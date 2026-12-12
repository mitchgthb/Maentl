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
    }

    public interface IAuditChainService
    {
        /// <summary>For a firm admin: is our log complete and unchanged?</summary>
        Task<AuditVerificationResponse> VerifyAsync();

        /// <summary>The daily check of the current firm. Writes a new anchor only when the log is sound.</summary>
        Task<AuditVerificationResponse> VerifyAndAnchorAsync(CancellationToken ct = default);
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

            var hash = await HashAtAsync(result.Events, ct) ?? throw new InvalidOperationException("The audit log changed while it was read.");
            var anchor = new AuditAnchor(TenantId, result.Events, hash, time.GetUtcNow().UtcDateTime);
            await anchors.AddAsync(anchor, ct);
            return result with { AnchoredEvents = anchor.Seq, AnchoredAt = anchor.At };
        }

        private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No tenant.");

        private async Task<AuditVerificationResponse> CheckAsync(CancellationToken ct)
        {
            // The anchor first: rows added in between only make the log longer.
            var anchor = await anchors.LatestAsync(TenantId, ct);
            var check = await db.Database.SqlQuery<Check>($"""SELECT events AS "Events", broken AS "Broken" FROM app_audit_check()""").SingleAsync(ct);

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
