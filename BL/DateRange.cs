namespace BL
{
    /// <summary>Periods asked for in lists: in order, not too long, within sane years.</summary>
    public static class DateRange
    {
        /// <summary>A list covers at most a bit more than a year.</summary>
        public const int MaxDays = 400;

        public static void Check(DateOnly from, DateOnly to)
        {
            if (from.Year < 2000 || to.Year > 2100) throw DomainException.Invalid("Use dates from 2000 to 2100.");
            if (to < from) throw DomainException.Invalid("The end date must be on or after the start date.");
            if (to.DayNumber - from.DayNumber > MaxDays) throw DomainException.Invalid($"Choose a period of at most {MaxDays} days.");
        }

        public static void Check(DateTime from, DateTime to) => Check(DateOnly.FromDateTime(from), DateOnly.FromDateTime(to));
    }
}
