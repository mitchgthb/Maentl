using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Enums;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.WebUtilities;

namespace Maentl.Tests.Integration;

/// <summary>
/// Access that was taken away stops at the next request, everywhere: other browser sessions, user
/// tokens and their refresh tokens, open live connections, devices and pairing codes.
/// </summary>
public sealed class RevocationTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Mail(string name) => $"{name}-{Guid.NewGuid().ToString("N")[..8]}@a.test";

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string url) => (await client.GetAsync(url, Ct)).StatusCode;

    private static async Task SetRolesAsync(HttpClient admin, string email, params string[] roles) =>
        (await admin.PostAsJsonAsync("/api/users", new { email, displayName = email, roles }, Ct)).EnsureSuccessStatusCode();

    [Fact]
    public async Task A_role_change_ends_every_session_token_and_live_connection_of_that_person_only()
    {
        app.SkipIfUnavailable();
        string eva = Mail("eva"), tim = Mail("tim");
        await app.AddUserAsync(eva, UserRole.Manager);
        await app.AddUserAsync(tim, UserRole.Manager);
        var admin = await app.SignInAsync(TestApp.AdamA);
        HttpClient office = await app.SignInAsync(eva), home = await app.SignInAsync(eva), other = await app.SignInAsync(tim);
        var (token, refresh) = await TokensAsync(home);
        var bearer = Bearer(token);
        var closed = new TaskCompletionSource();
        await using var live = Live(token);
        live.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        await live.StartAsync(Ct);

        foreach (var client in new[] { office, home, bearer, other }) Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/api/clients"));

        // A new name is not a reason to sign anybody out.
        (await admin.PostAsJsonAsync("/api/users", new { email = eva, displayName = "Eva", roles = new[] { "Manager" } }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, await GetAsync(office, "/api/clients"));

        await SetRolesAsync(admin, eva, "Consultant");
        foreach (var client in new[] { office, home, bearer }) Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(client, "/api/clients"));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(office, "/bff/user"));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, (await TokenAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(other, "/api/clients"));

        // Signing in again works, with the new role.
        var again = await app.SignInAsync(eva);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(again, "/api/clients"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(again, "/api/time-entries/colleagues"));
    }

    [Fact]
    public async Task Deactivation_ends_sessions_tokens_and_pairing_codes()
    {
        app.SkipIfUnavailable();
        var leaver = Mail("leaver");
        var id = await app.AddUserAsync(leaver, UserRole.Consultant);
        var admin = await app.SignInAsync(TestApp.AdamA);
        var session = await app.SignInAsync(leaver);
        var bearer = Bearer((await TokensAsync(session)).Access);
        (await session.PostAsync("/api/devices/enrolment-codes", null, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/users/{leaver}/deactivate", null, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(session, "/api/clients"));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(bearer, "/api/clients"));
        Assert.Equal(0L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"DeviceEnrolmentCodes\" WHERE \"UserId\" = '{id}'"));
    }

    [Fact]
    public async Task A_change_made_straight_in_the_database_counts_too()
    {
        app.SkipIfUnavailable();
        var name = Mail("direct");
        var id = await app.AddUserAsync(name, UserRole.Consultant);
        var session = await app.SignInAsync(name);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(session, "/api/clients"));
        await app.ScalarAsync<int>($"UPDATE \"AspNetUsers\" SET \"SecurityStamp\" = 'changed' WHERE \"Id\" = '{id}' RETURNING 1");
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(session, "/api/clients"));
    }

    [Fact]
    public async Task Setting_up_mfa_keeps_this_session_and_ends_the_others()
    {
        app.SkipIfUnavailable();
        var fresh = Mail("fresh");
        await app.AddUserAsync(fresh, mfa: false, UserRole.Consultant);
        async Task<HttpClient> PasswordOnlyAsync()
        {
            var client = app.CreateClient();
            (await client.PostAsJsonAsync("/bff/login", new { email = fresh, password = TestApp.Password }, Ct)).EnsureSuccessStatusCode();
            return client;
        }

        HttpClient other = await PasswordOnlyAsync(), mine = await PasswordOnlyAsync();
        Assert.Equal(HttpStatusCode.OK, await GetAsync(mine, "/bff/mfa/setup"));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(other, "/bff/user")); // the new key ended it
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(mine, "/api/clients")); // still only a password
        (await mine.PostAsJsonAsync("/bff/mfa/enable", new { code = await app.CurrentTotpAsync(fresh) }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, await GetAsync(mine, "/api/clients"));
    }

    // ---------- A native client signing in as a user: authorization code with PKCE ----------

    private async Task<(string Access, string Refresh)> TokensAsync(HttpClient session)
    {
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        const string redirect = "http://127.0.0.1:53712/callback";
        var authorize = await session.GetAsync(QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = "maentl-desktop", ["response_type"] = "code", ["redirect_uri"] = redirect, ["scope"] = "api offline_access",
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256",
        }), Ct);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        var code = QueryHelpers.ParseQuery(authorize.Headers.Location!.Query)["code"].ToString();
        Assert.NotEmpty(code);

        var response = await TokenAsync(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirect, ["code_verifier"] = verifier });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (body.GetProperty("access_token").GetString()!, body.GetProperty("refresh_token").GetString()!);
    }

    private async Task<HttpResponseMessage> TokenAsync(Dictionary<string, string> form)
    {
        form["client_id"] = "maentl-desktop";
        return await app.CreateClient(csrfHeader: false).PostAsync("/connect/token", new FormUrlEncodedContent(form), Ct);
    }

    private HttpClient Bearer(string token)
    {
        var client = app.CreateClient(csrfHeader: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private HubConnection Live(string token) => new HubConnectionBuilder()
        .WithUrl("https://localhost/hubs/work", o =>
        {
            o.HttpMessageHandlerFactory = _ => app.Factory.Server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
            o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        })
        .Build();
}
