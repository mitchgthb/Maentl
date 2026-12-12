using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Maentl.Tests.Integration;

/// <summary>A firm with one partner: firm B, where Carol is the partner and the admin.</summary>
public sealed class SelfApprovalTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Settings(bool PartnerSelfApproval, int ActivityRetentionDays);
    private sealed record Viewer(string Name, bool Approves);
    private sealed record MyData(Viewer[] Viewers);
    private sealed record Todo(int Waiting);
    private sealed record Entry(Guid Id, string Status, bool CanApprove, string? ApprovedBy);
    private sealed record Audit(string Action, string EntityType, string? After, string? ActorEmail);

    private static async Task SetAsync(HttpClient admin, bool on)
    {
        var response = await admin.PutAsJsonAsync("/api/firm/settings", new { partnerSelfApproval = on }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(on, (await response.Content.ReadFromJsonAsync<Settings>(Ct))!.PartnerSelfApproval);
    }

    private static async Task<Guid> ConfirmedAsync(HttpClient client, Guid dossierId, string workDate)
    {
        var created = await client.PostAsJsonAsync("/api/time-entries", new { dossierId, workDate, actualMinutes = 45, chargeBasis = "Hourly", isBillable = true }, Ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await client.PostAsync($"/api/time-entries/{id}/confirm", null, Ct)).EnsureSuccessStatusCode();
        return id;
    }

    private static Task<HttpResponseMessage> ApproveAsync(HttpClient client, params Guid[] ids) => client.PostAsJsonAsync("/api/time-entries/approve", new { ids }, Ct);

    [Fact]
    public async Task The_only_partner_approves_their_own_time_once_the_firm_allows_it()
    {
        app.SkipIfUnavailable();
        var carol = await app.SignInAsync(TestApp.CarolB);
        Assert.False((await carol.GetFromJsonAsync<Settings>("/api/firm/settings", Ct))!.PartnerSelfApproval); // off unless asked for
        Guid first = await ConfirmedAsync(carol, app.DossierBId, "2026-05-01"), second = await ConfirmedAsync(carol, app.DossierBId, "2026-05-02");
        async Task<Entry[]> ListAsync() => (await carol.GetFromJsonAsync<Entry[]>("/api/time-entries/firm?from=2026-05-01&to=2026-05-31", Ct))!;

        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(carol, first)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await carol.PostAsync($"/api/time-entries/{first}/approve", null, Ct)).StatusCode);
        Assert.All(await ListAsync(), e => Assert.False(e.CanApprove));
        Assert.Empty((await carol.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Viewers);

        await SetAsync(carol, true);
        Assert.All(await ListAsync(), e => Assert.True(e.CanApprove));
        Assert.Equal(2, (await carol.GetFromJsonAsync<Todo>("/api/time-entries/todo", Ct))!.Waiting);
        Assert.Equal([new Viewer(TestApp.CarolB, true)], (await carol.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Viewers);

        // Confirmed by mistake: the same person may take it back, correct it, and approve it after all.
        Assert.Equal(HttpStatusCode.NoContent, (await carol.PostAsJsonAsync("/api/time-entries/return", new { ids = new[] { second }, note = "Wrong day" }, Ct)).StatusCode);
        (await carol.PostAsync($"/api/time-entries/{second}/confirm", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await ApproveAsync(carol, first, second)).StatusCode);
        Assert.All(await ListAsync(), e => Assert.Equal(("Approved", TestApp.CarolB), (e.Status, e.ApprovedBy)));
        (await carol.PostAsJsonAsync("/api/time-entries/export", new { from = "2026-05-01", to = "2026-05-31" }, Ct)).EnsureSuccessStatusCode();

        // The log says that it was switched on, and that nobody else looked.
        var log = (await carol.GetFromJsonAsync<Audit[]>("/api/audit?take=500", Ct))!;
        Assert.Contains(log, a => a is { EntityType: "Tenant", After: "{\"PartnerSelfApproval\": true}", ActorEmail: TestApp.CarolB });
        Assert.Equal("{\"Entries\": 2, \"Minutes\": 90}", Assert.Single(log, a => a.EntityType == "TimeSelfApproval").After);

        var third = await ConfirmedAsync(carol, app.DossierBId, "2026-05-03");
        await SetAsync(carol, false);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(carol, third)).StatusCode);
    }

    [Fact]
    public async Task It_gives_nobody_else_anything_and_ends_with_a_second_partner()
    {
        app.SkipIfUnavailable();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        Assert.Equal(HttpStatusCode.Forbidden, (await paula.PutAsJsonAsync("/api/firm/settings", new { partnerSelfApproval = true }, Ct)).StatusCode); // the admin's setting
        await SetAsync(await app.SignInAsync(TestApp.AdamA), true);

        var bob = await app.SignInAsync(TestApp.BobA);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(bob, await ConfirmedAsync(bob, app.DossierAId, "2026-05-01"))).StatusCode); // a lead never
        Assert.Equal(HttpStatusCode.NoContent, (await ApproveAsync(paula, await ConfirmedAsync(paula, app.DossierAId, "2026-05-01"))).StatusCode);

        var mine = await ConfirmedAsync(paula, app.DossierAId, "2026-05-02");
        var mail = $"second-{Guid.NewGuid().ToString("N")[..8]}@a.test";
        await app.AddUserAsync(mail, Enums.UserRole.Partner);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(paula, mine)).StatusCode); // from the next request on
        Assert.Equal(HttpStatusCode.NoContent, (await ApproveAsync(await app.SignInAsync(mail), mine)).StatusCode);
    }
}
