using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;

namespace Maentl.Tests.Integration;

/// <summary>
/// Connecting to the firm's Microsoft 365: who may, what Microsoft is asked, what is stored, and that
/// withdrawing leaves nothing. The real library talks to FakeMicrosoft.
/// </summary>
public sealed class Microsoft365Tests(TestApp app) : IClassFixture<TestApp>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Directory = Guid.Parse("d1111111-1111-4111-8111-111111111111");

    private sealed record Mine(string Status, string? Account, DateTime? ConnectedAt);
    private sealed record Firm(bool Available, Guid? DirectoryId, DateTime? SwitchedOnAt, string? ApprovalUrl);

    private FakeMicrosoft Microsoft => app.Microsoft;

    // Every test starts with a firm that has it switched off, and a Microsoft that works.
    public async ValueTask InitializeAsync()
    {
        if (!app.Available) return;
        (Microsoft.Error, Microsoft.Down, Microsoft.Meanwhile, Microsoft.Scope) = (null, false, null, FakeMicrosoft.DefaultScope);
        await app.ScalarAsync<long>("WITH gone AS (DELETE FROM \"MicrosoftDirectories\" RETURNING 1) SELECT count(*) FROM gone");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static async Task<T> OkAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private static async Task RefusedAsync(HttpStatusCode status, string says, HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(status == response.StatusCode && text.Contains(says), $"{(int)response.StatusCode}: {text}");
        Assert.DoesNotContain("secret-detail", text); // Microsoft's own words stay with us
    }

    private async Task<HttpClient> SwitchOnAsync(string admin = TestApp.AdamA, Guid? directory = null)
    {
        var client = await app.SignInAsync(admin);
        await OkAsync<Firm>(await client.PutAsJsonAsync("/api/firm/microsoft365", new { directoryId = directory ?? Directory }, Ct));
        return client;
    }

    private static async Task<Dictionary<string, string>> StartAsync(HttpClient client)
    {
        var started = await OkAsync<JsonElement>(await client.PostAsync("/api/microsoft365/start", null, Ct));
        var url = new Uri(started.GetProperty("url").GetString()!);
        var query = QueryHelpers.ParseQuery(url.Query).ToDictionary(p => p.Key, p => p.Value.ToString());
        query["(address)"] = url.GetLeftPart(UriPartial.Path);
        return query;
    }

    private string Code(string name, Guid? directory = null, Guid? id = null)
    {
        var code = "1.AXo~" + Guid.NewGuid().ToString("N") + ".code";
        Microsoft.Codes[code] = new(directory ?? Directory, id ?? Guid.NewGuid(), name);
        return code;
    }

    private static Task<HttpResponseMessage> CompleteAsync(HttpClient client, string code, string state) =>
        client.PostAsJsonAsync("/api/microsoft365/complete", new { code, state }, Ct);

    private async Task<Mine> ConnectAsync(HttpClient client, string name, Guid? id = null) =>
        await OkAsync<Mine>(await CompleteAsync(client, Code(name, id: id), (await StartAsync(client))["state"]));

    private static async Task<Mine> MineAsync(HttpClient client) => (await client.GetFromJsonAsync<Mine>("/api/microsoft365", Ct))!;

    private Task<long> StoredAsync() => app.ScalarAsync<long>("SELECT count(*) FROM \"MicrosoftConnections\"");

    [Fact]
    public async Task Microsoft_is_asked_for_two_read_only_permissions_in_the_firms_own_directory()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        Assert.Equal("Off", (await MineAsync(alice)).Status);
        await RefusedAsync(HttpStatusCode.Conflict, "not switched", await alice.PostAsync("/api/microsoft365/start", null, Ct));

        var adam = await SwitchOnAsync();
        var firm = (await adam.GetFromJsonAsync<Firm>("/api/firm/microsoft365", Ct))!;
        var approval = new Uri(firm.ApprovalUrl!);
        Assert.Equal($"https://login.microsoftonline.com/{Directory}/v2.0/adminconsent", approval.GetLeftPart(UriPartial.Path));
        var asked = QueryHelpers.ParseQuery(approval.Query);
        const string graph = "https://graph.microsoft.com/";
        Assert.Equal($"{graph}Calendars.ReadBasic {graph}Mail.ReadBasic", asked["scope"]);
        Assert.Equal("https://localhost/microsoft365/approved", asked["redirect_uri"]);

        Assert.Equal("NotConnected", (await MineAsync(alice)).Status);
        var response = await alice.PostAsync("/api/microsoft365/start", null, Ct);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Host-midiora-m365="));
        foreach (var part in new[] { "secure", "httponly", "samesite=strict", "path=/", "max-age=600" }) Assert.Contains(part, cookie);

        var start = await StartAsync(alice);
        Assert.Equal($"https://login.microsoftonline.com/{Directory}/oauth2/v2.0/authorize", start["(address)"]);
        Assert.Equal(["email", graph + "Calendars.ReadBasic", graph + "Mail.ReadBasic", "offline_access", "openid", "profile"],
            start["scope"].Split(' ').Append("email").Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(("code", "fragment", "S256", "https://localhost/microsoft365"),
            (start["response_type"], start["response_mode"], start["code_challenge_method"], start["redirect_uri"]));

        var code = Code("alice@firm-a.example");
        Assert.Equal(("Connected", "alice@firm-a.example"), await OkAsync<Mine>(await CompleteAsync(alice, code, start["state"])) is var m ? (m.Status, m.Account) : default);

        // The exchange: the firm's directory, the code with its PKCE proof, and our certificate instead of a secret.
        var (url, form) = Microsoft.Requests.Last();
        Assert.Equal($"https://login.microsoftonline.com/{Directory}/oauth2/v2.0/token", url.GetLeftPart(UriPartial.Path));
        Assert.Equal(start["code_challenge"], WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))));
        Assert.False(form.ContainsKey("client_secret"));
        var header = JsonDocument.Parse(WebEncoders.Base64UrlDecode(form["client_assertion"].Split('.')[0])).RootElement;
        Assert.StartsWith("PS", header.GetProperty("alg").GetString()!);
    }

    [Fact]
    public async Task The_database_holds_no_readable_token_and_the_audit_log_none_at_all()
    {
        app.SkipIfUnavailable();
        await SwitchOnAsync();
        var alice = await app.SignInAsync(TestApp.AliceA);
        await ConnectAsync(alice, "alice@firm-a.example");
        var stored = await app.ScalarAsync<string>("SELECT \"Tokens\" FROM \"MicrosoftConnections\"");
        Assert.StartsWith("CfDJ8", stored);
        Assert.DoesNotContain("refresh-", stored);
        Assert.DoesNotContain("refresh-", Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(stored)));

        Assert.NotEqual(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"AuditEvents\" WHERE \"EntityType\" = 'MicrosoftConnection' AND \"Action\" = 'Created' AND \"After\" ->> 'AccountName' = 'alice@firm-a.example'"));
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"AuditEvents\" WHERE \"After\"::text LIKE '%CfDJ8%' OR \"Before\"::text LIKE '%CfDJ8%' OR \"After\"::text LIKE '%Tokens%'"));

        // Copied to a colleague's row it does not open: that person has to connect again.
        var sam = await app.SignInAsync(TestApp.SamA);
        await ConnectAsync(sam, "sam@firm-a.example");
        var samId = await app.UserIdAsync(TestApp.SamA);
        await app.ScalarAsync<int>($"UPDATE \"MicrosoftConnections\" SET \"Tokens\" = '{stored}' WHERE \"UserId\" = '{samId}' RETURNING 1");
        var before = Microsoft.Requests.Count;
        Assert.Equal("ReconnectNeeded", (await OkAsync<Mine>(await sam.PostAsync("/api/microsoft365/check", null, Ct))).Status);
        Assert.Equal(before, Microsoft.Requests.Count);
        Assert.Equal("Connected", (await ConnectAsync(sam, "sam@firm-a.example")).Status);
    }

    [Fact]
    public async Task A_check_renews_the_tokens_and_notices_when_Microsoft_withdrew_them()
    {
        app.SkipIfUnavailable();
        await SwitchOnAsync();
        var alice = await app.SignInAsync(TestApp.AliceA);
        await ConnectAsync(alice, "alice@firm-a.example");
        Task<string> Stored() => app.ScalarAsync<string>("SELECT \"Tokens\" FROM \"MicrosoftConnections\"");
        var first = await Stored();

        for (var i = 0; i < 2; i++) // the second time with the token the first one brought
            Assert.Equal("Connected", (await OkAsync<Mine>(await alice.PostAsync("/api/microsoft365/check", null, Ct))).Status);
        var used = Microsoft.Requests.TakeLast(2).Select(r => r.Form["refresh_token"]).ToList();
        Assert.NotEqual(used[0], used[1]);
        Assert.NotEqual(first, await Stored());

        // Microsoft away: nothing changes, and it works again later.
        Microsoft.Down = true;
        await RefusedAsync(HttpStatusCode.Conflict, "could not be reached", await alice.PostAsync("/api/microsoft365/check", null, Ct));
        Microsoft.Down = false;
        Assert.Equal("Connected", (await MineAsync(alice)).Status);

        Microsoft.Error = "invalid_grant";
        Assert.Equal("ReconnectNeeded", (await OkAsync<Mine>(await alice.PostAsync("/api/microsoft365/check", null, Ct))).Status);
        Assert.Equal("ReconnectNeeded", (await MineAsync(alice)).Status);

        // Someone who disconnects during a check stays disconnected.
        Microsoft.Error = null;
        await ConnectAsync(alice, "alice@firm-a.example");
        Microsoft.Meanwhile = async () => (await alice.DeleteAsync("/api/microsoft365", Ct)).EnsureSuccessStatusCode();
        Assert.Equal("NotConnected", (await OkAsync<Mine>(await alice.PostAsync("/api/microsoft365/check", null, Ct))).Status);
        Assert.Equal(0L, await StoredAsync());
    }

    [Fact]
    public async Task Switching_it_off_deletes_every_connection_also_one_being_made()
    {
        app.SkipIfUnavailable();
        var adam = await SwitchOnAsync();
        var carol = await SwitchOnAsync(TestApp.CarolB); // another firm
        var alice = await app.SignInAsync(TestApp.AliceA);
        var sam = await app.SignInAsync(TestApp.SamA);
        await ConnectAsync(alice, "alice@firm-a.example");
        await ConnectAsync(sam, "sam@firm-a.example");
        await ConnectAsync(carol, "carol@firm-b.example");

        // Not to another directory while people are connected to this one.
        await RefusedAsync(HttpStatusCode.Conflict, "Switch it off first", await adam.PutAsJsonAsync("/api/firm/microsoft365", new { directoryId = Guid.NewGuid() }, Ct));
        Assert.Equal(3L, await StoredAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await adam.DeleteAsync("/api/firm/microsoft365", Ct)).StatusCode);
        Assert.Equal("Off", (await MineAsync(alice)).Status);
        Assert.Equal("Connected", (await MineAsync(carol)).Status);
        Assert.Equal(1L, await StoredAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await alice.PostAsync("/api/microsoft365/check", null, Ct)).StatusCode);

        // Withdrawn while Microsoft was answering.
        await SwitchOnAsync();
        var state = (await StartAsync(alice))["state"];
        Microsoft.Meanwhile = async () =>
        {
            Microsoft.Meanwhile = null;
            (await adam.DeleteAsync("/api/firm/microsoft365", Ct)).EnsureSuccessStatusCode();
        };
        await RefusedAsync(HttpStatusCode.Conflict, "just switched Microsoft 365 off", await CompleteAsync(alice, Code("alice@firm-a.example"), state));
        Assert.Equal(1L, await StoredAsync());
    }

    [Fact]
    public async Task Opting_out_leaving_and_changing_roles_delete_the_connection()
    {
        app.SkipIfUnavailable();
        var adam = await SwitchOnAsync();
        var alice = await app.SignInAsync(TestApp.AliceA);
        await ConnectAsync(alice, "alice@firm-a.example");
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync("/api/microsoft365", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync("/api/microsoft365", Ct)).StatusCode); // twice is fine
        Assert.Equal("NotConnected", (await MineAsync(alice)).Status);
        Assert.Equal(0L, await StoredAsync());

        await ConnectAsync(alice, "alice@firm-a.example"); // stays, whatever happens to the others
        var leaver = await app.AddUserAsync("leaver365@a.test", UserRole.Consultant);
        await ConnectAsync(await app.SignInAsync("leaver365@a.test"), "leaver@firm-a.example");
        Assert.Equal(2L, await StoredAsync());
        (await adam.PostAsync($"/api/users/{leaver}/deactivate", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(1L, await StoredAsync());

        await app.AddUserAsync("mover365@a.test", UserRole.Consultant);
        await ConnectAsync(await app.SignInAsync("mover365@a.test"), "mover@firm-a.example");
        async Task RolesAsync(params string[] roles) => (await adam.PostAsJsonAsync("/api/users",
            new { email = "mover365@a.test", displayName = "mover365@a.test", roles }, Ct)).EnsureSuccessStatusCode();
        await RolesAsync("Assistant");
        Assert.Equal(2L, await StoredAsync());
        await RolesAsync("Admin"); // no client work any more
        Assert.Equal(1L, await StoredAsync());
        Assert.Equal("Connected", (await MineAsync(alice)).Status);
    }

    [Fact]
    public async Task Only_the_sign_in_started_here_by_this_person_a_moment_ago_counts()
    {
        app.SkipIfUnavailable();
        await SwitchOnAsync();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var sam = await app.SignInAsync(TestApp.SamA);
        const string wrong = "not the one you started";

        // An attacker's code and state, sent to Alice: she never started it.
        var foreign = (await StartAsync(sam))["state"];
        await RefusedAsync(HttpStatusCode.BadRequest, wrong, await CompleteAsync(alice, Code("sam@firm-a.example"), foreign));
        await StartAsync(alice);
        await RefusedAsync(HttpStatusCode.BadRequest, wrong, await CompleteAsync(alice, Code("sam@firm-a.example"), foreign));

        // The refusal used up Alice's own start as well.
        var state = (await StartAsync(alice))["state"];
        await RefusedAsync(HttpStatusCode.BadRequest, wrong, await CompleteAsync(alice, Code("a"), new string('x', 43)));
        await RefusedAsync(HttpStatusCode.BadRequest, wrong, await CompleteAsync(alice, Code("a"), state));

        state = (await StartAsync(alice))["state"];
        app.Clock.Ahead += TimeSpan.FromMinutes(11);
        await RefusedAsync(HttpStatusCode.BadRequest, wrong, await CompleteAsync(alice, Code("a"), state));
        app.Clock.Ahead -= TimeSpan.FromMinutes(11);

        // A code that is not one never leaves for Microsoft.
        var asked = Microsoft.Requests.Count;
        state = (await StartAsync(alice))["state"];
        foreach (var bad in new[] { "", "a b", "a&grant_type=x", "a\r\nb", new string('a', 8001) })
            Assert.Equal(HttpStatusCode.BadRequest, (await CompleteAsync(alice, bad, state)).StatusCode);
        Assert.Equal(asked, Microsoft.Requests.Count);
        Assert.Equal(0L, await StoredAsync());
    }

    [Fact]
    public async Task The_wrong_account_or_the_wrong_permissions_are_not_stored()
    {
        app.SkipIfUnavailable();
        await SwitchOnAsync();
        var alice = await app.SignInAsync(TestApp.AliceA);
        async Task<HttpResponseMessage> TryAsync(string code) => await CompleteAsync(alice, code, (await StartAsync(alice))["state"]);

        await RefusedAsync(HttpStatusCode.Forbidden, "not in your firm", await TryAsync(Code("x@other.example", directory: Guid.NewGuid())));
        await RefusedAsync(HttpStatusCode.BadRequest, "did not accept", await TryAsync("unknown-code"));

        Microsoft.Scope = "openid profile https://graph.microsoft.com/Calendars.ReadBasic";
        await RefusedAsync(HttpStatusCode.Conflict, "both permissions", await TryAsync(Code("alice@firm-a.example")));
        Microsoft.Scope = FakeMicrosoft.DefaultScope + " https://graph.microsoft.com/Mail.Read";
        await RefusedAsync(HttpStatusCode.Conflict, "more access than it asks for", await TryAsync(Code("alice@firm-a.example")));
        Microsoft.Scope = FakeMicrosoft.DefaultScope;
        Microsoft.Down = true;
        await RefusedAsync(HttpStatusCode.Conflict, "could not complete", await TryAsync(Code("alice@firm-a.example")));
        Microsoft.Down = false;
        Assert.Equal(0L, await StoredAsync());

        // One Microsoft account belongs to one person.
        var sam = await app.SignInAsync(TestApp.SamA);
        var id = Guid.NewGuid();
        await ConnectAsync(sam, "sam@firm-a.example", id);
        await RefusedAsync(HttpStatusCode.Conflict, "already connected", await TryAsync(Code("sam@firm-a.example", id: id)));
        Assert.Equal(1L, await StoredAsync());
    }

    [Fact]
    public async Task Only_a_real_directory_can_be_switched_on()
    {
        app.SkipIfUnavailable();
        var adam = await app.SignInAsync(TestApp.AdamA);
        foreach (var bad in new object?[] { null, "", "common", "firm-a.example", Guid.Empty, "9188040d-6c67-4c5b-b112-36a304b66dad" })
            Assert.Equal(HttpStatusCode.BadRequest, (await adam.PutAsJsonAsync("/api/firm/microsoft365", new { directoryId = bad }, Ct)).StatusCode);
        Assert.Null((await adam.GetFromJsonAsync<Firm>("/api/firm/microsoft365", Ct))!.DirectoryId);
    }

    [Fact]
    public async Task The_client_for_Microsoft_talks_to_that_host_only()
    {
        using var client = new MicrosoftHttp(new FakeMicrosoft()).GetHttpClient();
        foreach (var url in new[] { "http://login.microsoftonline.com/x", "https://login.microsoftonline.com.evil.example/x", "https://graph.microsoft.com/x", "https://login.microsoftonline.com:444/x" })
            Assert.Contains("Refused", (await Assert.ThrowsAsync<HttpRequestException>(() => client.PostAsync(url, new StringContent("a=b"), Ct))).Message);
    }

    [Theory]
    [InlineData("not-an-id", "https://app.example/microsoft365", false)]
    [InlineData("c1111111-1111-4111-8111-111111111111", "http://app.example/microsoft365", true)]
    [InlineData("c1111111-1111-4111-8111-111111111111", "http://localhost:8080/microsoft365", false)]
    [InlineData("c1111111-1111-4111-8111-111111111111", "https://app.example/elsewhere", false)]
    [InlineData("c1111111-1111-4111-8111-111111111111", null, false)]
    public void A_wrong_registration_stops_the_start(string id, string? redirect, bool local)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Microsoft365:ClientId"] = id, ["Microsoft365:RedirectUri"] = redirect,
        }).Build();
        Assert.Throws<InvalidOperationException>(() => MicrosoftApp.Load(config, local));
        Assert.Null(MicrosoftApp.Load(new ConfigurationBuilder().Build(), local));
    }
}
