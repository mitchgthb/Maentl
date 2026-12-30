using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BL.Firms;
using DTO;
using Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>The set-up page and the first-day list: they count what is there, and only what the reader may know.</summary>
public sealed class SetupTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Password = "a-first-password-of-my-own";

    private static string Unique(string text) => $"{text}{Guid.NewGuid().ToString("N")[..10]}";

    private static async Task<FirmSetupResponse> FirmAsync(HttpClient client) => (await client.GetFromJsonAsync<FirmSetupResponse>("/api/setup/firm", Ct))!;
    private static async Task<MySetupResponse> MineAsync(HttpClient client) => (await client.GetFromJsonAsync<MySetupResponse>("/api/setup/me", Ct))!;

    private static async Task<Guid> PostAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        var text = await response.Content.ReadAsStringAsync(Ct);
        return text.Length > 0 && JsonDocument.Parse(text).RootElement.TryGetProperty("id", out var id) ? id.GetGuid() : Guid.Empty;
    }

    /// <summary>A new firm, as the operator makes it, with its first admin signed in.</summary>
    private async Task<HttpClient> NewFirmAsync(bool partner)
    {
        var mail = Unique("setup") + "@new.test";
        InvitationResponse invitation;
        using (var scope = app.Factory.Services.CreateScope())
            invitation = await ActivatorUtilities.CreateInstance<NewFirmService>(scope.ServiceProvider)
                .CreateAsync(new NewFirmRequest { FirmName = Unique("Setup "), AdminEmail = mail, AdminName = "First Admin", AdminIsPartner = partner });
        return await ArriveAsync(mail, invitation.UserId, invitation.Token);
    }

    private async Task<HttpClient> ArriveAsync(string mail, Guid userId, string token)
    {
        var client = app.CreateClient();
        await PostAsync(client, "/bff/invitation", new { userId, token, password = Password });
        (await client.GetAsync("/bff/mfa/setup", Ct)).EnsureSuccessStatusCode();
        await PostAsync(client, "/bff/mfa/enable", new { code = await app.TotpAtAsync(mail, TimeSpan.Zero) });
        return client;
    }

    [Fact]
    public async Task A_new_firm_goes_from_nothing_to_ready()
    {
        app.SkipIfUnavailable();
        // The other two firms have people, clients, services and dossiers: none of it counts here.
        var admin = await NewFirmAsync(partner: false);
        Assert.Equal(new FirmSetupResponse(1, 0, false, 0, 0, 0, 0, false, false), await FirmAsync(admin));

        // The admin invites a partner, who has not come in yet.
        var mail = Unique("partner") + "@new.test";
        var id = await PostAsync(admin, "/api/users", new { email = mail, displayName = "Partner", roles = new[] { "Partner" } });
        Assert.Equal(new FirmSetupResponse(2, 1, true, 0, 0, 0, 0, false, false), await FirmAsync(admin));
        var invitation = await (await admin.PostAsync($"/api/users/{id}/invitation", null, Ct)).Content.ReadFromJsonAsync<InvitationResponse>(Ct);
        var partner = await ArriveAsync(mail, id, invitation!.Token);
        Assert.Equal(0, (await FirmAsync(admin)).UnusedInvitations);

        // The partner does the rest. Internal categories are no services.
        await PostAsync(partner, "/api/service-types", new { name = "Training", isInternal = true, chargeBasis = "Hourly", standardMinutes = 60 });
        Assert.Equal(0, (await FirmAsync(partner)).Services);
        var service = await PostAsync(partner, "/api/service-types", new { name = "Tax return", isInternal = false, chargeBasis = "Hourly", standardMinutes = 60, hourlyRate = 100 });
        var client = await PostAsync(partner, "/api/clients", new { name = "Jansen BV", clientNumber = "1001" });
        await PostAsync(partner, "/api/dossiers", new { clientId = client, serviceTypeId = service, taxYear = 2026, chargeBasis = "Hourly", status = "InProgress" });
        await PostAsync(admin, "/api/teams", new { name = "Team", members = Array.Empty<object>() });
        Assert.Equal(new FirmSetupResponse(2, 0, true, 1, 1, 1, 1, false, false), await FirmAsync(admin));

        // Someone who left does not count.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/users/{id}/deactivate", null, Ct)).StatusCode);
        var after = await FirmAsync(admin);
        Assert.Equal((1, false), (after.People, after.HasPartner));
    }

    [Fact]
    public async Task A_partner_is_not_told_who_still_has_to_come_in()
    {
        app.SkipIfUnavailable();
        Assert.Null((await FirmAsync(await app.SignInAsync(TestApp.PaulaA))).UnusedInvitations); // only an admin sees that of people
        Assert.NotNull((await FirmAsync(await app.SignInAsync(TestApp.AdamA))).UnusedInvitations);
        Assert.NotNull((await FirmAsync(await app.SignInAsync(TestApp.CarolB))).UnusedInvitations); // both roles
        foreach (var other in new[] { TestApp.AliceA, TestApp.BobA, TestApp.SamA })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await app.SignInAsync(other)).GetAsync("/api/setup/firm", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await app.SignInAsync(TestApp.AdamA)).GetAsync("/api/setup/me", Ct)).StatusCode);

        // Naming another firm or person changes nothing.
        var paula = await app.SignInAsync(TestApp.PaulaA);
        Assert.Equal(await FirmAsync(paula), await paula.GetFromJsonAsync<FirmSetupResponse>($"/api/setup/firm?tenantId={TestApp.FirmB}&TenantId={TestApp.FirmB}", Ct));
    }

    [Fact]
    public async Task The_first_day_is_about_oneself_only()
    {
        app.SkipIfUnavailable();
        var (mail, colleague) = (Unique("day") + "@a.test", Unique("col") + "@a.test");
        await app.AddUserAsync(mail, UserRole.Consultant);
        await app.AddUserAsync(colleague, UserRole.Partner); // sees the time of the whole firm, and still only their own here
        var (me, other) = (await app.SignInAsync(mail), await app.SignInAsync(colleague));
        var nothing = new MySetupResponse(false, false, false, false);
        Assert.Equal(nothing, await MineAsync(me));

        async Task<Guid> PairAsync(string kind)
        {
            var code = (await (await me.PostAsync("/api/devices/enrolment-codes", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();
            var body = await (await app.CreateClient().PostAsJsonAsync("/api/devices/enrol", new { code, name = "Mine", kind, platform = "Test" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
            return body.GetProperty("deviceId").GetGuid();
        }
        var desktop = await PairAsync("Desktop");
        Assert.Equal(nothing with { Desktop = true }, await MineAsync(me));
        await PairAsync("BrowserExtension");
        Assert.Equal(nothing with { Desktop = true, Browser = true }, await MineAsync(me));
        Assert.True((await FirmAsync(other)).HasDevice);
        (await me.PostAsync($"/api/devices/{desktop}/revoke", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(nothing with { Browser = true }, await MineAsync(me));

        var start = DateTime.UtcNow.AddHours(-1);
        await PostAsync(me, "/api/ingest/activities", new { activities = new[] { new { source = "Desktop", startedAt = start, endedAt = start.AddMinutes(20), app = "EXCEL", title = "Work" } } });
        Assert.True((await MineAsync(me)).Captured);

        // A draft is not booked yet.
        var entry = await PostAsync(me, "/api/time-entries", new { dossierId = app.DossierAId, workDate = "2026-10-05", actualMinutes = 30, chargeBasis = "Hourly", isBillable = true });
        Assert.False((await MineAsync(me)).Booked);
        await PostAsync(me, $"/api/time-entries/{entry}/confirm", new { });
        Assert.Equal(new MySetupResponse(false, true, true, true), await MineAsync(me));
        Assert.Equal(nothing, await MineAsync(other));
    }
}
