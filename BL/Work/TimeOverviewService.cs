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
    public interface ITimeOverviewService
    {
        /// <summary>The week around a day, for the people in the caller's scope: totals per person per day.</summary>
        Task<TeamWeekResponse> GetWeekAsync(DateOnly day);

        /// <summary>Totals per team over a period, for partners.</summary>
        Task<FirmOverviewResponse> GetFirmAsync(DateOnly from, DateOnly to);

        /// <summary>What waits for the signed-in user, for the numbers in the menu.</summary>
        Task<TimeTodoResponse> GetTodoAsync();
    }

    /// <summary>
    /// Totals of confirmed time. Drafts, returned entries and captured activity are never counted or
    /// mentioned: a day without confirmed time looks the same whatever the person has in their inbox.
    /// </summary>
    public sealed class TimeOverviewService(MaentlDbContext db, ITenantProvider tenant, IAccessService access, ITimeScopeService scopes) : ITimeOverviewService
    {
        private static readonly TimeEntryStatus[] Counted = [TimeEntryStatus.Confirmed, TimeEntryStatus.Approved, TimeEntryStatus.Exported];

        public async Task<TeamWeekResponse> GetWeekAsync(DateOnly day)
        {
            await access.RequireAsync(Permission.TimeView);
            var me = CurrentUser.Id(tenant);
            var scope = await scopes.GetAsync();
            var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            var sunday = monday.AddDays(6);

            var visible = scope.Visible.ToList();
            var totals = (await db.TimeEntries.AsNoTracking()
                    .Where(t => Counted.Contains(t.Status) && t.UserId != me && (scope.WholeFirm || visible.Contains(t.UserId))
                                && t.WorkDate >= monday && t.WorkDate <= sunday)
                    .GroupBy(t => new { t.UserId, t.WorkDate })
                    .Select(g => new
                    {
                        g.Key.UserId, g.Key.WorkDate, Minutes = g.Sum(t => t.ActualMinutes),
                        Billable = g.Sum(t => t.IsBillable ? t.ActualMinutes : 0),
                        Waiting = g.Count(t => t.Status == TimeEntryStatus.Confirmed),
                    }).ToListAsync())
                .ToLookup(t => t.UserId);

            // A lead sees only the teams they lead, not which others their people are in.
            var teams = await db.Teams.AsNoTracking()
                .Where(t => scope.WholeFirm || t.Members.Any(m => m.UserId == me && m.IsLead))
                .OrderBy(t => t.Name)
                .Select(t => new { t.Id, t.Name, Members = t.Members.Select(m => m.UserId).ToList() }).ToListAsync();

            var today = FirmClock.Today;
            var people = (await db.Users.AsNoTracking()
                    .Where(u => u.TenantId == tenant.TenantId && u.Id != me && (scope.WholeFirm || visible.Contains(u.Id)))
                    .OrderBy(u => u.DisplayName).Select(u => new { u.Id, u.DisplayName, u.IsActive, u.Roles }).ToListAsync())
                // Who left, or only configures, is listed only with time in this week.
                .Where(u => totals.Contains(u.Id) || (u.IsActive && RolePermissions.For(u.Roles).Contains(Permission.OwnWork)))
                .Select(u =>
                {
                    var days = Enumerable.Range(0, 7).Select(i =>
                    {
                        var date = monday.AddDays(i);
                        var total = totals[u.Id].FirstOrDefault(t => t.WorkDate == date);
                        return new TeamWeekDay(date, total?.Minutes ?? 0, total?.Billable ?? 0, total?.Waiting ?? 0);
                    }).ToList();
                    var empty = days.Take(5).Count(d => d.Minutes == 0 && d.Date < today);
                    return new TeamWeekPerson(u.Id, u.DisplayName, teams.Where(t => t.Members.Contains(u.Id)).Select(t => t.Id).ToList(),
                        days, u.IsActive ? empty : 0, scope.MayApprove(u.Id));
                }).ToList();

            return new TeamWeekResponse(monday, teams.Select(t => new TeamName(t.Id, t.Name)).ToList(), people);
        }

        public async Task<FirmOverviewResponse> GetFirmAsync(DateOnly from, DateOnly to)
        {
            await access.RequireAsync(Permission.TimeView);
            await access.RequireAsync(Permission.FirmTime);

            var totals = (await db.TimeEntries.AsNoTracking()
                    .Where(t => Counted.Contains(t.Status) && t.WorkDate >= from && t.WorkDate <= to)
                    .GroupBy(t => t.UserId)
                    .Select(g => new PersonTotal(g.Key, g.Sum(t => t.ActualMinutes), g.Sum(t => t.IsBillable ? t.ActualMinutes : 0), g.Sum(t => t.ChargedAmount) ?? 0))
                    .ToListAsync())
                .ToDictionary(t => t.UserId);
            // What waits, waits, also from before the period.
            var waiting = (await db.TimeEntries.AsNoTracking()
                    .Where(t => t.Status == TimeEntryStatus.Confirmed)
                    .GroupBy(t => t.UserId).Select(g => new { UserId = g.Key, Count = g.Count(), Oldest = g.Min(t => t.WorkDate) })
                    .ToListAsync())
                .ToDictionary(w => w.UserId);

            OverviewTotals Sum(IReadOnlyCollection<Guid> people)
            {
                var theirs = people.Where(totals.ContainsKey).Select(id => totals[id]).ToList();
                var open = people.Where(waiting.ContainsKey).Select(id => waiting[id]).ToList();
                return new OverviewTotals(theirs.Sum(t => t.Minutes), theirs.Sum(t => t.BillableMinutes), theirs.Sum(t => t.Amount),
                    open.Sum(w => w.Count), open.Count == 0 ? null : open.Min(w => w.Oldest));
            }

            var teams = await db.Teams.AsNoTracking().OrderBy(t => t.Name)
                .Select(t => new { t.Id, t.Name, Members = t.Members.Select(m => m.UserId).ToList() }).ToListAsync();
            var everyone = totals.Keys.Union(waiting.Keys).ToList();
            var inTeams = teams.SelectMany(t => t.Members).ToHashSet();
            return new FirmOverviewResponse(Sum(everyone),
                teams.Select(t => new TeamOverview(t.Id, t.Name, t.Members.Count, Sum(t.Members))).ToList(),
                Sum(everyone.Where(id => !inTeams.Contains(id)).ToList()));
        }

        private sealed record PersonTotal(Guid UserId, int Minutes, int BillableMinutes, decimal Amount);

        public async Task<TimeTodoResponse> GetTodoAsync()
        {
            var me = CurrentUser.Id(tenant);
            var returned = await db.TimeEntries.CountAsync(t => t.UserId == me && t.Status == TimeEntryStatus.Returned);
            var openDays = await OpenDaysAsync(me);
            if (!await access.CanAsync(Permission.TimeApprove)) return new TimeTodoResponse(returned, 0, null, openDays);

            var mine = (await scopes.GetAsync()).Approvable.ToList();
            var waiting = db.TimeEntries.Where(t => t.Status == TimeEntryStatus.Confirmed && mine.Contains(t.UserId));
            return new TimeTodoResponse(returned, await waiting.CountAsync(), await waiting.MinAsync(t => (DateOnly?)t.WorkDate), openDays);
        }

        private async Task<IReadOnlyList<DateOnly>> OpenDaysAsync(Guid me)
        {
            var today = FirmClock.Today;
            var first = today.AddDays(-14);
            // Nobody owes time for the days before they started here: their first entry, draft or not.
            if (await db.TimeEntries.Where(t => t.UserId == me).MinAsync(t => (DateOnly?)t.WorkDate) is not { } started) return [];
            if (started > first) first = started;
            var done = await db.TimeEntries
                .Where(t => t.UserId == me && Counted.Contains(t.Status) && t.WorkDate >= first && t.WorkDate < today)
                .Select(t => t.WorkDate).Distinct().ToListAsync();
            return Enumerable.Range(0, Math.Max(0, today.DayNumber - first.DayNumber)).Select(first.AddDays)
                .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !done.Contains(d)).ToList();
        }
    }
}
