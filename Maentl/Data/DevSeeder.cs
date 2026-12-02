using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Data
{
    /// <summary>
    /// Development only: applies migrations with the owner connection and creates two demo
    /// firms, so tenant isolation can be tried by hand. Demo users are created only when
    /// Seed:DemoPassword is configured (user-secrets or .env), never with a password in code.
    /// </summary>
    public static class DevSeeder
    {
        public static readonly Guid FirmA = Guid.Parse("a0000000-0000-0000-0000-00000000000a");
        public static readonly Guid FirmB = Guid.Parse("b0000000-0000-0000-0000-00000000000b");

        public static async Task RunAsync(WebApplication app)
        {
            var migrationConnection = app.Configuration.GetConnectionString("MigrationConnection");
            if (string.IsNullOrWhiteSpace(migrationConnection))
                throw new InvalidOperationException(
                    "ConnectionStrings:MigrationConnection (database owner) is required in Development to apply migrations.");

            // Owner connection: may run DDL and bypasses row-level security, so TenantId is set explicitly below.
            var ownerOptions = new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(migrationConnection).Options;
            await using (var owner = new MaentlDbContext(ownerOptions))
            {
                await owner.Database.MigrateAsync();

                if (!await owner.Tenants.AnyAsync())
                {
                    owner.Tenants.AddRange(
                        new Tenant { Id = FirmA, Name = "Demo Firm A" },
                        new Tenant { Id = FirmB, Name = "Demo Firm B" });

                    owner.Projects.AddRange(
                        new Project { TenantId = FirmA, Name = "IB-aangifte 2025 Jansen", OwnerEmail = "bob@firm-a.example", Status = ProjectStatus.Active, Deadline = DateTime.UtcNow.AddDays(30), CreatedBy = "seed" },
                        new Project { TenantId = FirmB, Name = "Jaarrekening 2025 Bakker BV", OwnerEmail = "carol@firm-b.example", Status = ProjectStatus.Active, Deadline = DateTime.UtcNow.AddDays(45), CreatedBy = "seed" });

                    owner.CalendarEvents.Add(new CalendarEvent
                    {
                        TenantId = FirmA, Subject = "Kick-off Jansen", Location = "Teams",
                        StartTime = DateTime.UtcNow.AddDays(-1).AddHours(10), EndTime = DateTime.UtcNow.AddDays(-1).AddHours(11),
                        OrganizerEmail = "bob@firm-a.example", AttendeeEmail = "alice@firm-a.example", UserEmail = "alice@firm-a.example",
                        SourceSystem = SourceSystem.Outlook, CreatedBy = "seed",
                    });

                    await owner.SaveChangesAsync();
                }
            }

            using var scope = app.Services.CreateScope();
            await Maentl.Auth.OpenIddictSetup.RegisterClientsAsync(scope.ServiceProvider, app.Configuration);

            var password = app.Configuration["Seed:DemoPassword"];
            if (string.IsNullOrWhiteSpace(password))
            {
                app.Logger.LogInformation("Seed:DemoPassword not set; demo users not created.");
                return;
            }

            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            (string Email, string Name, UserRole Role, Guid Tenant)[] demo =
            [
                ("alice@firm-a.example", "Alice (Firm A)", UserRole.Consultant, FirmA),
                ("bob@firm-a.example", "Bob (Firm A)", UserRole.Manager, FirmA),
                ("carol@firm-b.example", "Carol (Firm B)", UserRole.Admin, FirmB),
            ];
            foreach (var (email, name, role, tenant) in demo)
            {
                if (await users.FindByEmailAsync(email) is not null) continue;
                var result = await users.CreateAsync(
                    new AppUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = name, Role = role, TenantId = tenant },
                    password);
                if (!result.Succeeded)
                    throw new InvalidOperationException($"Seeding {email} failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }
        }
    }
}
