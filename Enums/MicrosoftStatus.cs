namespace Enums
{
    /// <summary>Where someone's own Microsoft 365 connection stands.</summary>
    public enum MicrosoftStatus
    {
        /// <summary>The firm has not switched it on.</summary>
        Off = 0,

        /// <summary>The firm has, this person has not: nothing of theirs is read.</summary>
        NotConnected = 1,

        Connected = 2,

        /// <summary>Microsoft no longer accepts the connection (withdrawn there, or a new password): connect again.</summary>
        ReconnectNeeded = 3,
    }
}
