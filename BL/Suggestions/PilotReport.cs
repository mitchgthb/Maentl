using Enums;
using Maentl.SQL.Model;

namespace BL.Suggestions
{
    /// <summary>One suggestion as the pilot report counts it: how it ended, and nothing about what it was.</summary>
    public sealed record CountedSuggestion(DateOnly Day, ReportSource Source, SuggestionOutcome Outcome, int Minutes, int? BookedMinutes);

    /// <summary>
    /// Adds up a week of a firm. Nothing leaves here about fewer than <see cref="PilotReportLimits.MinPeople"/>
    /// people, also not by subtracting one number from another. Reads and stores nothing itself.
    /// </summary>
    public static class PilotReport
    {
        /// <summary>
        /// A week is counted this many days after its Monday, once: people get three days to finish it, and a
        /// count that changed later would show what one person did in between.
        /// </summary>
        public const int DaysUntilCounted = 10;

        /// <summary>Activity must be kept at least this long, or a week would lose suggestions before it is counted.</summary>
        public const int MinRetentionDays = 14;

        /// <summary>The first day of the first whole week from this day on.</summary>
        public static DateOnly FirstMonday(DateOnly from) => from.AddDays((8 - (int)from.DayOfWeek) % 7);

        /// <summary>The source that says most about where a suggestion came from.</summary>
        public static ReportSource SourceOf(IEnumerable<(ActivitySource Source, double Minutes)> activities)
        {
            var list = activities.ToList();
            if (list.Any(a => a.Source == ActivitySource.Calendar)) return ReportSource.Calendar;
            if (list.Any(a => a.Source == ActivitySource.Mail)) return ReportSource.Mail;
            return list.GroupBy(a => a.Source).OrderByDescending(g => g.Sum(a => a.Minutes)).ThenBy(g => g.Key).FirstOrDefault()?.Key switch
            {
                ActivitySource.Desktop => ReportSource.Desktop,
                ActivitySource.Browser => ReportSource.Browser,
                _ => ReportSource.Other, // also once the activity was deleted
            };
        }

        /// <param name="people">Per person, their suggestions of that week.</param>
        /// <returns>The total first, then per source. Only an empty total when too few people decided on anything.</returns>
        public static IReadOnlyList<ReportWeek> Count(Guid firm, DateOnly monday, IReadOnlyList<IReadOnlyList<CountedSuggestion>> people)
        {
            // Only who decided on something counts as a person: numbers about one person who worked in the
            // inbox and four who never opened it are numbers about one person.
            var decided = people.Select(p => p.Where(s => s.Outcome != SuggestionOutcome.Open).ToList()).Where(p => p.Count > 0).ToList();
            var total = new ReportWeek { TenantId = firm, Monday = monday, Source = ReportSource.Total };
            if (decided.Count < PilotReportLimits.MinPeople) return [total];

            Fill(total, decided);
            total.Open = people.Sum(p => p.Count(s => s.Outcome == SuggestionOutcome.Open));
            var days = people.SelectMany(p => p.GroupBy(s => s.Day)).ToList();
            total.Days = days.Count;
            total.DaysFinished = days.Count(d => d.All(s => s.Outcome != SuggestionOutcome.Open));

            // A source used by too few people goes into "other". When "other" itself is about too few people, the
            // next smallest source goes in as well: total minus the rest must never leave a few people over.
            var bySource = Enum.GetValues<ReportSource>().Where(s => s != ReportSource.Total)
                .ToDictionary(s => s, s => decided.Select(p => p.Where(x => x.Source == s).ToList()).ToList());
            int People(ReportSource s) => bySource[s].Count(p => p.Count > 0);
            void ToOther(ReportSource s)
            {
                bySource[ReportSource.Other] = bySource[ReportSource.Other].Zip(bySource[s], (a, b) => a.Concat(b).ToList()).ToList();
                bySource.Remove(s);
            }
            foreach (var s in bySource.Keys.Where(s => s != ReportSource.Other && People(s) < PilotReportLimits.MinPeople).ToList()) ToOther(s);
            while (People(ReportSource.Other) is > 0 and < PilotReportLimits.MinPeople && bySource.Count > 1)
                ToOther(bySource.Keys.Where(s => s != ReportSource.Other).OrderBy(People).ThenBy(s => s).First());

            var result = new List<ReportWeek> { total };
            foreach (var (source, list) in bySource.OrderBy(b => b.Key))
            {
                if (People(source) == 0 || (source == ReportSource.Other && bySource.Count == 1)) continue;
                var row = new ReportWeek { TenantId = firm, Monday = monday, Source = source };
                Fill(row, list.Where(p => p.Count > 0).ToList());
                result.Add(row);
            }
            return result;
        }

        private static void Fill(ReportWeek row, IReadOnlyList<IReadOnlyList<CountedSuggestion>> people)
        {
            var all = people.SelectMany(p => p).ToList();
            int Of(SuggestionOutcome outcome) => all.Count(s => s.Outcome == outcome);
            row.People = people.Count;
            row.Unchanged = Of(SuggestionOutcome.Unchanged);
            row.TimeChanged = Of(SuggestionOutcome.TimeChanged);
            row.DossierMissing = Of(SuggestionOutcome.DossierMissing);
            row.DossierChanged = Of(SuggestionOutcome.DossierChanged);
            row.ClientMissing = Of(SuggestionOutcome.ClientMissing);
            row.ClientChanged = Of(SuggestionOutcome.ClientChanged);
            row.Split = Of(SuggestionOutcome.Split);
            row.NotWork = Of(SuggestionOutcome.NotWork);
            row.SuggestedMinutes = all.Sum(s => s.Minutes);
            row.BookedMinutes = all.Sum(s => s.BookedMinutes ?? 0);
            row.CorrectedMinutes = all.Sum(s => s.BookedMinutes is { } b ? Math.Abs(b - s.Minutes) : 0);
            row.NoClientMinutes = all.Where(s => s.Outcome == SuggestionOutcome.ClientMissing).Sum(s => s.Minutes);
        }
    }
}
