using BL.Suggestions;
using Enums;
using Maentl.SQL.Model;

namespace Maentl.Tests;

/// <summary>The counting of the pilot report: right numbers, and never anything about a few people.</summary>
public sealed class PilotReportTests
{
    private static readonly DateOnly Monday = new(2026, 11, 30);

    private static CountedSuggestion Said(ReportSource source, SuggestionOutcome outcome = SuggestionOutcome.Unchanged, int minutes = 10, int? booked = 10, int day = 0) =>
        new(Monday.AddDays(day), source, outcome, minutes, booked);

    private static IReadOnlyList<ReportWeek> Count(params CountedSuggestion[][] people) => PilotReport.Count(Guid.NewGuid(), Monday, people);

    private static int Decided(ReportWeek w) =>
        w.Unchanged + w.TimeChanged + w.DossierMissing + w.DossierChanged + w.ClientMissing + w.ClientChanged + w.Split + w.NotWork;

    [Fact]
    public void Five_people_who_decided_make_a_week_and_people_who_never_opened_the_inbox_do_not_count()
    {
        CountedSuggestion[] worked = [Said(ReportSource.Desktop)], never = [Said(ReportSource.Desktop, SuggestionOutcome.Open, booked: null)];
        var few = Assert.Single(Count(worked, worked, worked, worked, never, never, never));
        Assert.Equal((0, 0, 0, 0, 0), (few.People, Decided(few), few.Open, few.Days, few.SuggestedMinutes));

        var enough = Count(worked, worked, worked, worked, worked, never)[0];
        Assert.Equal((5, 5, 1, 6, 5), (enough.People, enough.Unchanged, enough.Open, enough.Days, enough.DaysFinished));
    }

    [Fact]
    public void Minutes_and_outcomes_are_added_up()
    {
        CountedSuggestion[] one =
        [
            Said(ReportSource.Mail, SuggestionOutcome.TimeChanged, 10, 25), Said(ReportSource.Mail, SuggestionOutcome.ClientMissing, 30, 20),
            Said(ReportSource.Mail, SuggestionOutcome.NotWork, 5, null, day: 1), Said(ReportSource.Mail, SuggestionOutcome.Open, 50, null, day: 1),
        ];
        var total = Count(one, one, one, one, one)[0];
        Assert.Equal((5, 5, 5, 5), (total.TimeChanged, total.ClientMissing, total.NotWork, total.Open));
        Assert.Equal((225, 225, 125, 150), (total.SuggestedMinutes, total.BookedMinutes, total.CorrectedMinutes, total.NoClientMinutes));
        Assert.Equal((10, 5), (total.Days, total.DaysFinished));
    }

    [Fact]
    public void A_source_of_a_few_people_cannot_be_found_by_subtracting_the_others()
    {
        // Five people used the tray app and the extension, one of them the calendar too.
        CountedSuggestion[] usual = [Said(ReportSource.Desktop), Said(ReportSource.Browser), Said(ReportSource.Browser)];
        var rows = Count(usual, usual, usual, usual, [.. usual, Said(ReportSource.Calendar, SuggestionOutcome.ClientChanged)]);
        // The calendar went into "other", and because that was one person, a whole source went with it.
        Assert.Equal([ReportSource.Total, ReportSource.Browser, ReportSource.Other], rows.Select(r => r.Source));
        Assert.Equal((5, 6), (rows[2].People, Decided(rows[2])));
    }

    [Fact]
    public void Whatever_people_did_no_row_and_no_remainder_is_about_fewer_than_five()
    {
        var random = new Random(20261228);
        var sources = Enum.GetValues<ReportSource>().Where(s => s != ReportSource.Total).ToArray();
        var outcomes = Enum.GetValues<SuggestionOutcome>();
        for (var i = 0; i < 3000; i++)
        {
            var people = Enumerable.Range(0, random.Next(0, 12)).Select(_ => Enumerable.Range(0, random.Next(0, 5))
                .Select(_ => Said(sources[random.Next(sources.Length)], outcomes[random.Next(outcomes.Length)])).ToArray()).ToArray();
            var rows = Count(people);
            var total = rows[0];
            var decided = people.Select(p => p.Where(s => s.Outcome != SuggestionOutcome.Open).ToList()).Where(p => p.Count > 0).ToList();
            if (decided.Count < 5) { Assert.Equal(0, Assert.Single(rows).People); continue; }

            Assert.Equal((decided.Count, decided.Sum(p => p.Count)), (total.People, Decided(total)));
            Assert.All(rows, r => Assert.True(r.People >= PilotReportLimits.MinPeople));
            // Every number of the total is in the rows below it, so nothing is left over to subtract.
            if (rows.Count > 1) Assert.Equal(Decided(total), rows.Skip(1).Sum(Decided));
            // "Other" says who it is about by which sources are missing: count them again from the start.
            var shown = rows.Skip(1).Select(r => r.Source).Where(s => s != ReportSource.Other).ToHashSet();
            var rest = decided.Count(p => p.Any(s => !shown.Contains(s.Source)));
            if (rows.Count > 1) Assert.True(rest is 0 or >= 5);
        }
    }

    [Theory]
    [InlineData("2026-12-28", "2026-12-28")] // a Monday
    [InlineData("2026-12-29", "2027-01-04")]
    [InlineData("2027-01-03", "2027-01-04")]
    public void Only_whole_weeks_after_switching_on_count(string from, string monday) =>
        Assert.Equal(DateOnly.Parse(monday), PilotReport.FirstMonday(DateOnly.Parse(from)));

    [Fact]
    public void The_source_is_the_one_that_says_most()
    {
        Assert.Equal(ReportSource.Calendar, PilotReport.SourceOf([(ActivitySource.Desktop, 60), (ActivitySource.Calendar, 30)]));
        Assert.Equal(ReportSource.Mail, PilotReport.SourceOf([(ActivitySource.Browser, 60), (ActivitySource.Mail, 1)]));
        Assert.Equal(ReportSource.Browser, PilotReport.SourceOf([(ActivitySource.Browser, 20), (ActivitySource.Browser, 20), (ActivitySource.Desktop, 30)]));
        Assert.Equal(ReportSource.Other, PilotReport.SourceOf([]));
    }
}
