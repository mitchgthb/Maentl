using BL.Access;
using BL.Suggestions;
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
    }

    /// <summary>
    /// Raw captured activity. It is personal: every query is limited to the signed-in user,
    /// and nobody else (not even a manager) can read it.
    /// </summary>
    public sealed partial class ActivityService(MaentlDbContext db, ITenantProvider tenant, Retention.IActivityRetentionService retention) : IActivityService
    {
        private static readonly TimeSpan MaxLength = TimeSpan.FromHours(24);

        // kind:value, e.g. "client:1043", "kvk:12345678", "domain:jansen.nl". No RSIN: it cannot be told apart from a BSN.
        [System.Text.RegularExpressions.GeneratedRegex(@"^(client|kvk|vat|domain|email|name|dossier):[^\s\x00-\x1F\x7F][^\x00-\x1F\x7F]{0,119}\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant, RegexTimeout.Milliseconds)]
        private static partial System.Text.RegularExpressions.Regex SignalFormat();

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
                    if (!SignalFormat().IsMatch(signal))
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

            // What was captured while the user had paused is not stored either, whenever it arrives.
            var pauses = await db.CapturePauses.AsNoTracking()
                .Where(p => p.UserId == userId && (p.EndsAt == null || p.EndsAt > now.AddDays(-32))).ToListAsync();

            // Programs the firm never records. The tray app leaves them out itself; an older version, or one that
            // did not hear about a change yet, may still send them.
            var excludedApps = await db.Tenants.AsNoTracking().Where(t => t.Id == tenant.TenantId).Select(t => t.ExcludedApps).FirstAsync();

            int accepted = 0, duplicates = 0, expired = 0, paused = 0, excluded = 0;
            foreach (var a in request.Activities)
            {
                if (a.StartedAt < cutoff) { expired++; continue; }
                if (AppNames.IsOn(excludedApps, a.App)) { excluded++; continue; }
                if (a.ContentHash is not null && !known.Add(a.ContentHash)) { duplicates++; continue; }
                var parts = Privacy.PausedTime.Outside(a.StartedAt, a.EndedAt, pauses);
                if (parts.Count == 0) { paused++; continue; }

                // The tray app never sends page titles; an older version might. Only the extension
                // knows which sites are business sites. A PDF file from the computer or network is kept.
                var browserWindow = a.Source == ActivitySource.Desktop && Browsers.IsBrowser(a.App) && !Browsers.IsLocalPdf(a.Title, a.Reference);
                foreach (var (start, end) in parts)
                    db.ActivityEvents.Add(new ActivityEvent
                    {
                        UserId = userId,
                        DeviceId = deviceId,
                        Source = a.Source,
                        StartedAt = start,
                        EndedAt = end,
                        App = OneLine(a.App),
                        // Clients strip BSNs before sending; this is the second line of defence.
                        Title = browserWindow ? null : Clients.ClientRules.RedactBsns(OneLine(a.Title)),
                        Reference = browserWindow ? null : Clients.ClientRules.RedactBsns(OneLine(a.Reference)),
                        // One part carries the hash, so a block sent twice is still recognised as a whole.
                        ContentHash = start == parts[0].Start ? a.ContentHash : null,
                        Signals = browserWindow ? [] : a.Signals?.Distinct().ToList() ?? [],
                    });
                accepted++;
            }
            await db.SaveChangesAsync();
            return new ActivityBatchResult(accepted, duplicates, expired, paused, excluded);
        }

        /// <summary>
        /// How long an activity took, from its start and end. Without an end nothing was measured, and that is
        /// what it says: Midiora never makes up minutes, not even for a mail.
        /// </summary>
        public static double? MeasuredMinutes(ActivityEvent a) =>
            a.EndedAt is { } end ? Math.Max(0, Math.Round((end - a.StartedAt).TotalMinutes, 2)) : null;

        // Window titles come from any program: control characters become spaces instead of refusing the whole batch.
        private static string? OneLine(string? text) =>
            text is null || !text.Any(char.IsControl) ? text : new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray());

        public async Task<IReadOnlyList<ActivityResponse>> ListMineAsync(DateTime from, DateTime to)
        {
            var userId = CurrentUser.Id(tenant);
            var events = await db.ActivityEvents.AsNoTracking()
                .Where(e => e.UserId == userId && e.StartedAt >= from && e.StartedAt < to)
                .OrderBy(e => e.StartedAt).Take(5000).ToListAsync();
            var devices = await db.Devices.AsNoTracking().Where(d => d.UserId == userId).ToDictionaryAsync(d => d.Id, d => d.Name);
            return events.Select(e => new ActivityResponse(
                e.Id, e.Source, e.StartedAt, e.EndedAt, e.App, e.Title, e.Reference, MeasuredMinutes(e),
                e.DeviceId is { } device ? devices.GetValueOrDefault(device) : null)).ToList();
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
        /// <summary>All of them or, when one cannot be approved, none.</summary>
        Task ApproveAsync(IReadOnlyCollection<Guid> ids);
        /// <summary>Sends confirmed entries back to their owners with a note. All or none.</summary>
        Task ReturnAsync(IReadOnlyCollection<Guid> ids, string note);
        /// <summary>The caller's own entries that came back, of any date.</summary>
        Task<IReadOnlyList<TimeEntryResponse>> ListReturnedAsync();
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
            return await ToResponsesAsync(await Entries.AsNoTracking()
                .Where(t => t.UserId == userId && t.WorkDate >= from && t.WorkDate <= to)
                .OrderBy(t => t.WorkDate).ThenBy(t => t.CreatedAt).ToListAsync());
        }

        public async Task<IReadOnlyList<TimeEntryResponse>> ListReturnedAsync()
        {
            var userId = CurrentUser.Id(tenant);
            return await ToResponsesAsync(await Entries.AsNoTracking()
                .Where(t => t.UserId == userId && t.Status == TimeEntryStatus.Returned)
                .OrderBy(t => t.WorkDate).Take(500).ToListAsync());
        }

        /// <summary>Confirmed time only: a draft is its owner's business until they confirm it. A returned entry is shown as it was confirmed.</summary>
        public async Task<IReadOnlyList<TimeEntryResponse>> ListFirmAsync(DateOnly from, DateOnly to, Guid? userId)
        {
            await access.RequireAsync(Permission.TimeView);
            var scope = await scopes.GetAsync();
            var visible = scope.Visible.ToList();
            return await ToResponsesAsync(await Entries.AsNoTracking()
                .Where(t => t.Status != TimeEntryStatus.Draft
                            && (scope.WholeFirm || visible.Contains(t.UserId))
                            && t.WorkDate >= from && t.WorkDate <= to && (userId == null || t.UserId == userId))
                .OrderBy(t => t.WorkDate).Take(5000).ToListAsync(), scope);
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
            return await ToResponseAsync(entry, entry.UserId == CurrentUser.Id(tenant) ? null : await RequireVisibleAsync(entry));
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
            db.TimeEntries.Add(entry);
            if (confirm) await FinishAsync(entry);
            await db.SaveChangesAsync();
            return await ToResponseAsync(await LoadAsync(entry.Id));
        }

        public Task<TimeEntryResponse> UpdateAsync(Guid id, TimeEntryRequest request) => db.InUserLockAsync(CurrentUser.Id(tenant), async () =>
        {
            var entry = await LoadOwnAsync(id);
            RequireOpen(entry, "Only draft entries can be changed. Confirmed time is final.");
            var before = entry.Dossier?.ClientId;
            if (entry.Status == TimeEntryStatus.Returned) await DossierFees.ReleaseAsync(db, entry);
            await ApplyAsync(entry, request);
            entry.Status = TimeEntryStatus.Draft; // a returned entry is the owner's own business again
            var after = await db.Dossiers.Where(d => d.Id == request.DossierId).Select(d => (Guid?)d.ClientId).FirstOrDefaultAsync();
            if (await SuggestionOfAsync(entry) is { } suggestion) await BookingMemory.MoveAsync(db, suggestion, before, after);
            await db.SaveChangesAsync();
            return await ToResponseAsync(await LoadAsync(id));
        });

        public Task<TimeEntryResponse> ConfirmAsync(Guid id) => db.InUserLockAsync(CurrentUser.Id(tenant), async () =>
        {
            var entry = await LoadOwnAsync(id);
            RequireOpen(entry, "This entry is already confirmed.");
            await FinishAsync(entry);
            await db.SaveChangesAsync();
            return await ToResponseAsync(entry);
        });

        /// <summary>
        /// Confirms the entry, inside a transaction. A draft is charged at the price that is known now for its work date,
        /// with the dossier's fee if that is still open; from here on the amount is final. A returned entry confirmed
        /// again as it is keeps the amount, and the fee, it was confirmed with before.
        /// </summary>
        private async Task FinishAsync(TimeEntry entry)
        {
            if (entry.Status == TimeEntryStatus.Draft)
            {
                await DossierFees.LockAsync(db, entry.DossierId);
                var used = (await FeesAsync([entry])).Of(entry);
                entry.ChargedAmount = DraftCharge(entry, await PricesAsync([entry]), used);
                DossierFees.Record(db, entry, used);
            }
            entry.Status = TimeEntryStatus.Confirmed;
            entry.ConfirmedAt = DateTime.UtcNow;
        }

        private Task<Dictionary<(Guid, Guid), FeeState>> FeesAsync(IEnumerable<TimeEntry> entries) =>
            DossierFees.LoadAsync(db, entries.Select(t => t.DossierId).OfType<Guid>());

        public async Task<TimeEntryResponse> ApproveAsync(Guid id)
        {
            await ApproveAsync([id]);
            return await ToResponseAsync(await LoadAsync(id));
        }

        public async Task ApproveAsync(IReadOnlyCollection<Guid> ids)
        {
            var now = DateTime.UtcNow;
            var entries = await LoadForApproverAsync(ids);
            foreach (var entry in entries)
            {
                entry.Status = TimeEntryStatus.Approved;
                entry.ApprovedByUserId = CurrentUser.Id(tenant);
                entry.ApprovedAt = now;
            }
            // The only partner, approving their own time: nobody checked it, and the audit log says so in as many words.
            var own = entries.Where(e => e.UserId == CurrentUser.Id(tenant)).ToList();
            if (own.Count > 0)
                db.AuditEvents.Add(new AuditEvent
                {
                    TenantId = tenant.TenantId!.Value,
                    ActorUserId = tenant.UserId,
                    ActorEmail = tenant.UserEmail,
                    IpAddress = tenant.IpAddress,
                    Action = "Created",
                    EntityType = SelfApprovalAuditType,
                    EntityId = Guid.NewGuid().ToString(),
                    After = System.Text.Json.JsonSerializer.Serialize(new { Entries = own.Count, Minutes = own.Sum(e => e.ActualMinutes) }),
                });
            await db.SaveChangesAsync();
        }

        public async Task ReturnAsync(IReadOnlyCollection<Guid> ids, string note)
        {
            var text = note.Trim();
            if (text.Length == 0) throw DomainException.Invalid("Write what should be different.");
            var now = DateTime.UtcNow;
            foreach (var entry in await LoadForApproverAsync(ids))
            {
                entry.Status = TimeEntryStatus.Returned;
                entry.ConfirmedAt = null;
                entry.ReturnNote = text;
                entry.ReturnedByUserId = CurrentUser.Id(tenant);
                entry.ReturnedAt = now;
            }
            await db.SaveChangesAsync();
        }

        public const string SelfApprovalAuditType = "TimeSelfApproval";

        /// <summary>Entries that wait for a decision of the caller. Throws when one of them does not.</summary>
        private async Task<List<TimeEntry>> LoadForApproverAsync(IReadOnlyCollection<Guid> ids)
        {
            await access.RequireAsync(Permission.TimeApprove);
            var me = CurrentUser.Id(tenant);
            var wanted = ids.Distinct().ToList();
            var entries = await db.TimeEntries.Where(t => wanted.Contains(t.Id)).ToListAsync();
            if (entries.Count != wanted.Count) throw DomainException.NotFound("Time entry");
            foreach (var entry in entries)
            {
                if (entry.UserId == me && !(await scopes.GetAsync()).MayApprove(me)) throw DomainException.Forbidden("You cannot approve your own time.");
                var scope = await RequireVisibleAsync(entry);
                if (!scope.MayApprove(entry.UserId))
                    throw DomainException.Forbidden("This time is approved by someone else: a team's lead approves its members, a partner approves leads and partners.");
                if (entry.Status != TimeEntryStatus.Confirmed)
                    throw DomainException.Conflict("Only confirmed entries can be approved or returned. The list may have changed: load it again.");
            }
            return entries;
        }

        /// <summary>The owner may still change it: a draft, or sent back to them.</summary>
        private static void RequireOpen(TimeEntry entry, string otherwise)
        {
            if (entry.Status is not (TimeEntryStatus.Draft or TimeEntryStatus.Returned)) throw DomainException.Conflict(otherwise);
        }

        public Task DeleteAsync(Guid id) => db.InUserLockAsync(CurrentUser.Id(tenant), async () =>
        {
            var entry = await LoadOwnAsync(id);
            RequireOpen(entry, "Only draft entries can be deleted.");
            if (entry.Status == TimeEntryStatus.Returned) await DossierFees.ReleaseAsync(db, entry);
            // A draft made from a suggestion: the suggestion goes back to the inbox, and what the booking taught is taken back.
            if (await SuggestionOfAsync(entry) is { } suggestion)
            {
                await BookingMemory.MoveAsync(db, suggestion, from: entry.Dossier?.ClientId, to: null);
                suggestion.Status = SuggestionStatus.Open;
            }
            db.TimeEntries.Remove(entry);
            await db.SaveChangesAsync();
            return true;
        });

        /// <summary>The suggestion this entry was booked from, if it is still there.</summary>
        private async Task<Suggestion?> SuggestionOfAsync(TimeEntry entry) => entry.SuggestionId is { } id
            ? await db.Suggestions.FirstOrDefaultAsync(s => s.Id == id && s.UserId == entry.UserId && s.Status == SuggestionStatus.Accepted)
            : null;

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
                serviceType = await db.ServiceTypes.Include(s => s.Prices).FirstOrDefaultAsync(s => s.Id == serviceTypeId) ?? throw DomainException.Invalid("Unknown service type.");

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
            var used = dossier is null ? default : (await DossierFees.LoadAsync(db, [dossier.Id], except: entry.Id)).Of(entry);
            entry.ChargedAmount = billable ? Charge.Suggest(r.ChargeBasis, r.ActualMinutes, serviceType?.Prices, r.WorkDate, used) : null;
        }

        /// <summary>What a draft is charged if it is confirmed now: a price may have changed since it was saved.</summary>
        private static decimal? DraftCharge(TimeEntry entry, ILookup<Guid, ServicePrice> prices, FeeState used) =>
            entry.IsBillable && entry.ServiceTypeId is { } service
                ? Charge.Suggest(entry.ChargeBasis, entry.ActualMinutes, prices[service], entry.WorkDate, used)
                : null;

        private async Task<ILookup<Guid, ServicePrice>> PricesAsync(IEnumerable<TimeEntry> entries)
        {
            var services = entries.Select(t => t.ServiceTypeId).OfType<Guid>().Distinct().ToList();
            var prices = services.Count == 0 ? [] : await db.ServicePrices.AsNoTracking().Where(p => services.Contains(p.ServiceTypeId)).ToListAsync();
            return prices.ToLookup(p => p.ServiceTypeId);
        }

        private async Task<TimeEntryResponse> ToResponseAsync(TimeEntry entry, TimeScope? scope = null) => (await ToResponsesAsync([entry], scope))[0];

        private async Task<IReadOnlyList<TimeEntryResponse>> ToResponsesAsync(IReadOnlyCollection<TimeEntry> entries, TimeScope? scope = null)
        {
            // Who had a hand in it: the owner may always see who returned, approved or exported their time.
            var exportIds = entries.Where(t => t.ExportId is not null).Select(t => t.ExportId!.Value.ToString()).Distinct().ToList();
            var exports = exportIds.Count == 0 ? [] : await db.AuditEvents.AsNoTracking()
                .Where(a => a.EntityType == TimeExportService.AuditType && exportIds.Contains(a.EntityId))
                .ToDictionaryAsync(a => a.EntityId, a => (By: a.ActorUserId, a.At));
            var people = entries.SelectMany(t => new[] { t.ReturnedByUserId, t.ApprovedByUserId })
                .Concat(exports.Values.Select(e => e.By)).OfType<Guid>().Distinct().ToList();
            var names = people.Count == 0 ? [] : await db.Users.AsNoTracking()
                .Where(u => u.TenantId == tenant.TenantId && people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);

            var drafts = entries.Where(t => t.Status == TimeEntryStatus.Draft).ToList();
            var prices = await PricesAsync(drafts);
            var fees = await FeesAsync(drafts);
            var final = entries.Where(t => t.Status != TimeEntryStatus.Draft && DossierFees.Uses(t.ChargeBasis)).Select(t => t.Id).ToList();
            var withoutFee = final.Count == 0 ? [] :
                (await db.FeeUses.AsNoTracking().Where(f => final.Contains(f.TimeEntryId) && !f.HasFee).Select(f => f.TimeEntryId).ToListAsync()).ToHashSet();
            var once = drafts.Count == 0 ? [] :
                (await db.ServiceTypes.Where(s => s.FeeOncePerDossier).Select(s => s.Id).ToListAsync()).ToHashSet();

            (decimal? Amount, bool FeeAlreadyCharged) Charged(TimeEntry t)
            {
                if (t.Status != TimeEntryStatus.Draft) return (t.ChargedAmount, withoutFee.Contains(t.Id));
                var used = fees.Of(t);
                var amount = DraftCharge(t, prices, used);
                // As if the drafts are confirmed in this order: several on one dossier do not each show its fee.
                if (amount is not null && t is { DossierId: { } d, ServiceTypeId: { } s } && DossierFees.Uses(t.ChargeBasis) && once.Contains(s))
                    fees[(d, s)] = used.With(t.ActualMinutes);
                return (amount, used.FeeCharged);
            }

            return entries.Select(t => ToResponse(t, Charged(t), scope, names, t.ExportId is { } id && exports.TryGetValue(id.ToString(), out var export) ? export : null)).ToList();
        }

        private static TimeEntryResponse ToResponse(TimeEntry t, (decimal? Amount, bool FeeAlreadyCharged) charged, TimeScope? scope, Dictionary<Guid, string> names, (Guid? By, DateTime At)? export) => new(
            t.Id, t.UserId, t.DossierId, t.Dossier is null ? null : DossierService.Title(t.Dossier), t.ServiceTypeId,
            t.ServiceType?.Name, t.ServiceType?.IsInternal == true, t.WorkDate, t.ActualMinutes, t.ChargeBasis, charged.Amount, charged.FeeAlreadyCharged, t.IsBillable, t.Status, t.Description,
            t.ConfirmedAt, t.ApprovedAt, t.Status == TimeEntryStatus.Confirmed && scope?.MayApprove(t.UserId) == true,
            t.ReturnNote, Name(names, t.ReturnedByUserId), t.ReturnedAt, Name(names, t.ApprovedByUserId), Name(names, export?.By), export?.At);

        private static string? Name(Dictionary<Guid, string> names, Guid? id) => id is { } known ? names.GetValueOrDefault(known) : null;
    }

    /// <summary>
    /// "Record the truth, charge the value": the one place where an amount is worked out. The price is the one
    /// valid on the work date. The actual minutes are never changed or rounded to fit the charge.
    /// </summary>
    public static class Charge
    {
        public static decimal? Suggest(ChargeBasis basis, int actualMinutes, IEnumerable<ServicePrice>? prices, DateOnly workDate, FeeState used = default) =>
            prices is null ? null : Amount(basis, actualMinutes, PriceOn(prices, workDate), used);

        /// <summary>
        /// The amount after earlier work on the same dossier: the fee only if it was not charged yet, and extra time
        /// counted over all the work together. So the entries add up to what one long entry would cost.
        /// </summary>
        public static decimal? Amount(ChargeBasis basis, int actualMinutes, ServicePrice price, FeeState used)
        {
            if (!DossierFees.Uses(basis) || used == default) return Amount(basis, actualMinutes, price);
            var fee = Amount(ChargeBasis.Standard, 0, price);
            decimal? Extra(int minutes) => Amount(basis, minutes, price) - fee;
            return (used.FeeCharged ? 0 : fee) + Extra(used.Minutes + actualMinutes) - Extra(used.Minutes);
        }

        /// <summary>Null when the price lacks the rate or fee this basis needs.</summary>
        public static decimal? Amount(ChargeBasis basis, int actualMinutes, ServicePrice price)
        {
            decimal? Time(int minutes) => minutes / 60m * price.HourlyRate;
            var standard = price.FixedFee ?? Time(price.StandardMinutes);
            var amount = basis switch
            {
                ChargeBasis.Hourly => Time(actualMinutes),
                ChargeBasis.Standard => standard,
                ChargeBasis.AtLeastStandard => standard is { } fee && Time(actualMinutes) is { } time ? Math.Max(fee, time) : null,
                ChargeBasis.StandardPlusExtra => standard + Time(Math.Max(0, actualMinutes - price.StandardMinutes)),
                ChargeBasis.Included => 0,
                _ => throw new ArgumentOutOfRangeException(nameof(basis), basis, null),
            };
            return amount is { } exact ? Math.Round(exact, 2, MidpointRounding.AwayFromZero) : null;
        }

        /// <summary>What accepting this stretch of work would charge. A standard fee belongs to the task, not to each stretch of time.</summary>
        public static decimal? ForSuggestion(Dossier? dossier, int minutes, DateOnly workDate, Dictionary<(Guid, Guid), FeeState> fees) =>
            dossier is null or { ChargeBasis: ChargeBasis.Standard } ? null
                : Suggest(dossier.ChargeBasis, minutes, dossier.ServiceType!.Prices, workDate, fees.GetValueOrDefault((dossier.Id, dossier.ServiceTypeId)));

        /// <summary>The price that holds on this day. Every service has one from the beginning, so none means they were not loaded.</summary>
        public static ServicePrice PriceOn(IEnumerable<ServicePrice> prices, DateOnly day) =>
            prices.Where(p => p.ValidFrom <= day).MaxBy(p => p.ValidFrom) ?? throw new InvalidOperationException("This service has no price for that day.");

        /// <summary>Today's price and every planned one must have what this basis needs.</summary>
        public static void RequirePrices(ChargeBasis basis, ServiceType service)
        {
            var today = PriceOn(service.Prices, FirmClock.Today);
            foreach (var price in service.Prices.Where(p => p.ValidFrom >= today.ValidFrom)) RequirePrice(basis, price);
        }

        public static void RequirePrice(ChargeBasis basis, ServicePrice price)
        {
            if (Amount(basis, 1, price) is not null) return;
            throw DomainException.Invalid(basis == ChargeBasis.Standard
                ? "A standard fee needs a fixed fee or an hourly rate."
                : "This way of charging needs an hourly rate.");
        }
    }
}
