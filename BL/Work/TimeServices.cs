using BL.Access;
using BL.Effort;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Work
{
    /// <summary>The signed-in user, for services that work on "my" data.</summary>
    internal static class CurrentUser
    {
        public static Guid Id(ITenantProvider tenant) =>
            tenant.UserId ?? throw new InvalidOperationException("No signed-in user for this request.");
    }

    public interface IActivityService
    {
        /// <param name="allowedSources">Sources this caller may send; a browser extension cannot claim desktop activity.</param>
        Task<ActivityBatchResult> IngestAsync(ActivityBatchRequest request, Guid? deviceId, IReadOnlySet<ActivitySource>? allowedSources = null);
        Task<IReadOnlyList<ActivityResponse>> ListMineAsync(DateTime from, DateTime to);
        Task DeleteMineAsync(Guid id);
    }

    /// <summary>
    /// Raw captured activity. It is personal: every query is limited to the signed-in user,
    /// and nobody else (not even a manager) can read it.
    /// </summary>
    public sealed class ActivityService(MaentlDbContext db, ITenantProvider tenant, IEffortService effort, Retention.IActivityRetentionService retention) : IActivityService
    {
        private static readonly TimeSpan MaxLength = TimeSpan.FromHours(24);

        // kind:value, e.g. "client:1043", "kvk:12345678", "domain:jansen.nl". No RSIN: it cannot be told apart from a BSN.
        private static readonly System.Text.RegularExpressions.Regex SignalFormat =
            new(@"^(client|kvk|vat|domain|email|name|dossier):[^\s\x00-\x1F\x7F][^\x00-\x1F\x7F]{0,119}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        public async Task<ActivityBatchResult> IngestAsync(ActivityBatchRequest request, Guid? deviceId, IReadOnlySet<ActivitySource>? allowedSources = null)
        {
            var userId = CurrentUser.Id(tenant);
            var now = DateTime.UtcNow;

            // Agent data is untrusted input: no future or ancient timestamps, no absurd lengths.
            foreach (var a in request.Activities)
            {
                if (a.StartedAt.Kind != DateTimeKind.Utc || a.EndedAt is { Kind: not DateTimeKind.Utc })
                    throw DomainException.Invalid("Times must be UTC (ending in Z).");
                if (a.StartedAt > now.AddMinutes(5) || a.StartedAt < now.AddDays(-31))
                    throw DomainException.Invalid("Activity start must be within the last 31 days.");
                if (a.EndedAt is { } end && (end < a.StartedAt || end - a.StartedAt > MaxLength))
                    throw DomainException.Invalid("Activity end must be after its start and within 24 hours.");
                if (allowedSources is not null && !allowedSources.Contains(a.Source))
                    throw DomainException.Forbidden($"This device cannot send {a.Source} activity.");
                foreach (var signal in a.Signals ?? [])
                {
                    if (!SignalFormat.IsMatch(signal))
                        throw DomainException.Invalid($"Signal \"{signal}\" must look like kind:value (client, kvk, vat, domain, email, name or dossier).");
                    if (Clients.ClientRules.RedactBsns(signal) != signal)
                        throw DomainException.Invalid("Signals must never contain a BSN.");
                }
            }

            var hashes = request.Activities.Where(a => a.ContentHash is not null).Select(a => a.ContentHash!).ToList();
            var known = (await db.ActivityEvents
                    .Where(e => e.UserId == userId && e.ContentHash != null && hashes.Contains(e.ContentHash))
                    .Select(e => e.ContentHash!).ToListAsync())
                .ToHashSet();

            // Activity older than the firm keeps it (a device that was offline a long time) is not stored at all.
            var cutoff = await retention.CutoffAsync(now);

            int accepted = 0, duplicates = 0, expired = 0;
            foreach (var a in request.Activities)
            {
                if (a.StartedAt < cutoff) { expired++; continue; }
                if (a.ContentHash is not null && !known.Add(a.ContentHash)) { duplicates++; continue; }
                db.ActivityEvents.Add(new ActivityEvent
                {
                    UserId = userId,
                    DeviceId = deviceId,
                    Source = a.Source,
                    StartedAt = a.StartedAt,
                    EndedAt = a.EndedAt,
                    App = OneLine(a.App),
                    // Clients strip BSNs before sending; this is the second line of defence.
                    Title = Clients.ClientRules.RedactBsns(OneLine(a.Title)),
                    Reference = Clients.ClientRules.RedactBsns(OneLine(a.Reference)),
                    ContentHash = a.ContentHash,
                    Signals = a.Signals?.Distinct().ToList() ?? [],
                });
                accepted++;
            }
            await db.SaveChangesAsync();
            return new ActivityBatchResult(accepted, duplicates, expired);
        }

        // Window titles come from any program: control characters become spaces instead of refusing the whole batch.
        private static string? OneLine(string? text) =>
            text is null || !text.Any(char.IsControl) ? text : new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray());

        public async Task<IReadOnlyList<ActivityResponse>> ListMineAsync(DateTime from, DateTime to)
        {
            var userId = CurrentUser.Id(tenant);
            var events = await db.ActivityEvents.AsNoTracking()
                .Where(e => e.UserId == userId && e.StartedAt >= from && e.StartedAt < to)
                .OrderBy(e => e.StartedAt).Take(5000).ToListAsync();
            return events.Select(e => new ActivityResponse(
                e.Id, e.Source, e.StartedAt, e.EndedAt, e.App, e.Title, e.Reference, effort.EstimateMinutes(e))).ToList();
        }

        public async Task DeleteMineAsync(Guid id)
        {
            var userId = CurrentUser.Id(tenant);
            var activity = await db.ActivityEvents.FirstOrDefaultAsync(e => e.Id == id && e.UserId == userId)
                           ?? throw DomainException.NotFound("Activity");
            db.ActivityEvents.Remove(activity);
            await db.SaveChangesAsync();
        }
    }

    public interface ITimeEntryService
    {
        Task<IReadOnlyList<TimeEntryResponse>> ListMineAsync(DateOnly from, DateOnly to);
        /// <summary>Confirmed time of everyone in the caller's scope: their teams, or the firm for partners.</summary>
        Task<IReadOnlyList<TimeEntryResponse>> ListFirmAsync(DateOnly from, DateOnly to, Guid? userId);
        /// <summary>The people whose time ListFirmAsync can return.</summary>
        Task<IReadOnlyList<ColleagueResponse>> ListColleaguesAsync();
        /// <summary>The caller's own entry, or someone's confirmed time when the caller may see that.</summary>
        Task<TimeEntryResponse> GetAsync(Guid id);
        Task<TimeEntryResponse> CreateAsync(TimeEntryRequest request);
        /// <summary>A time entry made from a suggestion; with confirm it is final at once.</summary>
        Task<TimeEntryResponse> CreateAsync(TimeEntryRequest request, Guid? suggestionId, bool confirm);
        Task<TimeEntryResponse> UpdateAsync(Guid id, TimeEntryRequest request);
        Task<TimeEntryResponse> ConfirmAsync(Guid id);
        Task<TimeEntryResponse> ApproveAsync(Guid id);
        Task DeleteAsync(Guid id);
    }

    /// <summary>
    /// Time entries: actual minutes record the truth and freeze on confirmation; the charge is
    /// computed by the server from the service catalogue, never sent by the client.
    /// </summary>
    public sealed class TimeEntryService(MaentlDbContext db, ITenantProvider tenant, IAccessService access, ITimeScopeService scopes) : ITimeEntryService
    {
        private IQueryable<TimeEntry> Entries =>
            db.TimeEntries.Include(t => t.Dossier).ThenInclude(d => d!.Client)
              .Include(t => t.Dossier).ThenInclude(d => d!.ServiceType)
              .Include(t => t.ServiceType);

        public async Task<IReadOnlyList<TimeEntryResponse>> ListMineAsync(DateOnly from, DateOnly to)
        {
            var userId = CurrentUser.Id(tenant);
            return (await Entries.AsNoTracking()
                    .Where(t => t.UserId == userId && t.WorkDate >= from && t.WorkDate <= to)
                    .OrderBy(t => t.WorkDate).ToListAsync())
                .Select(t => ToResponse(t)).ToList();
        }

        /// <summary>Confirmed time only: a draft is its owner's business until they confirm it.</summary>
        public async Task<IReadOnlyList<TimeEntryResponse>> ListFirmAsync(DateOnly from, DateOnly to, Guid? userId)
        {
            await access.RequireAsync(Permission.TimeView);
            var scope = await scopes.GetAsync();
            var visible = scope.Visible.ToList();
            return (await Entries.AsNoTracking()
                    .Where(t => t.Status != TimeEntryStatus.Draft
                                && (scope.WholeFirm || visible.Contains(t.UserId))
                                && t.WorkDate >= from && t.WorkDate <= to && (userId == null || t.UserId == userId))
                    .OrderBy(t => t.WorkDate).Take(5000).ToListAsync())
                .Select(t => ToResponse(t, scope)).ToList();
        }

        public async Task<IReadOnlyList<ColleagueResponse>> ListColleaguesAsync()
        {
            await access.RequireAsync(Permission.TimeView);
            var scope = await scopes.GetAsync();
            var visible = scope.Visible.ToList();
            return await db.Users.AsNoTracking()
                .Where(u => u.TenantId == tenant.TenantId && (scope.WholeFirm || visible.Contains(u.Id)))
                .OrderBy(u => u.DisplayName)
                .Select(u => new ColleagueResponse(u.Id, u.DisplayName, u.IsActive)).ToListAsync();
        }

        public async Task<TimeEntryResponse> GetAsync(Guid id)
        {
            var entry = await LoadAsync(id);
            if (entry.UserId == CurrentUser.Id(tenant)) return ToResponse(entry);
            return ToResponse(entry, await RequireVisibleAsync(entry));
        }

        /// <summary>Someone else's entry: outside the caller's scope, or still a draft, it does not exist for them.</summary>
        private async Task<TimeScope> RequireVisibleAsync(TimeEntry entry)
        {
            if (entry.Status != TimeEntryStatus.Draft && await access.CanAsync(Permission.TimeView)
                && await scopes.GetAsync() is var scope && scope.Sees(entry.UserId))
                return scope;
            throw DomainException.NotFound("Time entry");
        }

        public Task<TimeEntryResponse> CreateAsync(TimeEntryRequest request) => CreateAsync(request, null, false);

        public async Task<TimeEntryResponse> CreateAsync(TimeEntryRequest request, Guid? suggestionId, bool confirm)
        {
            if (request.ActualMinutes is < 1 or > 1440) throw DomainException.Invalid("Time must be between 1 minute and 24 hours.");
            var entry = new TimeEntry { UserId = CurrentUser.Id(tenant), SuggestionId = suggestionId };
            await ApplyAsync(entry, request);
            if (confirm)
            {
                entry.Status = TimeEntryStatus.Confirmed;
                entry.ConfirmedAt = DateTime.UtcNow;
            }
            db.TimeEntries.Add(entry);
            await db.SaveChangesAsync();
            return ToResponse(await LoadAsync(entry.Id));
        }

        public async Task<TimeEntryResponse> UpdateAsync(Guid id, TimeEntryRequest request)
        {
            var entry = await LoadOwnAsync(id);
            if (entry.Status != TimeEntryStatus.Draft)
                throw DomainException.Conflict("Only draft entries can be changed. Confirmed time is final.");
            await ApplyAsync(entry, request);
            await db.SaveChangesAsync();
            return ToResponse(await LoadAsync(id));
        }

        public async Task<TimeEntryResponse> ConfirmAsync(Guid id)
        {
            var entry = await LoadOwnAsync(id);
            if (entry.Status != TimeEntryStatus.Draft) throw DomainException.Conflict("This entry is already confirmed.");
            entry.Status = TimeEntryStatus.Confirmed;
            entry.ConfirmedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return ToResponse(entry);
        }

        public async Task<TimeEntryResponse> ApproveAsync(Guid id)
        {
            await access.RequireAsync(Permission.TimeApprove);
            var approver = CurrentUser.Id(tenant);
            var entry = await LoadAsync(id);
            if (entry.UserId == approver) throw DomainException.Forbidden("You cannot approve your own time.");
            var scope = await RequireVisibleAsync(entry);
            if (!scope.MayApprove(entry.UserId))
                throw DomainException.Forbidden("This time is approved by someone else: a team's lead approves its members, a partner approves leads and partners.");
            if (entry.Status != TimeEntryStatus.Confirmed) throw DomainException.Conflict("Only confirmed entries can be approved.");
            entry.Status = TimeEntryStatus.Approved;
            entry.ApprovedByUserId = approver;
            entry.ApprovedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return ToResponse(entry);
        }

        public async Task DeleteAsync(Guid id)
        {
            var entry = await LoadOwnAsync(id);
            if (entry.Status != TimeEntryStatus.Draft) throw DomainException.Conflict("Only draft entries can be deleted.");
            // A draft made from a suggestion: the suggestion goes back to the inbox.
            if (entry.SuggestionId is { } suggestionId
                && await db.Suggestions.FirstOrDefaultAsync(s => s.Id == suggestionId && s.Status == SuggestionStatus.Accepted) is { } suggestion)
                suggestion.Status = SuggestionStatus.Open;
            db.TimeEntries.Remove(entry);
            await db.SaveChangesAsync();
        }

        private async Task<TimeEntry> LoadAsync(Guid id) =>
            await Entries.FirstOrDefaultAsync(t => t.Id == id) ?? throw DomainException.NotFound("Time entry");

        private async Task<TimeEntry> LoadOwnAsync(Guid id)
        {
            var entry = await LoadAsync(id);
            return entry.UserId == CurrentUser.Id(tenant) ? entry : throw DomainException.NotFound("Time entry");
        }

        private async Task ApplyAsync(TimeEntry entry, TimeEntryRequest r)
        {
            Dossier? dossier = null;
            if (r.DossierId is not null)
                dossier = await db.Dossiers.FirstOrDefaultAsync(d => d.Id == r.DossierId) ?? throw DomainException.Invalid("Unknown dossier.");

            var serviceTypeId = r.ServiceTypeId ?? dossier?.ServiceTypeId;
            ServiceType? serviceType = null;
            if (serviceTypeId is not null)
                serviceType = await db.ServiceTypes.FirstOrDefaultAsync(s => s.Id == serviceTypeId) ?? throw DomainException.Invalid("Unknown service type.");

            if (r.WorkDate > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)))
                throw DomainException.Invalid("Work date cannot be in the future.");

            // Internal time (training, office work...) is never on a client dossier and never billed.
            var isInternal = serviceType?.IsInternal == true;
            if (isInternal && dossier is not null)
                throw DomainException.Invalid("Internal time cannot be booked on a client dossier.");
            var billable = r.IsBillable && !isInternal;

            entry.DossierId = r.DossierId;
            entry.ServiceTypeId = serviceTypeId;
            entry.WorkDate = r.WorkDate;
            entry.ActualMinutes = r.ActualMinutes;
            entry.ChargeBasis = r.ChargeBasis;
            entry.IsBillable = billable;
            entry.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
            entry.ChargedAmount = billable ? Charge.Suggest(r.ChargeBasis, r.ActualMinutes, serviceType) : null;
        }

        private static TimeEntryResponse ToResponse(TimeEntry t, TimeScope? scope = null) => new(
            t.Id, t.UserId, t.DossierId, t.Dossier is null ? null : DossierService.Title(t.Dossier), t.ServiceTypeId,
            t.ServiceType?.Name, t.ServiceType?.IsInternal == true, t.WorkDate, t.ActualMinutes, t.ChargeBasis, t.ChargedAmount, t.IsBillable, t.Status, t.Description,
            t.ConfirmedAt, t.ApprovedAt, t.Status == TimeEntryStatus.Confirmed && scope?.MayApprove(t.UserId) == true);
    }

    /// <summary>
    /// "Record the truth, charge the value": the standard fee for catalogue tasks, or actual
    /// time × rate for hourly work. The actual minutes are never changed to fit the charge.
    /// </summary>
    public static class Charge
    {
        public static decimal? Suggest(ChargeBasis basis, int actualMinutes, ServiceType? serviceType)
        {
            if (serviceType is null) return null;
            return basis switch
            {
                ChargeBasis.Standard => serviceType.FixedFee
                                        ?? (serviceType.HourlyRate is { } rate ? Math.Round(serviceType.StandardMinutes / 60m * rate, 2) : null),
                _ => serviceType.HourlyRate is { } hourly ? Math.Round(actualMinutes / 60m * hourly, 2) : null,
            };
        }
    }

    public interface IAuditService
    {
        Task<IReadOnlyList<AuditEventResponse>> ListAsync(string? entityType, string? entityId, int take);
    }

    /// <summary>
    /// The log holds the full content of changed rows, people's time included. Who may not see
    /// the whole firm's time (a firm admin who is not also a partner) sees that an entry changed, by whom and when, not what is in it.
    /// </summary>
    public sealed class AuditService(MaentlDbContext db, IAccessService access) : IAuditService
    {
        private static readonly HashSet<string> TimeEntities = [nameof(TimeEntry)];

        public async Task<IReadOnlyList<AuditEventResponse>> ListAsync(string? entityType, string? entityId, int take)
        {
            await access.RequireAsync(Permission.AuditView);
            var seesTime = await access.CanAsync(Permission.TimeView) && await access.CanAsync(Permission.FirmTime);
            var query = db.AuditEvents.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(a => a.EntityType == entityType);
            if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(a => a.EntityId == entityId);
            return (await query.OrderByDescending(a => a.Id).Take(Math.Clamp(take, 1, 500)).ToListAsync())
                .Select(a =>
                {
                    var hidden = !seesTime && TimeEntities.Contains(a.EntityType);
                    return new AuditEventResponse(a.Id, a.At, a.ActorEmail, a.Action, a.EntityType, a.EntityId,
                        hidden ? null : a.Before, hidden ? null : a.After, a.IpAddress, hidden);
                })
                .ToList();
        }
    }
}
