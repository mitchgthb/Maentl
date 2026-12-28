using Enums;
using Maentl.SQL.Model;

namespace BL.Suggestions
{
    /// <summary>A stretch of time in which one activity was what the user was doing.</summary>
    /// <param name="Measured">What was on screen, when Activity says what it was for: Outlook, for a sent message.</param>
    public sealed record TimelineSegment(DateTime Start, DateTime End, ActivityEvent Activity, ActivityEvent? Measured = null)
    {
        public double Minutes => (End - Start).TotalMinutes;
    }

    /// <summary>
    /// Merges the capture sources of one user into one timeline without overlaps. When sources
    /// overlap, the most specific one wins: a call or meeting over the screen, the browser
    /// extension's page over the tray app's "Chrome is in front". An appointment with nobody else in
    /// it is only a plan: anything measured wins from it. A sent message has no measured length and is
    /// not on the timeline: MailTime gives it the Outlook time before it was sent.
    /// </summary>
    public static class Timeline
    {
        public static int Priority(ActivityEvent activity) => activity.Source switch
        {
            ActivitySource.Call => 6,
            ActivitySource.Calendar => Microsoft365.Meetings.IsOwn(activity) ? 1 : 5,
            ActivitySource.Manual => 4,
            ActivitySource.Browser => 3,
            ActivitySource.Desktop => 2,
            _ => 0, // Mail: not on the timeline
        };

        /// <summary>Non-overlapping segments within [from, to), in time order.</summary>
        public static List<TimelineSegment> Build(IEnumerable<ActivityEvent> activities, DateTime from, DateTime to)
        {
            var events = activities
                .Where(a => Priority(a) > 0 && a.EndedAt is { } end && end > a.StartedAt && end > from && a.StartedAt < to)
                .Select(a => (Activity: a, Start: Max(a.StartedAt, from), End: Min(a.EndedAt!.Value, to)))
                .OrderBy(e => e.Start)
                .ToList();

            var bounds = events.SelectMany(e => new[] { e.Start, e.End }).Distinct().Order().ToList();
            var segments = new List<TimelineSegment>();
            var active = new List<(ActivityEvent Activity, DateTime Start, DateTime End)>();
            var next = 0;

            for (var i = 0; i + 1 < bounds.Count; i++)
            {
                DateTime a = bounds[i], b = bounds[i + 1];
                while (next < events.Count && events[next].Start <= a) active.Add(events[next++]);
                active.RemoveAll(e => e.End <= a);

                // Highest priority wins; between equals, the one that started last (the latest switch).
                (ActivityEvent Activity, DateTime Start, DateTime End)? best = null;
                foreach (var e in active)
                {
                    if (e.Start > a || e.End < b) continue;
                    if (best is null || Wins(e, best.Value)) best = e;
                }
                if (best is null) continue;

                if (segments.Count > 0 && segments[^1].Activity == best.Value.Activity && segments[^1].End == a)
                    segments[^1] = segments[^1] with { End = b };
                else
                    segments.Add(new TimelineSegment(a, b, best.Value.Activity));
            }
            return segments;
        }

        /// <summary>The segments with the given time ranges taken out (time the user already decided on).</summary>
        public static List<TimelineSegment> Without(IEnumerable<TimelineSegment> segments, Func<TimelineSegment, IEnumerable<(DateTime Start, DateTime End)>> excluded)
        {
            var result = new List<TimelineSegment>();
            foreach (var segment in segments)
            {
                var pieces = new List<TimelineSegment> { segment };
                foreach (var (start, end) in excluded(segment))
                {
                    pieces = pieces.SelectMany(p =>
                    {
                        if (end <= p.Start || start >= p.End) return [p];
                        var left = new List<TimelineSegment>();
                        if (start > p.Start) left.Add(p with { End = start });
                        if (end < p.End) left.Add(p with { Start = end });
                        return left;
                    }).ToList();
                }
                result.AddRange(pieces);
            }
            return result;
        }

        private static bool Wins((ActivityEvent Activity, DateTime Start, DateTime End) e, (ActivityEvent Activity, DateTime Start, DateTime End) best)
        {
            var (pe, pb) = (Priority(e.Activity), Priority(best.Activity));
            if (pe != pb) return pe > pb;
            if (e.Activity.StartedAt != best.Activity.StartedAt) return e.Activity.StartedAt > best.Activity.StartedAt;
            return e.Activity.Id.CompareTo(best.Activity.Id) > 0;
        }

        private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
        private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    }
}
