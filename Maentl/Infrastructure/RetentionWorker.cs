using BL.Retention;
using BL.Suggestions;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Infrastructure
{
    /// <summary>
    /// Once a day, counts the pilot report of firms that switched it on, and deletes raw captured activity older than each firm's retention period
    /// (Tenant.ActivityRetentionDays). Each firm runs in its own scope as that firm, so
    /// row-level security applies exactly as for a request. Logs counts only.
    /// Settings: Retention:FirstRunDelay (default 5 minutes after start), Retention:Interval (default 24 hours).
    /// </summary>
    public sealed class RetentionWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<RetentionWorker> log) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var firstRun = config.GetValue("Retention:FirstRunDelay", TimeSpan.FromMinutes(5));
            var interval = config.GetValue("Retention:Interval", TimeSpan.FromHours(24));

            try
            {
                await Task.Delay(firstRun, stoppingToken);
                using var timer = new PeriodicTimer(interval);
                do
                {
                    await RunOnceAsync(stoppingToken);
                }
                while (await timer.WaitForNextTickAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // shutting down
            }
        }

        /// <summary>Every active firm, one after another. A failure in one firm does not stop the others.</summary>
        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            List<Guid> firms;
            using (var scope = scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MaentlDbContext>();
                firms = await db.Tenants.AsNoTracking().Where(t => t.IsActive).Select(t => t.Id).ToListAsync(cancellationToken);
            }

            foreach (var firm in firms)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // First the count, then the deleting it depends on. A failed count is tried again
                // the next day and never holds up the deleting.
                try
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(firm, null, PilotReportService.Actor);
                    await scope.ServiceProvider.GetRequiredService<IPilotReportService>().CountAsync(DateTime.UtcNow);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.LogError(e, "Pilot report failed for firm {FirmId}", firm);
                }

                try
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(firm, null, ActivityRetentionService.Actor);
                    var result = await scope.ServiceProvider.GetRequiredService<IActivityRetentionService>().PurgeAsync(DateTime.UtcNow);
                    if (result.Activities + result.Suggestions + result.SuggestionsUnlinked > 0)
                    {
                        log.LogInformation("Retention for firm {FirmId}: deleted {Activities} activities and {Suggestions} suggestions older than {Cutoff:u}",
                            firm, result.Activities, result.Suggestions, result.Cutoff);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.LogError(e, "Retention failed for firm {FirmId}", firm);
                }
            }
        }
    }
}
