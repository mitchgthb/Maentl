using Enums;
using Maentl.SQL.Model;

namespace BL.Effort
{
    /// <summary>Estimates the minutes of work behind an activity from one or more capture sources.</summary>
    public interface IEffortStrategy
    {
        IReadOnlyCollection<ActivitySource> Sources { get; }

        double EstimateMinutes(ActivityEvent activity);
    }

    public interface IEffortService
    {
        /// <summary>Estimated minutes for one activity, never negative.</summary>
        double EstimateMinutes(ActivityEvent activity);
    }

    /// <summary>
    /// The single entry point for effort estimates. Each capture source has exactly one
    /// strategy, checked at construction. The Phase 1 week 5 timeline builder uses this for
    /// activities that carry no measured duration (mainly mail).
    /// </summary>
    public sealed class EffortService : IEffortService
    {
        private readonly IReadOnlyDictionary<ActivitySource, IEffortStrategy> _bySource;

        public EffortService(IEnumerable<IEffortStrategy> strategies)
        {
            var pairs = strategies.SelectMany(s => s.Sources.Select(source => (source, s))).ToList();
            var duplicate = pairs.GroupBy(p => p.source).FirstOrDefault(g => g.Count() > 1);
            if (duplicate is not null)
                throw new InvalidOperationException($"More than one effort strategy for {duplicate.Key}.");

            _bySource = pairs.ToDictionary(p => p.source, p => p.s);
        }

        public double EstimateMinutes(ActivityEvent activity)
        {
            ArgumentNullException.ThrowIfNull(activity);

            if (!_bySource.TryGetValue(activity.Source, out var strategy))
                throw new NotSupportedException($"No effort strategy for {activity.Source}.");

            return Math.Max(0, Math.Round(strategy.EstimateMinutes(activity), 2));
        }
    }

    // Rule kept from the roadmap: estimates are suggestions, actual time is never inflated.

    /// <summary>Desktop, browser, call and manual activity are measured: their length is the effort.</summary>
    public sealed class MeasuredEffortStrategy : IEffortStrategy
    {
        public IReadOnlyCollection<ActivitySource> Sources { get; } =
            [ActivitySource.Desktop, ActivitySource.Browser, ActivitySource.Call, ActivitySource.Manual];

        public double EstimateMinutes(ActivityEvent a) => Duration(a);

        internal static double Duration(ActivityEvent a) =>
            a.EndedAt is { } end && end > a.StartedAt ? (end - a.StartedAt).TotalMinutes : 0;
    }

    /// <summary>A meeting takes exactly its scheduled length; no multipliers.</summary>
    public sealed class CalendarEffortStrategy : IEffortStrategy
    {
        public IReadOnlyCollection<ActivitySource> Sources { get; } = [ActivitySource.Calendar];

        public double EstimateMinutes(ActivityEvent a) => MeasuredEffortStrategy.Duration(a);
    }

    /// <summary>
    /// A sent or handled mail has no measured length: fixed handling time, more for reports
    /// and tax returns. Placeholder until mail time is measured from desktop activity.
    /// </summary>
    public sealed class MailEffortStrategy : IEffortStrategy
    {
        public const double DefaultMinutes = 30;
        public const double HeavyMinutes = 45;

        private static readonly string[] HeavyWords = ["report", "rapport", "aangifte", "jaarrekening"];

        public IReadOnlyCollection<ActivitySource> Sources { get; } = [ActivitySource.Mail];

        public double EstimateMinutes(ActivityEvent a) =>
            a.Title is { } subject && HeavyWords.Any(w => subject.Contains(w, StringComparison.OrdinalIgnoreCase))
                ? HeavyMinutes
                : DefaultMinutes;
    }
}
