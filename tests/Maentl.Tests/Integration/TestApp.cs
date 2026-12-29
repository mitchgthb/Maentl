using System.Net.Http.Json;
using System.Security.Cryptography;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Maentl.Tests.Integration;

/// <summary>
/// Starts the real API against a fresh, throwaway PostgreSQL database with the real
/// migrations, row-level security and restricted app role.
///
/// Needs MAENTL_TEST_PG: an owner/superuser connection string (CI sets it; locally use the
/// docker compose database, e.g. Host=localhost;Username=maentl;Password=...;Database=postgres).
/// Without it the integration tests are skipped.
/// </summary>
public sealed class TestApp : IAsyncLifetime
{
    public const string Password = "integration-test-password-1";
    private const string AppRolePassword = "integration-test-app-role";

    // Roles are server-wide in PostgreSQL: a unique role per run never touches the
    // developer's maentl_app role on the same server.
    private readonly string _appRole = "maentl_test_app_" + Guid.NewGuid().ToString("N")[..12];

    public static readonly Guid FirmA = Guid.Parse("a1111111-1111-1111-1111-111111111111");
    public static readonly Guid FirmB = Guid.Parse("b2222222-2222-2222-2222-222222222222");

    public const string AliceA = "alice@a.test";      // consultant, firm A, MFA on
    public const string BobA = "bob@a.test";          // manager, firm A, leads the team Alice is in, MFA on
    public const string SamA = "sam@a.test";          // assistant, firm A, MFA on
    public const string PaulaA = "paula@a.test";      // partner, firm A, MFA on
    public const string AdamA = "adam@a.test";        // admin only, firm A, MFA on
    public const string CarolB = "carol@b.test";      // partner and admin, firm B, MFA on
    public const string DaveA = "dave@a.test";        // consultant, firm A, no MFA yet
    public const string LockA = "lock@a.test";        // for the lockout test
    public const string RecoverA = "recover@a.test";  // consultant, firm A, MFA on, for the recovery-code test

    public const string ClientNameA = "Jansen BV (firm A)";
    public const string ClientNameB = "Bakker BV (firm B)";

    private string? _database;
    private string? _ownerAdmin;
    private WebApplicationFactory<Program>? _factory;

    /// <summary>The API's clock: the real time, plus what a test added.</summary>
    public sealed class ShiftedClock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    public ShiftedClock Clock { get; } = new();

    /// <summary>The test server has no real connections: this header says where a request comes from.</summary>
    public const string AddressHeader = "X-Test-Address";

