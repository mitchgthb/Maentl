using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace BL
{
    /// <summary>
    /// For work that first looks and then changes, and must not cross with the same work in another
    /// request (on any server): whoever comes second waits, and then looks at what the first one saved.
    /// </summary>
    public static class NamedLock
    {
        /// <summary>
        /// One transaction, retried as a whole on a dropped connection. The work must therefore read what
        /// it needs itself, and do nothing outside the database: that belongs after this call.
        /// </summary>
        public static Task<T> InLockAsync<T>(this MaentlDbContext db, string name, Func<Task<T>> work)
        {
            var strategy = db.Database.CreateExecutionStrategy();
            return strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))");
                var result = await work();
                await transaction.CommitAsync();
                return result;
            });
        }
    }
}
