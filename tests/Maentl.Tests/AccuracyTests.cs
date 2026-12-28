using System.Text;
using BL;
using BL.Import;
using BL.Suggestions;
using Enums;

namespace Maentl.Tests;

/// <summary>Someone's own notes next to what was suggested: reading the notes and the calculation.</summary>
public sealed class AccuracyTests
{
    private static readonly Guid Jansen = Guid.NewGuid(), Vries = Guid.NewGuid();
    private static readonly NotesClient[] Clients =
        [new(Jansen, "1001", "Jansen BV"), new(Vries, "1002", "De Vries Holding"), new(Guid.NewGuid(), "1003", "De Vries Beheer")];
    private static readonly DateTime Nine = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private static NotedTime Note(int from, int to, Guid? client) => new(from, Nine.AddMinutes(from), Nine.AddMinutes(to), client, null);
    private static SuggestedTime Said(int from, int to, Guid? client, int? minutes = null) =>
        new(Guid.NewGuid(), Nine.AddMinutes(from), Nine.AddMinutes(to), minutes ?? to - from, client);

    private static (List<NotedTime> Notes, List<DTO.NoteProblem> Problems) Read(string rows, string header = "datum;van;tot;klant;wat") =>
        NotesReader.Read(TableReader.ReadCsv(new MemoryStream(Encoding.UTF8.GetBytes(header + "\n" + rows))), Clients);

    [Fact]
    public void Work_in_between_counts_for_its_own_client()
    {
        // An hour for Jansen with fifteen minutes for De Vries in the middle: both notes and both suggestions are right.
        NotedTime[] notes = [Note(0, 20, Jansen), Note(20, 35, Vries), Note(35, 60, Jansen)];
        var shared = Accuracy.Compare(notes, [Said(0, 60, Jansen, 45), Said(20, 35, Vries)]);
        Assert.Equal([20, 15, 25], notes.Select(n => shared.Where(s => s.Note == n && s.Suggestion.ClientId == n.ClientId).Sum(s => s.Minutes)));
        Assert.Equal(60, shared.Sum(s => s.Minutes));
    }

    [Fact]
    public void Wrong_missing_and_extra_time_are_told_apart_and_no_minute_counts_twice()
    {
        NotedTime[] notes = [Note(0, 30, Jansen), Note(60, 90, Vries)];
        var wrong = Said(0, 20, Vries);
        var unknown = Said(20, 25, null);
        var after = Said(85, 120, Vries);
        var shared = Accuracy.Compare(notes, [wrong, unknown, after]);
        Assert.Equal((20, 5), (shared.Single(s => s.Suggestion == wrong).Minutes, shared.Single(s => s.Suggestion == unknown).Minutes));
        Assert.Equal(5, shared.Single(s => s.Suggestion == after && s.Note is not null).Minutes);
        Assert.Equal(30, shared.Single(s => s.Note is null).Minutes);
        Assert.Equal(60, shared.Sum(s => s.Minutes));
    }

    [Fact]
    public void Two_suggestions_in_the_same_time_never_fill_a_note_twice()
    {
        var shared = Accuracy.Compare([Note(0, 30, Jansen)], [Said(0, 30, Jansen), Said(0, 30, Jansen)]);
        Assert.Equal((30, 30), (shared.Where(s => s.Note is not null).Sum(s => s.Minutes), shared.Where(s => s.Note is null).Sum(s => s.Minutes)));
    }

