using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Maentl.Tests.Integration;

/// <summary>
/// Capture clients: pairing with a one-time code, the device's own credential and token, what
/// that token may reach, revocation, and the rules on what a device may send. Also internal time.
/// </summary>
public sealed class DeviceTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string DeviceGrant = "urn:midiora:params:oauth:grant-type:device_credential";

    private sealed record CodeBody(string Code, DateTime ExpiresAt);
    private sealed record CredentialBody(Guid TenantId, Guid DeviceId, string DeviceSecret, string UserEmail);
    private sealed record DeviceBody(Guid Id, Guid UserId, string Name, string Kind, DateTime? RevokedAt);
    private sealed record SessionBody(Guid DeviceId, string DeviceName, string Kind, string UserEmail, string[] BrowserDomains);
    private sealed record BatchBody(int Accepted, int Duplicates);
    private sealed record EntryBody(Guid Id, bool IsBillable, decimal? ChargedAmount, string? ServiceTypeName, bool IsInternal);

    private async Task<CredentialBody> PairAsync(HttpClient user, string kind = "Desktop")
    {
        var code = (await (await user.PostAsync("/api/devices/enrolment-codes", null, Ct)).Content.ReadFromJsonAsync<CodeBody>(Ct))!;
        Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", code.Code); // no 0/O, 1/I

        // Typed loosely on the device: lowercase, no dash.
        var enrol = await app.CreateClient().PostAsJsonAsync("/api/devices/enrol",
            new { code = code.Code.Replace("-", "").ToLowerInvariant(), name = "Test " + kind, kind, platform = "test" }, Ct);
        Assert.Equal(HttpStatusCode.OK, enrol.StatusCode);
        return (await enrol.Content.ReadFromJsonAsync<CredentialBody>(Ct))!;
    }

    private async Task<HttpResponseMessage> RequestTokenAsync(CredentialBody device, string clientId = "maentl-desktop", Guid? tenant = null, string? secret = null) =>
        await app.CreateClient(csrfHeader: false).PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = DeviceGrant,
            ["client_id"] = clientId,
            ["tenant_id"] = (tenant ?? device.TenantId).ToString(),
            ["device_id"] = device.DeviceId.ToString(),
            ["device_secret"] = secret ?? device.DeviceSecret,
        }), Ct);

    // A device client: bearer token only, no cookie, no CSRF header (bearer requests do not need it).
    private async Task<HttpClient> DeviceClientAsync(CredentialBody device, string clientId = "maentl-desktop")
    {
        var token = await RequestTokenAsync(device, clientId);
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        var accessToken = (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString();

        var client = app.CreateClient(csrfHeader: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static object Batch(string source, string title = "Jansen IB 2025.xlsx", params string[] signals)
    {
        var start = DateTime.UtcNow.AddMinutes(-Random.Shared.Next(20, 600));
        return new
        {
            activities = new[]
            {
                new
                {
                    source, startedAt = start, endedAt = start.AddMinutes(5), app = "EXCEL.EXE", title,
                    reference = @"\\Klanten\1001 Jansen\2025\IB", signals,
                },
            },
        };
    }

    [Fact]
    public async Task Paired_device_sends_activity_with_its_own_token_and_reaches_nothing_else()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var credential = await PairAsync(alice);
        Assert.Equal(TestApp.AliceA, credential.UserEmail);

        var device = await DeviceClientAsync(credential);
        var session = await device.GetFromJsonAsync<SessionBody>("/api/ingest/session", Json, Ct);
        Assert.Equal(TestApp.AliceA, session!.UserEmail);
        Assert.Contains("belastingdienst.nl", session.BrowserDomains); // the firm's list for the extension

        var sent = await device.PostAsJsonAsync("/api/ingest/activities", Batch("Desktop", signals: ["client:1001", "kvk:12345678"]), Json, Ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal(1, (await sent.Content.ReadFromJsonAsync<BatchBody>(Ct))!.Accepted);

        // The device token opens the ingest endpoints only.
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync("/api/clients", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync("/api/time-entries", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsync("/api/devices/enrolment-codes", null, Ct)).StatusCode);

        // The device shows up for its owner, with a last-seen time.
        var mine = await alice.GetFromJsonAsync<DeviceBody[]>("/api/devices", Json, Ct);
        Assert.Contains(mine!, d => d.Id == credential.DeviceId && d.RevokedAt == null);
    }

    private sealed record ExclusionBody(string[] ExcludedApps);
    private sealed record CountsBody(int Accepted, int Excluded);

    [Fact]
    public async Task Programs_the_firm_never_records_are_not_stored()
    {
        app.SkipIfUnavailable();
        async Task<HttpResponseMessage> SaveAsync(HttpClient who, params string?[] apps) => await who.PutAsJsonAsync("/api/firm/settings", new { excludedApps = apps }, Ct);
        async Task<string[]> ListAsync(HttpClient who, string url = "/api/firm/settings") => (await who.GetFromJsonAsync<ExclusionBody>(url, Json, Ct))!.ExcludedApps;
        static object Block(string program) { var at = DateTime.UtcNow.AddMinutes(-Random.Shared.Next(20, 600)); return new { source = "Desktop", startedAt = at, endedAt = at.AddMinutes(5), app = program, title = "Private " + program }; }

        var carol = await app.SignInAsync(TestApp.CarolB);
        var alice = await app.SignInAsync(TestApp.AliceA);
        try
        {
            Assert.Empty(await ListAsync(carol));

            // One spelling, sorted, no doubles.
            Assert.Equal(HttpStatusCode.OK, (await SaveAsync(carol, "Spotify.exe", @"C:\Program Files\Signal\Signal.exe", "SIGNAL", " ")).StatusCode);
            Assert.Equal(["signal", "spotify"], await ListAsync(carol));
            Assert.Empty(await ListAsync(alice)); // another firm

            var device = await DeviceClientAsync(await PairAsync(carol));
            Assert.Equal(["signal", "spotify"], await ListAsync(device, "/api/ingest/session"));

            // An older tray app sends them anyway.
            var sent = await device.PostAsJsonAsync("/api/ingest/activities", new { activities = new[] { Block("Signal"), Block("SPOTIFY.EXE"), Block("EXCEL") } }, Json, Ct);
            Assert.Equal(new CountsBody(1, 2), await sent.Content.ReadFromJsonAsync<CountsBody>(Json, Ct));
            Assert.Equal(0, await app.ScalarAsync<long>("SELECT count(*) FROM \"ActivityEvents\" WHERE \"Title\" IN ('Private Signal', 'Private SPOTIFY.EXE')"));

            // The other firm still records it.
            var other = await DeviceClientAsync(await PairAsync(alice));
            sent = await other.PostAsJsonAsync("/api/ingest/activities", new { activities = new[] { Block("Signal") } }, Json, Ct);
            Assert.Equal(new CountsBody(1, 0), await sent.Content.ReadFromJsonAsync<CountsBody>(Json, Ct));

            // Refused, and the list stays as it was. A browser would still be recorded by the extension.
            foreach (var wrong in new[] { "<script>", "a|b", "si\u200bgnal", "a\nb", "a,b", "chrome", "MSEDGE.exe", new string('a', 101), new string('a', 5000) })
                Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(carol, wrong)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(carol, [null])).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(carol, [.. Enumerable.Range(0, 101).Select(i => "app" + i)])).StatusCode);
            foreach (var who in new[] { alice, await app.SignInAsync(TestApp.PaulaA), device })
                Assert.Equal(HttpStatusCode.Forbidden, (await SaveAsync(who, "excel")).StatusCode);
            Assert.Equal(["signal", "spotify"], await ListAsync(carol));

            // Who changed it, and into what, is in the firm's log.
            Assert.Equal(1, await app.ScalarAsync<long>($"SELECT count(*) FROM \"AuditEvents\" WHERE \"TenantId\" = '{TestApp.FirmB}' AND \"ActorEmail\" = '{TestApp.CarolB}' AND \"After\"::text LIKE '%ExcludedApps%spotify%'"));
        }
        finally
        {
            await SaveAsync(carol);
        }
        Assert.Empty(await ListAsync(carol));
    }

    [Fact]
    public async Task Reading_documents_is_on_until_a_firm_admin_switches_it_off_for_that_firm()
    {
        app.SkipIfUnavailable();
        async Task<HttpStatusCode> SetAsync(HttpClient who, object? read) => (await who.PutAsJsonAsync("/api/firm/settings", new { readDocuments = read }, Ct)).StatusCode;
        async Task<bool> SaysAsync(HttpClient who, string url = "/api/firm/settings") => (await who.GetFromJsonAsync<JsonElement>(url, Json, Ct)).GetProperty("readDocuments").GetBoolean();
        var (carol, alice) = (await app.SignInAsync(TestApp.CarolB), await app.SignInAsync(TestApp.AliceA));
        var (hers, other) = (await DeviceClientAsync(await PairAsync(carol)), await DeviceClientAsync(await PairAsync(alice)));
        try
        {
            Assert.True(await SaysAsync(hers, "/api/ingest/session"));
            Assert.Equal(HttpStatusCode.OK, await SetAsync(carol, false));
            Assert.False(await SaysAsync(carol) || await SaysAsync(hers, "/api/ingest/session"));
            Assert.True(await SaysAsync(alice) && await SaysAsync(other, "/api/ingest/session")); // another firm

            // Only an admin, only yes or no, and another setting leaves it alone.
            foreach (var who in new[] { alice, await app.SignInAsync(TestApp.PaulaA), hers }) Assert.Equal(HttpStatusCode.Forbidden, await SetAsync(who, true));
            foreach (var wrong in new object[] { "true", 1, "yes", new[] { true } }) Assert.Equal(HttpStatusCode.BadRequest, await SetAsync(carol, wrong));
            Assert.Equal(HttpStatusCode.OK, await SetAsync(carol, null));
            Assert.Equal(HttpStatusCode.OK, (await carol.PutAsJsonAsync("/api/firm/settings", new { partnerSelfApproval = false }, Ct)).StatusCode);
            Assert.False(await SaysAsync(hers, "/api/ingest/session"));

            Assert.Equal(1, await app.ScalarAsync<long>($"SELECT count(*) FROM \"AuditEvents\" WHERE \"TenantId\" = '{TestApp.FirmB}' AND \"ActorEmail\" = '{TestApp.CarolB}' AND \"After\"::text LIKE '%ReadDocuments%false%'"));
        }
        finally { Assert.Equal(HttpStatusCode.OK, await SetAsync(carol, true)); }
    }

    [Fact]
    public async Task Pairing_code_works_once()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var code = (await (await alice.PostAsync("/api/devices/enrolment-codes", null, Ct)).Content.ReadFromJsonAsync<CodeBody>(Ct))!;

        var body = new { code = code.Code, name = "Laptop", kind = "Desktop" };
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().PostAsJsonAsync("/api/devices/enrol", body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.CreateClient().PostAsJsonAsync("/api/devices/enrol", body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.CreateClient().PostAsJsonAsync("/api/devices/enrol",
            new { code = "ABCD-EFGH", name = "Guess", kind = "Desktop" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Revoked_device_is_refused_at_once()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var credential = await PairAsync(alice);
        var device = await DeviceClientAsync(credential);

        Assert.Equal(HttpStatusCode.NoContent, (await alice.PostAsync($"/api/devices/{credential.DeviceId}/revoke", null, Ct)).StatusCode);

        // Its still-valid access token stops working, and it cannot get a new one.
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsJsonAsync("/api/ingest/activities", Batch("Desktop"), Json, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestTokenAsync(credential)).StatusCode);
    }

    /// <summary>Found by the automatic scan (F44): this gave an error 500.</summary>
    [Fact]
    public async Task Pairing_inside_a_session_is_refused_and_leaves_the_code_unused()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var code = (await (await alice.PostAsync("/api/devices/enrolment-codes", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();
        var request = new { code, name = "Laptop", kind = "Desktop" };
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsJsonAsync("/api/devices/enrol", request, Json, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().PostAsJsonAsync("/api/devices/enrol", request, Json, Ct)).StatusCode);
    }

    [Fact]
    public async Task Wrong_secret_or_other_firm_gets_no_token()
    {
        app.SkipIfUnavailable();
        var credential = await PairAsync(await app.SignInAsync(TestApp.AliceA));

        Assert.Equal(HttpStatusCode.BadRequest, (await RequestTokenAsync(credential, secret: "not-the-secret")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestTokenAsync(credential, tenant: TestApp.FirmB)).StatusCode);
    }

    [Fact]
    public async Task Extension_can_only_send_browser_activity()
    {
        app.SkipIfUnavailable();
        var credential = await PairAsync(await app.SignInAsync(TestApp.AliceA), kind: "BrowserExtension");
        var extension = await DeviceClientAsync(credential, clientId: "maentl-extension");

        Assert.Equal(HttpStatusCode.Forbidden, (await extension.PostAsJsonAsync("/api/ingest/activities", Batch("Desktop"), Json, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await extension.PostAsJsonAsync("/api/ingest/activities", Batch("Browser"), Json, Ct)).StatusCode);
    }

    [Fact]
    public async Task Only_the_owner_or_a_firm_admin_manages_a_device()
    {
        app.SkipIfUnavailable();
        var credential = await PairAsync(await app.SignInAsync(TestApp.AliceA));

        // A manager of the same firm is not the owner and not a firm admin.
        var bob = await app.SignInAsync(TestApp.BobA);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/devices/{credential.DeviceId}/revoke", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/devices/firm", Ct)).StatusCode);

        // The admin of another firm does not see it and cannot revoke it.
        var carol = await app.SignInAsync(TestApp.CarolB);
        var firmB = await carol.GetFromJsonAsync<DeviceBody[]>("/api/devices/firm", Json, Ct);
        Assert.DoesNotContain(firmB!, d => d.Id == credential.DeviceId);
        Assert.Equal(HttpStatusCode.NotFound, (await carol.PostAsync($"/api/devices/{credential.DeviceId}/revoke", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Bsns_never_get_stored_from_activity()
    {
        app.SkipIfUnavailable();
        var device = await DeviceClientAsync(await PairAsync(await app.SignInAsync(TestApp.AliceA)));

        // 111222333 passes the elfproef.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await device.PostAsJsonAsync("/api/ingest/activities", Batch("Desktop", signals: ["name:111222333"]), Json, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await device.PostAsJsonAsync("/api/ingest/activities", Batch("Desktop", signals: ["no format"]), Json, Ct)).StatusCode);

        var title = "Aangifte 1112 22 333 Jansen.pdf";
        Assert.Equal(HttpStatusCode.OK, (await device.PostAsJsonAsync("/api/ingest/activities", Batch("Desktop", title), Json, Ct)).StatusCode);
        var stored = await app.ScalarAsync<long>("""SELECT count(*) FROM "ActivityEvents" WHERE "Title" LIKE '%1112%333%'""");
        Assert.Equal(0, stored);
    }

    [Fact]
    public async Task A_browser_window_from_the_tray_app_is_stored_without_its_page_title()
    {
        app.SkipIfUnavailable();
        var device = await DeviceClientAsync(await PairAsync(await app.SignInAsync(TestApp.AliceA)));
        var start = DateTime.UtcNow.AddMinutes(-15);
        string Hash(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        string browser = Hash($"browser {start.Ticks}"), excel = Hash($"excel {start.Ticks}"), pdf = Hash($"pdf {start.Ticks}");

        // An older tray app that still sends the page title.
        var sent = await device.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[]
            {
                new { source = "Desktop", startedAt = start, endedAt = start.AddMinutes(5), app = "MSEDGE.exe", title = "Mijn bloeduitslag",
                    reference = "https://huisarts.example/uitslag", signals = new[] { "domain:huisarts.example" }, contentHash = browser },
                new { source = "Desktop", startedAt = start.AddMinutes(5), endedAt = start.AddMinutes(10), app = "EXCEL", title = "Jansen.xlsx",
                    reference = @"K:\Klanten\Jansen.xlsx", signals = new[] { "client:1001" }, contentHash = excel },
                // A PDF from the firm's network open in a browser: a file, not a page.
                new { source = "Desktop", startedAt = start.AddMinutes(10), endedAt = start.AddMinutes(14), app = "msedge", title = "Aanslag.pdf",
                    reference = @"\\server\Klanten\Aanslag.pdf", signals = new[] { "client:1001" }, contentHash = pdf },
            },
        }, Json, Ct);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal(3, (await sent.Content.ReadFromJsonAsync<BatchBody>(Ct))!.Accepted); // the time still counts

        Task<long> Stored(string hash, string rest) => app.ScalarAsync<long>(
            $"SELECT count(*) FROM \"ActivityEvents\" WHERE \"ContentHash\" = '{hash}' AND {rest}");
        Assert.Equal(1, await Stored(browser, "\"App\" = 'MSEDGE.exe' AND \"Title\" IS NULL AND \"Reference\" IS NULL AND cardinality(\"Signals\") = 0"));
        Assert.Equal(1, await Stored(pdf, "\"Title\" = 'Aanslag.pdf' AND \"Reference\" LIKE '%Aanslag.pdf' AND cardinality(\"Signals\") = 1"));
        Assert.Equal(1, await Stored(excel, "\"Title\" = 'Jansen.xlsx' AND \"Reference\" IS NOT NULL AND cardinality(\"Signals\") = 1"));
    }

    [Fact]
    public async Task Internal_time_is_never_billed_or_put_on_a_dossier()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);

        var training = await alice.PostAsJsonAsync("/api/time-entries",
            new { serviceTypeId = app.InternalCategoryAId, workDate = "2026-11-03", actualMinutes = 90, chargeBasis = "Hourly", isBillable = true }, Ct);
        Assert.Equal(HttpStatusCode.Created, training.StatusCode);
        var entry = (await training.Content.ReadFromJsonAsync<EntryBody>(Json, Ct))!;
        Assert.True(entry.IsInternal);
        Assert.False(entry.IsBillable);
        Assert.Null(entry.ChargedAmount);
        Assert.Equal("Opleiding", entry.ServiceTypeName);

        var onDossier = await alice.PostAsJsonAsync("/api/time-entries",
            new { dossierId = app.DossierAId, serviceTypeId = app.InternalCategoryAId, workDate = "2026-11-03", actualMinutes = 30, chargeBasis = "Hourly" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, onDossier.StatusCode);

        var bob = await app.SignInAsync(TestApp.BobA);
        var dossier = await bob.PostAsJsonAsync("/api/dossiers",
            new { clientId = app.ClientAId, serviceTypeId = app.InternalCategoryAId, taxYear = 2031, chargeBasis = "Hourly", status = "InProgress" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, dossier.StatusCode);
    }
}
