using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Suggestions
{
    public interface IPilotReportService
    {
        /// <summary>The weeks that were counted for the signed-in user's firm.</summary>
        Task<PilotReportResponse> GetAsync();

        /// <summary>Counts the weeks of the current firm that are due and were not counted yet. Returns how many.</summary>
        Task<int> CountAsync(DateTime now);
    }

    /// <summary>
    /// The pilot report. Suggestions open only for their owner, also for this job: like retention it
    /// works as each person in turn, keeps the counts in memory, and stores only the firm's totals.
    /// </summary>
    public sealed class PilotReportService(MaentlDbContext db, ITenantProvider tenant, ITenantOverride runAs) : IPilotReportService
    {
        public const string Actor = "system:pilot-report";

        private Guid Firm => tenant.TenantId ?? throw new InvalidOperationException("No tenant.");

        public async Task<PilotReportResponse> GetAsync()
        {
            var firm = Firm;
            if (await db.Tenants.Where(t => t.Id == firm).Select(t => t.PilotReportFrom).SingleAsync() is not { } from)
                return new PilotReportResponse(null, null, PilotReportLimits.MinPeople, []);

            var rows = await db.ReportWeeks.AsNoTracking().Where(w => w.Monday >= from).ToListAsync();
            var weeks = rows.GroupBy(w => w.Monday).OrderByDescending(g => g.Key)
                .Select(g => new PilotWeek(g.Key,
                    g.Where(w => w.Source == ReportSource.Total && w.People > 0).Select(ToCounts).FirstOrDefault(),
                    g.Where(w => w.Source != ReportSource.Total).OrderBy(w => w.Source).Select(ToCounts).ToList()))
                .ToList();
            var next = weeks.Count > 0 ? weeks[0].Monday.AddDays(7) : PilotReport.FirstMonday(from);
            return new PilotReportResponse(from, next.AddDays(PilotReport.DaysUntilCounted), PilotReportLimits.MinPeople, weeks);
        }

        public async Task<int> CountAsync(DateTime now)
        {
            var firm = Firm;
            var settings = await db.Tenants.AsNoTracking().Where(t => t.Id == firm)
                .Select(t => new { t.PilotReportFrom, t.ActivityRetentionDays }).SingleAsync();
            if (settings.PilotReportFrom is not { } from)
            {
                // Normally nothing: only a week that was being counted at the moment someone switched the report off.
                await db.ReportWeeks.ExecuteDeleteAsync();
                return 0;
            }

            var today = FirmClock.LocalDate(now);
            // Older weeks have lost part of their suggestions: no number is better than a wrong one.
            var oldest = today.AddDays(1 - settings.ActivityRetentionDays);
            var done = (await db.ReportWeeks.AsNoTracking().Select(w => w.Monday).Distinct().ToListAsync()).ToHashSet();
            var count = 0;
            for (var monday = PilotReport.FirstMonday(from); monday.AddDays(PilotReport.DaysUntilCounted) <= today; monday = monday.AddDays(7))
            {
                if (monday < oldest || done.Contains(monday)) continue;
                var people = await ReadAsync(firm, monday);
                db.ChangeTracker.Clear();
                db.ReportWeeks.AddRange(PilotReport.Count(firm, monday, people));
                await db.SaveChangesAsync(); // one transaction: the whole week or nothing
                db.ChangeTracker.Clear();
                count++;
            }
            return count;
        }

        private async Task<List<IReadOnlyList<CountedSuggestion>>> ReadAsync(Guid firm, DateOnly monday)
        {
            var (start, end) = (FirmClock.Day(monday).From, FirmClock.Day(monday.AddDays(6)).To);
            var users = await db.Users.AsNoTracking().Where(u => u.TenantId == firm).Select(u => u.Id).ToListAsync();
            var result = new List<IReadOnlyList<CountedSuggestion>>();
            try
            {
                foreach (var user in users)
                {
                    runAs.ActAs(firm, user, Actor);
                    result.Add(await ReadPersonAsync(user, start, end));
                }
            }
            finally
            {
                runAs.ActAs(firm, null, Actor);
            }
            return result;
        }

        /// <summary>No titles, reasons or names are read: only what is needed to count.</summary>
        private async Task<IReadOnlyList<CountedSuggestion>> ReadPersonAsync(Guid user, DateTime start, DateTime end)
        {
            var suggestions = await db.Suggestions.AsNoTracking().Where(s => s.UserId == user && s.StartedAt >= start && s.StartedAt < end)
                .Select(s => new { s.Id, s.StartedAt, s.EndedAt, s.Minutes, s.ClientId, s.DossierId, s.Status, s.EditedByUser, s.ActivityEventIds }).ToListAsync();
            if (suggestions.Count == 0) return [];

            var ids = suggestions.Select(s => s.Id).ToList();
            var booked = await db.TimeEntries.AsNoTracking().Where(t => t.UserId == user && t.SuggestionId != null && ids.Contains(t.SuggestionId.Value))
                .Select(t => new { Id = t.SuggestionId!.Value, ClientId = t.Dossier == null ? (Guid?)null : t.Dossier.ClientId, t.DossierId, t.ActualMinutes })
                .ToDictionaryAsync(t => t.Id);
            var activityIds = suggestions.SelectMany(s => s.ActivityEventIds).Distinct().ToList();
            var activities = await db.ActivityEvents.AsNoTracking().Where(a => a.UserId == user && activityIds.Contains(a.Id))
                .Select(a => new ActivityEvent { Id = a.Id, Source = a.Source, StartedAt = a.StartedAt, EndedAt = a.EndedAt }).ToDictionaryAsync(a => a.Id);

            return suggestions.Select(s =>
            {
                var entry = booked.GetValueOrDefault(s.Id);
                return new CountedSuggestion(
                    FirmClock.LocalDate(s.StartedAt),
                    PilotReport.SourceOf(s.ActivityEventIds.Where(activities.ContainsKey).Select(i => activities[i])
                        .Select(a => (a.Source, SuggestionService.Overlap(a, s.StartedAt, s.EndedAt)))),
                    Accuracy.Outcome(s.Status, s.EditedByUser, (s.ClientId, s.DossierId, s.Minutes),
                        entry is null ? null : (entry.ClientId, entry.DossierId, entry.ActualMinutes)),
                    s.Minutes, entry?.ActualMinutes);
            }).ToList();
        }

        private static PilotCounts ToCounts(ReportWeek w) => new(
            w.Source, w.People, w.Unchanged, w.TimeChanged, w.DossierMissing, w.DossierChanged, w.ClientMissing, w.ClientChanged, w.Split, w.NotWork,
            w.SuggestedMinutes, w.BookedMinutes, w.CorrectedMinutes, w.NoClientMinutes, w.Open, w.Days, w.DaysFinished);
    }
}
