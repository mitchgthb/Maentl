using System.Net;
using System.Net.Http.Json;
using BL.Access;
using Enums;

namespace Maentl.Tests.Integration;

/// <summary>Teams: whose time a lead sees, who approves whom, and who may change a team.</summary>
public sealed class TeamTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record EntryBody(Guid Id, Guid UserId, string Status, bool CanApprove);
    private sealed record PersonBody(Guid Id, string DisplayName);
    private sealed record MemberBody(Guid UserId, string DisplayName, bool IsLead, bool IsActive);
    private sealed record TeamBody(Guid Id, string Name, MemberBody[] Members);
    private sealed record AuditBody(string Action, string EntityType, string EntityId, string? After, bool DetailsHidden);

    private static string Unique(string name) => $"{name}-{Guid.NewGuid():N}"[..20].ToLowerInvariant() + "@a.test";

    private Task<Guid> IdAsync(string email) => app.ScalarAsync<Guid>($"""SELECT "Id" FROM "AspNetUsers" WHERE "Email" = '{email}'""");

    private static object Member(Guid userId, bool isLead = false) => new { userId, isLead };
    private static object Team(string name, params object[] members) => new { name, members };

    private async Task<TeamBody> CreateTeamAsync(HttpClient admin, params object[] members)
    {
        var response = await admin.PostAsJsonAsync("/api/teams", Team("Team " + Guid.NewGuid().ToString("N")[..8], members), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TeamBody>(Ct))!;
    }

    private async Task<EntryBody> ConfirmedAsync(HttpClient client)
    {
        var created = await client.PostAsJsonAsync("/api/time-entries",
            new { dossierId = app.DossierAId, workDate = "2026-10-01", actualMinutes = 30, chargeBasis = "Hourly", isBillable = true }, Ct);
        var entry = (await created.Content.ReadFromJsonAsync<EntryBody>(Ct))!;
        (await client.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct)).EnsureSuccessStatusCode();
        return entry;
    }

    private static async Task<HttpStatusCode> ApproveAsync(HttpClient client, EntryBody entry) =>
        (await client.PostAsync($"/api/time-entries/{entry.Id}/approve", null, Ct)).StatusCode;

    private static async Task<EntryBody[]> FirmAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<EntryBody[]>("/api/time-entries/firm?from=2026-10-01&to=2026-10-01", Ct))!;

    [Fact]
    public async Task A_lead_sees_and_approves_only_the_members_of_their_own_team()
    {
        app.SkipIfUnavailable();
        string bea = Unique("bea"), tom = Unique("tom");
        var beaId = await app.AddUserAsync(bea, UserRole.Manager);
        var tomId = await app.AddUserAsync(tom, UserRole.Consultant);
        var admin = await app.SignInAsync(TestApp.AdamA);
        await CreateTeamAsync(admin, Member(beaId, isLead: true), Member(tomId));

        var bobClient = await app.SignInAsync(TestApp.BobA);
        var beaClient = await app.SignInAsync(bea);
        var alices = await ConfirmedAsync(await app.SignInAsync(TestApp.AliceA));
        var toms = await ConfirmedAsync(await app.SignInAsync(tom));
        var sams = await ConfirmedAsync(await app.SignInAsync(TestApp.SamA)); // in no team

        var bobSees = await FirmAsync(bobClient);
        Assert.Contains(bobSees, e => e.Id == alices.Id && e.CanApprove);
        Assert.DoesNotContain(bobSees, e => e.Id == toms.Id || e.Id == sams.Id);
        var aliceId = await IdAsync(TestApp.AliceA);
        Assert.All(bobSees, e => Assert.Equal(aliceId, e.UserId));

        // Asking for someone outside the team by id gives nothing, in every way of asking.
        Assert.Empty((await bobClient.GetFromJsonAsync<EntryBody[]>($"/api/time-entries/firm?from=2026-10-01&to=2026-10-01&userId={tomId}", Ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await bobClient.GetAsync($"/api/time-entries/{toms.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await ApproveAsync(bobClient, toms));
        Assert.Equal(HttpStatusCode.NotFound, await ApproveAsync(beaClient, alices));
        Assert.Equal([aliceId], (await bobClient.GetFromJsonAsync<PersonBody[]>("/api/time-entries/colleagues", Ct))!.Select(p => p.Id));

        Assert.Equal(HttpStatusCode.OK, await ApproveAsync(beaClient, toms));
        Assert.Equal(HttpStatusCode.OK, await ApproveAsync(bobClient, alices));
        Assert.DoesNotContain(await FirmAsync(bobClient), e => e.Id == alices.Id && e.CanApprove); // done
    }

    [Fact]
    public async Task Approval_goes_up_a_level()
    {
        app.SkipIfUnavailable();
        string lena = Unique("lena"), max = Unique("max"), pim = Unique("pim");
        var lenaId = await app.AddUserAsync(lena, UserRole.Manager);
        var maxId = await app.AddUserAsync(max, UserRole.Manager);
        var pimId = await app.AddUserAsync(pim, UserRole.Partner);
        var admin = await app.SignInAsync(TestApp.AdamA);
        // Lena leads Max, who leads a team too, and Pim, who is a partner.
        await CreateTeamAsync(admin, Member(lenaId, isLead: true), Member(maxId), Member(pimId));
        await CreateTeamAsync(admin, Member(maxId, isLead: true));

        var lenaClient = await app.SignInAsync(lena);
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var pimClient = await app.SignInAsync(pim);
        var lenas = await ConfirmedAsync(lenaClient);
        var maxs = await ConfirmedAsync(await app.SignInAsync(max));
        var pims = await ConfirmedAsync(pimClient);
        var alices = await ConfirmedAsync(await app.SignInAsync(TestApp.AliceA));
        var sams = await ConfirmedAsync(await app.SignInAsync(TestApp.SamA));

        // A lead sees the members, but does not approve another lead or a partner.
        Assert.Contains(await FirmAsync(lenaClient), e => e.Id == maxs.Id && !e.CanApprove);
        Assert.Equal(HttpStatusCode.Forbidden, await ApproveAsync(lenaClient, maxs));
        Assert.Equal(HttpStatusCode.Forbidden, await ApproveAsync(lenaClient, pims));
        Assert.Equal(HttpStatusCode.Forbidden, await ApproveAsync(lenaClient, lenas));
        Assert.Equal(HttpStatusCode.Forbidden, await ApproveAsync(pimClient, pims));

        // A partner sees everyone, approves leads, partners and people without a lead; Alice has Bob.
        var firm = await FirmAsync(paula);
        Assert.All(new[] { lenas, maxs, pims, sams }, entry => Assert.Contains(firm, e => e.Id == entry.Id && e.CanApprove));
        Assert.Contains(firm, e => e.Id == alices.Id && !e.CanApprove);
        Assert.Equal(HttpStatusCode.Forbidden, await ApproveAsync(paula, alices));
        foreach (var entry in new[] { lenas, maxs, pims, sams }) Assert.Equal(HttpStatusCode.OK, await ApproveAsync(paula, entry));
    }

    [Fact]
    public async Task Team_and_role_changes_count_from_the_next_request()
    {
        app.SkipIfUnavailable();
        string lars = Unique("lars"), eva = Unique("eva");
        var larsId = await app.AddUserAsync(lars, UserRole.Manager);
        var evaId = await app.AddUserAsync(eva, UserRole.Consultant);
        var admin = await app.SignInAsync(TestApp.AdamA);
        var larsClient = await app.SignInAsync(lars);
        var entry = await ConfirmedAsync(await app.SignInAsync(eva));

        Assert.Empty(await FirmAsync(larsClient)); // a manager without a team sees nobody
        var team = await CreateTeamAsync(admin, Member(larsId, isLead: true), Member(evaId));
        Assert.Contains(await FirmAsync(larsClient), e => e.Id == entry.Id);

        (await admin.PutAsJsonAsync($"/api/teams/{team.Id}", Team(team.Name, Member(larsId, isLead: true)), Ct)).EnsureSuccessStatusCode();
        Assert.Empty(await FirmAsync(larsClient));
        Assert.Equal(HttpStatusCode.NotFound, await ApproveAsync(larsClient, entry));

        // Losing the manager role also loses the lead; the role alone does not bring it back.
        (await admin.PutAsJsonAsync($"/api/teams/{team.Id}", Team(team.Name, Member(larsId, isLead: true), Member(evaId)), Ct)).EnsureSuccessStatusCode();
        foreach (var role in new[] { "Consultant", "Manager" })
            (await admin.PostAsJsonAsync("/api/users", new { email = lars, displayName = lars, roles = new[] { role } }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await larsClient.GetAsync("/api/time-entries/colleagues", Ct)).StatusCode); // the old session ended
        larsClient = await app.SignInAsync(lars);
        Assert.Empty(await FirmAsync(larsClient));
        // Nobody leads Eva now, so a partner can approve.
        Assert.Equal(HttpStatusCode.OK, await ApproveAsync(await app.SignInAsync(TestApp.PaulaA), entry));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/teams/{team.Id}", Ct)).StatusCode);
        Assert.DoesNotContain((await admin.GetFromJsonAsync<TeamBody[]>("/api/teams", Ct))!, t => t.Id == team.Id);
        var log = (await admin.GetFromJsonAsync<AuditBody[]>("/api/audit?entityType=TeamMember&take=500", Ct))!;
        Assert.Contains(log, a => a.Action == "Created" && a.After!.Contains(evaId.ToString()));
        Assert.Contains(log, a => a.Action == "Deleted");
    }

    [Fact]
    public async Task Nobody_changes_a_team_they_are_in()
    {
        app.SkipIfUnavailable();
        var both = Unique("both"); // admin and manager: could otherwise add people to see their time
        var bothId = await app.AddUserAsync(both, UserRole.Manager, UserRole.Admin);
        var aliceId = await IdAsync(TestApp.AliceA);
        var adam = await app.SignInAsync(TestApp.AdamA);
        var client = await app.SignInAsync(both);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/teams", Team("Mine", Member(bothId, isLead: true), Member(aliceId)), Ct)).StatusCode);
        var team = await CreateTeamAsync(adam, Member(bothId, isLead: true));
        var url = $"/api/teams/{team.Id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(url, Team(team.Name, Member(bothId, isLead: true), Member(aliceId)), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(url, Team(team.Name, Member(aliceId)), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync(url, Ct)).StatusCode);

        // And the audit log does not show an admin with only a team what is in everyone's time.
        await ConfirmedAsync(await app.SignInAsync(TestApp.SamA));
        var log = (await client.GetFromJsonAsync<AuditBody[]>("/api/audit?entityType=TimeEntry", Ct))!;
        Assert.NotEmpty(log);
        Assert.All(log, a => Assert.True(a is { After: null, DetailsHidden: true }));
    }

    [Fact]
    public async Task Team_input_is_checked_and_stays_inside_the_firm()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var aliceId = await IdAsync(TestApp.AliceA);
        async Task<HttpStatusCode> Post(object body) => (await admin.PostAsJsonAsync("/api/teams", body, Ct)).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await Post(Team("", Member(aliceId))));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Team("Two\nlines")));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(new { name = "No members field" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Team("Twice", Member(aliceId), Member(aliceId))));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Team("Lead without the role", Member(aliceId, isLead: true))));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Team("Unknown", Member(Guid.NewGuid()))));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(Team("Other firm", Member(await IdAsync(TestApp.CarolB)))));
        Assert.Equal(HttpStatusCode.Conflict, await Post(Team("Team Bob")));

        var carol = await app.SignInAsync(TestApp.CarolB);
        var bobsTeam = await app.ScalarAsync<Guid>("""SELECT "Id" FROM "Teams" WHERE "Name" = 'Team Bob'""");
        Assert.Empty((await carol.GetFromJsonAsync<TeamBody[]>("/api/teams", Ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await carol.PutAsJsonAsync($"/api/teams/{bobsTeam}", Team("Taken over"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await carol.DeleteAsync($"/api/teams/{bobsTeam}", Ct)).StatusCode);
    }

    [Fact]
    public void A_deactivated_lead_hands_over_to_the_partners()
    {
        Guid lead = Guid.NewGuid(), member = Guid.NewGuid(), partner = Guid.NewGuid(), team = Guid.NewGuid();
        ScopeMembership[] memberships = [new(team, lead, true), new(team, member, false)];
        TimeScope Partner(bool leadActive) => TimeScope.Resolve(partner,
            [new(lead, [UserRole.Manager], leadActive), new(member, [UserRole.Consultant], true), new(partner, [UserRole.Partner], true)], memberships);

        Assert.False(Partner(leadActive: true).MayApprove(member));
        Assert.True(Partner(leadActive: false).MayApprove(member));
        Assert.True(Partner(leadActive: false).MayApprove(lead)); // what they confirmed before leaving
    }
}
