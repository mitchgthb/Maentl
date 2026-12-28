namespace Enums
{
    /// <summary>What came of reading someone's calendar for a day in their inbox.</summary>
    public enum CalendarRead
    {
        /// <summary>No Microsoft 365 connection: there is no calendar to read.</summary>
        NotConnected = 0,

        Read = 1,

        /// <summary>Microsoft did not answer or refused: what was read earlier stays, meetings may be missing.</summary>
        Unavailable = 2,

        /// <summary>The person has to connect again.</summary>
        ReconnectNeeded = 3,
    }
}
