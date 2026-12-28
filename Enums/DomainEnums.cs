namespace Enums
{
    /// <summary>How a task is charged. The calculation is in BL.Work.Charge; the recorded minutes never change with it.</summary>
    public enum ChargeBasis
    {
        /// <summary>Actual time × hourly rate.</summary>
        Hourly = 0,
        /// <summary>The standard fee, whatever the time.</summary>
        Standard = 1,
        /// <summary>The standard fee, or actual time × rate when that is more.</summary>
        AtLeastStandard = 2,
        /// <summary>The standard fee, plus the hourly rate for every minute above the standard minutes.</summary>
        StandardPlusExtra = 3,
        /// <summary>Recorded and charged at €0: the dossier's fixed price covers it.</summary>
        Included = 4,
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

    /// <summary>What the user made of a suggestion, compared with what was suggested.</summary>
    public enum SuggestionOutcome
    {
        /// <summary>Not decided on yet.</summary>
        Open = 0,
        Unchanged = 1,
        TimeChanged = 2,
        DossierMissing = 3,
        DossierChanged = 4,
        ClientMissing = 5,
        ClientChanged = 6,
        Split = 7,
        NotWork = 8,
    }

    /// <summary>Rows of the pilot report: everything together, or one source of suggestions.</summary>
    public enum ReportSource
    {
        Total = 0,
        Desktop = 1,
        Browser = 2,
        Mail = 3,
        Calendar = 4,

        /// <summary>Other sources, and sources that too few people used to show them on their own.</summary>
        Other = 5,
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
