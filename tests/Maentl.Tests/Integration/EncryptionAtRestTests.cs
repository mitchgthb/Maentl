using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Enums;
using Maentl.Auth;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace Maentl.Tests.Integration;

/// <summary>What a stolen copy of the database gives away: no cookie keys and no authenticator secrets.</summary>
public sealed class EncryptionAtRestTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> UserAsync()
    {
        var mail = $"e{Guid.NewGuid().ToString("N")[..10]}@a.test";
        await app.AddUserAsync(mail, UserRole.Consultant);
        return mail;
    }

    private Task<string> StoredSecretAsync(string mail) => app.ScalarAsync<string>(
        $"""SELECT t."Value" FROM "AspNetUserTokens" t JOIN "AspNetUsers" u ON u."Id" = t."UserId" WHERE t."Name" = 'AuthenticatorKey' AND u."Email" = '{mail}'""");

    private static async Task<string?> SecretAsync(WebApplicationFactory<Program> factory, string mail)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return await users.GetAuthenticatorKeyAsync((await users.FindByEmailAsync(mail))!);
    }

    private MaentlDbContext Owner() => new(new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(app.OwnerConnection).Options);

    [Fact]
    public async Task The_database_holds_no_readable_authenticator_secret()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var secret = await SecretAsync(app.Factory, mail);
        var stored = await StoredSecretAsync(mail);

        Assert.Matches("^[A-Z2-7]{32}$", secret);
        Assert.DoesNotContain(secret!, stored);
        Assert.StartsWith("CfDJ8", stored);
        await app.SignInAsync(mail); // and the code from the phone still works
    }

    [Fact]
    public async Task A_secret_copied_from_someone_else_or_put_in_readable_does_not_work()
    {
        app.SkipIfUnavailable();
        var (mine, theirs) = (await UserAsync(), await UserAsync());
        foreach (var planted in new[] { await StoredSecretAsync(mine), "JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP" })
        {
            await app.ScalarAsync<int>($"""UPDATE "AspNetUserTokens" SET "Value" = '{planted}' WHERE "Name" = 'AuthenticatorKey' AND "UserId" = '{await app.UserIdAsync(theirs)}' RETURNING 1""");
            await Assert.ThrowsAnyAsync<CryptographicException>(() => SecretAsync(app.Factory, theirs));
        }
    }

    [Fact]
    public async Task A_secret_that_does_not_open_keeps_the_second_factor_required_and_a_recovery_code_works()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var codes = await app.NewRecoveryCodesAsync(mail);
        await app.ScalarAsync<int>($"""UPDATE "AspNetUserTokens" SET "Value" = 'damaged' WHERE "Name" = 'AuthenticatorKey' AND "UserId" = '{await app.UserIdAsync(mail)}' RETURNING 1""");

        var client = app.CreateClient();
        var login = await client.PostAsJsonAsync("/bff/login", new { email = mail, password = TestApp.Password }, Ct);
        Assert.Contains("mfa_required", await login.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/clients", Ct)).StatusCode);
        var refused = await client.PostAsJsonAsync("/bff/login/mfa", new { code = "123456" }, Ct);
        Assert.InRange((int)refused.StatusCode, 400, 499);
        var recovered = await client.PostAsJsonAsync("/bff/login/recovery", new { code = codes[0] }, Ct);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Fact]
    public async Task The_keys_open_only_with_the_certificate_also_after_it_was_replaced()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var secret = await SecretAsync(app.Factory, mail);

        await using (var db = Owner())
        {
            var keys = await db.DataProtectionKeys.Select(k => k.Xml!).ToListAsync(Ct);
            Assert.NotEmpty(keys);
            Assert.All(keys, xml =>
            {
                Assert.Contains("<encryptedSecret", xml);
                Assert.DoesNotContain("<masterKey", xml);
            });
        }

        using var next = new CertificateFile();
        WebApplicationFactory<Program> With(bool previous) => app.Factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("DataProtection:Certificate:Path", next.Path);
            b.UseSetting("DataProtection:Certificate:Password", next.Password);
            if (!previous) return;
            b.UseSetting("DataProtection:PreviousCertificates:0:Path", app.KeyCertificate.Path);
            b.UseSetting("DataProtection:PreviousCertificates:0:Password", app.KeyCertificate.Password);
        });

        await using (var replaced = With(previous: true)) Assert.Equal(secret, await SecretAsync(replaced, mail));
        await using (var stranger = With(previous: false)) await Assert.ThrowsAnyAsync<CryptographicException>(() => SecretAsync(stranger, mail));
    }

    [Fact]
    public async Task A_readable_key_in_the_database_stops_the_start()
    {
        app.SkipIfUnavailable();
        await SecretAsync(app.Factory, await UserAsync());
        await using var db = Owner();
        await KeyProtection.RequireEncryptedKeysAsync(db, Ct);

        await using var transaction = await db.Database.BeginTransactionAsync(Ct); // never committed
        db.DataProtectionKeys.Add(new DataProtectionKey { FriendlyName = "readable", Xml = """<key id="x" version="1"><descriptor><masterKey><value>AAAA</value></masterKey></descriptor></key>""" });
        await db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => KeyProtection.RequireEncryptedKeysAsync(db, Ct));
    }

    // ---------- Settings; no database needed ----------

    private sealed class Env(string name) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static void Configure(string environment, CertificateFile? file = null) =>
        new ServiceCollection().AddKeyProtection(new Env(environment), new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DataProtection:Certificate:Path"] = file?.Path,
            ["DataProtection:Certificate:Password"] = file?.Password,
        }).Build());

    [Fact]
    public void Outside_development_the_certificate_is_required()
    {
        using var good = new CertificateFile();
        using var notRsa = new CertificateFile(rsa: false);
        Configure("Development");
        Configure("Production", good);
        Assert.Throws<InvalidOperationException>(() => Configure("Production"));
        Assert.Throws<InvalidOperationException>(() => Configure("Staging"));
        Assert.Throws<InvalidOperationException>(() => Configure("Production", notRsa));
    }

    [Theory]
    [InlineData("")]
    [InlineData(";SSL Mode=Disable")]
    [InlineData(";SSL Mode=Prefer")]
    [InlineData(";SSL Mode=Require")]
    [InlineData(";SSL Mode=VerifyCA")]
    public void A_database_connection_without_full_verification_is_refused(string mode)
    {
        var error = Assert.Throws<InvalidOperationException>(() => DatabaseTls.Require("Host=db.example;Username=u;Password=not-in-the-message" + mode, "Setting"));
        Assert.DoesNotContain("not-in-the-message", error.Message);
        Assert.Throws<InvalidOperationException>(() => DatabaseTls.RequireUnlessThisMachine("Host=db.example;Username=u" + mode, "Setting"));
        Assert.Throws<InvalidOperationException>(() => DatabaseTls.RequireUnlessThisMachine("Host=localhost,db.example;Username=u" + mode, "Setting"));
        DatabaseTls.RequireUnlessThisMachine("Host=localhost;Username=u" + mode, "Setting");
    }

    [Fact]
    public void A_verified_connection_is_accepted_and_cannot_be_swapped_for_kerberos()
    {
        var result = new Npgsql.NpgsqlConnectionStringBuilder(DatabaseTls.Require("Host=db.example;Username=u;SSL Mode=VerifyFull;Root Certificate=/ca.pem", "Setting"));
        Assert.Equal(Npgsql.SslMode.VerifyFull, result.SslMode);
        Assert.Equal("/ca.pem", result.RootCertificate);
        Assert.Equal(Npgsql.GssEncryptionMode.Disable, result.GssEncryptionMode);
    }
}
