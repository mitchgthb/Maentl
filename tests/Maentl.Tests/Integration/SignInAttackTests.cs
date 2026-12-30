using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Enums;
using Maentl.SQL.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;

namespace Maentl.Tests.Integration;

/// <summary>
/// Round 1 of the vulnerability plan: attacks on signing in and on tokens. Finding out who has an
/// account, guessing, locking others out, using something once twice, and making or changing tokens.
/// </summary>
public sealed class SignInAttackTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Wrong = "not-the-right-one-9";

    private async Task<string> UserAsync(bool mfa = true)
    {
        var mail = $"r1{Guid.NewGuid().ToString("N")[..10]}@a.test";
        await app.AddUserAsync(mail, mfa, UserRole.Consultant);
        return mail;
    }

    /// <summary>A browser somewhere: every address is another network, unless the test says otherwise.</summary>
    private HttpClient From(string address, WebApplicationFactory<Program>? server = null)
    {
        var client = (server ?? app.Factory).CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add(TestApp.AddressHeader, address);
        return client;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object? body = null) => client.PostAsJsonAsync(url, body ?? new { }, Ct);

    private static async Task<HttpStatusCode> PasswordAsync(HttpClient client, string email, string password = TestApp.Password) =>
        (await PostAsync(client, "/bff/login", new { email, password })).StatusCode;

    private static async Task<HttpStatusCode> CodeAsync(HttpClient client, string code, string url = "/bff/login/mfa") =>
        (await PostAsync(client, url, new { code })).StatusCode;

    // ---------- Who has an account ----------

    private sealed class CountingHasher : PasswordHasher<AppUser>
    {
        public int Checks;

        public override PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref Checks);
            return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    [Fact]
    public async Task Every_refused_sign_in_gives_the_same_answer_after_the_same_work()
    {
        app.SkipIfUnavailable();
        var hasher = new CountingHasher();
        using var server = app.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IPasswordHasher<AppUser>>(hasher)));

        string known = await UserAsync(), gone = await UserAsync(), invited = await UserAsync(), locked = await UserAsync();
        await app.ScalarAsync<int>($"UPDATE \"AspNetUsers\" SET \"IsActive\" = false WHERE \"Email\" = '{gone}' RETURNING 1");
        await app.ScalarAsync<int>($"UPDATE \"AspNetUsers\" SET \"PasswordHash\" = NULL WHERE \"Email\" = '{invited}' RETURNING 1");
        await app.ScalarAsync<int>($"UPDATE \"AspNetUsers\" SET \"LockoutEnd\" = now() + interval '1 hour' WHERE \"Email\" = '{locked}' RETURNING 1");

        var answers = new List<(string Who, int Checks, string Answer)>();
        foreach (var (who, email, password) in new[]
                 {
                     ("wrong password", known, Wrong), ("unknown address", "nobody@a.test", Wrong), ("not an address", "nobody", Wrong),
                     ("deactivated", gone, Wrong), ("deactivated, right password", gone, TestApp.Password), ("no password yet", invited, Wrong),
                     ("locked", locked, Wrong), ("locked, right password", locked, TestApp.Password),
                 })
        {
            hasher.Checks = 0;
            var response = await PostAsync(From("198.51.100.1", server), "/bff/login", new { email, password });
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            answers.Add((who, hasher.Checks, $"{(int)response.StatusCode} {body.GetProperty("title")} {response.Headers.Contains("Set-Cookie")}"));
        }
        Assert.All(answers, a => Assert.Equal((a.Who, 1, answers[0].Answer), a));
    }

    // ---------- Guessing, and locking someone out ----------

    [Fact]
    public async Task Wrong_passwords_from_elsewhere_do_not_keep_someone_out()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var stranger = From("203.0.113.7");
        for (var i = 0; i < 8; i++) Assert.Equal(HttpStatusCode.Unauthorized, await PasswordAsync(stranger, mail, Wrong));

        Assert.Equal(HttpStatusCode.Unauthorized, await PasswordAsync(stranger, mail)); // too late for the stranger, even when right
        Assert.Equal(HttpStatusCode.OK, await PasswordAsync(From("198.51.100.20"), mail));
    }

    [Fact]
    public async Task Guessing_one_password_from_many_places_stops_too_and_a_passkey_still_gets_in()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var owner = From("198.51.100.30");
        Assert.Equal(HttpStatusCode.OK, await PasswordAsync(owner, mail));
        Assert.Equal(HttpStatusCode.OK, await CodeAsync(owner, await app.CurrentTotpAsync(mail)));
        var key = new SoftwarePasskey();
        var options = await (await PostAsync(owner, "/bff/passkeys/options")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        (await PostAsync(owner, "/bff/passkeys", new { name = "Laptop", credential = key.Create(options) })).EnsureSuccessStatusCode();

        for (var i = 0; i < 40; i++) await PasswordAsync(From($"203.0.{i}.9"), mail, Wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, await PasswordAsync(From("192.0.2.200"), mail));

        var home = From("198.51.100.31");
        options = await (await PostAsync(home, "/bff/login/passkey/options")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(home, "/bff/login/passkey", new { credential = key.Get(options) })).StatusCode);

        app.Clock.Ahead += TimeSpan.FromMinutes(16);
        Assert.Equal(HttpStatusCode.OK, await PasswordAsync(From("192.0.2.201"), mail));
    }

    [Fact]
    public async Task Passwords_guessed_at_the_same_moment_count_one_by_one()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var thief = From("203.0.113.50");
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => PasswordAsync(thief, mail, Wrong)));
        Assert.Equal(HttpStatusCode.Unauthorized, await PasswordAsync(thief, mail));
    }

    [Fact]
    public async Task Codes_guessed_at_the_same_moment_count_one_by_one()
    {
        app.SkipIfUnavailable();
        // Someone who has the password, from several places at once.
        var mail = await UserAsync();
        var browsers = Enumerable.Range(1, 4).Select(i => From($"203.0.113.{60 + i}")).ToList();
        foreach (var b in browsers) Assert.Equal(HttpStatusCode.OK, await PasswordAsync(b, mail));
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => CodeAsync(browsers[i % 4], "abc")));
        Assert.Equal(HttpStatusCode.Unauthorized, await CodeAsync(browsers[0], await app.CurrentTotpAsync(mail)));
    }

    [Fact]
    public async Task Codes_guessed_at_the_same_moment_in_a_stolen_session_count_one_by_one()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var session = From("203.0.113.70");
        await PasswordAsync(session, mail);
        Assert.Equal(HttpStatusCode.OK, await CodeAsync(session, await app.CurrentTotpAsync(mail)));
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => CodeAsync(session, "abc", "/bff/step-up")));
        Assert.Equal(HttpStatusCode.BadRequest, await CodeAsync(session, await app.CurrentTotpAsync(mail), "/bff/step-up"));
    }

    [Fact]
    public async Task A_recovery_code_used_twice_at_the_same_moment_opens_one_session()
    {
        app.SkipIfUnavailable();
        for (var round = 0; round < 3; round++)
        {
            var mail = await UserAsync();
            var code = (await app.NewRecoveryCodesAsync(mail))[0];
            var browsers = Enumerable.Range(1, 6).Select(i => From($"203.0.113.{80 + i}")).ToList();
            foreach (var b in browsers) Assert.Equal(HttpStatusCode.OK, await PasswordAsync(b, mail));
            var results = await Task.WhenAll(browsers.Select(b => CodeAsync(b, code, "/bff/login/recovery")));
            Assert.Single(results, HttpStatusCode.OK);
            Assert.Equal(9, (await app.StoredRecoveryCodesAsync(mail)).Count);
        }
    }

    // ---------- The limits per address ----------

    /// <summary>The app with the limits people get, not the high one of the other tests.</summary>
    private WebApplicationFactory<Program> WithRealLimits(int perMinute = Maentl.Auth.RateLimits.AuthPerMinute) => app.Factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:AuthPerMinute", perMinute.ToString()));

    [Fact]
    public async Task An_office_behind_one_address_signs_in_while_its_devices_report()
    {
        app.SkipIfUnavailable();
        using var server = WithRealLimits();
        var office = From("198.51.100.99", server);
        // A hundred people: a password and a code each, and their devices that want a token.
        var signIns = await Task.WhenAll(Enumerable.Range(0, 200).Select(i => PasswordAsync(office, $"person{i}@a.test", Wrong)));
        Assert.All(signIns, s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        var tokens = await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => TokenAsync(office, Device(Guid.NewGuid(), Guid.NewGuid(), "x"))));
        Assert.All(tokens, t => Assert.Equal(HttpStatusCode.BadRequest, t.StatusCode));

        // There is still an end to it.
        var more = await Task.WhenAll(Enumerable.Range(0, 150).Select(i => PasswordAsync(office, $"more{i}@a.test", Wrong)));
        Assert.Contains(HttpStatusCode.TooManyRequests, more);
        // And the person reads what to do.
        var refused = await office.PostAsJsonAsync("/bff/login", new { email = "more@a.test", password = Wrong }, TestContext.Current.CancellationToken);
        Assert.Equal("60", refused.Headers.GetValues("Retry-After").Single());
        Assert.Contains("Wait a minute", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Another_address_from_the_same_connection_is_not_a_new_start()
    {
        app.SkipIfUnavailable();
        using var server = WithRealLimits(60);
        // One home connection has at least 2^72 of these.
        var results = new List<HttpStatusCode>();
        for (var i = 0; i < 90; i++) results.Add(await PasswordAsync(From($"2001:db8:1:{i % 200:x}::{i + 1:x}", server), $"six{i}@a.test", Wrong));
        Assert.Contains(HttpStatusCode.TooManyRequests, results);
        // Someone else's connection does not notice, and an IPv4 address written as IPv6 is that IPv4 address.
        Assert.Equal(HttpStatusCode.Unauthorized, await PasswordAsync(From("2001:db8:2::1", server), "six@a.test", Wrong));
        for (var i = 0; i < 90; i++) results.Add(await PasswordAsync(From(i % 2 == 0 ? "192.0.2.77" : "::ffff:192.0.2.77", server), $"four{i}@a.test", Wrong));
        Assert.Equal(HttpStatusCode.TooManyRequests, results[^1]);
        Assert.Equal(HttpStatusCode.Unauthorized, await PasswordAsync(From("::ffff:192.0.2.78", server), "four@a.test", Wrong));
    }

    // ---------- Passwords everybody tries first ----------

    [Fact]
    public async Task A_first_password_that_is_easy_to_guess_is_refused()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var mail = $"r1{Guid.NewGuid().ToString("N")[..8]}@a.test";
        var person = await (await PostAsync(admin, "/api/users", new { email = mail, displayName = "Wilhelmina Oosterbeek", roles = new[] { "Consultant" } }))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = person.GetProperty("id").GetGuid();
        var token = (await (await admin.PostAsync($"/api/users/{id}/invitation", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("token").GetString();

        foreach (var weak in new[] { "Welkom123456", "Wachtwoord2026!", "Oosterbeek2026", "qwertyuiop12", "Midiora12345" })
        {
            var refused = await PostAsync(app.CreateClient(), "/bff/invitation", new { userId = id, token, password = weak });
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, weak);
            Assert.Contains("easy to guess", await refused.Content.ReadAsStringAsync(Ct));
        }
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(app.CreateClient(), "/bff/invitation", new { userId = id, token, password = "fiets lantaarn 7 koffie" })).StatusCode);
    }

    // ---------- Tokens ----------

    private const string DeviceGrant = "urn:midiora:params:oauth:grant-type:device_credential";

    private static Dictionary<string, string> Device(Guid tenant, Guid device, string secret) => new()
    {
        ["grant_type"] = DeviceGrant, ["client_id"] = "maentl-desktop",
        ["tenant_id"] = tenant.ToString(), ["device_id"] = device.ToString(), ["device_secret"] = secret,
    };

    private static Task<HttpResponseMessage> TokenAsync(HttpClient client, Dictionary<string, string> form) =>
        client.PostAsync("/connect/token", new FormUrlEncodedContent(form), Ct);

    private async Task<(JsonElement Device, string Token)> DeviceTokenAsync(string mail)
    {
        var user = await app.SignInAsync(mail);
        var code = (await (await user.PostAsync("/api/devices/enrolment-codes", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();
        var device = await (await PostAsync(app.CreateClient(), "/api/devices/enrol", new { code, name = "Test", kind = "Desktop", platform = "test" })).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var token = await TokenAsync(app.CreateClient(false), Device(device.GetProperty("tenantId").GetGuid(), device.GetProperty("deviceId").GetGuid(), device.GetProperty("deviceSecret").GetString()!));
        token.EnsureSuccessStatusCode();
        return (device, (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString()!);
    }

    private async Task<HttpStatusCode> UseAsync(string token, string url = "/api/ingest/session")
    {
        var client = app.CreateClient(false);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + token);
        return (await client.GetAsync(url, Ct)).StatusCode;
    }

    [Fact]
    public async Task A_token_that_was_changed_made_up_or_is_old_opens_nothing()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var (device, token) = await DeviceTokenAsync(mail);
        Assert.Equal(HttpStatusCode.OK, await UseAsync(token));
        Assert.Equal(HttpStatusCode.Forbidden, await UseAsync(token, "/api/clients"));

        var bad = new Dictionary<string, string> { ["empty"] = "", ["nonsense"] = "x", ["dots"] = "....", ["twice"] = token + "." + token };
        // One character changed in every part, and every part left out.
        var parts = token.Split('.');
        for (var i = 0; i < parts.Length; i++)
        {
            var middle = parts[i].Length / 2;
            if (parts[i].Length > 0)
                bad[$"part {i} changed"] = string.Join('.', parts.Select((p, j) => j != i ? p : p[..middle] + (p[middle] == 'A' ? 'B' : 'A') + p[(middle + 1)..]));
            bad[$"part {i} left out"] = string.Join('.', parts.Select((p, j) => j == i ? "" : p));
        }

        // Tokens of our own making, for this person and this device, and with more than a device may have.
        var options = app.Factory.Services.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;
        var issuer = "https://localhost/";
        Dictionary<string, object> Claims(bool admin) => new()
        {
            ["sub"] = app.UserIdAsync(mail).GetAwaiter().GetResult().ToString(), ["tenant_id"] = TestApp.FirmA.ToString(), ["scope"] = "ingest",
            ["oi_scp"] = "ingest", ["client_id"] = "maentl-desktop", ["oi_prst"] = "maentl-desktop", ["jti"] = Guid.NewGuid().ToString(),
            [admin ? "amr" : "device_id"] = admin ? "mfa" : device.GetProperty("deviceId").GetString()!,
        };
        string Make(bool admin, SigningCredentials? sign, EncryptingCredentials? encrypt) => new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = true }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer, TokenType = "at+jwt", Claims = Claims(admin), Expires = DateTime.UtcNow.AddMinutes(10), SigningCredentials = sign, EncryptingCredentials = encrypt,
        });
        using var rsa = RSA.Create(2048);
        var ownKey = new RsaSecurityKey(rsa) { KeyId = options.SigningCredentials[0].Kid };
        var ours = options.EncryptionCredentials[0];
        var publicKey = ((RsaSecurityKey)options.SigningCredentials.First(c => c.Key is RsaSecurityKey).Key).Rsa?.ExportSubjectPublicKeyInfo()
                        ?? RSA.Create(((RsaSecurityKey)options.SigningCredentials.First(c => c.Key is RsaSecurityKey).Key).Parameters).ExportSubjectPublicKeyInfo();
        foreach (var admin in new[] { false, true })
        {
            var who = admin ? "a user" : "the device";
            foreach (var (how, encrypt) in new[] { ("", (EncryptingCredentials?)null), (", encrypted for us", ours) })
            {
                bad[$"{who}, signed with another key{how}"] = Make(admin, new SigningCredentials(ownKey, "RS256"), encrypt);
                bad[$"{who}, our public key as a password{how}"] = Make(admin, new SigningCredentials(new SymmetricSecurityKey(publicKey), "HS256"), encrypt);
                bad[$"{who}, no signature{how}"] = Make(admin, null, encrypt);
            }
            foreach (var none in new[] { "none", "None", "NONE", "nOnE" })
                bad[$"{who}, alg {none}"] = Encode(new { alg = none, typ = "at+jwt" }) + "." + Encode(Claims(admin)) + ".";
        }
        var wrong = new List<string>();
        foreach (var (name, value) in bad)
            foreach (var url in new[] { "/api/ingest/session", "/api/clients" })
                if (await UseAsync(value, url) is not HttpStatusCode.Unauthorized and var status) wrong.Add($"{name} {url}: {status}");
        Assert.Empty(wrong);

        Assert.Equal(HttpStatusCode.OK, await UseAsync(token));
        app.Clock.Ahead += TimeSpan.FromMinutes(16);
        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(token));
    }

    private static string Encode(object value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));

    [Fact]
    public async Task A_program_on_someones_computer_cannot_turn_their_session_into_a_token()
    {
        app.SkipIfUnavailable();
        var session = await app.SignInAsync(TestApp.AliceA);
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize = await session.GetAsync("/connect/authorize?client_id=maentl-desktop&response_type=code&scope=api%20offline_access"
            + $"&redirect_uri=http%3A%2F%2F127.0.0.1%3A53712%2Fcallback&code_challenge={challenge}&code_challenge_method=S256", Ct);
        Assert.Null(authorize.Headers.Location);
        Assert.NotEqual(HttpStatusCode.OK, authorize.StatusCode);

        foreach (var grant in new[] { "authorization_code", "refresh_token", "password", "client_credentials", "implicit", "" })
        {
            var refused = await TokenAsync(app.CreateClient(false), new()
            {
                ["grant_type"] = grant, ["client_id"] = "maentl-desktop", ["code"] = "x", ["refresh_token"] = "x", ["username"] = TestApp.AliceA,
                ["password"] = TestApp.Password, ["scope"] = "api", ["code_verifier"] = verifier, ["redirect_uri"] = "http://127.0.0.1:53712/callback",
            });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.DoesNotContain("invalid_grant", await refused.Content.ReadAsStringAsync(Ct)); // the way itself is closed, not only this code
        }
    }

    [Fact]
    public async Task A_device_gets_no_more_than_it_may_have_whatever_it_asks()
    {
        app.SkipIfUnavailable();
        var (device, _) = await DeviceTokenAsync(await UserAsync());
        var form = Device(device.GetProperty("tenantId").GetGuid(), device.GetProperty("deviceId").GetGuid(), device.GetProperty("deviceSecret").GetString()!);
        foreach (var scope in new[] { "api", "ingest api", "offline_access", "openid" })
        {
            var response = await TokenAsync(app.CreateClient(false), new(form) { ["scope"] = scope, ["amr"] = "mfa", ["sub"] = Guid.NewGuid().ToString() });
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.False(body.TryGetProperty("refresh_token", out _));
            if (!body.TryGetProperty("access_token", out var token)) continue;
            Assert.Equal(HttpStatusCode.Forbidden, await UseAsync(token.GetString()!, "/api/clients"));
            Assert.Equal(HttpStatusCode.Forbidden, await UseAsync(token.GetString()!, "/api/my-data"));
        }
    }
}
