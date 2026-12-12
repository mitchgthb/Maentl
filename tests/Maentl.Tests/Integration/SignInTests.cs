using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Enums;

namespace Maentl.Tests.Integration;

/// <summary>Signing out for real, giving the second factor again for sensitive actions, and passkeys.</summary>
public sealed class SignInTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Cookie = "__Host-maentl";

    private async Task<string> UserAsync(params UserRole[] roles)
    {
        var mail = $"u{Guid.NewGuid().ToString("N")[..10]}@a.test";
        await app.AddUserAsync(mail, roles.Length == 0 ? [UserRole.Consultant] : roles);
        return mail;
    }

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string url = "/api/clients") => (await client.GetAsync(url, Ct)).StatusCode;

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object? body = null) => client.PostAsJsonAsync(url, body ?? new { }, Ct);

    /// <summary>The session cookie a response sets, as a thief would copy it.</summary>
    private static string CookieOf(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(Cookie + "=", StringComparison.Ordinal)).Split(';')[0];

    private HttpClient Copy(string cookie)
    {
        var client = app.Factory.CreateDefaultClient(new Uri("https://localhost"));
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        return client;
    }

    private async Task<(HttpClient Client, string Cookie)> SignInAsync(string mail)
    {
        var client = app.CreateClient();
        (await PostAsync(client, "/bff/login", new { email = mail, password = TestApp.Password })).EnsureSuccessStatusCode();
        var done = await PostAsync(client, "/bff/login/mfa", new { code = await app.CurrentTotpAsync(mail) });
        done.EnsureSuccessStatusCode();
        return (client, CookieOf(done));
    }

    // ---------- Signing out ----------

    [Fact]
    public async Task Signing_out_ends_the_session_for_a_copied_cookie_too_and_leaves_the_others()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var (client, cookie) = await SignInAsync(mail);
        var (elsewhere, _) = await SignInAsync(mail);
        var thief = Copy(cookie);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(thief));

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/bff/logout", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(thief));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(thief, "/bff/user"));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(client));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(elsewhere));
    }

    [Fact]
    public async Task A_session_ends_after_twelve_hours_however_active()
    {
        app.SkipIfUnavailable();
        var (client, _) = await SignInAsync(await UserAsync());
        for (var i = 0; i < 35; i++) // 11 h 40
        {
            app.Clock.Ahead += TimeSpan.FromMinutes(20);
            Assert.Equal(HttpStatusCode.OK, await GetAsync(client));
        }
        app.Clock.Ahead += TimeSpan.FromMinutes(25);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(client));
        // The next sign-in clears away what ended.
        await SignInAsync(await UserAsync());
        Assert.Equal(1L, await app.ScalarAsync<long>("SELECT count(*) FROM \"UserSessions\""));
    }

    // ---------- Step-up ----------

    private static Task<HttpResponseMessage> SensitiveAsync(HttpClient admin, string mail) =>
        PostAsync(admin, "/api/users", new { email = mail, displayName = "New name", roles = new[] { "Consultant" } });

    private static async Task AssertStepUpAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("step_up_required", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_sensitive_action_wants_a_code_from_the_last_five_minutes()
    {
        app.SkipIfUnavailable();
        string admin = await UserAsync(UserRole.Admin), target = await UserAsync();
        var (client, cookie) = await SignInAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await SensitiveAsync(client, target)).StatusCode); // just signed in

        app.Clock.Ahead += TimeSpan.FromMinutes(6);
        await AssertStepUpAsync(await SensitiveAsync(client, target));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/api/users")); // looking still works

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, "/bff/step-up", new { code = "000000x" })).StatusCode);
        await AssertStepUpAsync(await SensitiveAsync(client, target));

        var stepUp = await PostAsync(client, "/bff/step-up", new { code = await app.CurrentTotpAsync(admin) });
        Assert.Equal(HttpStatusCode.NoContent, stepUp.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SensitiveAsync(client, target)).StatusCode);
        await AssertStepUpAsync(await SensitiveAsync(Copy(cookie), target)); // the cookie from before the code

        app.Clock.Ahead += TimeSpan.FromMinutes(4);
        Assert.Equal(HttpStatusCode.OK, (await SensitiveAsync(client, target)).StatusCode);
        app.Clock.Ahead += TimeSpan.FromMinutes(2); // the cookie was rebuilt in between; that is not a fresh code
        await AssertStepUpAsync(await SensitiveAsync(client, target));
        Assert.Equal(1L, await app.ScalarAsync<long>($"""SELECT count(*) FROM "UserSessions" s JOIN "AspNetUsers" u ON u."Id" = s."UserId" WHERE u."Email" = '{admin}'"""));
    }

    [Fact]
    public async Task Without_the_permission_a_fresh_code_is_not_even_suggested()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var (client, _) = await SignInAsync(mail);
        app.Clock.Ahead += TimeSpan.FromMinutes(6);
        var refused = await SensitiveAsync(client, mail);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.DoesNotContain("step_up", await refused.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Guessing_codes_locks_the_step_up()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync(UserRole.Admin);
        var (client, _) = await SignInAsync(mail);
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, "/bff/step-up", new { code = "abc" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, "/bff/step-up", new { code = await app.CurrentTotpAsync(mail) })).StatusCode); // right, but too late
    }

    // ---------- Codes work once ----------

    private async Task<HttpClient> PasswordAsync(string mail)
    {
        var client = app.CreateClient();
        (await PostAsync(client, "/bff/login", new { email = mail, password = TestApp.Password })).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<HttpStatusCode> CodeAsync(HttpClient client, string code, string url = "/bff/login/mfa") =>
        (await PostAsync(client, url, new { code })).StatusCode;

    [Fact]
    public async Task An_authenticator_code_works_once_everywhere()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync(UserRole.Admin);
        var code = await app.CurrentTotpAsync(mail);
        var client = await PasswordAsync(mail);
        Assert.Equal(HttpStatusCode.OK, await CodeAsync(client, code));

        Assert.Equal(HttpStatusCode.Unauthorized, await CodeAsync(await PasswordAsync(mail), code));
        Assert.Equal(HttpStatusCode.BadRequest, await CodeAsync(client, code, "/bff/step-up"));
        // One from before it, still valid and never used, does not work either.
        Assert.Equal(HttpStatusCode.Unauthorized, await CodeAsync(await PasswordAsync(mail), await app.TotpAtAsync(mail, TimeSpan.FromSeconds(-30))));

        // The next one does, and saving the person in between did not bring an old one back.
        var next = await app.TotpAtAsync(mail, TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.NoContent, await CodeAsync(client, next, "/bff/step-up"));
        Assert.Equal(HttpStatusCode.Unauthorized, await CodeAsync(await PasswordAsync(mail), next));
    }

    [Fact]
    public async Task Of_several_people_with_the_same_code_at_the_same_moment_one_gets_in()
    {
        app.SkipIfUnavailable();
        var mail = await UserAsync();
        var browsers = new List<HttpClient>();
        for (var i = 0; i < 4; i++) browsers.Add(await PasswordAsync(mail));
        var code = await app.CurrentTotpAsync(mail);
        var results = await Task.WhenAll(browsers.Select(b => PostAsync(b, "/bff/login/mfa", new { code })));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
    }

    // ---------- Passkeys ----------

    private static async Task<JsonElement> OptionsAsync(HttpClient client, string url)
    {
        var response = await PostAsync(client, url);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<HttpResponseMessage> AddAsync(HttpClient client, SoftwarePasskey key, string name = "Laptop") =>
        await PostAsync(client, "/bff/passkeys", new { name, credential = key.Create(await OptionsAsync(client, "/bff/passkeys/options")) });

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, SoftwarePasskey key) =>
        await PostAsync(client, "/bff/login/passkey", new { credential = key.Get(await OptionsAsync(client, "/bff/login/passkey/options")) });

    [Fact]
    public async Task A_passkey_signs_in_steps_up_and_can_be_removed()
    {
        app.SkipIfUnavailable();
        string admin = await UserAsync(UserRole.Admin), target = await UserAsync();
        var (client, _) = await SignInAsync(admin);
        var key = new SoftwarePasskey();
        var added = await AddAsync(client, key, "  Office laptop ");
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var listed = Assert.Single((await client.GetFromJsonAsync<JsonElement[]>("/bff/passkeys", Ct))!);
        Assert.Equal("Office laptop", listed.GetProperty("name").GetString());

        // Signing in: no address, no password, and a complete session.
        var fresh = app.CreateClient();
        var options = await OptionsAsync(fresh, "/bff/login/passkey/options");
        Assert.Equal("required", options.GetProperty("userVerification").GetString());
        Assert.True(!options.TryGetProperty("allowCredentials", out var allowed) || allowed.GetArrayLength() == 0);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(fresh, key)).StatusCode);
        var me = await fresh.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.True(me.GetProperty("mfa").GetBoolean() && me.GetProperty("hasPasskey").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await SensitiveAsync(fresh, target)).StatusCode);

        // Step-up with it.
        app.Clock.Ahead += TimeSpan.FromMinutes(6);
        await AssertStepUpAsync(await SensitiveAsync(fresh, target));
        var answer = key.Get(await OptionsAsync(fresh, "/bff/step-up/passkey/options"));
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(fresh, "/bff/step-up/passkey", new { credential = answer })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SensitiveAsync(fresh, target)).StatusCode);

        // Removing it.
        var url = "/bff/passkeys/" + listed.GetProperty("id").GetString();
        var (other, _) = await SignInAsync(target);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(url, Ct)).StatusCode); // someone else's
        Assert.Equal(HttpStatusCode.NoContent, (await fresh.DeleteAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(app.CreateClient(), key)).StatusCode);
        Assert.Equal(2L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"AuditEvents\" WHERE \"EntityType\" = 'Passkey' AND \"ActorEmail\" = '{admin}'"));
    }

    [Fact]
    public async Task A_passkey_from_a_fake_site_or_without_a_check_of_who_holds_it_is_refused()
    {
        app.SkipIfUnavailable();
        var (client, _) = await SignInAsync(await UserAsync());
        foreach (var bad in new[]
                 {
                     new SoftwarePasskey { Origin = "https://localhost.evil.test" }, new SoftwarePasskey { Origin = "http://localhost" },
                     new SoftwarePasskey { Domain = "evil.test" }, new SoftwarePasskey { ChecksWhoHoldsIt = false },
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, bad)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, new SoftwarePasskey(), "")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, new SoftwarePasskey(), "a\u202Eb")).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>("/bff/passkeys", Ct))!);

        var key = new SoftwarePasskey();
        Assert.Equal(HttpStatusCode.OK, (await AddAsync(client, key)).StatusCode);
        key.Origin = "https://taxflow-login.test";
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(app.CreateClient(), key)).StatusCode);
        key.Origin = "https://localhost";
        key.ChecksWhoHoldsIt = false;
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(app.CreateClient(), key)).StatusCode);
        key.ChecksWhoHoldsIt = true;
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(app.CreateClient(), key)).StatusCode);
    }

    [Fact]
    public async Task An_answer_counts_once_for_its_own_challenge_and_its_own_person()
    {
        app.SkipIfUnavailable();
        string one = await UserAsync(), two = await UserAsync();
        var (first, _) = await SignInAsync(one);
        var (second, _) = await SignInAsync(two);
        SoftwarePasskey mine = new(), theirs = new();
        (await AddAsync(first, mine)).EnsureSuccessStatusCode();
        (await AddAsync(second, theirs)).EnsureSuccessStatusCode();

        var browser = app.CreateClient();
        var answer = new { credential = mine.Get(await OptionsAsync(browser, "/bff/login/passkey/options")) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(app.CreateClient(), "/bff/login/passkey", answer)).StatusCode); // another browser
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(browser, "/bff/login/passkey", answer)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(browser, "/bff/login/passkey", answer)).StatusCode); // again
        foreach (var nonsense in new object[] { "x", 1, new { }, new { id = "x", response = new { } } })
            Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(browser, "/bff/login/passkey", new { credential = nonsense })).StatusCode);

        // Someone else's passkey does not confirm it is you.
        var foreign = theirs.Get(await OptionsAsync(first, "/bff/step-up/passkey/options"));
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(first, "/bff/step-up/passkey", new { credential = foreign })).StatusCode);

        // A key whose counter runs back was copied.
        mine.Counter = 0;
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(app.CreateClient(), mine)).StatusCode);

        // A deactivated person's passkey opens nothing.
        await app.ScalarAsync<int>($"UPDATE \"AspNetUsers\" SET \"IsActive\" = false WHERE \"Email\" = '{two}' RETURNING 1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(app.CreateClient(), theirs)).StatusCode);
    }
}
