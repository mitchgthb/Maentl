using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Commands
{
    /// <summary>
    /// <c>dotnet Maentl.WebApi.dll migrate</c>: brings the database up to date, before a new version of the web server starts.
    /// It connects as the owner of the database (ConnectionStrings:MigrationConnection). Give that setting to this command
    /// only: the web server works without it, as a role that cannot change the database.
    /// </summary>
    public static class MigrateCommand
    {
        public static bool Is(string[] args) => args is ["migrate"];

        /// <summary>Gives the exit code: 0 done, 1 refused.</summary>
        public static async Task<int> RunAsync(IConfiguration config, bool local, TextWriter output)
        {
            const string setting = "ConnectionStrings:MigrationConnection";
            var connection = config.GetConnectionString("MigrationConnection");
            if (string.IsNullOrWhiteSpace(connection))
            {
                await output.WriteLineAsync($"{setting} (the owner of the database) is not set. Nothing was changed.");
                return 1;
            }
            if (!local) connection = DatabaseTls.Require(connection, setting);

            await using var db = new MaentlDbContext(new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(connection).Options);
            var waiting = (await db.Database.GetPendingMigrationsAsync()).Count();
            await db.Database.MigrateAsync();
            await output.WriteLineAsync($"The database is up to date ({waiting} changes made).");
            return 0;
        }
    }
}
