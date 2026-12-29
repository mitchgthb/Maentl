using System.Net;
using System.Net.Http.Json;
using Enums;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace Maentl.Tests.Integration;

/// <summary>
/// Access that was taken away stops at the next request, everywhere: other browser sessions,
/// open live connections, devices and pairing codes.
/// </summary>
public sealed class RevocationTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Mail(string name) => $"{name}-{Guid.NewGuid().ToString("N")[..8]}@a.test";

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string url) => (await client.GetAsync(url, Ct)).StatusCode;

    private static async Task SetRolesAsync(HttpClient admin, string email, params string[] roles) =>
        (await admin.PostAsJsonAsync("/api/users", new { email, displayName = email, roles }, Ct)).EnsureSuccessStatusCode();

    [Fact]
    public async Task A_role_change_ends_every_session_and_live_connection_of_that_person_only()
    {
        app.SkipIfUnavailable();
        string eva = Mail("eva"), tim = Mail("tim");
        await app.AddUserAsync(eva, UserRole.Manager);
        await app.AddUserAsync(tim, UserRole.Manager);
        var admin = await app.SignInAsync(TestApp.AdamA);
        HttpClient office = await app.SignInAsync(eva), home = await app.SignInAsync(eva), other = await app.SignInAsync(tim);
        var closed = new TaskCompletionSource();
        await using var live = Live(await CookieAsync(eva));
        live.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        await live.StartAsync(Ct);

        foreach (var client in new[] { office, home, other }) Assert.Equal(HttpStatusCode.OK, await GetAsync(client, "/api/clients"));

        // A new name is not a reason to sign anybody out.
        (await admin.PostAsJsonAsync("/api/users", new { email = eva, displayName = "Eva", roles = new[] { "Manager" } }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, await GetAsync(office, "/api/clients"));

        await SetRolesAsync(admin, eva, "Consultant");
        foreach (var client in new[] { office, home }) Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(client, "/api/clients"));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(office, "/bff/user"));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(other, "/api/clients"));

        // Signing in again works, with the new role.
        var again = await app.SignInAsync(eva);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(again, "/api/clients"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(again, "/api/time-entries/colleagues"));
    }

    [Fact]
    public async Task Deactivation_ends_sessions_and_pairing_codes()
    {
        app.SkipIfUnavailable();
        var leaver = Mail("leaver");
        var id = await app.AddUserAsync(leaver, UserRole.Consultant);
        var admin = await app.SignInAsync(TestApp.AdamA);
        var session = await app.SignInAsync(leaver);
        (await session.PostAsync("/api/devices/enrolment-codes", null, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/users/{id}/deactivate", null, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(session, "/api/clients"));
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

    // ---------- A live connection with the cookie of a session of its own ----------

    private async Task<string> CookieAsync(string mail)
    {
        var client = app.CreateClient();
        (await client.PostAsJsonAsync("/bff/login", new { email = mail, password = TestApp.Password }, Ct)).EnsureSuccessStatusCode();
        var done = await client.PostAsJsonAsync("/bff/login/mfa", new { code = await app.CurrentTotpAsync(mail) }, Ct);
        done.EnsureSuccessStatusCode();
        return done.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-maentl=", StringComparison.Ordinal)).Split(';')[0];
    }

    private HubConnection Live(string cookie) => new HubConnectionBuilder()
        .WithUrl("https://localhost/hubs/work", o =>
        {
            o.HttpMessageHandlerFactory = _ => app.Factory.Server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
            o.Headers["X-CSRF"] = "1";
            o.Headers["Cookie"] = cookie;
        })
        .Build();
}
