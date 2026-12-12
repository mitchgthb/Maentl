using BL.Work;
using DTO;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Privacy
{
    public interface ICapturePauseService
    {
        /// <summary>The signed-in user's pause that runs now.</summary>
        Task<CapturePauseResponse> GetAsync();

        /// <summary>Pauses from now, for some minutes or until resumed. Replaces a pause that runs.</summary>
        Task<CapturePauseResponse> PauseAsync(int? minutes);

        Task<CapturePauseResponse> ResumeAsync();
    }

    /// <summary>
    /// "Do not record me now", for all devices of one person. Devices read it once a minute and stop;
    /// whatever they send from within a pause is not stored, also when it arrives days later. The
    /// rows are personal: nobody in the firm can see that someone paused.
    /// </summary>
    public sealed class CapturePauseService(MaentlDbContext db, ITenantProvider tenant) : ICapturePauseService
    {
        public async Task<CapturePauseResponse> GetAsync()
        {
            var running = await Running(DateTime.UtcNow).AsNoTracking().OrderBy(p => p.StartedAt).FirstOrDefaultAsync();
            return new CapturePauseResponse(running is not null, running?.EndsAt);
        }

        public Task<CapturePauseResponse> PauseAsync(int? minutes) => ChangeAsync(now =>
        {
            var pause = new CapturePause { UserId = CurrentUser.Id(tenant), StartedAt = now, EndsAt = minutes is { } m ? now.AddMinutes(m) : null };
            db.CapturePauses.Add(pause);
            return new CapturePauseResponse(true, pause.EndsAt);
        });

        public Task<CapturePauseResponse> ResumeAsync() => ChangeAsync(_ => new CapturePauseResponse(false, null));

        private IQueryable<CapturePause> Running(DateTime now)
        {
            var me = CurrentUser.Id(tenant);
            return db.CapturePauses.Where(p => p.UserId == me && p.StartedAt <= now && (p.EndsAt == null || p.EndsAt > now));
        }

        /// <summary>Ends what runs and does the rest in one transaction, one change per person at a time.</summary>
        private Task<CapturePauseResponse> ChangeAsync(Func<DateTime, CapturePauseResponse> then) =>
            db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"pause:" + CurrentUser.Id(tenant)}, 0))");
                var now = DateTime.UtcNow;
                await Running(now).ExecuteUpdateAsync(s => s.SetProperty(p => p.EndsAt, now));
                var result = then(now);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return result;
            });
    }

    /// <summary>Which parts of a captured stretch fall outside someone's pauses.</summary>
    public static class PausedTime
    {
        public static List<(DateTime Start, DateTime? End)> Outside(DateTime start, DateTime? end, IEnumerable<CapturePause> pauses)
        {
            var ordered = pauses.OrderBy(p => p.StartedAt).ToList();
            // No length: it is in a pause or it is not.
            if (end is not { } last || last == start)
                return ordered.Any(p => p.StartedAt <= start && (p.EndsAt is null || start < p.EndsAt)) ? [] : [(start, end)];

            var parts = new List<(DateTime, DateTime?)>();
            var from = start;
            foreach (var pause in ordered)
            {
                if (pause.StartedAt >= last) break;
                if (pause.EndsAt <= from) continue;
                if (pause.StartedAt > from) parts.Add((from, pause.StartedAt));
                if (pause.EndsAt is not { } resumed) return parts;
                from = resumed;
            }
            if (from < last) parts.Add((from, last));
            return parts;
        }
    }
}
