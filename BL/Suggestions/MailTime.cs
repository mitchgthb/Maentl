using BL.Microsoft365;
using Enums;
using Maentl.SQL.Model;

namespace BL.Suggestions
{
    /// <summary>
    /// Gives each sent message the time that was measured in Outlook until it was sent. Nothing is estimated:
    /// a message without measured time, such as one sent from a phone, gets none.
    /// </summary>
    public static class MailTime
    {
        /// <summary>Outlook was in front until this long before the message went out ("undo send", a slow connection).</summary>
        public static readonly TimeSpan SendDelay = TimeSpan.FromMinutes(2);

        public static List<TimelineSegment> Assign(IReadOnlyList<TimelineSegment> timeline, IEnumerable<ActivityEvent> mails, AttributionRules rules)
        {
            var result = timeline.ToList();
            foreach (var mail in mails.Where(m => m.Source == ActivitySource.Mail && m.EndedAt is not null).OrderBy(m => m.EndedAt))
                if (rules.Attribute(mail).ClientId is { } client)
                    result = Assign(result, mail, client, rules);
            return result;
        }

        private static List<TimelineSegment> Assign(List<TimelineSegment> timeline, ActivityEvent mail, Guid client, AttributionRules rules)
        {
            DateTime from = mail.StartedAt, sent = mail.EndedAt!.Value;
            // Reading another client's mail in between is not time for this message.
            bool Writing(TimelineSegment s) =>
                s.Measured is null && Mails.IsMailTime(s.Activity) && (rules.Attribute(s.Activity).ClientId is not { } other || other == client);

            // Back from the moment it was sent, for as long as the mail time goes on.
            int first = -1, last = -1;
            var reached = sent;
            for (var i = timeline.Count - 1; i >= 0; i--)
            {
                var s = timeline[i];
                if (s.Start >= sent) continue;
                if (s.End <= from) break;
                if (!Writing(s)) continue;
                if (reached - s.End > (last < 0 ? SendDelay : SuggestionPlanner.MergeGap)) break;
                (first, last, reached) = (i, last < 0 ? i : last, s.Start);
            }
            if (last < 0) return timeline;

            // Outlook stays in front for a moment after the message before this one. Time away that is longer
            // than the mail time before it is not a pause in writing: this message starts after it.
            for (var i = first + 1; i <= last; i++)
            {
                if (!Writing(timeline[i])) continue;
                var j = i - 1;
                while (j > first && !Writing(timeline[j])) j--;
                var written = Enumerable.Range(first, j - first + 1).Select(k => timeline[k]).Where(Writing)
                    .Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.End - (s.Start > from ? s.Start : from)));
                if (timeline[i].Start - timeline[j].End > written) first = i;
            }

            var result = new List<TimelineSegment>(timeline.Count + 2);
            for (var i = 0; i < timeline.Count; i++)
            {
                var s = timeline[i];
                if (i < first || i > last || !(Writing(s) || (i > first && i < last && IsGlance(s, rules)))) { result.Add(s); continue; }
                DateTime start = s.Start > from ? s.Start : from, end = s.End < sent ? s.End : sent;
                if (s.Start < start) result.Add(s with { End = start });
                result.Add(new TimelineSegment(start, end, mail, s.Activity));
                if (end < s.End) result.Add(s with { Start = end });
            }
            return result;
        }

        /// <summary>A quick look at something else while writing, as with other work.</summary>
        private static bool IsGlance(TimelineSegment s, AttributionRules rules) =>
            s.Measured is null && s.Activity.Source is ActivitySource.Desktop or ActivitySource.Browser
            && s.End - s.Start < SuggestionPlanner.ShortInterruption && rules.Attribute(s.Activity).ClientId is null;
    }
}
