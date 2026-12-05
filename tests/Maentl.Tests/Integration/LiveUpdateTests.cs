using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using BL.Suggestions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;

namespace Maentl.Tests.Integration;

/// <summary>
/// Live updates over SignalR: new activity reaches only its owner's browser sessions, carries only
/// the days, and the hub refuses anyone without a full (MFA) browser session, devices included.
/// </summary>
public sealed class LiveUpdateTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string DeviceGrant = "urn:taxflow:params:oauth:grant-type:device_credential";

    private sealed record CodeBody(string Code, DateTime ExpiresAt);
    private sealed record CredentialBody(Guid TenantId, Guid DeviceId, string DeviceSecret, string UserEmail);
    private sealed record StatusBody(string Status);

    [Fact]
    public async Task New_activity_is_announced_to_its_owner_only_and_carries_only_the_days()
    {
        app.SkipIfUnavailable();

        await using var alice = await ConnectAsync(await SessionCookieAsync(TestApp.AliceA));
        await using var aliceSecondTab = await ConnectAsync(await SessionCookieAsync(TestApp.AliceA));
        await using var bob = await ConnectAsync(await SessionCookieAsync(TestApp.BobA)); // same firm, manager
        await using var carol = await ConnectAsync(await SessionCookieAsync(TestApp.CarolB)); // other firm

        var device = await DeviceClientAsync(await PairAsync(await app.SignInAsync(TestApp.AliceA)));
        var start = DateTime.UtcNow.AddMinutes(-30);
        var sent = await device.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[]
            {
                new { source = "Desktop", startedAt = start, endedAt = start.AddMinutes(5), app = "EXCEL", title = "Live test Jansen.xlsx", signals = new[] { "client:1001" } },
            },
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);

        var day = FirmClock.LocalDate(start).ToString("yyyy-MM-dd");
        foreach (var tab in new[] { alice, aliceSecondTab })
        {
            var message = await tab.NextAsync(TimeSpan.FromSeconds(10));
            Assert.Equal([day], message.GetProperty("days").EnumerateArray().Select(d => d.GetString()).ToArray());
            Assert.DoesNotContain("Live test", message.GetRawText()); // no titles, no content: only the days
        }

        // Nobody else hears about it.
        Assert.Null(await bob.NextOrNullAsync(TimeSpan.FromSeconds(2)));
        Assert.Null(await carol.NextOrNullAsync(TimeSpan.FromMilliseconds(200)));

        // A resend of the same activity (duplicates only) is not announced again.
        var again = await device.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[] { new { source = "Desktop", startedAt = start, endedAt = start.AddMinutes(5), app = "EXCEL", title = "Live test Jansen.xlsx", contentHash = new string('a', 64) } },
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        await alice.NextAsync(TimeSpan.FromSeconds(10)); // first time with this hash: accepted
        await device.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[] { new { source = "Desktop", startedAt = start, endedAt = start.AddMinutes(5), app = "EXCEL", title = "Live test Jansen.xlsx", contentHash = new string('a', 64) } },
        }, Ct);
        Assert.Null(await alice.NextOrNullAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task The_hub_refuses_anonymous_callers_unfinished_sign_ins_and_devices()
    {
        app.SkipIfUnavailable();

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => ConnectAsync(cookie: null));

        // Password only, MFA not done yet: no live updates either.
        await Assert.ThrowsAnyAsync<HttpRequestException>(async () => await ConnectAsync(await SessionCookieAsync(TestApp.DaveA)));

        // A device token is for sending activity, not for watching.
        var device = await PairAsync(await app.SignInAsync(TestApp.AliceA));
        var token = await AccessTokenAsync(device);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => ConnectAsync(cookie: null, bearer: token));
    }

    /// <summary>A hub connection over the test server (long polling: the test server has no real sockets).</summary>
    private async Task<Listener> ConnectAsync(string? cookie, string? bearer = null)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl("https://localhost/hubs/work", o =>
            {
                o.HttpMessageHandlerFactory = _ => app.Factory.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                o.Headers["X-CSRF"] = "1";
                if (cookie is not null) o.Headers["Cookie"] = cookie;
                if (bearer is not null) o.AccessTokenProvider = () => Task.FromResult<string?>(bearer);
            })
            .Build();
        var listener = new Listener(connection);
        await connection.StartAsync(Ct);
        return listener;
    }

    private sealed class Listener : IAsyncDisposable
    {
        private readonly HubConnection _connection;
        private readonly Channel<JsonElement> _messages = Channel.CreateUnbounded<JsonElement>();

        public Listener(HubConnection connection)
        {
            _connection = connection;
            connection.On<JsonElement>("activityChanged", m => _messages.Writer.TryWrite(m));
        }

        public async Task<JsonElement> NextAsync(TimeSpan timeout) =>
            await NextOrNullAsync(timeout) ?? throw new TimeoutException("No live update arrived.");

        public async Task<JsonElement?> NextOrNullAsync(TimeSpan timeout)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            cts.CancelAfter(timeout);
            try { return await _messages.Reader.ReadAsync(cts.Token); }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested) { return null; }
        }

        public ValueTask DisposeAsync() => _connection.DisposeAsync();
    }

    /// <summary>Signs in like the browser and returns the session cookie, to hand to the hub client.</summary>
    private async Task<string> SessionCookieAsync(string email)
    {
        var client = app.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add("X-CSRF", "1");

        var login = await client.PostAsJsonAsync("/bff/login", new { email, password = TestApp.Password }, Ct);
        login.EnsureSuccessStatusCode();
        var cookies = Cookies(login);
        if ((await login.Content.ReadFromJsonAsync<StatusBody>(Ct))!.Status != "mfa_required") return Header(cookies);

        using var mfa = new HttpRequestMessage(HttpMethod.Post, "/bff/login/mfa")
        {
            Content = JsonContent.Create(new { code = await app.CurrentTotpAsync(email) }),
        };
        mfa.Headers.Add("Cookie", Header(cookies));
        var done = await client.SendAsync(mfa, Ct);
        done.EnsureSuccessStatusCode();
        return Header(Cookies(done));
    }

    private static Dictionary<string, string> Cookies(HttpResponseMessage response) =>
        (response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
            .Select(v => v.Split(';', 2)[0].Split('=', 2))
            .Where(kv => kv.Length == 2 && kv[1].Length > 0)
            .ToDictionary(kv => kv[0], kv => kv[1]);

    private static string Header(Dictionary<string, string> cookies) => string.Join("; ", cookies.Select(kv => $"{kv.Key}={kv.Value}"));

    private async Task<CredentialBody> PairAsync(HttpClient user)
    {
        var code = (await (await user.PostAsync("/api/devices/enrolment-codes", null, Ct)).Content.ReadFromJsonAsync<CodeBody>(Ct))!;
        var enrol = await app.CreateClient().PostAsJsonAsync("/api/devices/enrol",
            new { code = code.Code, name = "Live test", kind = "Desktop", platform = "test" }, Ct);
        Assert.Equal(HttpStatusCode.OK, enrol.StatusCode);
        return (await enrol.Content.ReadFromJsonAsync<CredentialBody>(Ct))!;
    }

    private async Task<string> AccessTokenAsync(CredentialBody device)
    {
        var token = await app.CreateClient(csrfHeader: false).PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = DeviceGrant,
            ["client_id"] = "maentl-desktop",
            ["tenant_id"] = device.TenantId.ToString(),
            ["device_id"] = device.DeviceId.ToString(),
            ["device_secret"] = device.DeviceSecret,
        }), Ct);
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        return (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString()!;
    }

    private async Task<HttpClient> DeviceClientAsync(CredentialBody device)
    {
        var client = app.CreateClient(csrfHeader: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(device));
        return client;
    }
}
