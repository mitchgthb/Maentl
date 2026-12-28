namespace Enums
{
    /// <summary>What came of reading someone's calendar, or their sent mail, for a day in their inbox.</summary>
    public enum MicrosoftRead
    {
        /// <summary>No Microsoft 365 connection, or nothing to read for this day.</summary>
        NotConnected = 0,

        Read = 1,

        /// <summary>Microsoft did not answer or refused: what was read earlier stays, something may be missing.</summary>
        Unavailable = 2,

        /// <summary>The person has to connect again.</summary>
        ReconnectNeeded = 3,
    }
}