    private sealed class FromAddress : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, go) =>
            {
                if (http.Request.Headers.TryGetValue(AddressHeader, out var address)) http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(address.ToString());
                return go(http);
            });
            next(app);
        };
    }

    public string AnchorFile { get; } = Path.Combine(Path.GetTempPath(), $"midiora-test-anchors-{Guid.NewGuid():N}.jsonl");

    /// <summary>Encrypts the keys in the database, as outside development.</summary>
    public CertificateFile KeyCertificate { get; } = new();

    /// <summary>What answers instead of Microsoft's sign-in.</summary>
    public FakeMicrosoft Microsoft { get; } = new();

    public bool Available { get; private set; }
    public string OwnerConnection { get; private set; } = "";
    public string AppConnection { get; private set; } = "";
    public Guid ClientAId { get; private set; }
    public Guid ClientBId { get; private set; }
    public Guid ServiceTypeAId { get; private set; }
    public Guid InternalCategoryAId { get; private set; }
    public Guid ServiceTypeBId { get; private set; }
    public Guid DossierAId { get; private set; }
    public Guid DossierBId { get; private set; }

    /// <summary>Firm A's fixed-fee service: €275 for a return, whatever the actual minutes.</summary>
    public const decimal FixedFeeA = 275m;

    public WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Not started.");

    public void SkipIfUnavailable() =>
        Assert.SkipUnless(Available, "MAENTL_TEST_PG is not set; integration tests need PostgreSQL.");

    public async ValueTask InitializeAsync()
    {
        _ownerAdmin = Environment.GetEnvironmentVariable("MAENTL_TEST_PG");
        if (string.IsNullOrWhiteSpace(_ownerAdmin)) return;

        _database = "maentl_test_" + Guid.NewGuid().ToString("N")[..12];
        await ExecAsync(_ownerAdmin, $"CREATE DATABASE {_database}");

        var owner = new NpgsqlConnectionStringBuilder(_ownerAdmin) { Database = _database };
        OwnerConnection = owner.ConnectionString;
        AppConnection = new NpgsqlConnectionStringBuilder(_ownerAdmin)
        {
            Database = _database, Username = _appRole, Password = AppRolePassword,
        }.ConnectionString;

        // Same setup as db/init/01-app-role.sh.
        await ExecAsync(OwnerConnection, $"""
            CREATE ROLE {_appRole} LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD '{AppRolePassword}';
            GRANT CONNECT ON DATABASE {_database} TO {_appRole};
            GRANT USAGE ON SCHEMA public TO {_appRole};
            ALTER DEFAULT PRIVILEGES FOR ROLE "{owner.Username}" IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {_appRole};
            ALTER DEFAULT PRIVILEGES FOR ROLE "{owner.Username}" IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO {_appRole};
            """);

        // Migrations and tenant data as the owner (RLS bypassed, TenantId set explicitly).
        await using (var db = new MaentlDbContext(new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(OwnerConnection).Options))
        {
            await db.Database.MigrateAsync();
            db.Tenants.AddRange(new Tenant { Id = FirmA, Name = "Firm A" }, new Tenant { Id = FirmB, Name = "Firm B" });
            await db.SaveChangesAsync();

            static ServicePrice Price(Guid firm, int minutes, decimal? rate, decimal? fee) =>
                new() { TenantId = firm, StandardMinutes = minutes, HourlyRate = rate, FixedFee = fee, CreatedBy = "seed" };
            var serviceA = new ServiceType { TenantId = FirmA, Name = "IB-aangifte", ChargeBasis = ChargeBasis.Standard, CreatedBy = "seed", Prices = [Price(FirmA, 120, 125, FixedFeeA)] };
            var serviceB = new ServiceType { TenantId = FirmB, Name = "IB-aangifte", ChargeBasis = ChargeBasis.Standard, CreatedBy = "seed", Prices = [Price(FirmB, 120, null, 300)] };
            var clientA = new Client { TenantId = FirmA, ClientNumber = "1001", Name = ClientNameA, EmailDomains = ["jansen.test"], CreatedBy = "seed" };
            var clientB = new Client { TenantId = FirmB, ClientNumber = "1001", Name = ClientNameB, EmailDomains = ["bakker.test"], CreatedBy = "seed" };
            var dossierA = new Dossier { TenantId = FirmA, Client = clientA, ServiceType = serviceA, TaxYear = 2025, CreatedBy = "seed" };
            var dossierB = new Dossier { TenantId = FirmB, Client = clientB, ServiceType = serviceB, TaxYear = 2025, CreatedBy = "seed" };
            var trainingA = new ServiceType { TenantId = FirmA, Name = "Opleiding", IsInternal = true, CreatedBy = "seed", Prices = [Price(FirmA, 60, null, null)] };
            db.AddRange(serviceA, serviceB, trainingA, clientA, clientB, dossierA, dossierB);
            await db.SaveChangesAsync();

            ClientAId = clientA.Id;
            ClientBId = clientB.Id;
            ServiceTypeAId = serviceA.Id;
            InternalCategoryAId = trainingA.Id;
            ServiceTypeBId = serviceB.Id;
            DossierAId = dossierA.Id;
            DossierBId = dossierB.Id;
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:DefaultConnection", AppConnection);
            b.UseSetting("RateLimits:AuthPerMinute", "10000");
            b.UseSetting("Audit:AnchorFile", AnchorFile);
            b.UseSetting("DataProtection:Certificate:Path", KeyCertificate.Path);
            b.UseSetting("DataProtection:Certificate:Password", KeyCertificate.Password);
            b.UseSetting("Microsoft365:ClientId", "c1111111-1111-4111-8111-111111111111");
            b.UseSetting("Microsoft365:RedirectUri", "https://localhost/microsoft365");
            b.UseSetting("Microsoft365:Certificate:Path", KeyCertificate.Path);
            b.UseSetting("Microsoft365:Certificate:Password", KeyCertificate.Password);
            b.ConfigureServices(s => s.AddSingleton<TimeProvider>(Clock));
            b.ConfigureServices(s => s.AddTransient<IStartupFilter, FromAddress>());
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<global::Microsoft.Identity.Client.IMsalHttpClientFactory>(new Maentl.Auth.MicrosoftHttp(Microsoft));
                s.AddSingleton(
                    new Maentl.Auth.MicrosoftGraph(global::Microsoft.Extensions.Logging.Abstractions.NullLogger<Maentl.Auth.MicrosoftGraph>.Instance, Microsoft));
                s.AddSingleton(new BL.Microsoft365.MicrosoftReads(Clock, TimeSpan.Zero)); // every look asks again
            });
        });

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        await CreateUserAsync(users, AliceA, UserRole.Consultant, FirmA, mfa: true);
        await CreateUserAsync(users, BobA, UserRole.Manager, FirmA, mfa: true);
        await CreateUserAsync(users, SamA, UserRole.Assistant, FirmA, mfa: true);
        await CreateUserAsync(users, PaulaA, UserRole.Partner, FirmA, mfa: true);
        await CreateUserAsync(users, AdamA, UserRole.Admin, FirmA, mfa: true);
        await CreateUserAsync(users, CarolB, [UserRole.Partner, UserRole.Admin], FirmB, mfa: true);
        await CreateUserAsync(users, DaveA, UserRole.Consultant, FirmA, mfa: false);
        await CreateUserAsync(users, LockA, UserRole.Consultant, FirmA, mfa: false);
        await CreateUserAsync(users, RecoverA, UserRole.Consultant, FirmA, mfa: true);

        await using (var db = new MaentlDbContext(new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(OwnerConnection).Options))
        {
            var ids = await db.Users.ToDictionaryAsync(u => u.Email!, u => u.Id);
            db.Teams.Add(new Team
            {
                TenantId = FirmA, Name = "Team Bob", CreatedBy = "seed",
                Members =
                [
                    new TeamMember { TenantId = FirmA, UserId = ids[BobA], IsLead = true, CreatedBy = "seed" },
                    new TeamMember { TenantId = FirmA, UserId = ids[AliceA], CreatedBy = "seed" },
                ],
            });
            await db.SaveChangesAsync();
        }

        Available = true;
    }

    /// <summary>One more person in firm A with MFA on, for tests that need a bigger firm.</summary>
    public Task<Guid> AddUserAsync(string email, params UserRole[] roles) => AddUserAsync(email, mfa: true, roles);

    public Task<Guid> UserIdAsync(string email) => ScalarAsync<Guid>($"SELECT \"Id\" FROM \"AspNetUsers\" WHERE \"Email\" = '{email}'");

    public async Task<Guid> AddUserAsync(string email, bool mfa, params UserRole[] roles)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        await CreateUserAsync(users, email, [.. roles], FirmA, mfa);
        return (await users.FindByEmailAsync(email))!.Id;
    }

    private static Task CreateUserAsync(UserManager<AppUser> users, string email, UserRole role, Guid tenant, bool mfa) =>
        CreateUserAsync(users, email, [role], tenant, mfa);

    private static async Task CreateUserAsync(UserManager<AppUser> users, string email, List<UserRole> roles, Guid tenant, bool mfa)
    {
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = email, Roles = roles, TenantId = tenant };
        var result = await users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        if (mfa)
        {
            await users.ResetAuthenticatorKeyAsync(user);
            await users.SetTwoFactorEnabledAsync(user, true);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        File.Delete(AnchorFile);
        KeyCertificate.Dispose();
        if (_database is not null && _ownerAdmin is not null)
        {
            NpgsqlConnection.ClearAllPools();
            await ExecAsync(_ownerAdmin, $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)");
            await ExecAsync(_ownerAdmin, $"DROP ROLE IF EXISTS {_appRole}");
        }
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Runs a query as the database owner (row-level security bypassed) and returns the first value.</summary>
    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(OwnerConnection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    /// <summary>A browser-like client: HTTPS, cookies kept, CSRF header on every request.</summary>
    public HttpClient CreateClient(bool csrfHeader = true)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
            AllowAutoRedirect = false,
        });
        if (csrfHeader) client.DefaultRequestHeaders.Add("X-CSRF", "1");
        return client;
    }

    /// <summary>Signs in with password and, when the user has MFA, a valid TOTP code.</summary>
    public async Task<HttpClient> SignInAsync(string email)
    {
        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/bff/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        var status = (await login.Content.ReadFromJsonAsync<StatusBody>())!.Status;

        if (status == "mfa_required")
        {
            var mfa = await client.PostAsJsonAsync("/bff/login/mfa", new { code = await CurrentTotpAsync(email) });
            mfa.EnsureSuccessStatusCode();
        }
        return client;
    }

    /// <summary>A code that works now. Forgets the last one used: tests sign in more often than twice a minute.</summary>
    public async Task<string> CurrentTotpAsync(string email)
    {
        await ScalarAsync<int>($"UPDATE \"AspNetUsers\" SET \"LastCodeStep\" = NULL WHERE \"Email\" = '{email}' RETURNING 1");
        return await TotpAtAsync(email, TimeSpan.Zero);
    }

    /// <summary>The code the person's phone shows this much earlier or later.</summary>
    public async Task<string> TotpAtAsync(string email, TimeSpan offset)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException(email);
        var key = await users.GetAuthenticatorKeyAsync(user) ?? throw new InvalidOperationException("No key.");
        return Totp(Base32Decode(key), DateTimeOffset.UtcNow + offset);
    }

    /// <summary>New recovery codes for a user, as the user would see them once.</summary>
    public async Task<string[]> NewRecoveryCodesAsync(string email)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException(email);
        return (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))!.ToArray();
    }

    /// <summary>Stores codes the way the standard Identity store did (plain text), as older accounts have them.</summary>
    public async Task StorePlainRecoveryCodesAsync(string email, params string[] codes)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException(email);
        await users.SetAuthenticationTokenAsync(user, "[AspNetUserStore]", "RecoveryCodes", string.Join(";", codes));
    }

    /// <summary>What the database holds for a user's recovery codes.</summary>
    public async Task<(string? Stored, int Count)> StoredRecoveryCodesAsync(string email)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException(email);
        return (await users.GetAuthenticationTokenAsync(user, "[AspNetUserStore]", "RecoveryCodes"),
                await users.CountRecoveryCodesAsync(user));
    }

    public sealed record StatusBody(string Status);

    // RFC 6238: HMAC-SHA1, 30-second steps, 6 digits (what authenticator apps use).
    private static string Totp(byte[] key, DateTimeOffset time)
    {
        var counter = time.ToUnixTimeSeconds() / 30;
        var message = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian) Array.Reverse(message);
        var hash = HMACSHA1.HashData(key, message);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    private static byte[] Base32Decode(string input)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = 0;
        var value = 0;
        var output = new List<byte>();
        foreach (var c in input.TrimEnd('=').ToUpperInvariant())
        {
            value = (value << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)(value >> (bits - 8)));
                bits -= 8;
            }
        }
        return output.ToArray();
    }
}
