using BL.Access;
using DTO;
using Enums;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Audit
{
    /// <summary>How far a firm's audit log had come at some moment, written down outside the database.</summary>
    public sealed record AuditAnchor(Guid TenantId, long Seq, string Hash, DateTime At);

    /// <summary>
    /// Keeps the anchors somewhere the database's owner cannot reach. Whoever can rewrite the whole log
    /// with new, matching hashes, or cut off its end, still cannot make it fit an anchor kept elsewhere.
    /// </summary>
    public interface IAuditAnchorStore
    {
        Task AddAsync(AuditAnchor anchor, CancellationToken ct = default);

        /// <summary>The firm's last anchor; null when it has none yet.</summary>
        Task<AuditAnchor?> LatestAsync(Guid tenantId, CancellationToken ct = default);

        /// <summary>All of them, in the order they were written.</summary>
        Task<IReadOnlyList<AuditAnchor>> AllAsync(Guid tenantId, CancellationToken ct = default);
    }

    public interface IAuditChainService
    {
        /// <summary>For a firm admin: is our log complete and unchanged?</summary>
        Task<AuditVerificationResponse> VerifyAsync();

        /// <summary>The daily check of the current firm. Writes a new anchor only when the log is sound.</summary>
        Task<AuditVerificationResponse> VerifyAndAnchorAsync(CancellationToken ct = default);

        /// <summary>
        /// After a restore: how many events we know of are not in the backup. Null when the log does not add up
        /// in a way that an older backup explains, so when it was changed.
        /// </summary>
        Task<long?> EventsLostByRestoreAsync(CancellationToken ct = default);

        /// <summary>Makes the restored log the one to compare with. Only after <see cref="EventsLostByRestoreAsync"/> found it sound.</summary>
        Task AnchorAfterRestoreAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// The database chains every audit row to the one before it (migration SessionsPasskeysAuditChain).
    /// This works the chain out again and compares it with the last anchor.
    /// </summary>
    public sealed class AuditChainService(MaentlDbContext db, ITenantProvider tenant, IAccessService access, IAuditAnchorStore anchors, TimeProvider time) : IAuditChainService
    {
        private sealed record Check(long Events, long? Broken);

        public async Task<AuditVerificationResponse> VerifyAsync()
        {
            await access.RequireAsync(Permission.AuditView);
            return await CheckAsync(CancellationToken.None);
        }

        public async Task<AuditVerificationResponse> VerifyAndAnchorAsync(CancellationToken ct = default)
        {
            var result = await CheckAsync(ct);
            if (!result.Valid || result.Events == 0 || result.Events == result.AnchoredEvents) return result;

            var anchor = await AnchorAsync(result.Events, ct);
            return result with { AnchoredEvents = anchor.Seq, AnchoredAt = anchor.At };
        }

        public async Task<long?> EventsLostByRestoreAsync(CancellationToken ct = default)
        {
            var check = await ChainAsync(ct);
            if (check.Broken is not null) return null;
            var written = await anchors.AllAsync(TenantId, ct);
            // An older backup is a shorter log, and up to its end the same one. The last anchor it reaches proves that;
            // anchors from before an earlier restore can be about events that were lost then.
            if (written.LastOrDefault(a => a.Seq <= check.Events) is { } reached && await HashAtAsync(reached.Seq, ct) != reached.Hash) return null;
            return Math.Max(0, (written.LastOrDefault()?.Seq ?? 0) - check.Events);
        }

        public async Task AnchorAfterRestoreAsync(CancellationToken ct = default) => await AnchorAsync((await ChainAsync(ct)).Events, ct);

        private async Task<AuditAnchor> AnchorAsync(long events, CancellationToken ct)
        {
            var hash = await HashAtAsync(events, ct) ?? throw new InvalidOperationException("The audit log changed while it was read.");
            var anchor = new AuditAnchor(TenantId, events, hash, time.GetUtcNow().UtcDateTime);
            await anchors.AddAsync(anchor, ct);
            return anchor;
        }

        private async Task<Check> ChainAsync(CancellationToken ct)
        {
            // Goes through the whole log, about 30 seconds for a million events. The standard limit of 30 seconds would one day stop
            // the daily check of a big firm for good.
            var standard = db.Database.GetCommandTimeout();
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
            try
            {
                return await db.Database.SqlQuery<Check>($"""SELECT events AS "Events", broken AS "Broken" FROM app_audit_check()""").SingleAsync(ct);
            }
            finally
            {
                db.Database.SetCommandTimeout(standard);
            }
        }

        private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No tenant.");

        private async Task<AuditVerificationResponse> CheckAsync(CancellationToken ct)
        {
            // The anchor first: rows added in between only make the log longer.
            var anchor = await anchors.LatestAsync(TenantId, ct);
            var check = await ChainAsync(ct);

            var broken = check.Broken;
            // Sound in itself, but not the log we wrote down earlier: shortened, or rewritten as a whole.
            if (broken is null && anchor is not null && await HashAtAsync(anchor.Seq, ct) != anchor.Hash)
                broken = Math.Min(anchor.Seq, check.Events + 1);
            return new AuditVerificationResponse(broken is null, check.Events, broken, anchor?.Seq, anchor?.At);
        }

        private Task<string?> HashAtAsync(long seq, CancellationToken ct) =>
            db.AuditEvents.Where(a => a.Seq == seq).Select(a => (string?)a.Hash).FirstOrDefaultAsync(ct);
    }
}
