using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Maentl.SQL.Repository
{
    /// <summary>
    /// Used only by the EF Core tools (dotnet ef migrations ...). Reads the owner connection
    /// string from the environment so no credentials live in the repository. Creating a
    /// migration or checking for model changes does not open a connection, so the
    /// password-less fallback is enough for those commands.
    /// </summary>
    public class MaentlDbContextFactory : IDesignTimeDbContextFactory<MaentlDbContext>
    {
        public MaentlDbContext CreateDbContext(string[] args)
        {
            var connectionString =
                Environment.GetEnvironmentVariable("ConnectionStrings__MigrationConnection")
                ?? "Host=localhost;Port=5432;Database=maentl;Username=maentl";

            var optionsBuilder = new DbContextOptionsBuilder<MaentlDbContext>();
            optionsBuilder.UseNpgsql(DatabaseTls.RequireUnlessThisMachine(connectionString, "ConnectionStrings__MigrationConnection"));

            return new MaentlDbContext(optionsBuilder.Options);
        }
    }
}
