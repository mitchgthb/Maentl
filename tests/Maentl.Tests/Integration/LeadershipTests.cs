using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BL.Suggestions;
using Enums;

namespace Maentl.Tests.Integration;

/// <summary>What leads and partners do with confirmed time: return it, approve it in bulk, see totals, and export it.</summary>
public sealed class LeadershipTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record EntryBody(
        Guid Id, Guid UserId, string Status, int ActualMinutes, string? Description, bool CanApprove, string? ReturnNote, string? ReturnedBy, DateTime? ReturnedAt,
        string? ApprovedBy, string? ExportedBy, DateTime? ExportedAt);
    private sealed record TodoBody(int Returned, int Waiting, DateOnly? OldestWaiting);
    private sealed record DayBody(DateOnly Date, int Minutes, int BillableMinutes, int Waiting);
    private sealed record PersonBody(Guid UserId, Guid[] TeamIds, DayBody[] Days, int EmptyDays, bool CanApprove);
    private sealed record WeekBody(DateOnly Monday, JsonElement[] Teams, PersonBody[] People);
    private sealed record TotalsBody(int Minutes, int BillableMinutes, decimal Amount, int Waiting, DateOnly? OldestWaiting);
    private sealed record TeamTotalsBody(Guid Id, string Name, int Members, TotalsBody Totals);
    private sealed record OverviewBody(TotalsBody Total, TeamTotalsBody[] Teams, TotalsBody NoTeam);
    private sealed record ExportBody(string Id, string By, DateOnly From, DateOnly To, bool IncludeExported, int Entries, int Minutes);

    private static string Mail(string name) => $"{name}-{Guid.NewGuid().ToString("N")[..8]}@a.test";

    /// <summary>A lead with one member, apart from everyone else's data.</summary>
    private async Task<(HttpClient Lead, HttpClient Member, Guid LeadId, Guid MemberId, Guid TeamId)> TeamAsync()
    {
        string lead = Mail("lead"), member = Mail("member");
        var leadId = await app.AddUserAsync(lead, UserRole.Manager);
        var memberId = await app.AddUserAsync(member, UserRole.Consultant);
        var admin = await app.SignInAsync(TestApp.AdamA);
        var team = await admin.PostAsJsonAsync("/api/teams", new
        {
            name = "Team " + Guid.NewGuid().ToString("N")[..8],
            members = new object[] { new { userId = leadId, isLead = true }, new { userId = memberId, isLead = false } },
        }, Ct);
        var id = (await team.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        return (await app.SignInAsync(lead), await app.SignInAsync(member), leadId, memberId, id);
    }

    private object Work(string day, int minutes = 60, string? description = null, bool billable = true) =>
        new { dossierId = app.DossierAId, workDate = day, actualMinutes = minutes, chargeBasis = "Hourly", isBillable = billable, description };

    private async Task<EntryBody> EntryAsync(HttpClient owner, string day, int minutes = 60, string? description = null, bool billable = true, bool confirm = true)
    {
        var created = await owner.PostAsJsonAsync("/api/time-entries", Work(day, minutes, description, billable), Ct);
        created.EnsureSuccessStatusCode();
        var entry = (await created.Content.ReadFromJsonAsync<EntryBody>(Ct))!;
        if (confirm) (await owner.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct)).EnsureSuccessStatusCode();
        return entry;
    }

    private static async Task<HttpStatusCode> ReturnAsync(HttpClient client, string note, params Guid[] ids) =>
        (await client.PostAsJsonAsync("/api/time-entries/return", new { ids, note }, Ct)).StatusCode;

    private static async Task<HttpStatusCode> ApproveAsync(HttpClient client, params Guid[] ids) =>
        (await client.PostAsJsonAsync("/api/time-entries/approve", new { ids }, Ct)).StatusCode;

    private static async Task<EntryBody> GetAsync(HttpClient client, Guid id) => (await client.GetFromJsonAsync<EntryBody>($"/api/time-entries/{id}", Ct))!;
    private static async Task<TodoBody> TodoAsync(HttpClient client) => (await client.GetFromJsonAsync<TodoBody>("/api/time-entries/todo", Ct))!;

    // ---------- Returning ----------

    [Fact]
    public async Task A_returned_entry_goes_back_with_a_note_and_its_correction_stays_private()
    {
        app.SkipIfUnavailable();
        var (lead, member, _, _, _) = await TeamAsync();
        var entry = await EntryAsync(member, "2026-09-07", 60, "as confirmed");
        Assert.Equal(new TodoBody(0, 1, new DateOnly(2026, 9, 7)), await TodoAsync(lead));

        Assert.Equal(HttpStatusCode.NoContent, await ReturnAsync(lead, "  Wrong dossier?\nPlease check. ", entry.Id));
        Assert.Equal(new TodoBody(0, 0, null), await TodoAsync(lead));
        Assert.Equal(1, (await TodoAsync(member)).Returned);
        var mine = Assert.Single((await member.GetFromJsonAsync<EntryBody[]>("/api/time-entries/returned", Ct))!);
        Assert.Equal(("Returned", "Wrong dossier?\nPlease check."), (mine.Status, mine.ReturnNote));
        Assert.StartsWith("lead-", mine.ReturnedBy);

        // The lead still sees what was confirmed, and cannot decide about it again.
        Assert.True(await GetAsync(lead, entry.Id) is { Status: "Returned", Description: "as confirmed", CanApprove: false });
        Assert.Equal(HttpStatusCode.Conflict, await ApproveAsync(lead, entry.Id));
        Assert.Equal(HttpStatusCode.Conflict, await ReturnAsync(lead, "again", entry.Id));

        // While the owner corrects it, it is a draft like any other: nobody else sees it.
        (await member.PutAsJsonAsync($"/api/time-entries/{entry.Id}", Work("2026-09-07", 45, "corrected"), Ct)).EnsureSuccessStatusCode();
        Assert.Equal("Draft", (await GetAsync(member, entry.Id)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.GetAsync($"/api/time-entries/{entry.Id}", Ct)).StatusCode);
        Assert.Equal(0, (await TodoAsync(member)).Returned);

        (await member.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct)).EnsureSuccessStatusCode();
        var again = await GetAsync(lead, entry.Id);
        Assert.True(again is { Status: "Confirmed", ActualMinutes: 45, CanApprove: true, ReturnNote: not null }); // and what was asked
        Assert.Equal(HttpStatusCode.NoContent, await ApproveAsync(lead, entry.Id));
        Assert.Equal(HttpStatusCode.Conflict, await ReturnAsync(lead, "too late", entry.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await member.PutAsJsonAsync($"/api/time-entries/{entry.Id}", Work("2026-09-07"), Ct)).StatusCode);
    }

    [Fact]
    public async Task The_owner_may_confirm_a_returned_entry_unchanged_or_delete_it()
    {
        app.SkipIfUnavailable();
        var (lead, member, _, _, _) = await TeamAsync();
        EntryBody keep = await EntryAsync(member, "2026-09-08"), drop = await EntryAsync(member, "2026-09-08");
        Assert.Equal(HttpStatusCode.NoContent, await ReturnAsync(lead, "Twice?", keep.Id, drop.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await lead.DeleteAsync($"/api/time-entries/{drop.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await member.PostAsync($"/api/time-entries/{keep.Id}/confirm", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await member.DeleteAsync($"/api/time-entries/{drop.Id}", Ct)).StatusCode);
        Assert.Equal(1, (await TodoAsync(lead)).Waiting);
    }

    [Fact]
    public async Task Only_the_approver_decides_and_it_is_all_or_nothing()
    {
        app.SkipIfUnavailable();
        var (lead, member, _, _, _) = await TeamAsync();
        var (otherLead, _, _, _, _) = await TeamAsync();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        EntryBody one = await EntryAsync(member, "2026-09-09"), two = await EntryAsync(member, "2026-09-09");
        var draft = await EntryAsync(member, "2026-09-09", confirm: false);
        var leads = await EntryAsync(lead, "2026-09-09");

        Assert.Equal(HttpStatusCode.NotFound, await ReturnAsync(otherLead, "x", one.Id));
        Assert.Equal(HttpStatusCode.Forbidden, await ReturnAsync(member, "x", one.Id)); // an employee has no such door
        Assert.Equal(HttpStatusCode.Forbidden, await ReturnAsync(paula, "x", one.Id)); // sees it, but the lead decides
        Assert.Equal(HttpStatusCode.Forbidden, await ReturnAsync(lead, "x", leads.Id));
        // One that is not theirs to decide holds back the rest.
        Assert.Equal(HttpStatusCode.NotFound, await ApproveAsync(lead, one.Id, draft.Id));
        Assert.Equal(HttpStatusCode.Forbidden, await ApproveAsync(lead, one.Id, leads.Id));
        Assert.Equal("Confirmed", (await GetAsync(member, one.Id)).Status);

        foreach (var note in new[] { "", "   ", "a\u0007b", "a\u202Eb", new string('x', 501) })
            Assert.Equal(HttpStatusCode.BadRequest, await ReturnAsync(lead, note, one.Id));
        Assert.Equal(HttpStatusCode.BadRequest, await ReturnAsync(lead, "nothing chosen"));
        Assert.Equal(HttpStatusCode.BadRequest, await ApproveAsync(lead, [.. Enumerable.Range(0, 501).Select(_ => Guid.NewGuid())]));

        Assert.Equal(HttpStatusCode.NoContent, await ApproveAsync(lead, one.Id, two.Id, two.Id));
        Assert.Equal("Approved", (await GetAsync(member, two.Id)).Status);
        Assert.Equal(HttpStatusCode.NoContent, await ReturnAsync(paula, "Goes up: a partner may", leads.Id));
    }

    // ---------- Totals ----------

    [Fact]
    public async Task People_are_reminded_of_their_own_open_days_only()
    {
        app.SkipIfUnavailable();
        var (_, member, _, _, _) = await TeamAsync();
        async Task<DateOnly[]> OpenAsync() =>
            (await member.GetFromJsonAsync<JsonElement>("/api/time-entries/todo", Ct)).GetProperty("openDays").Deserialize<DateOnly[]>()!;

        Assert.Empty(await OpenAsync()); // has not started yet
        await EntryAsync(member, FirmClock.Today.AddDays(-30).ToString("yyyy-MM-dd"));
        var open = await OpenAsync();
        Assert.Equal(10, open.Length); // two weeks always hold ten working days
        Assert.DoesNotContain(FirmClock.Today, open);

        await EntryAsync(member, open[0].ToString("yyyy-MM-dd"));
        await EntryAsync(member, open[1].ToString("yyyy-MM-dd"), confirm: false);
        Assert.Equal(open[1..], await OpenAsync());
    }

    [Fact]
    public async Task The_week_shows_confirmed_totals_of_the_team_and_nothing_else()
    {
        app.SkipIfUnavailable();
        var (lead, member, leadId, memberId, teamId) = await TeamAsync();
        await EntryAsync(member, "2026-09-14", 60);
        await EntryAsync(member, "2026-09-14", 30, billable: false);
        await EntryAsync(member, "2026-09-20", 15); // Sunday
        await EntryAsync(member, "2026-09-21", 99); // the week after
        await EntryAsync(member, "2026-09-16", 77, confirm: false);
        var returned = await EntryAsync(member, "2026-09-17", 88);
        await ReturnAsync(lead, "no", returned.Id);

        var week = (await lead.GetFromJsonAsync<WeekBody>("/api/time-entries/team-week?day=2026-09-20", Ct))!;
        Assert.Equal(new DateOnly(2026, 9, 14), week.Monday);
        Assert.Equal(teamId, Assert.Single(week.Teams).GetProperty("id").GetGuid());
        var person = Assert.Single(week.People);
        Assert.Equal((memberId, true, 4), (person.UserId, person.CanApprove, person.EmptyDays)); // a draft or a returned entry looks like an empty day
        Assert.Equal([90, 0, 0, 0, 0, 0, 15], person.Days.Select(d => d.Minutes));
        Assert.Equal((60, 2), (person.Days[0].BillableMinutes, person.Days[0].Waiting));

        // This week: days that are still to come are not empty.
        var monday = FirmClock.Today.AddDays(-(((int)FirmClock.Today.DayOfWeek + 6) % 7));
        var now = (await lead.GetFromJsonAsync<WeekBody>($"/api/time-entries/team-week?day={FirmClock.Today:yyyy-MM-dd}", Ct))!;
        Assert.Equal(Math.Min(5, FirmClock.Today.DayNumber - monday.DayNumber), Assert.Single(now.People).EmptyDays);

        var firm = (await (await app.SignInAsync(TestApp.PaulaA)).GetFromJsonAsync<WeekBody>("/api/time-entries/team-week?day=2026-09-14", Ct))!;
        Assert.Contains(firm.People, p => p.UserId == memberId && !p.CanApprove && p.TeamIds.SequenceEqual([teamId]));
        Assert.Contains(firm.People, p => p.UserId == leadId && p.CanApprove);
        var adam = await app.UserIdAsync(TestApp.AdamA);
        var carol = await app.UserIdAsync(TestApp.CarolB);
        Assert.DoesNotContain(firm.People, p => p.UserId == adam || p.UserId == carol); // does no work here; another firm
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/time-entries/team-week", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/time-entries/team-week?day=9999-12-31", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_firm_overview_adds_up_per_team()
    {
        app.SkipIfUnavailable();
        var (lead, member, _, _, teamId) = await TeamAsync();
        var paula = await app.SignInAsync(TestApp.PaulaA);
        var before = (await paula.GetFromJsonAsync<OverviewBody>("/api/time-entries/firm-overview?from=2026-08-01&to=2026-08-31", Ct))!;

        var early = await EntryAsync(member, "2026-07-30", 20);
        var approved = await EntryAsync(member, "2026-08-03", 60);
        await EntryAsync(lead, "2026-08-04", 30, billable: false);
        await EntryAsync(member, "2026-08-05", 500, confirm: false);
        await ApproveAsync(lead, approved.Id);

        var after = (await paula.GetFromJsonAsync<OverviewBody>("/api/time-entries/firm-overview?from=2026-08-01&to=2026-08-31", Ct))!;
        var team = after.Teams.Single(t => t.Id == teamId);
        Assert.Equal((2, 90, 60), (team.Members, team.Totals.Minutes, team.Totals.BillableMinutes));
        Assert.Equal((2, new DateOnly(2026, 7, 30)), (team.Totals.Waiting, team.Totals.OldestWaiting!.Value)); // also from before the period
        Assert.Equal(90, after.Total.Minutes - before.Total.Minutes);
        Assert.Equal(before.NoTeam.Minutes, after.NoTeam.Minutes);
        Assert.Equal("Confirmed", (await GetAsync(member, early.Id)).Status);
    }

    // ---------- Export ----------

    private static Task<HttpResponseMessage> ExportAsync(HttpClient client, string from, string to, bool includeExported = false) =>
        client.PostAsJsonAsync("/api/time-entries/export", new { from, to, includeExported }, Ct);

    [Fact]
    public async Task An_export_holds_approved_time_once_and_every_partner_sees_it()
    {
        app.SkipIfUnavailable();
        var (lead, member, _, _, _) = await TeamAsync();
        var partner = Mail("partner");
        await app.AddUserAsync(partner, UserRole.Partner);
        var client = await app.SignInAsync(partner);
        var approved = await EntryAsync(member, "2026-06-02", 90, "=1+1;\"x\"");
        var open = await EntryAsync(member, "2026-06-02", 30, "not approved");
        await ApproveAsync(lead, approved.Id);

        var response = await ExportAsync(client, "2026-06-01", "2026-06-30");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"90\";\"1,50\";\"yes\"", lines[1]);
        Assert.Contains("\"'=1+1;\"\"x\"\"\"", lines[1]); // text, not a formula
        Assert.Contains(approved.Id.ToString(), lines[1]);
        var theirs = await GetAsync(member, approved.Id); // the owner sees who approved and who exported
        Assert.Equal(("Exported", partner), (theirs.Status, theirs.ExportedBy));
        Assert.StartsWith("lead-", theirs.ApprovedBy);
        Assert.NotNull(theirs.ExportedAt);
        Assert.Equal("Confirmed", (await GetAsync(member, open.Id)).Status);

        // Not twice, unless asked; and nothing else of the entry changed.
        Assert.Equal(HttpStatusCode.BadRequest, (await ExportAsync(client, "2026-06-01", "2026-06-30")).StatusCode);
        Assert.Contains(approved.Id.ToString(), await (await ExportAsync(client, "2026-06-01", "2026-06-30", includeExported: true)).Content.ReadAsStringAsync(Ct));

        var paula = await app.SignInAsync(TestApp.PaulaA);
        var log = (await paula.GetFromJsonAsync<ExportBody[]>("/api/time-entries/exports", Ct))!.Where(e => e.By == partner).ToArray();
        Assert.Equal(2, log.Length); // the refused one left nothing
        Assert.True(log[1] is { Entries: 1, Minutes: 90, IncludeExported: false });
        Assert.Equal(log[1].Id, (await app.ScalarAsync<Guid>($"SELECT \"ExportId\" FROM \"TimeEntries\" WHERE \"Id\" = '{approved.Id}'")).ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await ExportAsync(lead, "2026-06-01", "2026-06-30")).StatusCode);
    }

    [Fact]
    public async Task Exports_at_the_same_moment_share_the_time_between_them_and_there_is_a_limit()
    {
        app.SkipIfUnavailable();
        var (lead, member, _, _, _) = await TeamAsync();
        var partner = Mail("limit");
        await app.AddUserAsync(partner, UserRole.Partner);
        var client = await app.SignInAsync(partner);
        var entry = await EntryAsync(member, "2026-05-04");
        await ApproveAsync(lead, entry.Id);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ExportAsync(client, "2026-05-01", "2026-05-31")));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);

        for (var i = 0; i < 9; i++)
            Assert.Equal(HttpStatusCode.OK, (await ExportAsync(client, "2026-05-01", "2026-05-31", includeExported: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ExportAsync(client, "2026-05-01", "2026-05-31", includeExported: true)).StatusCode);
    }
}
