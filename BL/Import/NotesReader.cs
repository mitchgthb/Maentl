using System.Globalization;
using System.Text.RegularExpressions;
using BL.Suggestions;
using DTO;

namespace BL.Import
{
    public sealed record NotesClient(Guid Id, string Number, string Name);

    /// <summary>
    /// Reads someone's own notes of a day (date, from, to, client, what) from CSV or Excel. A line that
    /// is not clear is reported and left out, never guessed: a wrong note would blame the wrong thing.
    /// </summary>
    public static partial class NotesReader
    {
        public const int MaxNotes = 2_000;
        /// <summary>First to last day of the notes.</summary>
        public const int MaxDays = 31;

        private enum Field { Date, From, To, Client, What }

        private static readonly Dictionary<string, Field> HeaderAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["datum"] = Field.Date, ["date"] = Field.Date, ["dag"] = Field.Date, ["day"] = Field.Date,
            ["van"] = Field.From, ["begin"] = Field.From, ["start"] = Field.From, ["from"] = Field.From,
            ["tot"] = Field.To, ["eind"] = Field.To, ["einde"] = Field.To, ["end"] = Field.To, ["to"] = Field.To, ["until"] = Field.To,
            ["klant"] = Field.Client, ["client"] = Field.Client, ["klantnaam"] = Field.Client, ["klantnummer"] = Field.Client,
            ["wat"] = Field.What, ["what"] = Field.What, ["omschrijving"] = Field.What, ["description"] = Field.What,
        };

        [GeneratedRegex(TextPatterns.Line, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex LineRegex();

        public static (List<NotedTime> Notes, List<NoteProblem> Problems) Read(Table table, IReadOnlyList<NotesClient> clients)
        {
            var columns = new Dictionary<Field, int>();
            for (var i = 0; i < table.Headers.Count; i++)
                if (HeaderAliases.TryGetValue(table.Headers[i], out var field) && !columns.TryAdd(field, i))
                    throw DomainException.Invalid("Two columns of the file mean the same. Use the template.");
            if (!columns.ContainsKey(Field.Date) || !columns.ContainsKey(Field.From) || !columns.ContainsKey(Field.To) || !columns.ContainsKey(Field.Client))
                throw DomainException.Invalid("The file needs the columns datum, van, tot and klant. Use the template.");
            if (table.Rows.Count > MaxNotes) throw DomainException.Invalid($"The file has more than {MaxNotes} lines. Split it into smaller files.");

            var notes = new List<NotedTime>();
            var problems = new List<NoteProblem>();
            for (var i = 0; i < table.Rows.Count; i++)
            {
                var row = i + 2; // the header is row 1
                string Cell(Field f) => columns.TryGetValue(f, out var c) ? table.Rows[i][c] : string.Empty;
                void Refuse(string message) => problems.Add(new NoteProblem(row, message));

                if (Date(Cell(Field.Date)) is not { } day) { Refuse("The date is not clear. Write it like 28-12-2026."); continue; }
                if (Time(Cell(Field.From)) is not { } from || Time(Cell(Field.To)) is not { } to) { Refuse("The time is not clear. Write it like 9:30."); continue; }
                if (to <= from) { Refuse("The end must be after the start. Split work past midnight over two days."); continue; }
                if (FirmClock.At(day, from) is not { } start || FirmClock.At(day, to) is not { } end || end <= start)
                { Refuse("This time does not exist on that day: the clock changed."); continue; }
                if (day > FirmClock.Today) { Refuse("This day has not been yet."); continue; }

                var what = Cell(Field.What);
                if (what.Length > 200 || !LineRegex().IsMatch(what) || what.Any(NoHiddenCharactersAttribute.IsHidden))
                { Refuse("The description is longer than 200 characters or holds characters that are not allowed."); continue; }

                var written = Cell(Field.Client);
                Guid? client = null;
                if (written.Length > 0)
                {
                    var found = Find(written, clients);
                    if (found.Count != 1)
                    {
                        Refuse(found.Count == 0 ? "This client is not in Midiora. Use the name or number from the Clients page."
                                                : "More than one client fits this name. Use the client number.");
                        continue;
                    }
                    client = found[0].Id;
                }
                notes.Add(new NotedTime(row, start, end, client, what.Length == 0 ? null : what));
            }

            var ordered = new List<NotedTime>();
            foreach (var note in notes.OrderBy(n => n.Start).ThenBy(n => n.Row))
            {
                if (ordered.Count > 0 && note.Start < ordered[^1].End)
                    problems.Add(new NoteProblem(note.Row, $"This time overlaps with row {ordered[^1].Row}."));
                else ordered.Add(note);
            }
            if (ordered.Count > 0 && (ordered[^1].Start - ordered[0].Start).TotalDays > MaxDays)
                throw DomainException.Invalid($"The notes cover more than {MaxDays} days. Split them into smaller files.");
            return (ordered, problems.OrderBy(p => p.Row).ToList());
        }

        /// <summary>By number, then by the whole name, then by a part of it ("Jansen" for "Jansen BV").</summary>
        private static List<NotesClient> Find(string written, IReadOnlyList<NotesClient> clients)
        {
            var found = clients.Where(c => c.Number.Equals(written, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0) found = clients.Where(c => c.Name.Equals(written, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0 && written.Length >= 3) found = clients.Where(c => c.Name.Contains(written, StringComparison.OrdinalIgnoreCase)).ToList();
            return found;
        }

        // Excel keeps a date as a number of days and a time as a part of a day.
        private static double? Number(string text) =>
            double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;

        private static DateOnly? Date(string text)
        {
            if (DateOnly.TryParseExact(text, ["d-M-yyyy", "d/M/yyyy", "yyyy-M-d"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                return day.Year is >= 2000 and <= 2100 ? day : null;
            // 36526 is 1 January 2000, 73050 is 31 December 2099.
            return Number(text) is >= 36526 and <= 73050 and { } n ? DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(n))) : null;
        }

        private static TimeOnly? Time(string text)
        {
            if (TimeOnly.TryParseExact(text, ["H:mm", "H:mm:ss", "H.mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return time;
            if (Number(text) is not (>= 0 and < 1 and { } part)) return null;
            var minutes = (int)Math.Round(part * 1440);
            return minutes < 1440 ? new TimeOnly(minutes / 60, minutes % 60) : null;
        }
    }
}
