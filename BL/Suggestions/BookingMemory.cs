using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace BL.Suggestions
{
    /// <summary>One change to a user's inbox at a time: a rebuild, a booking and a correction must not cross.</summary>
    public static class InboxLock
    {
        /// <summary>One transaction, retried as a whole on a dropped connection.</summary>
        public static Task<T> InUserLockAsync<T>(this MaentlDbContext db, Guid userId, Func<Task<T>> work)
        {
            var strategy = db.Database.CreateExecutionStrategy();
            return strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"suggestions:" + userId}, 0))");
                var result = await work();
                await transaction.CommitAsync();
                return result;
            });
        }
    }

    /// <summary>
    /// What bookings teach the inbox: "work with this title or address was for this client", as hashes
    /// (see LearningKeys). The last word counts: a draft moved to another client takes its lesson along,
    /// and a deleted draft takes it back. Nothing is saved here; the caller saves it with the time entry,
    /// inside the user's inbox lock.
    /// </summary>
    public static class BookingMemory
    {
        /// <summary>Learn from a booking only what the user spent real time on, not a window passed on the way.</summary>
        public static readonly TimeSpan LearnFrom = TimeSpan.FromMinutes(2);

        /// <summary>The booking made from this suggestion went from one client to another; null is no client.</summary>
        public static async Task MoveAsync(MaentlDbContext db, Suggestion suggestion, Guid? from, Guid? to)
        {
            if (from == to) return;
            // Empty once the captured activity was deleted: then there is nothing left to tell which keys these were.
            var keys = await KeysAsync(db, suggestion);
            if (keys.Count == 0) return;

            var known = await db.AttributionMemories
                .Where(m => m.UserId == suggestion.UserId && (m.ClientId == from || m.ClientId == to) && keys.Contains(m.KeyHash)).ToListAsync();
            foreach (var memory in known.Where(m => m.ClientId == from))
                if (--memory.Count <= 0) db.AttributionMemories.Remove(memory);

            if (to is not { } clientId) return;
            var now = DateTime.UtcNow;
            var taught = known.Where(m => m.ClientId == clientId).ToDictionary(m => m.KeyHash);
            foreach (var key in keys)
            {
                if (taught.TryGetValue(key, out var memory)) { memory.Count++; memory.LastSeenAt = now; }
                else db.AttributionMemories.Add(new AttributionMemory { UserId = suggestion.UserId, KeyHash = key, ClientId = clientId, Count = 1, LastSeenAt = now });
            }
        }

        private static async Task<List<string>> KeysAsync(MaentlDbContext db, Suggestion suggestion)
        {
            var activities = await db.ActivityEvents.AsNoTracking()
                .Where(a => a.UserId == suggestion.UserId && suggestion.ActivityEventIds.Contains(a.Id)).ToListAsync();
            // For a sent message its subject counts, not the Outlook window it was written in.
            if (activities.Any(a => a.Source == ActivitySource.Mail)) activities.RemoveAll(a => a.Source != ActivitySource.Mail);
            return activities
                .Where(a => SuggestionService.Overlap(a, suggestion.StartedAt, suggestion.EndedAt) >= LearnFrom.TotalMinutes)
                .SelectMany(LearningKeys.For).Distinct().ToList();
        }
    }
}