    [Fact]
    public void The_largest_correction_is_the_outcome()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        SuggestionOutcome Of((Guid?, Guid?, int) said, (Guid?, Guid?, int)? booked, bool split = false) =>
            Accuracy.Outcome(SuggestionStatus.Accepted, split, said, booked);
        Assert.Equal(SuggestionOutcome.Unchanged, Of((Jansen, a, 10), (Jansen, a, 10)));
        Assert.Equal(SuggestionOutcome.TimeChanged, Of((Jansen, a, 10), (Jansen, a, 15)));
        Assert.Equal(SuggestionOutcome.DossierMissing, Of((Jansen, null, 10), (Jansen, a, 15)));
        Assert.Equal(SuggestionOutcome.DossierChanged, Of((Jansen, a, 10), (Jansen, b, 10)));
        Assert.Equal(SuggestionOutcome.ClientMissing, Of((null, null, 10), (Jansen, a, 10)));
        Assert.Equal(SuggestionOutcome.ClientChanged, Of((Jansen, a, 10), (Vries, b, 5)));
        Assert.Equal(SuggestionOutcome.ClientChanged, Of((Jansen, a, 10), (null, null, 10)));
        Assert.Equal(SuggestionOutcome.Unchanged, Of((null, null, 10), (null, null, 10)));
        Assert.Equal(SuggestionOutcome.Split, Of((Jansen, a, 10), (Jansen, a, 10), split: true));
        Assert.Equal(SuggestionOutcome.NotWork, Accuracy.Outcome(SuggestionStatus.Rejected, false, (Jansen, a, 10), null));
        Assert.Equal(SuggestionOutcome.Open, Accuracy.Outcome(SuggestionStatus.Open, true, (Jansen, a, 10), null));
    }

    [Theory]
    [InlineData("1-12-2026;9:00;9:45;Jansen;Aangifte")]
    [InlineData("01/12/2026;09.00;09.45;1001;")]
    [InlineData("2026-12-01;09:00:00;09:45:00;jansen bv;")]
    [InlineData("46357;0.375;0.40625;JANSEN BV;")] // how Excel keeps a date and a time
    public void Notes_are_read_the_way_people_and_Excel_write_them(string row)
    {
        var (notes, problems) = Read(row);
        Assert.Empty(problems);
        var note = Assert.Single(notes);
        Assert.Equal((Nine, 45, (Guid?)Jansen), (note.Start, note.Minutes, note.ClientId));
    }

    [Theory]
    [InlineData("32-12-2026;9:00;9:45;Jansen;", "date")]
    [InlineData("1-12-1999;9:00;9:45;Jansen;", "date")]
    [InlineData("1e300;9:00;9:45;Jansen;", "date")]
    [InlineData("1-12-2026;25:00;26:00;Jansen;", "time")]
    [InlineData("1-12-2026;-0.5;9:45;Jansen;", "time")]
    [InlineData("1-12-2026;9:45;9:00;Jansen;", "after the start")]
    [InlineData("29-3-2026;2:15;2:45;Jansen;", "does not exist")]
    [InlineData("1-12-2099;9:00;9:45;Jansen;", "not been yet")]
    [InlineData("1-12-2026;9:00;9:45;Bakker;", "not in Midiora")]
    [InlineData("1-12-2026;9:00;9:45;Ja;", "not in Midiora")]
    [InlineData("1-12-2026;9:00;9:45;De Vries;", "More than one")]
    [InlineData("1-12-2026;9:00;9:45;Jansen;a\u0007b", "not allowed")]
    [InlineData("1-12-2026;9:00;9:45;Jansen;a\u202eb", "not allowed")]
    public void An_unclear_line_is_reported_never_guessed(string row, string message)
    {
        var (notes, problems) = Read(row);
        Assert.Empty(notes);
        var problem = Assert.Single(problems);
        Assert.Equal(2, problem.Row);
        Assert.Contains(message, problem.Message);
    }

    [Fact]
    public void Internal_work_has_no_client_and_overlapping_lines_are_reported()
    {
        var (notes, problems) = Read("1-12-2026;9:00;9:45;;Overleg\n1-12-2026;9:30;10:00;Jansen;\n1-12-2026;9:45;10:00;1002;");
        Assert.Equal([null, (Guid?)Vries], notes.Select(n => n.ClientId));
        Assert.Contains("overlaps with row 2", Assert.Single(problems).Message);
    }

    [Fact]
    public void Files_without_the_columns_or_over_too_many_days_are_refused()
    {
        Assert.Throws<DomainException>(() => Read("x", "naam"));
        Assert.Throws<DomainException>(() => Read("1-12-2026;1-12-2026;9:00;9:45;Jansen", "datum;date;van;tot;klant"));
        Assert.Throws<DomainException>(() => Read("1-10-2026;9:00;9:45;Jansen;\n1-12-2026;9:00;9:45;Jansen;"));
    }
}
