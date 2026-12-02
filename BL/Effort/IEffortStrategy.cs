using Enums;

namespace BL.Effort
{
    /// <summary>
    /// Estimates the minutes of work behind one kind of captured activity.
    /// One implementation per <see cref="WorkSource"/>; <see cref="EffortService"/> picks the right one.
    /// </summary>
    public interface IEffortStrategy
    {
        WorkSource Source { get; }

        Type ActivityType { get; }

        /// <summary>Estimated minutes, never negative.</summary>
        double EstimateMinutes(object activity);
    }

    /// <summary>Typed base class so each strategy works on one activity type only.</summary>
    public abstract class EffortStrategy<TActivity> : IEffortStrategy where TActivity : class
    {
        public abstract WorkSource Source { get; }

        public Type ActivityType => typeof(TActivity);

        public double EstimateMinutes(object activity)
        {
            if (activity is not TActivity typed)
                throw new ArgumentException(
                    $"{GetType().Name} expects {typeof(TActivity).Name}, got {activity?.GetType().Name ?? "null"}.",
                    nameof(activity));

            return Math.Max(0, Math.Round(Estimate(typed), 2));
        }

        protected abstract double Estimate(TActivity activity);

        protected static bool ContainsAny(string? text, params string[] words) =>
            text is not null && words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
