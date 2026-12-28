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

        /// <summary>A sent message is certain, so a short one counts sooner.</summary>
        public const double MinMailMinutes = 0.5;

        /// <summary>The most a meeting can score: below the inbox's "sure" (0.8), because a calendar holds planned time.</summary>
        public const double PlannedCap = 0.7;

        public const string PlannedReason = "planned time, please check";

        /// <summary>What is left of an appointment with only yourself, between measured work, counts from this length.</summary>
        public static readonly TimeSpan OwnAppointmentMin = TimeSpan.FromMinutes(5);

        public static List<PlannedSuggestion> Plan(IReadOnlyList<TimelineSegment> timeline, AttributionRules rules)
        {
            var attributed = timeline
                .Where(s => !Microsoft365.Meetings.IsOwn(s.Activity) || s.End - s.Start >= OwnAppointmentMin)
                .Select(s => (Segment: s, Attribution: rules.Attribute(s.Activity))).ToList();

            // A quick look elsewhere (under 2 minutes, no client) between work for the same client stays with that client.
            for (var i = 1; i + 1 < attributed.Count; i++)
            {
                var (segment, attribution) = attributed[i];
                if (attribution.ClientId is not null || segment.End - segment.Start >= ShortInterruption || IsApart(segment)) continue;
                var (before, after) = (attributed[i - 1].Attribution, attributed[i + 1].Attribution);
                if (before.ClientId is { } client && after.ClientId == client
                    && attributed[i + 1].Segment.Start - attributed[i - 1].Segment.End <= MergeGap + ShortInterruption)
                    attributed[i] = (segment, before with { Confidence = 0, Reasons = [] });
            }

            BetweenSameClient(attributed, rules);

            // Without a client, time on business sites is kept apart from everything else, so the user
            // sees it and can book it to a client in one step.
            var kinds = Kinds(attributed);
            var groups = new List<List<(TimelineSegment Segment, Attribution Attribution)>>();
            var messages = new Dictionary<Guid, List<(TimelineSegment Segment, Attribution Attribution)>>();
            for (var i = 0; i < attributed.Count; i++)
            {
                var item = attributed[i];
                // One message is one suggestion, also when a file was opened while writing it.
                if (IsMail(item.Segment))
                {
                    if (messages.TryGetValue(item.Segment.Activity.Id, out var message)) message.Add(item);
                    else groups.Add(messages[item.Segment.Activity.Id] = [item]);
                    continue;
                }
                var last = groups.Count > 0 ? groups[^1] : null;
                // A meeting or a message is a suggestion of its own: often charged differently, and a meeting is planned time.
                var apart = last is not null && (IsApart(item.Segment) || IsApart(last[^1].Segment)) && last[^1].Segment.Activity.Id != item.Segment.Activity.Id;
                if (last is not null && !apart && last[^1].Attribution.ClientId == item.Attribution.ClientId
                    && (item.Attribution.ClientId is not null || kinds[i] == kinds[i - 1])
                    && item.Segment.Start - last[^1].Segment.End <= MergeGap)
                    last.Add(item);
                else
                    groups.Add([item]);
            }

            var planned = new List<PlannedSuggestion>();
            foreach (var group in groups)
            {
                var minutes = group.Sum(g => g.Segment.Minutes);
                if (minutes < (IsMail(group[0].Segment) ? MinMailMinutes : MinMinutes)) continue;

                var start = group[0].Segment.Start;
                var end = group[^1].Segment.End;
                var activityIds = group.SelectMany(g => new[] { g.Segment.Activity.Id, g.Segment.Measured?.Id ?? g.Segment.Activity.Id }).Distinct().ToList();
                var clientId = group[0].Attribution.ClientId;

                if (clientId is null)
                {
                    planned.Add(new PlannedSuggestion(start, end, Round(minutes), activityIds, null, null, 0,
                        Limit("No client found. " + Describe(group.Select(g => g.Segment)) + (IsPlanned(group[0].Segment) ? "; " + PlannedReason : ""))));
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

                // A stretch that leans on a guess from context is never "sure": it must not be confirmed in bulk,
                // and it always says so.
                var guess = group.Select(g => g.Attribution.Reasons).FirstOrDefault(r => r is [var only] && only.StartsWith(ContextReason, StringComparison.Ordinal));
                if (guess is not null)
                {
                    confidence = Math.Min(confidence, ContextCap);
                    if (!reasons.Contains(guess[0])) reasons = [.. reasons.Take(2), guess[0]];
                }

                if (IsPlanned(group[0].Segment))
                {
                    confidence = Math.Min(confidence, PlannedCap);
                    reasons.Add(PlannedReason);
                }

                var (dossier, certainty, dossierReason) = rules.PickDossier(clientId.Value, group.Select(g => g.Segment.Activity));
                if (dossierReason is not null) reasons.Add(dossierReason);

                planned.Add(new PlannedSuggestion(start, end, Round(minutes), activityIds, clientId, dossier,
                    Math.Round(confidence * certainty, 2), Limit(string.Join("; ", reasons))));
            }
            return planned;
        }

        /// <summary>Business-site browsing between work for one client counts for that client, up to this long.</summary>
        public static readonly TimeSpan ContextLimit = TimeSpan.FromMinutes(15);

        /// <summary>Low on purpose: a guess from context, shown as "check this" so the user looks at it.</summary>
        public const double ContextConfidence = 0.45;

        /// <summary>The most a stretch with a context guess in it can score: below the inbox's "sure" (0.8).</summary>
        public const double ContextCap = 0.7;

        private static bool IsPlanned(TimelineSegment segment) => segment.Activity.Source == Enums.ActivitySource.Calendar;

        private static bool IsMail(TimelineSegment segment) => segment.Activity.Source == Enums.ActivitySource.Mail;

        private static bool IsApart(TimelineSegment segment) => IsPlanned(segment) || IsMail(segment);

        private const string ContextReason = "Business site between work for ";

        /// <summary>
        /// Portal pages (Belastingdienst, KvK, Exact...) rarely say which client they are about. When such
        /// browsing sits between two stretches of work for the same client, with no break longer than the
        /// merge gap, it was most likely for that client. Only business sites the extension recorded in
        /// detail qualify; "Other browsing" and desktop windows never get a client this way.
        /// </summary>
        private static void BetweenSameClient(List<(TimelineSegment Segment, Attribution Attribution)> attributed, AttributionRules rules)
        {
            static bool Candidate((TimelineSegment Segment, Attribution Attribution) x) =>
                x.Attribution.ClientId is null && x.Segment.Activity.Source == Enums.ActivitySource.Browser && x.Segment.Activity.Reference is not null;

            for (var i = 0; i < attributed.Count; i++)
            {
                if (!Candidate(attributed[i])) continue;
                var end = i;
                while (end + 1 < attributed.Count && Candidate(attributed[end + 1])
                       && attributed[end + 1].Segment.Start - attributed[end].Segment.End <= MergeGap) end++;

                if (i > 0 && end + 1 < attributed.Count
                    && attributed[i - 1].Attribution.ClientId is { } client && attributed[end + 1].Attribution.ClientId == client
                    && attributed[i].Segment.Start - attributed[i - 1].Segment.End <= MergeGap
                    && attributed[end + 1].Segment.Start - attributed[end].Segment.End <= MergeGap
                    && attributed[end].Segment.End - attributed[i].Segment.Start <= ContextLimit)
                {
                    var context = new Attribution(client, ContextConfidence, [ContextReason + rules.ClientName(client)]);
                    for (var j = i; j <= end; j++) attributed[j] = (attributed[j].Segment, context);
                }
                i = end;
            }
        }

        /// <summary>A page the extension recorded in detail: a business site, not "Other browsing".</summary>
        internal static bool IsBusinessSite(Enums.ActivitySource source, string? title) =>
            source == Enums.ActivitySource.Browser && title?.Trim() != LearningKeys.OtherBrowsing;

        /// <summary>
        /// True for each segment that is business-site browsing. A short stretch of something else
        /// (under 2 minutes) between business sites counts as part of them, so a second in which the
        /// extension had not caught up does not split the visit.
        /// </summary>
        private static bool[] Kinds(List<(TimelineSegment Segment, Attribution Attribution)> attributed)
        {
            var site = attributed.Select(a => IsBusinessSite(a.Segment.Activity.Source, a.Segment.Activity.Title)).ToArray();
            for (var i = 1; i + 1 < attributed.Count; i++)
            {
                if (site[i] || attributed[i].Segment.End - attributed[i].Segment.Start >= ShortInterruption) continue;
                var next = Array.IndexOf(site, true, i + 1);
                if (site[i - 1] && next > i && attributed[next].Segment.Start - attributed[i - 1].Segment.End <= ShortInterruption + MergeGap)
                    site[i] = true;
            }
            return site;
        }

        /// <summary>"Belastingdienst 1m, other browsing 3m, Excel 2m": what the time was spent on.</summary>
        private static string Describe(IEnumerable<TimelineSegment> segments) =>
            string.Join(", ", segments
                .GroupBy(s => Label(s.Activity), StringComparer.OrdinalIgnoreCase)
                .Select(g => (Label: g.Key, Minutes: g.Sum(s => s.Minutes)))
                .OrderByDescending(x => x.Minutes)
                .Where((x, i) => i == 0 || x.Minutes >= 0.5) // seconds in between are not worth naming
                .Take(3)
                .Select(x => $"{x.Label} {Round(x.Minutes)}m"));

        /// <summary>The site for a business page ("Voorlopige aanslag | Belastingdienst" → Belastingdienst), else the app.</summary>
        internal static string Label(Maentl.SQL.Model.ActivityEvent activity)
        {
            if (activity.Source == Enums.ActivitySource.Browser)
            {
                if (!IsBusinessSite(activity.Source, activity.Title)) return "other browsing";
                var bar = activity.Title!.LastIndexOf('|');
                if (bar >= 0 && activity.Title[(bar + 1)..].Trim() is { Length: > 1 } site) return site;
                if (Uri.TryCreate(activity.Reference, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
                    return uri.Host.StartsWith("www.", StringComparison.Ordinal) ? uri.Host[4..] : uri.Host;
                return activity.Title.Trim();
            }
            // The tray app sees the browser window; when the extension reported nothing for that moment it was no business site.
            if (DTO.Browsers.IsBrowser(activity.App)) return DTO.Browsers.IsLocalPdf(activity.Title, activity.Reference) ? "PDF" : "other browsing";
            return activity.App ?? activity.Source.ToString();
        }

        private static int Round(double minutes) => Math.Max(1, (int)Math.Round(minutes, MidpointRounding.AwayFromZero));

        private static string Limit(string text) => text.Length <= 500 ? text : text[..497] + "...";
    }
}
