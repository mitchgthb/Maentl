using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BL.Privacy;
using BL.Suggestions;
using Enums;
using Maentl.SQL.Model;

namespace Maentl.Tests.Integration;

/// <summary>What the employee sees and controls: their captured activity, pausing, and who handled their time.</summary>
public sealed class MyDataTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Batch(int Accepted, int Duplicates, int Expired, int Paused);
    private sealed record Pause(bool Paused, DateTime? Until);
    private sealed record Block(Guid Id, DateTime StartedAt, DateTime? EndedAt, string? Title, string? Device);
    private sealed record Viewer(string Name, bool Approves);
    private sealed record MyData(int RetentionDays, Pause Pause, int Activities, DateTime? Oldest, Viewer[] Viewers, Team[] Teams);
    private sealed record Team(string Name, bool Leads);
    private sealed record Decision(DateOnly Day, string By, string What, int Entries);
    private sealed record Suggested(Guid Id, string Status, string Reason, int Minutes);

    private static string Mail(string name) => $"{name}-{Guid.NewGuid().ToString("N")[..8]}@a.test";

    private async Task<(HttpClient Client, Guid Id, string Mail)> PersonAsync(string name, params UserRole[] roles)
    {
        var mail = Mail(name);
        var id = await app.AddUserAsync(mail, roles);
        return (await app.SignInAsync(mail), id, mail);
    }

    private static object Activity(DateTime start, DateTime end, string title, string? hash = null) =>
        new { source = "Desktop", startedAt = start, endedAt = end, app = "EXCEL", title, contentHash = hash };

    private static async Task<Batch> SendAsync(HttpClient client, params object[] activities)
    {
        var response = await client.PostAsJsonAsync("/api/ingest/activities", new { activities }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Batch>(Ct))!;
    }

    private static async Task<Block[]> BlocksAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Block[]>($"/api/activities?from={DateTime.UtcNow.AddDays(-20):O}&to={DateTime.UtcNow.AddDays(1):O}", Ct))!;

    private static async Task<Pause> PostAsync(HttpClient client, string path, object? body = null)
    {
        var response = await client.PostAsJsonAsync(path, body ?? new { }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Pause>(Ct))!;
    }

    // ---------- Pausing ----------

    private static readonly DateTime Nine = new(2026, 9, 1, 9, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int minutes) => Nine.AddMinutes(minutes);
    private static CapturePause From(int start, int? end) => new() { StartedAt = At(start), EndsAt = end is { } e ? At(e) : null };

    [Fact]
    public void Only_what_lies_outside_the_pauses_is_kept()
    {
        static string Show(int start, int? end, params CapturePause[] pauses) =>
            string.Join(" ", PausedTime.Outside(At(start), end is { } e ? At(e) : null, pauses)
                .Select(p => $"{(p.Start - Nine).TotalMinutes}-{(p.End is { } to ? (to - Nine).TotalMinutes : null)}"));

        Assert.Equal("0-30", Show(0, 30));
        Assert.Equal("0-30", Show(0, 30, From(30, 60), From(-20, 0))); // touching is not overlapping
        Assert.Equal("", Show(10, 20, From(0, 60)));
        Assert.Equal("", Show(10, 20, From(10, 20)));
        Assert.Equal("0-10", Show(0, 30, From(10, 40)));
        Assert.Equal("20-30", Show(0, 30, From(-5, 20)));
        Assert.Equal("0-10 20-30", Show(0, 30, From(10, 20)));
        Assert.Equal("0-5 10-15", Show(0, 30, From(15, null), From(5, 10)));
        Assert.Equal("15-20", Show(0, 20, From(0, 10), From(5, 15))); // overlapping pauses
        Assert.Equal("", Show(10, null, From(0, 20))); // no end: a moment
        Assert.Equal("20-", Show(20, null, From(0, 20)));
        Assert.Equal("", Show(10, 10, From(0, null)));
    }

    [Fact]
    public async Task Nothing_from_within_a_pause_is_stored_whenever_it_arrives()
    {
        app.SkipIfUnavailable();
        var (me, id, _) = await PersonAsync("pauser", UserRole.Consultant);
        Assert.False((await me.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Pause.Paused);

        var hour = await PostAsync(me, "/api/my-data/pause", new { minutes = 60 });
        Assert.True(hour.Paused);
        Assert.InRange(hour.Until!.Value, DateTime.UtcNow.AddMinutes(58), DateTime.UtcNow.AddMinutes(61));
        Assert.Equal(new Pause(true, null), await PostAsync(me, "/api/my-data/pause")); // replaces it: until resumed
        Assert.True((await me.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Pause is { Paused: true, Until: null });

        // As if it began an hour ago: what runs into it is cut off where it began.
        Assert.Equal(1, await app.ScalarAsync<int>($"UPDATE \"CapturePauses\" SET \"StartedAt\" = now() - interval '60 minutes' WHERE \"UserId\" = '{id}' AND \"EndsAt\" IS NULL RETURNING 1"));
        var now = DateTime.UtcNow;
        var hash = new string('a', 64);
        var into = Activity(now.AddMinutes(-70), now.AddMinutes(-50), "into", hash);
        Assert.Equal(new Batch(1, 0, 0, 1), await SendAsync(me, into, Activity(now.AddMinutes(-30), now.AddMinutes(-20), "secret")));
        Assert.Equal(new Batch(0, 1, 0, 0), await SendAsync(me, into)); // sent twice, kept once
        var kept = Assert.Single(await BlocksAsync(me));
        Assert.Equal("into", kept.Title);
        Assert.InRange((kept.EndedAt!.Value - kept.StartedAt).TotalMinutes, 9.5, 10.5);

        // Resumed: a laptop that was offline now sends what it recorded during the pause. Still not stored.
        Assert.False((await PostAsync(me, "/api/my-data/resume")).Paused);
        Assert.Equal(new Batch(0, 0, 0, 1), await SendAsync(me, Activity(now.AddMinutes(-30), now.AddMinutes(-20), "secret")));
        Assert.Equal(0L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"ActivityEvents\" WHERE \"UserId\" = '{id}' AND \"Title\" = 'secret'"));

        foreach (var minutes in new[] { 0, -5, 1441 })
            Assert.Equal(HttpStatusCode.BadRequest, (await me.PostAsJsonAsync("/api/my-data/pause", new { minutes }, Ct)).StatusCode);
        // The audit log, which admins read, does not say that someone paused.
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"AuditEvents\" WHERE \"EntityType\" ILIKE '%pause%'"));
    }

    [Fact]
    public async Task One_persons_pause_is_not_anothers()
    {
        app.SkipIfUnavailable();
        var (me, _, _) = await PersonAsync("one", UserRole.Consultant);
        var (other, _, _) = await PersonAsync("two", UserRole.Consultant);
        await PostAsync(me, "/api/my-data/pause");
        Assert.False((await other.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Pause.Paused);
        await PostAsync(other, "/api/my-data/resume");
        Assert.True((await me.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Pause.Paused);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostAsync(me, "/api/my-data/pause")));
        Assert.All(results, r => Assert.True(r.Paused));
        Assert.False((await PostAsync(me, "/api/my-data/resume")).Paused);
        Assert.False((await me.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Pause.Paused); // no second one left running
    }

    // ---------- Deleting ----------

    [Fact]
    public async Task Deleted_activity_is_gone_from_the_inbox_too()
    {
        app.SkipIfUnavailable();
        var (me, id, _) = await PersonAsync("deleter", UserRole.Consultant);
        var (stranger, _, _) = await PersonAsync("stranger", UserRole.Consultant);
        var day = FirmClock.Today.AddDays(-2);
        var nine = FirmClock.Day(day).From.AddHours(9);
        await SendAsync(me,
            Activity(nine, nine.AddMinutes(30), "Doctor appointment"),
            Activity(nine.AddHours(2), nine.AddHours(2).AddMinutes(40), "Annual report"),
            Activity(nine.AddHours(4), nine.AddHours(4).AddMinutes(20), "Booked work"));
        async Task<Suggested[]> InboxAsync() => (await me.GetFromJsonAsync<Suggested[]>($"/api/suggestions?day={day:yyyy-MM-dd}", Ct))!;
        (await me.PostAsync($"/api/suggestions/build?day={day:yyyy-MM-dd}", null, Ct)).EnsureSuccessStatusCode();
        var before = await InboxAsync();
        Assert.Equal([20, 30, 40], before.Select(s => s.Minutes).Order());
        (await me.PostAsJsonAsync($"/api/suggestions/{before.Single(s => s.Minutes == 20).Id}/accept",
            new { dossierId = app.DossierAId, isBillable = true, confirm = true }, Ct)).EnsureSuccessStatusCode();

        var blocks = await BlocksAsync(me);
        var doctor = blocks.Single(b => b.Title == "Doctor appointment").Id;
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync($"/api/activities/{doctor}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await me.DeleteAsync($"/api/activities/{doctor}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await me.DeleteAsync($"/api/activities/{doctor}", Ct)).StatusCode);
        Assert.Equal([40], (await InboxAsync()).Where(s => s.Status == "Open").Select(s => s.Minutes)); // the rest of the day still stands
        Assert.Equal(0L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"Suggestions\" WHERE '{doctor}' = ANY (\"ActivityEventIds\")"));

        // The whole day: only what is booked stays, without links to what it came from.
        var (from, to) = FirmClock.Day(day);
        var others = await SendAsync(stranger, Activity(nine, nine.AddMinutes(5), "Not yours"));
        Assert.Equal(1, others.Accepted);
        Assert.Equal(HttpStatusCode.NoContent, (await me.DeleteAsync($"/api/activities?from={from:O}&to={to:O}", Ct)).StatusCode);
        Assert.Empty(await BlocksAsync(me));
        Assert.Equal("Accepted", Assert.Single(await InboxAsync()).Status);
        Assert.Equal(0, await app.ScalarAsync<int>($"SELECT cardinality(\"ActivityEventIds\") FROM \"Suggestions\" WHERE \"UserId\" = '{id}'"));
        Assert.Equal(1L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"TimeEntries\" WHERE \"UserId\" = '{id}'"));
        Assert.Single(await BlocksAsync(stranger));

        Assert.Equal(HttpStatusCode.BadRequest, (await me.DeleteAsync("/api/activities", Ct)).StatusCode); // never "everything" by accident
    }

    // ---------- Who sees and who decided ----------

    [Fact]
    public async Task I_see_who_sees_my_time_and_what_they_did_with_it()
    {
        app.SkipIfUnavailable();
        var (lead, leadId, leadName) = await PersonAsync("lead", UserRole.Manager);
        var (me, myId, _) = await PersonAsync("me", UserRole.Consultant);
        var (_, _, strangerName) = await PersonAsync("otherlead", UserRole.Manager);
        var (partner, _, partnerName) = await PersonAsync("partner", UserRole.Partner);
        var admin = await app.SignInAsync(TestApp.AdamA);
        var team = "Team " + Guid.NewGuid().ToString("N")[..8];
        (await admin.PostAsJsonAsync("/api/teams", new
        {
            name = team,
            members = new object[] { new { userId = leadId, isLead = true }, new { userId = myId, isLead = false } },
        }, Ct)).EnsureSuccessStatusCode();

        var data = (await me.GetFromJsonAsync<MyData>("/api/my-data", Ct))!;
        Assert.True(data.RetentionDays >= 7);
        Assert.Contains(new Viewer(leadName, true), data.Viewers);
        Assert.Contains(new Viewer(partnerName, false), data.Viewers);
        Assert.DoesNotContain(data.Viewers, v => v.Name == strangerName || v.Name.StartsWith("me-"));
        Assert.Empty((await admin.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Viewers);
        // Only one's own teams, and one's own part in them.
        Assert.Equal([new Team(team, false)], data.Teams);
        Assert.Equal([new Team(team, true)], (await lead.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Teams);
        Assert.Empty((await partner.GetFromJsonAsync<MyData>("/api/my-data", Ct))!.Teams);

        async Task<Guid> ConfirmedAsync(string workDate)
        {
            var created = await me.PostAsJsonAsync("/api/time-entries", new { dossierId = app.DossierAId, workDate, actualMinutes = 30, chargeBasis = "Hourly", isBillable = true }, Ct);
            var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
            (await me.PostAsync($"/api/time-entries/{id}/confirm", null, Ct)).EnsureSuccessStatusCode();
            return id;
        }
        Guid one = await ConfirmedAsync("2026-04-01"), two = await ConfirmedAsync("2026-04-02");
        (await lead.PostAsJsonAsync("/api/time-entries/return", new { ids = new[] { one }, note = "Which year?" }, Ct)).EnsureSuccessStatusCode();
        (await me.PostAsync($"/api/time-entries/{one}/confirm", null, Ct)).EnsureSuccessStatusCode();
        (await lead.PostAsJsonAsync("/api/time-entries/approve", new { ids = new[] { one, two } }, Ct)).EnsureSuccessStatusCode();
        (await partner.PostAsJsonAsync("/api/time-entries/export", new { from = "2026-04-01", to = "2026-04-01" }, Ct)).EnsureSuccessStatusCode();
        (await partner.PostAsJsonAsync("/api/time-entries/export", new { from = "2026-04-01", to = "2026-04-30", includeExported = true }, Ct)).EnsureSuccessStatusCode();

        var today = FirmClock.Today;
        var period = $"/api/my-data/decisions?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}";
        var decisions = (await me.GetFromJsonAsync<Decision[]>(period, Ct))!;
        Assert.Equal(new HashSet<Decision>
        {
            new(today, leadName, "Returned", 1), // also after it was confirmed again
            new(today, leadName, "Approved", 2),
            new(today, partnerName, "Exported", 3), // one, then both
        }, decisions.ToHashSet());

        Assert.Empty((await lead.GetFromJsonAsync<Decision[]>(period, Ct))!); // about my time, not about what I did
        Assert.Equal(HttpStatusCode.BadRequest, (await me.GetAsync("/api/my-data/decisions", Ct)).StatusCode);
    }
}
