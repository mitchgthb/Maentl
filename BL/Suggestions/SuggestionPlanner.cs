namespace BL.Suggestions
{
    /// <summary>A suggestion before it is stored.</summary>
    public sealed record PlannedSuggestion(
        DateTime Start,
        DateTime End,
        int Minutes,
        IReadOnlyList<Guid> ActivityEventIds,
        Guid? ClientId,
        DossierFacts? Dossier,
        double Confidence,
        string Reason);

    /// <summary>
    /// Turns the attributed timeline into suggestions: one per stretch of work for one client, and
    /// one per stretch of work no client was found for (so the user can still assign it). Minutes
    /// are the time actually on the timeline; gaps between segments are never counted.
    /// </summary>
    public static class SuggestionPlanner
    {
        /// <summary>Work on the same client with breaks up to this long is one suggestion.</summary>
        public static readonly TimeSpan MergeGap = TimeSpan.FromMinutes(5);

        /// <summary>An unattributed interruption this short, between work for one client, counts for that client.</summary>
        public static readonly TimeSpan ShortInterruption = TimeSpan.FromMinutes(2);

        /// <summary>Suggestions shorter than this are left out.</summary>
        public const double MinMinutes = 1;

        public static List<PlannedSuggestion> Plan(IReadOnlyList<TimelineSegment> timeline, AttributionRules rules)
        {
            var attributed = timeline.Select(s => (Segment: s, Attribution: rules.Attribute(s.Activity))).ToList();

            // A quick look elsewhere (under 2 minutes, no client) between work for the same client stays with that client.
            for (var i = 1; i + 1 < attributed.Count; i++)
            {
                var (segment, attribution) = attributed[i];
                if (attribution.ClientId is not null || segment.End - segment.Start >= ShortInterruption) continue;
                var (before, after) = (attributed[i - 1].Attribution, attributed[i + 1].Attribution);
                if (before.ClientId is { } client && after.ClientId == client
                    && attributed[i + 1].Segment.Start - attributed[i - 1].Segment.End <= MergeGap + ShortInterruption)
                    attributed[i] = (segment, before with { Confidence = 0, Reasons = [] });
            }

            var groups = new List<List<(TimelineSegment Segment, Attribution Attribution)>>();
            foreach (var item in attributed)
            {
                var last = groups.Count > 0 ? groups[^1] : null;
                if (last is not null && last[^1].Attribution.ClientId == item.Attribution.ClientId
                    && item.Segment.Start - last[^1].Segment.End <= MergeGap)
                    last.Add(item);
                else
                    groups.Add([item]);
            }

            var planned = new List<PlannedSuggestion>();
            foreach (var group in groups)
            {
                var minutes = group.Sum(g => g.Segment.Minutes);
                if (minutes < MinMinutes) continue;

                var start = group[0].Segment.Start;
                var end = group[^1].Segment.End;
                var activityIds = group.Select(g => g.Segment.Activity.Id).Distinct().ToList();
                var clientId = group[0].Attribution.ClientId;

                if (clientId is null)
                {
                    planned.Add(new PlannedSuggestion(start, end, Round(minutes), activityIds, null, null, 0,
                        Limit("No client found. " + Describe(group.Select(g => g.Segment)))));
                    continue;
                }

                // The strongest evidence in the stretch is the reason; time-weighted confidence keeps a single
                // stray match from making a long stretch look certain.
                var withEvidence = group.Where(g => g.Attribution.Reasons.Count > 0).ToList();
                var weight = withEvidence.Sum(g => g.Segment.Minutes);
                var confidence = weight > 0 ? withEvidence.Sum(g => g.Attribution.Confidence * g.Segment.Minutes) / weight : 0;
                var reasons = withEvidence
                    .OrderByDescending(g => g.Attribution.Confidence).ThenByDescending(g => g.Segment.Minutes)
                    .SelectMany(g => g.Attribution.Reasons).Distinct().Take(3).ToList();

                var (dossier, certainty, dossierReason) = rules.PickDossier(clientId.Value, group.Select(g => g.Segment.Activity));
                if (dossierReason is not null) reasons.Add(dossierReason);

                planned.Add(new PlannedSuggestion(start, end, Round(minutes), activityIds, clientId, dossier,
                    Math.Round(confidence * certainty, 2), Limit(string.Join("; ", reasons))));
            }
            return planned;
        }

        /// <summary>"Excel 25m, Chrome 10m (other browsing)": what the time was spent in.</summary>
        private static string Describe(IEnumerable<TimelineSegment> segments) =>
            string.Join(", ", segments
                .GroupBy(s => s.Activity.App ?? s.Activity.Source.ToString())
                .Select(g => (App: g.Key, Minutes: g.Sum(s => s.Minutes)))
                .OrderByDescending(x => x.Minutes)
                .Take(3)
                .Select(x => $"{x.App} {Round(x.Minutes)}m"));

        private static int Round(double minutes) => Math.Max(1, (int)Math.Round(minutes, MidpointRounding.AwayFromZero));

        private static string Limit(string text) => text.Length <= 500 ? text : text[..497] + "...";
    }
}
