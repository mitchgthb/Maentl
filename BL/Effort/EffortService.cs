using Enums;

namespace BL.Effort
{
    public interface IEffortService
    {
        /// <summary>Estimated minutes for an activity DTO (email, calendar event, document).</summary>
        double EstimateMinutes(object activity);

        /// <summary>The <see cref="EffortMethod"/> recorded on a work entry built from this source.</summary>
        EffortMethod MethodFor(WorkSource source);
    }

    /// <summary>
    /// The single entry point for effort estimates. Strategies are registered in DI;
    /// each activity type has exactly one, checked at construction.
    /// </summary>
    public sealed class EffortService : IEffortService
    {
        private readonly IReadOnlyDictionary<Type, IEffortStrategy> _byType;

        public EffortService(IEnumerable<IEffortStrategy> strategies)
        {
            var list = strategies.ToList();
            var duplicate = list.GroupBy(s => s.ActivityType).FirstOrDefault(g => g.Count() > 1);
            if (duplicate is not null)
                throw new InvalidOperationException($"More than one effort strategy for {duplicate.Key.Name}.");

            _byType = list.ToDictionary(s => s.ActivityType);
        }

        public double EstimateMinutes(object activity)
        {
            ArgumentNullException.ThrowIfNull(activity);

            if (!_byType.TryGetValue(activity.GetType(), out var strategy))
                throw new NotSupportedException($"No effort strategy for {activity.GetType().Name}.");

            return strategy.EstimateMinutes(activity);
        }

        public EffortMethod MethodFor(WorkSource source) => source switch
        {
            WorkSource.Email => EffortMethod.EmailEstimation,
            WorkSource.Calendar => EffortMethod.CalendarParser,
            WorkSource.Document => EffortMethod.FileCheckIn,
            _ => EffortMethod.Manual,
        };
    }
}
