using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Data
{
    /// <summary>
    /// Development only: applies migrations with the owner connection and creates two demo
    /// firms with a service catalogue, clients and dossiers, so tenant isolation and the
    /// screens can be tried by hand. Demo users are created only when Seed:DemoPassword is
    /// configured (user-secrets or .env), never with a password in code.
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
                    await owner.SaveChangesAsync();
                }

                // Per firm, so an existing dev database gets the catalogue after a schema change too.
                var seeded = await owner.ServiceTypes.IgnoreQueryFilters().Select(s => s.TenantId).Distinct().ToListAsync();
                var firms = await owner.Tenants.Select(t => t.Id).ToListAsync();
                if (firms.Contains(FirmA) && !seeded.Contains(FirmA))
                    SeedFirm(owner, FirmA,
                    [
                        ("1001", "Jansen Installatietechniek BV", "12345678", "jansen-installatie.nl"),
                        ("1002", "Bakkerij De Vries VOF", "23456789", "bakkerijdevries.nl"),
                        ("1003", "P. de Boer (particulier)", null, null),
                    ]);
                if (firms.Contains(FirmB) && !seeded.Contains(FirmB))
                    SeedFirm(owner, FirmB,
                    [
                        ("B-200", "Bakker Holding BV", "34567890", "bakkerholding.nl"),
                        ("B-201", "Visser Transport BV", "45678901", "vissertransport.nl"),
                    ]);

                // Internal categories for non-client time, added to firms that have none yet.
                var withInternal = await owner.ServiceTypes.IgnoreQueryFilters().Where(s => s.IsInternal).Select(s => s.TenantId).Distinct().ToListAsync();
                foreach (var firm in new[] { FirmA, FirmB }.Where(f => firms.Contains(f) && !withInternal.Contains(f)))
                    SeedInternalCategories(owner, firm);
                await owner.SaveChangesAsync();
            }

            using var scope = app.Services.CreateScope();
            await Maentl.Auth.OpenIddictSetup.RegisterClientsAsync(scope.ServiceProvider, app.Configuration);

            await EncryptOldAuthenticatorSecretsAsync(scope.ServiceProvider);

            var password = app.Configuration["Seed:DemoPassword"];
            if (string.IsNullOrWhiteSpace(password))
            {
                app.Logger.LogInformation("Seed:DemoPassword not set; demo users not created.");
                return;
            }

            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            (string Email, string Name, UserRole[] Roles, Guid Tenant)[] demo =
            [
                ("alice@firm-a.example", "Alice (Firm A)", [UserRole.Consultant], FirmA),
                ("bob@firm-a.example", "Bob (Firm A)", [UserRole.Manager], FirmA),
                ("sam@firm-a.example", "Sam (Firm A)", [UserRole.Assistant], FirmA),
                ("paula@firm-a.example", "Paula (Firm A)", [UserRole.Partner], FirmA),
                ("adam@firm-a.example", "Adam (Firm A)", [UserRole.Admin], FirmA),
                ("petra@firm-a.example", "Petra (Firm A)", [UserRole.Partner, UserRole.Admin], FirmA),
                ("carol@firm-b.example", "Carol (Firm B)", [UserRole.Admin], FirmB),
            ];
            foreach (var (email, name, roles, tenant) in demo)
            {
                if (await users.FindByEmailAsync(email) is not null) continue;
                var result = await users.CreateAsync(
                    new AppUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = name, Roles = [.. roles], TenantId = tenant },
                    password);
                if (!result.Succeeded)
                    throw new InvalidOperationException($"Seeding {email} failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }

            // Bob leads Alice. Sam is in no team on purpose: their time goes to the partners.
            await using var teams = new MaentlDbContext(ownerOptions);
            if (!await teams.Teams.IgnoreQueryFilters().AnyAsync(t => t.TenantId == FirmA))
            {
                var ids = await teams.Users.Where(u => u.TenantId == FirmA).ToDictionaryAsync(u => u.Email!, u => u.Id);
                teams.Teams.Add(new Team
                {
                    TenantId = FirmA, Name = "Tax A", CreatedBy = "seed",
                    Members =
                    [
                        new TeamMember { TenantId = FirmA, UserId = ids["bob@firm-a.example"], IsLead = true, CreatedBy = "seed" },
                        new TeamMember { TenantId = FirmA, UserId = ids["alice@firm-a.example"], CreatedBy = "seed" },
                    ],
                });
                await teams.SaveChangesAsync();
            }
        }

        // Databases from before these were encrypted (27 December 2026) exist only on developers' machines.
        // The store itself never accepts a readable one.
        private static async Task EncryptOldAuthenticatorSecretsAsync(IServiceProvider services)
        {
            const string encrypted = "CfDJ8"; // how everything ASP.NET Core Data Protection makes begins
            var db = services.GetRequiredService<MaentlDbContext>();
            var old = await db.UserTokens.AsNoTracking().Where(t => t.Name == "AuthenticatorKey" && t.Value != null && !t.Value.StartsWith(encrypted)).ToListAsync();
            var store = (IUserAuthenticatorKeyStore<AppUser>)services.GetRequiredService<IUserStore<AppUser>>();
            foreach (var secret in old)
            {
                if (await db.Users.FindAsync(secret.UserId) is not { } user) continue;
                await store.SetAuthenticatorKeyAsync(user, secret.Value!, CancellationToken.None);
            }
            await db.SaveChangesAsync();
        }

        // Non-client time the firm wants to see in its reports. Never billed, never on a dossier.
        private static void SeedInternalCategories(MaentlDbContext db, Guid tenant)
        {
            foreach (var name in new[] { "Opleiding", "Kantoorwerk", "Acquisitie", "Management", "Overig intern" })
                db.ServiceTypes.Add(new ServiceType
                {
                    TenantId = tenant, Name = name, IsInternal = true, CreatedBy = "seed",
                    Prices = [new ServicePrice { TenantId = tenant, StandardMinutes = 60, CreatedBy = "seed" }],
                });
        }

        // A typical Dutch tax firm catalogue: standard time and fee per recurring task.
        private static void SeedFirm(MaentlDbContext db, Guid tenant, (string Number, string Name, string? Kvk, string? Domain)[] clients)
        {
            ServiceType Service(string name, int minutes, ChargeBasis basis, decimal? rate, decimal? fee, bool once = false) => new()
            {
                TenantId = tenant, Name = name, ChargeBasis = basis, FeeOncePerDossier = once, CreatedBy = "seed",
                Prices = [new ServicePrice { TenantId = tenant, StandardMinutes = minutes, HourlyRate = rate, FixedFee = fee, CreatedBy = "seed" }],
            };

            var ib = Service("IB-aangifte", 120, ChargeBasis.Standard, 125, 275, once: true);
            var vaVa = Service("Voorlopige aanslag", 30, ChargeBasis.Standard, 125, null, once: true); // 30 min × €125 = €62.50
            var btw = Service("Btw-aangifte (kwartaal)", 60, ChargeBasis.Standard, 125, 150);
            var jaarrekening = Service("Jaarrekening", 600, ChargeBasis.Hourly, 125, null);
            var vpb = Service("Vpb-aangifte", 240, ChargeBasis.Standard, 125, 650, once: true);
            var advies = Service("Adviesgesprek", 60, ChargeBasis.Hourly, 140, null);
            var mail = Service("Cliëntmail", 2, ChargeBasis.AtLeastStandard, 125, 5);
            var overleg = Service("Bespreking", 30, ChargeBasis.StandardPlusExtra, 125, 75);
            db.ServiceTypes.AddRange(ib, vaVa, btw, jaarrekening, vpb, advies, mail, overleg);

            foreach (var (number, name, kvk, domain) in clients)
            {
                var client = new Client
                {
                    TenantId = tenant, ClientNumber = number, Name = name, KvkNumber = kvk, CreatedBy = "seed",
                    EmailDomains = domain is null ? [] : [domain],
                };
                db.Clients.Add(client);

                var business = kvk is not null;
                db.Dossiers.AddRange(
                    new Dossier
                    {
                        TenantId = tenant, Client = client, ServiceType = business ? jaarrekening : ib, TaxYear = 2025,
                        Deadline = new DateOnly(2026, business ? 12 : 5, business ? 31 : 1),
                        ChargeBasis = business ? ChargeBasis.Hourly : ChargeBasis.Standard,
                        Status = DossierStatus.InProgress, CreatedBy = "seed",
                    },
                    new Dossier
                    {
                        TenantId = tenant, Client = client, ServiceType = business ? btw : vaVa, TaxYear = 2026,
                        Deadline = new DateOnly(2027, 1, 31), ChargeBasis = ChargeBasis.Standard,
                        Status = DossierStatus.WaitingForDocuments, CreatedBy = "seed",
                    });
            }
        }
    }
}
