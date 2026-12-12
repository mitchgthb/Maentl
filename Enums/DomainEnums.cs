namespace Enums
{
    /// <summary>How a task is charged: actual time × rate, or the service type's standard fee.</summary>
    public enum ChargeBasis
    {
        Hourly = 0,
        Standard = 1,
    }

    /// <summary>Where a dossier is in its life: waiting for documents → in progress → for approval → filed.</summary>
    public enum DossierStatus
    {
        WaitingForDocuments = 0,
        InProgress = 1,
        ForApproval = 2,
        Filed = 3,
        Closed = 4,
    }

    /// <summary>What kind of capture client a device is; it limits which activity sources the device may send.</summary>
    public enum DeviceKind
    {
        Desktop = 0,
        BrowserExtension = 1,
    }

    /// <summary>Which capture source produced an activity.</summary>
    public enum ActivitySource
    {
        Desktop = 0,
        Browser = 1,
        Mail = 2,
        Calendar = 3,
        Call = 4,
        Manual = 5,
    }

    public enum SuggestionStatus
    {
        Open = 0,
        Accepted = 1,
        Rejected = 2,
        Expired = 3,
    }

    /// <summary>draft → confirmed (actual minutes frozen) → approved → exported.</summary>
    public enum TimeEntryStatus
    {
        Draft = 0,
        Confirmed = 1,
        Approved = 2,
        Exported = 3,

        /// <summary>Sent back by the approver with a note. The owner corrects it (a draft again) or confirms it as it was.</summary>
        Returned = 4,
    }
}
