using System.ComponentModel.DataAnnotations;
using Enums;

// The API contract. Every endpoint takes an explicit request type and returns an explicit
// response type; entities are never bound or returned directly (no mass assignment).
// The validation attributes are enforced by the server on every request and are published
// in the OpenAPI document, from which the web app's TypeScript types and Zod schemas are
// generated. One set of rules, checked in both places.
namespace DTO
{
    public static class Patterns
    {
        public const string ClientNumber = @"^[A-Za-z0-9][A-Za-z0-9._/-]{0,49}$";
        public const string Kvk = @"^[0-9]{8}$";
        public const string Vat = @"^NL[0-9]{9}B[0-9]{2}$";
        public const string Domain = @"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$";
        public const string Phone = @"^[+0-9 ()-]{6,30}$";

        /// <summary>A program's process name without .exe. No comma or semicolon: they separate names.</summary>
        public const string App = @"^[^\s\x00-\x1F\x7F\\/:*?""<>|,;]([^\x00-\x1F\x7F\\/:*?""<>|,;]{0,98}[^\s\x00-\x1F\x7F\\/:*?""<>|,;])?$";
    }

    // ---------- Clients ----------

    public sealed class ContactRequest
    {
        [Required, StringLength(200, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string Name { get; init; }

        [StringLength(256), RegularExpression(TextPatterns.Email)]
        public string? Email { get; init; }

        [RegularExpression(Patterns.Phone)]
        public string? Phone { get; init; }
    }

    public sealed class ClientRequest
    {
        [Required, RegularExpression(Patterns.ClientNumber)]
        public required string ClientNumber { get; init; }

        [Required, StringLength(200, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string Name { get; init; }

        [RegularExpression(Patterns.Kvk)]
        public string? KvkNumber { get; init; }

        [RegularExpression(Patterns.Vat)]
        public string? VatNumber { get; init; }

        [MaxLength(20), EachMaxLength(253), NoNullItems]
        public List<string> EmailDomains { get; init; } = [];

        /// <summary>Folder names that mean this client ("1043 Jansen"), 3 to 100 characters each.</summary>
        [MaxLength(20), EachMatches(TextPatterns.FolderPattern), NoNullItems]
        public List<string> FolderPatterns { get; init; } = [];

        [MaxLength(50), NoNullItems]
        public List<ContactRequest> Contacts { get; init; } = [];

        public bool IsActive { get; init; } = true;
    }

    public sealed record ContactResponse(Guid Id, string Name, string? Email, string? Phone);

    public sealed record ClientResponse(
        Guid Id,
        string ClientNumber,
        string Name,
        string? KvkNumber,
        string? VatNumber,
        IReadOnlyList<string> EmailDomains,
        IReadOnlyList<string> FolderPatterns,
        bool IsActive,
        IReadOnlyList<ContactResponse> Contacts);

    public enum ImportRowStatus
    {
        Created,
        Updated,
        Error,
    }

    public sealed record ImportRowResult(int Row, string? ClientNumber, ImportRowStatus Status, IReadOnlyList<string> Messages);

    public sealed record ClientImportResult(
        bool DryRun,
        int Created,
        int Updated,
        int Errors,
        IReadOnlyList<string> Warnings,
        IReadOnlyList<ImportRowResult> Rows);

    // ---------- Service catalogue ----------

    /// <summary>A new service with its first price.</summary>
    public sealed class ServiceTypeRequest
    {
        [Required, StringLength(200, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string Name { get; init; }

        [Range(1, 10_000)]
        public int StandardMinutes { get; init; }

        public ChargeBasis ChargeBasis { get; init; }

        [Range(0, 10_000), MaxDecimals(2)]
        public decimal? HourlyRate { get; init; }

        [Range(0, 1_000_000), MaxDecimals(2)]
        public decimal? FixedFee { get; init; }

        /// <summary>The standard fee counts once per dossier instead of for every time entry.</summary>
        public bool FeeOncePerDossier { get; init; }

        /// <summary>Internal category (training, office work...): not billed, not used on dossiers, no rate needed.</summary>
        public bool IsInternal { get; init; }

        public bool IsActive { get; init; } = true;
    }

    /// <summary>Prices are changed separately, from a date. Internal or not is chosen once, when the service is made.</summary>
    public sealed class ServiceTypeUpdateRequest
    {
        [Required, StringLength(200, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string Name { get; init; }

        public ChargeBasis ChargeBasis { get; init; }

        /// <summary>The standard fee counts once per dossier instead of for every time entry.</summary>
        public bool FeeOncePerDossier { get; init; }

        public bool IsActive { get; init; } = true;
    }

    /// <summary>What a service costs from a date on.</summary>
    public sealed class ServicePriceRequest
    {
        [Range(1, 10_000)]
        public int StandardMinutes { get; init; }

        [Range(0, 10_000), MaxDecimals(2)]
        public decimal? HourlyRate { get; init; }

        [Range(0, 1_000_000), MaxDecimals(2)]
        public decimal? FixedFee { get; init; }
    }

    public sealed record ServicePriceResponse(Guid Id, DateOnly ValidFrom, int StandardMinutes, decimal? HourlyRate, decimal? FixedFee);

    /// <summary>Standard minutes, rate and fee are those of today.</summary>
    /// <param name="Prices">Earlier, current and planned prices, oldest first.</param>
    public sealed record ServiceTypeResponse(
        Guid Id, string Name, int StandardMinutes, ChargeBasis ChargeBasis, decimal? HourlyRate, decimal? FixedFee, bool IsInternal, bool IsActive, bool FeeOncePerDossier,
        IReadOnlyList<ServicePriceResponse> Prices);

    // ---------- Dossiers ----------

    public sealed class DossierRequest
    {
        [Required]
        public Guid ClientId { get; init; }

        [Required]
        public Guid ServiceTypeId { get; init; }

        [Range(2000, 2100)]
        public int TaxYear { get; init; }

        [YearBetween(2000, 2100)]
        public DateOnly? Deadline { get; init; }

        public ChargeBasis ChargeBasis { get; init; }

        public DossierStatus Status { get; init; }

        [StringLength(2000), RegularExpression(TextPatterns.Lines), NoHiddenCharacters]
        public string? Notes { get; init; }
    }

    public sealed class DossierStatusRequest
    {
        public DossierStatus Status { get; init; }
    }

    public sealed record DossierResponse(
        Guid Id,
        string Title,
        Guid ClientId,
        string ClientNumber,
        string ClientName,
        Guid ServiceTypeId,
        string ServiceTypeName,
        int TaxYear,
        DateOnly? Deadline,
        ChargeBasis ChargeBasis,
        DossierStatus Status,
        string? Notes);

    // ---------- Captured activity ----------

    public sealed class ActivityRequest
    {
        public ActivitySource Source { get; init; }

        public DateTime StartedAt { get; init; }

        public DateTime? EndedAt { get; init; }

        [StringLength(200)]
        public string? App { get; init; }

        [StringLength(500)]
        public string? Title { get; init; }

        [StringLength(1000)]
        public string? Reference { get; init; }

        [RegularExpression("^[0-9a-f]{64}$")]
        public string? ContentHash { get; init; }

        /// <summary>
        /// Identifiers found on the device, as "kind:value": client, kvk, rsin, vat, domain, email, name, dossier.
        /// The text they were found in stays on the device.
        /// </summary>
        [MaxLength(20), EachMaxLength(300), NoNullItems]
        public List<string>? Signals { get; init; }
    }

    public sealed class ActivityBatchRequest
    {
        [Required, MinLength(1), MaxLength(500), NoNullItems]
        public required List<ActivityRequest> Activities { get; init; }
    }

    /// <summary>Expired: older than the firm keeps raw activity, so not stored.</summary>
    /// <param name="Paused">Captured while the user had paused: not stored.</param>
    public sealed record ActivityBatchResult(int Accepted, int Duplicates, int Expired = 0, int Paused = 0, int Excluded = 0);

    /// <param name="MeasuredMinutes">How long it took; null when nothing measured it, such as a sent mail. Never an estimate.</param>
    public sealed record ActivityResponse(
        Guid Id, ActivitySource Source, DateTime StartedAt, DateTime? EndedAt, string? App, string? Title, string? Reference, double? MeasuredMinutes, string? Device);

    // ---------- Suggestions (the timesheet inbox) ----------

    /// <summary>What the suggested time was spent on: the user's own activity, never shown to anyone else.</summary>
    public sealed record SuggestionActivity(ActivitySource Source, string? App, string? Title, string? Reference, int Minutes);

    public sealed record SuggestionResponse(
        Guid Id,
        DateTime StartedAt,
        DateTime EndedAt,
        int Minutes,
        Guid? ClientId,
        string? ClientName,
        Guid? DossierId,
        string? DossierTitle,
        Guid? ServiceTypeId,
        ChargeBasis? ChargeBasis,
        decimal? SuggestedCharge,
        double Confidence,
        string Reason,
        SuggestionStatus Status,
        bool EditedByUser,
        IReadOnlyList<SuggestionActivity> Activities);

    // ---------- My accuracy (only for the user it is about; nothing of it is stored) ----------

    /// <summary>One suggestion and what the user made of it. Booked…: null while it is open or when it was not work.</summary>
    public sealed record AccuracyRow(
        Guid SuggestionId, DateTime StartedAt, DateTime EndedAt, int Minutes, string? Client, string? Dossier, string Reason,
        IReadOnlyList<ActivitySource> Sources, string? Title, SuggestionOutcome Outcome,
        int? BookedMinutes, string? BookedClient, string? BookedDossier);

    /// <param name="Decided">Suggestions the user booked or rejected; Unchanged is part of it.</param>
    public sealed record AccuracyResponse(DateOnly From, DateOnly To, int Decided, int Unchanged, IReadOnlyList<AccuracyRow> Rows);

    public sealed record NoteProblem(int Row, string Message);

    /// <param name="Minutes">The part of the suggestion that counts here.</param>
    public sealed record NotePart(
        DateTime StartedAt, DateTime EndedAt, int Minutes, string? Client, string Reason, IReadOnlyList<ActivitySource> Sources, string? Title);

    /// <summary>Right, WrongClient, NoClient and Missed add up to Minutes.</summary>
    public sealed record NoteRow(
        int Row, DateTime StartedAt, DateTime EndedAt, int Minutes, string? Client, string? What,
        int Right, int WrongClient, int NoClient, int Missed, IReadOnlyList<NotePart> Suggested);

    /// <param name="Extra">Suggested minutes outside the notes.</param>
    /// <param name="Suggestions">None usually means that the day was never opened in the inbox.</param>
    public sealed record NoteDay(DateOnly Date, int Noted, int Right, int WrongClient, int NoClient, int Missed, int Extra, int Suggestions);

    public sealed record NotesResult(
        IReadOnlyList<NoteDay> Days, IReadOnlyList<NoteRow> Notes, IReadOnlyList<NotePart> Extra, IReadOnlyList<NoteProblem> Problems);

    /// <summary>Removed: open suggestions that no longer fit the activity; Kept: unchanged.</summary>
    public sealed record SuggestionBuildResult(DateOnly Day, int Created, int Kept, int Removed, MicrosoftRead Calendar = MicrosoftRead.NotConnected, MicrosoftRead Mail = MicrosoftRead.NotConnected);

    /// <summary>
    /// Accepting a suggestion makes a time entry from it, as the user decides: dossier or internal
    /// category, minutes, billable. With Confirm the entry is final at once.
    /// </summary>
    public sealed class AcceptSuggestionRequest
    {
        public Guid? DossierId { get; init; }

        /// <summary>For internal time (no dossier): the internal category.</summary>
        public Guid? ServiceTypeId { get; init; }

        /// <summary>The time to record; the suggested minutes when left out.</summary>
        [Range(1, 1440)]
        public int? ActualMinutes { get; init; }

        /// <summary>The dossier's charge basis when left out.</summary>
        public ChargeBasis? ChargeBasis { get; init; }

        public bool IsBillable { get; init; } = true;

        [StringLength(1000), RegularExpression(TextPatterns.Lines), NoHiddenCharacters]
        public string? Description { get; init; }

        public bool Confirm { get; init; }
    }

    /// <summary>Splits off this many minutes into a second suggestion, e.g. to book part of it elsewhere.</summary>
    public sealed class SplitSuggestionRequest
    {
        [Range(1, 1439)]
        public int Minutes { get; init; }
    }

    // ---------- Time entries ----------

    public sealed class TimeEntryRequest
    {
        public Guid? DossierId { get; init; }

        public Guid? ServiceTypeId { get; init; }

        [YearBetween(2000, 2100)]
        public DateOnly WorkDate { get; init; }

        [Range(1, 1440)]
        public int ActualMinutes { get; init; }

        public ChargeBasis ChargeBasis { get; init; }

        public bool IsBillable { get; init; } = true;

        [StringLength(1000), RegularExpression(TextPatterns.Lines), NoHiddenCharacters]
        public string? Description { get; init; }
    }

    /// <param name="CanApprove">The reader may approve this entry now.</param>
    /// <param name="FeeAlreadyCharged">The dossier's standard fee is on another entry, so this one has at most the extra time.</param>
    public sealed record TimeEntryResponse(
        Guid Id,
        Guid UserId,
        Guid? DossierId,
        string? DossierTitle,
        Guid? ServiceTypeId,
        string? ServiceTypeName,
        bool IsInternal,
        DateOnly WorkDate,
        int ActualMinutes,
        ChargeBasis ChargeBasis,
        decimal? ChargedAmount,
        bool FeeAlreadyCharged,
        bool IsBillable,
        TimeEntryStatus Status,
        string? Description,
        DateTime? ConfirmedAt,
        DateTime? ApprovedAt,
        bool CanApprove,
        string? ReturnNote,
        string? ReturnedBy,
        DateTime? ReturnedAt,
        string? ApprovedBy,
        string? ExportedBy,
        DateTime? ExportedAt);

    public sealed class ApproveTimeRequest
    {
        [Required, MinLength(1), MaxLength(500)]
        public required List<Guid> Ids { get; init; }
    }

    public sealed class ReturnTimeRequest
    {
        [Required, MinLength(1), MaxLength(500)]
        public required List<Guid> Ids { get; init; }

        /// <summary>What should be different. The person it goes back to reads this.</summary>
        [Required, StringLength(500, MinimumLength = 1), RegularExpression(TextPatterns.Lines), NoHiddenCharacters]
        public required string Note { get; init; }
    }

    /// <param name="Returned">Own entries that came back with a note.</param>
    /// <param name="Waiting">Confirmed entries the caller may approve, and the day of the oldest.</param>
    /// <param name="OpenDays">The caller's own days from Monday to Friday, in the last two weeks before today, without confirmed time.</param>
    public sealed record TimeTodoResponse(int Returned, int Waiting, DateOnly? OldestWaiting, IReadOnlyList<DateOnly> OpenDays);

    public sealed record TeamName(Guid Id, string Name);

    /// <param name="Waiting">Entries of this day that are not approved yet.</param>
    public sealed record TeamWeekDay(DateOnly Date, int Minutes, int BillableMinutes, int Waiting);

    /// <param name="EmptyDays">Days from Monday to Friday before today without confirmed time. It does not say why.</param>
    /// <param name="CanApprove">The caller approves this person's time.</param>
    public sealed record TeamWeekPerson(
        Guid UserId, string DisplayName, IReadOnlyList<Guid> TeamIds, IReadOnlyList<TeamWeekDay> Days, int EmptyDays, bool CanApprove);

    public sealed record TeamWeekResponse(DateOnly Monday, IReadOnlyList<TeamName> Teams, IReadOnlyList<TeamWeekPerson> People);

    /// <param name="Waiting">Entries not approved yet, of any date, and the day of the oldest.</param>
    public sealed record OverviewTotals(int Minutes, int BillableMinutes, decimal Amount, int Waiting, DateOnly? OldestWaiting);

    public sealed record TeamOverview(Guid Id, string Name, int Members, OverviewTotals Totals);

    /// <param name="Total">Everyone once. Someone in two teams counts in both team rows.</param>
    public sealed record FirmOverviewResponse(OverviewTotals Total, IReadOnlyList<TeamOverview> Teams, OverviewTotals NoTeam);

    public sealed class TimeExportRequest
    {
        [YearBetween(2000, 2100)]
        public DateOnly From { get; init; }

        [YearBetween(2000, 2100)]
        public DateOnly To { get; init; }

        /// <summary>Also what went out with an earlier export.</summary>
        public bool IncludeExported { get; init; }
    }

    public sealed record TimeExportResponse(
        string Id, DateTime At, string By, DateOnly From, DateOnly To, bool IncludeExported, int Entries, int Minutes);

    // ---------- Devices ----------

    /// <summary>A one-time pairing code for a new device of the signed-in user.</summary>
    public sealed record EnrolmentCodeResponse(string Code, DateTime ExpiresAt);

    public sealed class DeviceEnrolRequest
    {
        /// <summary>The pairing code shown in the web app ("ABCD-EFGH").</summary>
        [Required, StringLength(20, MinimumLength = 8), RegularExpression(TextPatterns.PairingCode)]
        public required string Code { get; init; }

        [Required, StringLength(100, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string Name { get; init; }

        public DeviceKind Kind { get; init; }

        [StringLength(100), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public string? Platform { get; init; }
    }

    /// <summary>
    /// Returned once to the device. It keeps all three values in protected storage and exchanges
    /// them at /connect/token for short-lived access tokens.
    /// </summary>
    public sealed record DeviceEnrolResponse(Guid TenantId, Guid DeviceId, string DeviceSecret, string UserEmail);

    public sealed record DeviceResponse(
        Guid Id,
        Guid UserId,
        string? UserName,
        string Name,
        DeviceKind Kind,
        string? Platform,
        DateTime EnrolledAt,
        DateTime? LastSeenAt,
        DateTime? RevokedAt,
        string? RevokedBy);

    /// <param name="ExcludedApps">Programs the firm never records, by process name in lower case. Null: an older server, which has no list.</param>
    /// <param name="ReadDocuments">Whether the tray app may read the first pages of open documents. Null: an older server, which says nothing about it.</param>
    /// <param name="Paused">Paused in the web app, for all devices: capture nothing until PausedUntil, or until this is false.</param>
    /// <summary>What a capture client shows in its status ("signed in as ... on ...").</summary>
    public sealed record DeviceSessionResponse(
        Guid DeviceId, string DeviceName, DeviceKind Kind, string UserEmail, string? UserName, IReadOnlyList<string> BrowserDomains,
        bool Paused = false, DateTime? PausedUntil = null, IReadOnlyList<string>? ExcludedApps = null, bool? ReadDocuments = null);

    // ---------- My data and privacy ----------

    public sealed class CapturePauseRequest
    {
        /// <summary>How long; leave out to pause until resumed.</summary>
        [Range(1, 1440)]
        public int? Minutes { get; init; }
    }

    /// <param name="Until">Null while paused: until resumed.</param>
    public sealed record CapturePauseResponse(bool Paused, DateTime? Until);

    /// <param name="Approves">Approves this user's time; the others only see it.</param>
    public sealed record TimeViewer(string Name, bool Approves);

    /// <param name="Leads">Leads this team; otherwise a member.</param>
    public sealed record MyTeam(string Name, bool Leads);

    /// <param name="RetentionDays">After this many days captured activity is deleted.</param>
    /// <param name="Activities">How many captured blocks are kept now, and when the oldest started.</param>
    /// <param name="Learned">How many titles and addresses the inbox remembers from bookings, as hashes.</param>
    /// <param name="Viewers">Who can see this user's confirmed time. Captured activity: nobody.</param>
    public sealed record MyDataResponse(
        int RetentionDays, CapturePauseResponse Pause, int Activities, DateTime? Oldest, int Learned, IReadOnlyList<TimeViewer> Viewers,
        IReadOnlyList<MyTeam> Teams);

    /// <param name="What">Approved, Returned or Exported.</param>
    public sealed record TimeDecisionResponse(DateOnly Day, string By, TimeEntryStatus What, int Entries);

    // ---------- Firm settings ----------

    public sealed class FirmSettingsRequest
    {
        /// <summary>Days raw captured activity is kept before it is deleted. Time entries are not affected. Omit to leave unchanged.</summary>
        [Range(Maentl.SQL.Model.RetentionLimits.MinDays, Maentl.SQL.Model.RetentionLimits.MaxDays)]
        public int? ActivityRetentionDays { get; init; }

        /// <summary>
        /// Business sites the browser extension records in detail (each covers its subdomains, e.g.
        /// "belastingdienst.nl"). Other sites are recorded as "Other browsing" without address. Omit to leave unchanged.
        /// </summary>
        [MaxLength(Maentl.SQL.Model.BrowserDefaults.MaxDomains), EachMaxLength(300), NoNullItems]
        public List<string>? BrowserDomains { get; init; }

        /// <summary>Programs that are never recorded, by process name (e.g. "signal"). Omit to leave unchanged.</summary>
        [MaxLength(AppNames.Max), EachMaxLength(300), NoNullItems]
        public List<string>? ExcludedApps { get; init; }

        /// <summary>
        /// The firm's only partner approves their own time. Has no effect while a second partner is active.
        /// Omit to leave unchanged.
        /// </summary>
        public bool? PartnerSelfApproval { get; init; }

        /// <summary>Count weekly totals of how suggestions ended, for the firm's partners. Switching it off deletes them. Omit to leave unchanged.</summary>
        public bool? PilotReport { get; init; }

        /// <summary>The tray app reads the first pages of open documents for client identifiers. Omit to leave unchanged.</summary>
        public bool? ReadDocuments { get; init; }
    }

    public sealed record FirmSettingsResponse(
        string FirmName, int ActivityRetentionDays, int MinRetentionDays, int MaxRetentionDays, IReadOnlyList<string> BrowserDomains,
        IReadOnlyList<string> ExcludedApps, bool PartnerSelfApproval, DateOnly? PilotReportFrom, bool ReadDocuments);

    // ---------- Pilot report (totals of the firm, never about fewer than MinPeople people) ----------

    /// <param name="People">Who decided on at least one of these suggestions.</param>
    /// <param name="Open">Open, Days and DaysFinished are 0 per source; only the total has them.</param>
    public sealed record PilotCounts(
        ReportSource Source, int People, int Unchanged, int TimeChanged, int DossierMissing, int DossierChanged, int ClientMissing, int ClientChanged,
        int Split, int NotWork, int SuggestedMinutes, int BookedMinutes, int CorrectedMinutes, int NoClientMinutes, int Open, int Days, int DaysFinished);

    /// <param name="Total">Null: too few people decided on suggestions that week.</param>
    public sealed record PilotWeek(DateOnly Monday, PilotCounts? Total, IReadOnlyList<PilotCounts> Sources);

    /// <param name="From">Null: the firm has not switched the report on.</param>
    /// <param name="Next">The day from which the next week is counted.</param>
    public sealed record PilotReportResponse(DateOnly? From, DateOnly? Next, int MinPeople, IReadOnlyList<PilotWeek> Weeks);

    // ---------- Microsoft 365 ----------

    public sealed class FirmMicrosoft365Request
    {
        /// <summary>The firm's own directory (tenant) id, from the Microsoft Entra admin center.</summary>
        [Required]
        public Guid? DirectoryId { get; init; }
    }

    /// <param name="Available">This installation of Midiora can connect to Microsoft 365.</param>
    /// <param name="DirectoryId">Null: the firm has not switched it on.</param>
    /// <param name="ApprovalUrl">For the firm's IT, who approves Midiora there once.</param>
    public sealed record FirmMicrosoft365Response(bool Available, Guid? DirectoryId, DateTime? SwitchedOnAt, string? ApprovalUrl);

    /// <param name="Account">The Microsoft account that is connected.</param>
    public sealed record MyMicrosoft365Response(MicrosoftStatus Status, string? Account, DateTime? ConnectedAt);

    /// <param name="Url">The sign-in page at Microsoft.</param>
    public sealed record Microsoft365StartResponse(string Url);

    /// <summary>What Microsoft sent back to the browser.</summary>
    public sealed class Microsoft365CompleteRequest
    {
        [Required, StringLength(8000, MinimumLength = 1), RegularExpression(TextPatterns.MicrosoftCode)]
        public required string Code { get; init; }

        [Required, StringLength(43, MinimumLength = 43), RegularExpression(TextPatterns.MicrosoftState)]
        public required string State { get; init; }
    }

    // ---------- Users ----------

    public sealed class UserRequest
    {
        [Required, StringLength(256), RegularExpression(TextPatterns.Email)]
        public required string Email { get; init; }

        [Required, StringLength(100, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string DisplayName { get; init; }

        /// <summary>One or more; a person has the permissions of all their roles together.</summary>
        [Required, MinLength(1), MaxLength(5)]
        public required List<UserRole> Roles { get; init; }
    }

    /// <param name="HasPassword">False until the person has used their invitation.</param>
    public sealed record UserResponse(
        Guid Id, string Email, string DisplayName, IReadOnlyList<UserRole> Roles, bool IsActive, bool MfaEnabled, bool HasPassword, DateOnly? LastSignInOn);

    /// <summary>Lets one person set their password, once. Shown to the admin only now, to pass on; not stored.</summary>
    public sealed record InvitationResponse(Guid UserId, string Token, DateTime ExpiresAt);

    /// <summary>A new firm and its first admin. For the operator's command only: no endpoint takes this.</summary>
    public sealed class NewFirmRequest
    {
        [Required, StringLength(200, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string FirmName { get; init; }

        [Required, StringLength(256), RegularExpression(TextPatterns.Email)]
        public required string AdminEmail { get; init; }

        [Required, StringLength(100, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string AdminName { get; init; }

        /// <summary>For a firm of one person: nobody can give themselves a role later.</summary>
        public bool AdminIsPartner { get; init; }
    }

    /// <summary>For the operator's command only, like NewFirmRequest.</summary>
    public sealed class InviteAgainRequest
    {
        [Required, StringLength(256), RegularExpression(TextPatterns.Email)]
        public required string AdminEmail { get; init; }
    }

    /// <summary>A colleague's name, for pickers and lists. No address, roles or account details.</summary>
    public sealed record ColleagueResponse(Guid Id, string DisplayName, bool IsActive);

    // ---------- Setting up ----------

    /// <summary>What a firm has already. Totals and yes or no, never who.</summary>
    /// <param name="UnusedInvitations">People who have not set a password yet; null for who does not manage people.</param>
    /// <param name="HasDevice">Whether anyone ever connected a computer or browser.</param>
    public sealed record FirmSetupResponse(
        int People, int? UnusedInvitations, bool HasPartner, int Teams, int Services, int Clients, int Dossiers, bool HasDevice, bool Microsoft365);

    /// <summary>What the signed-in person has done of their first day.</summary>
    /// <param name="Captured">Whether there is any captured activity of theirs.</param>
    /// <param name="Booked">Whether they confirmed any time.</param>
    public sealed record MySetupResponse(bool Desktop, bool Browser, bool Captured, bool Booked);

    // ---------- Teams ----------

    public sealed class TeamRequest
    {
        [Required, StringLength(100, MinimumLength = 1), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public required string Name { get; init; }

        /// <summary>The complete list: who is not in it leaves the team.</summary>
        [Required, MaxLength(200), NoNullItems]
        public required List<TeamMemberRequest> Members { get; init; }
    }

    public sealed class TeamMemberRequest
    {
        public required Guid UserId { get; init; }

        /// <summary>Leads see and approve the members' confirmed time. Needs the manager or partner role.</summary>
        public bool IsLead { get; init; }
    }

    public sealed record TeamResponse(Guid Id, string Name, IReadOnlyList<TeamMemberResponse> Members);

    public sealed record TeamMemberResponse(Guid UserId, string DisplayName, bool IsLead, bool IsActive);

    // ---------- Audit ----------

    /// <param name="DetailsHidden">The row is about someone's time and the reader may not see the whole firm's time: Before and After are left out.</param>
    public sealed record AuditEventResponse(
        long Id, DateTime At, string? ActorEmail, string Action, string EntityType, string EntityId, string? Before, string? After, string? IpAddress,
        bool DetailsHidden);

    /// <summary>Which part of the audit log to read. Empty fields do not filter.</summary>
    public sealed class AuditFilter
    {
        [StringLength(100), RegularExpression("^[A-Za-z]+$")]
        public string? EntityType { get; init; }

        [StringLength(100), RegularExpression(TextPatterns.Line), NoHiddenCharacters]
        public string? EntityId { get; init; }

        /// <summary>Who did it.</summary>
        public Guid? ActorId { get; init; }

        /// <summary>First and last day, Dutch time.</summary>
        public DateOnly? From { get; init; }

        public DateOnly? To { get; init; }
    }

    /// <summary>Whether the firm's audit log is complete and unchanged.</summary>
    /// <param name="FirstBroken">Number of the first event that is missing, added or changed.</param>
    /// <param name="AnchoredEvents">How many events the last copy of the hash outside the database covers.</param>
    public sealed record AuditVerificationResponse(bool Valid, long Events, long? FirstBroken, long? AnchoredEvents, DateTime? AnchoredAt);
}
