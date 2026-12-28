using System.ComponentModel.DataAnnotations;
using Enums;

namespace Maentl.SQL.Model
{
    /// <summary>Marks entities whose every change is written to the append-only audit log.</summary>
    public interface IAuditLogged
    {
    }

    /// <summary>A firm's customer.</summary>
    public class Client : TenantEntityBase<Guid>, IAuditLogged
    {
        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        /// <summary>The firm's own client number; unique per firm.</summary>
        [Required, MaxLength(50)]
        public string ClientNumber { get; set; } = string.Empty;

        /// <summary>Chamber of Commerce (KvK) number, 8 digits.</summary>
        [MaxLength(8)]
        public string? KvkNumber { get; set; }

        /// <summary>Dutch VAT number (btw-id), e.g. NL123456789B01.</summary>
        [MaxLength(14)]
        public string? VatNumber { get; set; }

        /// <summary>Email domains that identify this client (attribution signal). Never free-mail domains.</summary>
        public List<string> EmailDomains { get; set; } = [];

        /// <summary>Folder or path fragments that identify this client's files (attribution signal).</summary>
        public List<string> FolderPatterns { get; set; } = [];

        public bool IsActive { get; set; } = true;

        public List<ClientContact> Contacts { get; set; } = [];
    }

    /// <summary>A known person at a client (attribution signal for mail and calls).</summary>
    public class ClientContact : TenantEntityBase<Guid>, IAuditLogged
    {
        public Guid ClientId { get; set; }

        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(256)]
        public string? Email { get; set; }

