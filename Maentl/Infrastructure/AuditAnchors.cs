using System.Text.Json;
using BL.Audit;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Infrastructure
{
    /// <summary>
    /// Anchors in a file, one line of JSON each, only ever added to (Audit:AnchorFile). It holds ids,
    /// numbers and hashes, no content. In production the file belongs on storage that does not allow
    /// changes or deletion, managed by someone else than the database.
    /// </summary>
    public sealed class FileAuditAnchorStore(string path) : IAuditAnchorStore
    {
        private readonly SemaphoreSlim _one = new(1, 1);

        public async Task AddAsync(AuditAnchor anchor, CancellationToken ct = default)
        {
            await _one.WaitAsync(ct);
            try
            {
                if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
                await using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                await file.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(anchor), ct);
                file.WriteByte((byte)'\n');
                await file.FlushAsync(ct);
            }
            finally
            {
                _one.Release();
            }
        }

        public async Task<AuditAnchor?> LatestAsync(Guid tenantId, CancellationToken ct = default) => (await AllAsync(tenantId, ct)).LastOrDefault();

        public async Task<IReadOnlyList<AuditAnchor>> AllAsync(Guid tenantId, CancellationToken ct = default)
        {
            await _one.WaitAsync(ct);
            try
            {
                if (!File.Exists(path)) return [];
                var found = new List<AuditAnchor>();
                await foreach (var line in File.ReadLinesAsync(path, ct))
                    if (line.Length > 0 && JsonSerializer.Deserialize<AuditAnchor>(line) is { } anchor && anchor.TenantId == tenantId)
                        found.Add(anchor);
                return found;
            }
            finally
            {
                _one.Release();
            }
        }
    }

    /// <summary>
    /// Once a day: checks every firm's audit log and writes down how far it has come. A log that does not
    /// add up is logged as critical and gets no new anchor, so the last good one stays the reference.
    /// Settings: Audit:FirstRunDelay (default 10 minutes after start), Audit:Interval (default 24 hours).
    /// </summary>
    public sealed class AuditAnchorWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<AuditAnchorWorker> log) : BackgroundService
    {
        public const string Actor = "system:audit";

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(config.GetValue("Audit:FirstRunDelay", TimeSpan.FromMinutes(10)), stoppingToken);
                using var timer = new PeriodicTimer(config.GetValue("Audit:Interval", TimeSpan.FromHours(24)));
                do
                {
                    try
                    {
                        await RunOnceAsync(stoppingToken);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        log.LogError(e, "The audit log check did not run"); // tomorrow again
                    }
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // shutting down
            }
        }

        /// <summary>Every firm, also one that stopped: its log must stay as it is.</summary>
        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            List<Guid> firms;
            using (var scope = scopes.CreateScope())
                firms = await scope.ServiceProvider.GetRequiredService<MaentlDbContext>().Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(cancellationToken);

            foreach (var firm in firms)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(firm, null, Actor);
                    var result = await scope.ServiceProvider.GetRequiredService<IAuditChainService>().VerifyAndAnchorAsync(cancellationToken);
                    if (result.Valid)
                        log.LogInformation("Audit log of firm {FirmId} is sound: {Events} events", firm, result.Events);
                    else
                        log.LogCritical("AUDIT LOG OF FIRM {FirmId} WAS CHANGED: the first event that does not fit is number {Seq}", firm, result.FirstBroken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.LogError(e, "Audit log check failed for firm {FirmId}", firm);
                }
            }
        }
    }
}
