using System.Text.Json;
using BL.Access;
using BL.Suggestions;
using BL.Work;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Privacy
{
    public interface IMyDataService
    {
        /// <summary>What Midiora keeps about the signed-in user, for how long, and who sees their confirmed time.</summary>
        Task<MyDataResponse> GetAsync();

        /// <summary>What others did with the signed-in user's time: approved, returned and exported, per person and day.</summary>
        Task<IReadOnlyList<TimeDecisionResponse>> ListDecisionsAsync(DateOnly from, DateOnly to);
    }

    /// <summary>The employee's own view of their data. Everything here is about the signed-in user and nobody else.</summary>
    public sealed class MyDataService(
        MaentlDbContext db, ITenantProvider tenant, IAccessService access, ITimeScopeService scopes, ICapturePauseService pauses) : IMyDataService
    {
        public async Task<MyDataResponse> GetAsync()
        {
            var me = CurrentUser.Id(tenant);
            var days = await db.Tenants.Where(t => t.Id == tenant.TenantId).Select(t => t.ActivityRetentionDays).SingleAsync();
            var approves = await access.CanAsync(Permission.TimeApprove); // a lead without it leads nobody
            var teams = await db.Teams.AsNoTracking().OrderBy(t => t.Name)
                .SelectMany(t => t.Members.Where(m => m.UserId == me).Select(m => new MyTeam(t.Name, m.IsLead && approves))).ToListAsync();
            // Who only configures the firm has no activity, no time, and nobody looking at it.
            if (!await access.CanAsync(Permission.OwnWork)) return new MyDataResponse(days, new CapturePauseResponse(false, null), 0, null, 0, [], teams);

            var mine = db.ActivityEvents.Where(a => a.UserId == me);
            var viewers = await scopes.GetViewersAsync();
            var ids = viewers.Keys.ToList();
            var names = await db.Users.AsNoTracking().Where(u => u.TenantId == tenant.TenantId && ids.Contains(u.Id))
                .OrderBy(u => u.DisplayName).Select(u => new { u.Id, u.DisplayName }).ToListAsync();
            return new MyDataResponse(days, await pauses.GetAsync(),
                await mine.CountAsync(), await mine.MinAsync(a => (DateTime?)a.StartedAt),
                await db.AttributionMemories.CountAsync(m => m.UserId == me),
                names.Select(n => new TimeViewer(n.DisplayName, viewers[n.Id])).ToList(), teams);
        }

        private sealed record Decision(DateTime At, Guid? By, TimeEntryStatus What, int Entries);

        public async Task<IReadOnlyList<TimeDecisionResponse>> ListDecisionsAsync(DateOnly from, DateOnly to)
        {
            DateRange.Check(from, to);
            var me = CurrentUser.Id(tenant);
            var (start, _) = FirmClock.Day(from);
            var (_, end) = FirmClock.Day(to);

            // The audit log has each decision, also one that was undone later (returned, then approved).
            var myEntries = db.TimeEntries.Where(t => t.UserId == me).Select(t => t.Id.ToString());
            var changes = await db.AuditEvents.AsNoTracking()
                .Where(a => a.EntityType == nameof(TimeEntry) && a.Action == "Updated" && a.At >= start && a.At < end
                            && a.ActorUserId != null && a.ActorUserId != me && myEntries.Contains(a.EntityId))
                .Select(a => new { a.At, a.ActorUserId, a.After }).ToListAsync();
            var decisions = changes
                .Select(c => new { c.At, c.ActorUserId, Status = NewStatus(c.After) })
                .Where(c => c.Status is TimeEntryStatus.Approved or TimeEntryStatus.Returned)
                .Select(c => new Decision(c.At, c.ActorUserId, c.Status!.Value, 1))
                .Concat(await ExportsAsync(me, start, end)).ToList();

            var names = await db.Users.AsNoTracking().Where(u => u.TenantId == tenant.TenantId).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            return decisions
                .GroupBy(d => (Day: FirmClock.LocalDate(d.At), d.By, d.What))
                .Select(g => new TimeDecisionResponse(g.Key.Day, names.GetValueOrDefault(g.Key.By ?? Guid.Empty) ?? "—", g.Key.What, g.Sum(d => d.Entries)))
                .OrderByDescending(d => d.Day).ThenBy(d => d.By).ThenBy(d => d.What).ToList();
        }

        private static TimeEntryStatus? NewStatus(string? after)
        {
            if (after is null) return null;
            using var json = JsonDocument.Parse(after);
            return json.RootElement.TryGetProperty(nameof(TimeEntry.Status), out var status) && status.TryGetInt32(out var value) ? (TimeEntryStatus)value : null;
        }

        /// <summary>An export is one event for the whole file. Counts how many of the user's entries were in it, also in a repeated one.</summary>
        private async Task<List<Decision>> ExportsAsync(Guid me, DateTime start, DateTime end)
        {
            var files = (await db.AuditEvents.AsNoTracking()
                    .Where(a => a.EntityType == TimeExportService.AuditType && a.At >= start && a.At < end && a.ActorUserId != me)
                    .Select(a => new { a.EntityId, a.At, a.ActorUserId, a.After }).ToListAsync())
                .Select(a => new { a.EntityId, a.At, a.ActorUserId, Details = JsonSerializer.Deserialize<TimeExportService.Details>(a.After!)! }).ToList();
            if (files.Count == 0) return [];

            DateOnly first = files.Min(f => f.Details.From), last = files.Max(f => f.Details.To);
            var entries = await db.TimeEntries.AsNoTracking()
                .Where(t => t.UserId == me && t.ExportId != null && t.WorkDate >= first && t.WorkDate <= last)
                .Select(t => new { t.WorkDate, Export = t.ExportId!.Value.ToString() }).ToListAsync();
            var exportIds = entries.Select(e => e.Export).Distinct().ToList();
            var exportedAt = await db.AuditEvents.AsNoTracking()
                .Where(a => a.EntityType == TimeExportService.AuditType && exportIds.Contains(a.EntityId))
                .ToDictionaryAsync(a => a.EntityId, a => a.At);

            return files
                .Select(f => new Decision(f.At, f.ActorUserId, TimeEntryStatus.Exported, entries.Count(e => e.Export == f.EntityId
                    || (f.Details.IncludeExported && e.WorkDate >= f.Details.From && e.WorkDate <= f.Details.To
                        && exportedAt.TryGetValue(e.Export, out var at) && at <= f.At))))
                .Where(d => d.Entries > 0).ToList();
        }
    }
}
