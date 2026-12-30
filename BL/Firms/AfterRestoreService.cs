using System.Text.Json;
using BL.Audit;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BL.Firms
{
    /// <summary>What a restore means for one firm. LostEvents: known to have been in its audit log, and not in the backup.</summary>
    public sealed record RestoredFirm(string Name, bool LogIsSound, long LostEvents, int MicrosoftConnections);

    /// <summary>
    /// Run once after a backup was put back, before the web server starts (Maentl/Commands/FirmCommands.cs). A backup
    /// brings back what people ended after it was made. What gives access or reads someone's data does not come back:
    /// every session, every pairing code, and every connection with Microsoft 365, which people make again themselves.
    /// Each firm sees the restore in its own audit log. Works under the same row-level security as everybody else.
    /// </summary>
    public sealed class AfterRestoreService(IServiceScopeFactory scopes)
    {
        public const string AuditType = "Restore";

        public async Task<IReadOnlyList<RestoredFirm>> RunAsync(CancellationToken ct = default)
        {
            List<(Guid Id, string Name)> firms;
            using (var scope = scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MaentlDbContext>();
                await db.UserSessions.ExecuteDeleteAsync(ct);
                await db.DeviceEnrolmentCodes.ExecuteDeleteAsync(ct);
                firms = [.. (await db.Tenants.AsNoTracking().OrderBy(t => t.Name).Select(t => new { t.Id, t.Name }).ToListAsync(ct)).Select(t => (t.Id, t.Name))];
            }
            var result = new List<RestoredFirm>();
            foreach (var (id, name) in firms) result.Add(await FirmAsync(id, name, ct));
            return result;
        }

        private async Task<RestoredFirm> FirmAsync(Guid firm, string name, CancellationToken ct)
        {
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            services.GetRequiredService<ITenantOverride>().ActAs(firm, null, NewFirmService.Actor);
            var db = services.GetRequiredService<MaentlDbContext>();
            var chain = services.GetRequiredService<IAuditChainService>();

            // First the log as it came out of the backup: what is added now must not hide that something is wrong.
            var lost = await chain.EventsLostByRestoreAsync(ct);

            // A connection is only visible to the person it belongs to, also for this command.
            var connections = 0;
            foreach (var user in await db.Users.Where(u => u.TenantId == firm).Select(u => u.Id).ToListAsync(ct))
            {
                using var own = scopes.CreateScope();
                own.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(firm, user, NewFirmService.Actor);
                var mine = own.ServiceProvider.GetRequiredService<MaentlDbContext>();
                var found = await mine.MicrosoftConnections.ToListAsync(ct);
                if (found.Count == 0) continue;
                mine.MicrosoftConnections.RemoveRange(found);
                await mine.SaveChangesAsync(ct);
                connections += found.Count;
            }

            db.AuditEvents.Add(new AuditEvent
            {
                TenantId = firm, ActorEmail = NewFirmService.Actor, Action = "Created", EntityType = AuditType, EntityId = firm.ToString(),
                After = JsonSerializer.Serialize(new { LogIsSound = lost is not null, LostEvents = lost ?? 0, MicrosoftConnectionsEnded = connections }),
            });
            await db.SaveChangesAsync(ct);
            // From here on the daily check compares with the restored log. The older lines stay in the file.
            if (lost is not null) await chain.AnchorAfterRestoreAsync(ct);
            return new RestoredFirm(name, lost is not null, lost ?? 0, connections);
        }
    }
}