        [MaxLength(30)]
        public string? Phone { get; set; }
    }

    /// <summary>The firm's service catalogue: a task it charges for.</summary>
    public class ServiceType : TenantEntityBase<Guid>, IAuditLogged
    {
        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        public ChargeBasis ChargeBasis { get; set; } = ChargeBasis.Hourly;

        /// <summary>
        /// The standard fee is charged once per dossier (a tax return worked on in several sittings) instead of
        /// for every time entry (each mail or meeting).
        /// </summary>
        public bool FeeOncePerDossier { get; set; }

        /// <summary>What it costs and from when. Always at least one, valid from <see cref="ServicePrice.Beginning"/>.</summary>
        public List<ServicePrice> Prices { get; set; } = [];

        /// <summary>
        /// Internal work (training, office work, sales, management): never billed, never on a dossier.
        /// Gives non-client time a category the firm can report on.
        /// </summary>
        public bool IsInternal { get; set; }

        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// The price of a service from a date on, until the next one. Work is charged at the price that is valid
    /// on the day it was done; an amount that was confirmed never changes.
    /// </summary>
    public class ServicePrice : TenantEntityBase<Guid>, IAuditLogged
    {
        /// <summary>The first price of a service holds for every work date before the first change.</summary>
        public static readonly DateOnly Beginning = new(2000, 1, 1);

        public Guid ServiceTypeId { get; set; }

        public DateOnly ValidFrom { get; set; } = Beginning;

        /// <summary>The time the task normally takes: basis of the standard fee, and what it covers.</summary>
        public int StandardMinutes { get; set; }

        public decimal? HourlyRate { get; set; }

        public decimal? FixedFee { get; set; }
    }

    /// <summary>The spine of Midiora: one client × service type × tax year (e.g. IB 2026 — Jansen BV).</summary>
    public class Dossier : TenantEntityBase<Guid>, IAuditLogged
    {
        public Guid ClientId { get; set; }
        public Client? Client { get; set; }

        public Guid ServiceTypeId { get; set; }
        public ServiceType? ServiceType { get; set; }

        public int TaxYear { get; set; }

        public DateOnly? Deadline { get; set; }

        public ChargeBasis ChargeBasis { get; set; } = ChargeBasis.Hourly;

        public DossierStatus Status { get; set; } = DossierStatus.WaitingForDocuments;

        [MaxLength(2000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// A raw captured signal, owned by the employee who produced it. Only that employee
    /// sees it. Deleted after the firm's retention period.
    /// </summary>
    public class ActivityEvent : TenantEntityBase<Guid>
    {
        public Guid UserId { get; set; }

        public ActivitySource Source { get; set; }

        /// <summary>The enrolled device that sent it (desktop agent, extension); null for server-side connectors.</summary>
        public Guid? DeviceId { get; set; }

        public DateTime StartedAt { get; set; }

        public DateTime? EndedAt { get; set; }

        [MaxLength(200)]
        public string? App { get; set; }

        [MaxLength(500)]
        public string? Title { get; set; }

        /// <summary>URL, file path, message id or similar; whatever identifies the work item.</summary>
        [MaxLength(1000)]
        public string? Reference { get; set; }

        /// <summary>Hash of the raw payload, to drop duplicates sent twice by an agent.</summary>
        [MaxLength(64)]
        public string? ContentHash { get; set; }

        /// <summary>
        /// Identifiers the capture client found on the device ("client:1043", "kvk:12345678",
        /// "domain:jansen.nl"). Document and mail text is read only on the device; only these
        /// derived signals are sent and stored.
        /// </summary>
        public List<string> Signals { get; set; } = [];
    }

    /// <summary>
    /// An enrolled capture client (desktop tray app or browser extension) of one user. It signs in
    /// with its own secret, stored here only as a hash, and can be revoked on its own.
    /// </summary>
    public class Device : TenantEntityBase<Guid>, IAuditLogged
    {
        public Guid UserId { get; set; }

        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        public DeviceKind Kind { get; set; }

        /// <summary>Operating system or browser, as reported by the client (informational).</summary>
        [MaxLength(100)]
        public string? Platform { get; set; }

        /// <summary>SHA-256 of the device secret; the secret itself is shown to the device once.</summary>
        [Required, MaxLength(64)]
        public string SecretHash { get; set; } = string.Empty;

        public DateTime? LastSeenAt { get; set; }

        public DateTime? RevokedAt { get; set; }

        [MaxLength(256)]
        public string? RevokedBy { get; set; }
    }

    /// <summary>
    /// A one-time pairing code, valid for a few minutes. Deliberately not row-level secured: the
    /// device redeeming it is not signed in yet, so the lookup by code hash has no tenant. It holds
    /// only the hash and ids, and is deleted when used.
    /// </summary>
    public class DeviceEnrolmentCode
    {
        [MaxLength(64)]
        public string CodeHash { get; set; } = string.Empty;

        public Guid TenantId { get; set; }

        public Guid UserId { get; set; }

        public DateTime ExpiresAt { get; set; }
    }

    /// <summary>
    /// A browser session that is open. The cookie names this row and counts only while it exists, so
    /// signing out ends the session itself, also for a copy of the cookie. Not row-level secured: it is
    /// looked up to find out who is asking. It holds only ids and times.
    /// </summary>
    public class UserSession
    {
        public Guid Id { get; set; }

        public Guid TenantId { get; set; }

        public Guid UserId { get; set; }

        public DateTime CreatedAt { get; set; }

        /// <summary>The end at the latest, however active the session is.</summary>
        public DateTime ExpiresAt { get; set; }
    }

    /// <summary>A proposed time entry built from activities, shown with confidence and the reason.</summary>
    public class Suggestion : TenantEntityBase<Guid>
    {
        public Guid UserId { get; set; }

        public DateTime StartedAt { get; set; }

        public DateTime EndedAt { get; set; }

        public int Minutes { get; set; }

        public List<Guid> ActivityEventIds { get; set; } = [];

        public Guid? ClientId { get; set; }
        public Guid? DossierId { get; set; }
        public Guid? ServiceTypeId { get; set; }

        public decimal? SuggestedCharge { get; set; }

        /// <summary>0..1</summary>
        public double Confidence { get; set; }

        /// <summary>Plain-language reason shown to the user, e.g. "Mail from @jansen.nl".</summary>
        [Required, MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        public SuggestionStatus Status { get; set; } = SuggestionStatus.Open;

        /// <summary>
        /// The user changed it (split it); rebuilding the day's suggestions keeps it as it is and
        /// does not suggest its time again.
        /// </summary>
        public bool EditedByUser { get; set; }
    }

    /// <summary>
    /// A stretch of time in which nothing of this person is recorded, on any device. Personal like
    /// activity: nobody else can see that someone paused. Deleted with the activity of that time.
    /// </summary>
    public class CapturePause : TenantEntityBase<Guid>
    {
        public Guid UserId { get; set; }

        public DateTime StartedAt { get; set; }

        /// <summary>Null: until resumed.</summary>
        public DateTime? EndsAt { get; set; }
    }

    /// <summary>
    /// The firm switched Microsoft 365 on, for this one directory of theirs. Everyone's connection hangs
    /// on this row: deleting it withdraws them all.
    /// </summary>
    public class MicrosoftDirectory : ITenantOwned, IAuditLogged
    {
        public Guid TenantId { get; set; }

        /// <summary>The directory ("tenant") id at Microsoft.</summary>
        public Guid DirectoryId { get; set; }

        public DateTime SwitchedOnAt { get; set; }
    }

    /// <summary>One person's connection with their own Microsoft 365 account. Exists only while they want it.</summary>
    public class MicrosoftConnection : TenantEntityBase<Guid>, IAuditLogged
    {
        public Guid UserId { get; set; }

        public Guid DirectoryId { get; set; }

        /// <summary>The account's fixed id at Microsoft.</summary>
        public Guid MicrosoftUserId { get; set; }

        /// <summary>The address of the account, to show the person which one it is.</summary>
        [Required, MaxLength(256)]
        public string AccountName { get; set; } = string.Empty;

        /// <summary>Opens the calendar and mail details: encrypted, never in the audit log (BL.Microsoft365).</summary>
        [Required]
        public string Tokens { get; set; } = string.Empty;

        public bool ReconnectNeeded { get; set; }

        public DateTime ConnectedAt { get; set; }
    }

    /// <summary>
    /// An appointment or sent message someone deleted from what Midiora keeps: only a hash, so that reading
    /// Microsoft 365 again does not bring it back. Kept as long as the activity itself would have been.
    /// </summary>
    public class ForgottenAppointment : TenantEntityBase<Guid>
    {
        public Guid UserId { get; set; }

        [Required, MaxLength(64)]
        public string KeyHash { get; set; } = string.Empty;

        /// <summary>When it was, for the retention period.</summary>
        public DateTime StartedAt { get; set; }
    }

    /// <summary>
    /// What a user taught the inbox by booking time: "work with this (hashed) title or address was
    /// for this client", with how often. Personal like activity, and only a SHA-256 hash of the title
    /// or address is kept, never the text, so it can outlive the raw activity it came from.
    /// </summary>
    public class AttributionMemory : TenantEntityBase<Guid>
    {
        public Guid UserId { get; set; }

        /// <summary>SHA-256 (hex) of the normalised title or address.</summary>
        [Required, MaxLength(64)]
        public string KeyHash { get; set; } = string.Empty;

        public Guid ClientId { get; set; }

        /// <summary>How many accepted suggestions taught this.</summary>
        public int Count { get; set; }

        public DateTime LastSeenAt { get; set; }
    }

    /// <summary>
    /// Confirmed work. Actual minutes record the truth and cannot change after confirmation
    /// (enforced in the service and by a database trigger); the charge is kept separately.
    /// </summary>
    public class TimeEntry : TenantEntityBase<Guid>, IAuditLogged
    {
        public Guid UserId { get; set; }

        public Guid? DossierId { get; set; }
        public Dossier? Dossier { get; set; }

        public Guid? ServiceTypeId { get; set; }
        public ServiceType? ServiceType { get; set; }

        public DateOnly WorkDate { get; set; }

        public int ActualMinutes { get; set; }

        public ChargeBasis ChargeBasis { get; set; } = ChargeBasis.Hourly;

        public decimal? ChargedAmount { get; set; }

        public bool IsBillable { get; set; } = true;

        public TimeEntryStatus Status { get; set; } = TimeEntryStatus.Draft;

        [MaxLength(1000)]
        public string? Description { get; set; }

        public Guid? SuggestionId { get; set; }

        public DateTime? ConfirmedAt { get; set; }

        public Guid? ApprovedByUserId { get; set; }

        public DateTime? ApprovedAt { get; set; }

        /// <summary>Why, by whom and when it was last sent back. Stays after the correction, so the approver sees what they asked.</summary>
        [MaxLength(500)]
        public string? ReturnNote { get; set; }

        public Guid? ReturnedByUserId { get; set; }

        public DateTime? ReturnedAt { get; set; }

        /// <summary>The export this entry went out with: the EntityId of its event in the audit log.</summary>
        public Guid? ExportId { get; set; }
    }

    /// <summary>
    /// What a confirmed time entry used of a dossier's standard fee: whether it carries the fee, and its minutes.
    /// Readable in the whole firm, unlike the entry itself, so it does not say whose it is: no user, no "created by".
    /// </summary>
    public class FeeUse : ITenantOwned
    {
        public Guid TenantId { get; set; }

        public Guid TimeEntryId { get; set; }

        public Guid DossierId { get; set; }

        public Guid ServiceTypeId { get; set; }

        public int Minutes { get; set; }

        public bool HasFee { get; set; }
    }

    public static class PilotReportLimits
    {
        /// <summary>The report never says anything about fewer people than this. The database refuses such a row too.</summary>
        public const int MinPeople = 5;
    }

    /// <summary>
    /// One counted week of the pilot report: how suggestions ended, for the whole firm or per source. It
    /// says about nobody in particular: no user, client, title or day. People is 0, and so is everything
    /// else, when too few people decided on suggestions that week. Written once by the nightly job and never changed.
    /// </summary>
    public class ReportWeek : ITenantOwned
    {
        public Guid TenantId { get; set; }

        public DateOnly Monday { get; set; }

        public ReportSource Source { get; set; }

        /// <summary>Who decided on at least one of these suggestions.</summary>
        public int People { get; set; }

        public int Unchanged { get; set; }
        public int TimeChanged { get; set; }
        public int DossierMissing { get; set; }
        public int DossierChanged { get; set; }
        public int ClientMissing { get; set; }
        public int ClientChanged { get; set; }
        public int Split { get; set; }
        public int NotWork { get; set; }

        /// <summary>Of the suggestions decided on, before and after the user looked at them.</summary>
        public int SuggestedMinutes { get; set; }
        public int BookedMinutes { get; set; }
        public int CorrectedMinutes { get; set; }
        public int NoClientMinutes { get; set; }

        /// <summary>Only in the total: suggestions nobody decided on, and days with suggestions, of everyone together.</summary>
        public int Open { get; set; }
        public int Days { get; set; }
        public int DaysFinished { get; set; }
    }

    /// <summary>
    /// Append-only change log: who changed what, when, before and after. The database
    /// refuses UPDATE and DELETE on this table for every role.
    /// </summary>
    public class AuditEvent : ITenantOwned
    {
        public long Id { get; set; }

        public Guid TenantId { get; set; }

        /// <summary>1, 2, 3 … within the firm, without gaps. Set by the database.</summary>
        public long Seq { get; private set; }

        /// <summary>
        /// SHA-256 over this row and the hash of the row before it, set by the database. Changing or
        /// removing a row breaks every hash after it (see BL.Audit).
        /// </summary>
        [MaxLength(64)]
        public string Hash { get; private set; } = string.Empty;

        /// <summary>The database's own clock when the row was written; a value sent by the API is replaced.</summary>
        public DateTime At { get; set; } = DateTime.UtcNow;

        public Guid? ActorUserId { get; set; }

        [MaxLength(256)]
        public string? ActorEmail { get; set; }

        /// <summary>Created, Updated or Deleted.</summary>
        [Required, MaxLength(20)]
        public string Action { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string EntityType { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string EntityId { get; set; } = string.Empty;

        /// <summary>JSON of the changed fields before the change (null when created).</summary>
        public string? Before { get; set; }

        /// <summary>JSON of the changed fields after the change (null when deleted).</summary>
        public string? After { get; set; }

        [MaxLength(45)]
        public string? IpAddress { get; set; }
    }
}
