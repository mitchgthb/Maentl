using Npgsql;

namespace Maentl.Infrastructure
{
    /// <summary>
    /// How many connections with the database the API may have open. The rest of the requests wait for one, which takes
    /// milliseconds. More does not make it faster: the database has a few processors, and a new connection costs it more
    /// than most questions. Npgsql's own limit of 100 is also all that PostgreSQL allows, so a busy moment ended in refused
    /// connections, and trying those again kept it that way.
    /// </summary>
    public static class DatabasePool
    {
        /// <summary>Per API instance. All instances together, and the backup, must stay under max_connections of the database.</summary>
        public const int MaxConnections = 20;

        public static string Limit(string connectionString, int max)
        {
            if (max is < 2 or > 1000) throw new InvalidOperationException("Database:MaxConnections must be between 2 and 1000.");
            return new NpgsqlConnectionStringBuilder(connectionString) 
            {
                MaxPoolSize = max,
                // The database keeps the plan of what is asked often. Making it anew each time took more than the answer.
                MaxAutoPrepare = 200,
            }.ConnectionString;
        }
    }
}
