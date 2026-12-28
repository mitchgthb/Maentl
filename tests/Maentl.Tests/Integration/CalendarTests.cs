using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BL.Suggestions;
using DTO;
using Enums;
using Microsoft.AspNetCore.WebUtilities;

namespace Maentl.Tests.Integration;

/// <summary>
/// Meetings from someone's own calendar in their inbox: which count, what is stored of them, and that
/// deleting, pausing, disconnecting and a Microsoft that is away all do what they say.
/// </summary>
public sealed class CalendarTests(TestApp app) : IClassFixture<TestApp>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Directory = Guid.Parse("d1111111-1111-4111-8111-111111111111");

    // Yesterday in the firm's time: everything in it is over.
    private static readonly DateOnly Day = FirmClock.Today.AddDays(-1);
    private static readonly DateTime Nine = FirmClock.Day(Day).From.AddHours(9);

    private sealed record Build(int Created, int Kept, int Removed, string Calendar);
    private sealed record Activity(string Source, string? App, string? Title, int Minutes);
    private sealed record Suggested(Guid Id, DateTime StartedAt, int Minutes, Guid? ClientId, double Confidence, string Reason, string Status, Activity[] Activities);
    private sealed record Block(Guid Id, string Source, DateTime StartedAt, DateTime? EndedAt, string? App, string? Title);

    private FakeMicrosoft Microsoft => app.Microsoft;

    public async ValueTask InitializeAsync()
    {
        if (!app.Available) return;
        (Microsoft.Error, Microsoft.Down, Microsoft.Meanwhile, Microsoft.Scope) = (null, false, null, FakeMicrosoft.DefaultScope);
        (Microsoft.GraphStatus, Microsoft.WhileReading) = (HttpStatusCode.OK, null);
        Microsoft.MailStatus = HttpStatusCode.OK;
        Microsoft.Calendar.Clear();
        Microsoft.Sent.Clear();
        foreach (var table in new[] { "MicrosoftDirectories", "TimeEntries", "Suggestions", "ActivityEvents", "ForgottenAppointments", "CapturePauses" })
            await app.ScalarAsync<long>($"WITH gone AS (DELETE FROM \"{table}\" RETURNING 1) SELECT count(*) FROM gone");
        var adam = await app.SignInAsync(TestApp.AdamA);
        (await adam.PutAsJsonAsync("/api/firm/microsoft365", new { directoryId = Directory }, Ct)).EnsureSuccessStatusCode();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<HttpClient> ConnectedAsync(string email = TestApp.AliceA)
    {
        var client = await app.SignInAsync(email);
        await ConnectAsync(client, email);
        return client;
    }

    private async Task ConnectAsync(HttpClient client, string email)
    {
        var started = await (await client.PostAsync("/api/microsoft365/start", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var state = QueryHelpers.ParseQuery(new Uri(started.GetProperty("url").GetString()!).Query)["state"].ToString();
        var code = "1.AXo~" + Guid.NewGuid().ToString("N") + ".code";
        Microsoft.Codes[code] = new(Directory, Guid.NewGuid(), email);
        (await client.PostAsJsonAsync("/api/microsoft365/complete", new { code, state }, Ct)).EnsureSuccessStatusCode();
    }

    private static async Task<Build> BuildAsync(HttpClient client, DateOnly? day = null)
    {
        var response = await client.PostAsync($"/api/suggestions/build?day={day ?? Day:yyyy-MM-dd}", null, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<Build>(Ct))!;
    }

    private static async Task<Suggested[]> InboxAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Suggested[]>($"/api/suggestions?day={Day:yyyy-MM-dd}", Ct))!;

    private static async Task<Block[]> BlocksAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Block[]>($"/api/activities?from={Nine.AddDays(-1):O}&to={Nine.AddDays(1):O}", Ct))!;

    private static async Task<string?[]> TitlesAsync(HttpClient client) => (await BlocksAsync(client)).Select(b => b.Title).ToArray();

    private FakeMicrosoft.Event Add(string title, double from, double minutes, params string[] others)
    {
        var e = new FakeMicrosoft.Event { Subject = title, Start = Nine.AddMinutes(from), End = Nine.AddMinutes(from + minutes), Others = [.. others] };
        Microsoft.Calendar.Add(e);
        return e;
    }

    [Fact]
    public async Task A_meeting_with_a_client_is_suggested_with_its_reason_and_never_as_sure()
    {
        app.SkipIfUnavailable();
        Add("Bespreking 1001 " + TestApp.ClientNameA, 0, 60, "Piet@Jansen.test", "stranger@elsewhere.example");
        var alice = await ConnectedAsync();
        Assert.Equal("Read", (await BuildAsync(alice)).Calendar);

        var meeting = Assert.Single(await InboxAsync(alice));
        Assert.Equal((60, (Guid?)app.ClientAId, Nine), (meeting.Minutes, meeting.ClientId, meeting.StartedAt));
        Assert.Contains("Meeting with jansen.test", meeting.Reason);
        Assert.Contains("planned time, please check", meeting.Reason);
        Assert.InRange(meeting.Confidence, 0.5, 0.7); // the title alone would make it surer: not confirmed in bulk
        Assert.Equal(("Calendar", "Meeting"), (meeting.Activities.Single().Source, meeting.Activities.Single().App));

        // Of the people in it only the client's domain is kept.
        Assert.Equal("domain:jansen.test", await app.ScalarAsync<string>("SELECT array_to_string(\"Signals\", ' ') FROM \"ActivityEvents\""));
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"ActivityEvents\" a WHERE a::text ILIKE '%stranger%' OR a::text ILIKE '%piet%'"));

        // Asked for: this person's own calendar, that day, no notes, and nothing private.
        var (url, authorization) = Microsoft.Reads.Last();
        var asked = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/calendarView", url.GetLeftPart(UriPartial.Path));
        Assert.StartsWith("Bearer access-", authorization);
        Assert.Contains("sensitivity eq 'normal'", asked["$filter"].ToString());
        Assert.DoesNotContain("body", asked["$select"].ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(FirmClock.Day(Day).From, DateTime.Parse(asked["startDateTime"]!).ToUniversalTime());
        Assert.Equal(FirmClock.Day(Day).To, DateTime.Parse(asked["endDateTime"]!).ToUniversalTime());

        // The same again changes nothing, and an unexpired token is used again.
        var signIns = Microsoft.Requests.Count;
        var again = await BuildAsync(alice);
        Assert.Equal((0, 1, 0), (again.Created, again.Kept, again.Removed));
        Assert.Equal(signIns, Microsoft.Requests.Count);
    }

    [Fact]
    public async Task What_is_private_or_did_not_happen_is_not_stored_even_when_Microsoft_sends_it()
    {
        app.SkipIfUnavailable();
        Add("Tandarts", 0, 30, "a@jansen.test").Sensitivity = "private";
        Add("Persoonlijk", 0, 30, "a@jansen.test").Sensitivity = "personal";
        Add("Vertrouwelijk", 0, 30, "a@jansen.test").Sensitivity = "confidential";
        Add("Geannuleerd", 0, 30, "a@jansen.test").Cancelled = true;
        Add("Vrije dag", 0, 30, "a@jansen.test").AllDay = true;
        Add("Lunch", 0, 30, "a@jansen.test").ShowAs = "free";
        Add("Afwezig", 0, 30, "a@jansen.test").ShowAs = "oof";
        foreach (var response in new[] { "notResponded", "tentativelyAccepted", "declined", "none" })
            (Add(response, 0, 30, "a@jansen.test").Organizer, Microsoft.Calendar[^1].Response) = (false, response);
        Add("Eergisteren begonnen", -10 * 60, 90, "a@jansen.test");
        Add("Fietsen", 60, 30); // only yourself, and no client in it
        var accepted = Add("Kennismaking", 120, 30, "a@jansen.test");
        (accepted.Organizer, accepted.Response) = (false, "accepted");
        Add("Intern overleg", 180, 30, "bob@firm-a.example"); // with others: shown, without a client

        var alice = await ConnectedAsync();
        await BuildAsync(alice);
        Assert.Equal(["Kennismaking", "Intern overleg"], await TitlesAsync(alice));

        var inbox = await InboxAsync(alice);
        Assert.Equal([app.ClientAId, null], inbox.Select(s => s.ClientId));
        Assert.StartsWith("No client found. Meeting 30m", inbox[1].Reason);

        // A meeting that still has to happen is no time yet.
        Microsoft.Calendar.Clear();
        var later = Add("Straks", 0, 30, "a@jansen.test");
        (later.Start, later.End) = (DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(25));
        await BuildAsync(alice, FirmClock.LocalDate(later.Start));
        Assert.DoesNotContain("Straks", await TitlesAsync(alice));
    }

    [Fact]
    public async Task Changes_in_the_calendar_are_followed_until_the_user_decided()
    {
        app.SkipIfUnavailable();
        var kept = Add("Eerste", 0, 30, "a@jansen.test");
        var moved = Add("Tweede", 60, 30, "a@jansen.test");
        var alice = await ConnectedAsync();
        await BuildAsync(alice);
        var first = (await InboxAsync(alice)).Single(s => s.StartedAt == Nine);
        (await alice.PostAsJsonAsync($"/api/suggestions/{first.Id}/accept", new { dossierId = app.DossierAId, isBillable = true, confirm = false }, Ct)).EnsureSuccessStatusCode();

        (moved.Start, moved.End, moved.Subject) = (Nine.AddMinutes(90), Nine.AddMinutes(135), "Verzet");
        (kept.Start, kept.End, kept.Subject) = (Nine.AddMinutes(200), Nine.AddMinutes(230), "Anders");
        await BuildAsync(alice);
        var open = Assert.Single(await InboxAsync(alice), s => s.Status == "Open");
        Assert.Equal((Nine.AddMinutes(90), 45), (open.StartedAt, open.Minutes));
        Assert.Equal(["Eerste", "Verzet"], await TitlesAsync(alice)); // booked: stays as it was

        // Cancelled, or marked private afterwards.
        moved.Sensitivity = "private";
        await BuildAsync(alice);
        Assert.Equal(["Eerste"], await TitlesAsync(alice));
        Assert.DoesNotContain(await InboxAsync(alice), s => s.Status == "Open");
    }

    [Fact]
    public async Task Deleted_appointments_and_paused_time_stay_out()
    {
        app.SkipIfUnavailable();
        Add("Weg ermee", 0, 30, "a@jansen.test");
        Add("Met pauze", 60, 60, "a@jansen.test");
        var alice = await ConnectedAsync();
        var me = await app.UserIdAsync(TestApp.AliceA);
        await app.ScalarAsync<int>($"""
            INSERT INTO "CapturePauses" ("Id", "TenantId", "UserId", "StartedAt", "EndsAt", "CreatedAt", "CreatedBy")
            VALUES ('{Guid.NewGuid()}', '{TestApp.FirmA}', '{me}', '{Nine.AddMinutes(80):O}', '{Nine.AddMinutes(100):O}', now(), 'test') RETURNING 1
            """);
        await BuildAsync(alice);
        Assert.Equal([(0d, 30d), (60d, 80d), (100d, 120d)], (await BlocksAsync(alice)).Select(b => ((b.StartedAt - Nine).TotalMinutes, (b.EndedAt!.Value - Nine).TotalMinutes)));

        var gone = (await BlocksAsync(alice)).Single(b => b.Title == "Weg ermee");
        (await alice.DeleteAsync($"/api/activities/{gone.Id}", Ct)).EnsureSuccessStatusCode();
        await BuildAsync(alice);
        Assert.Equal(["Met pauze", "Met pauze"], await TitlesAsync(alice));
        // What is remembered of it is a hash.
        Assert.Equal(1L, await app.ScalarAsync<long>("SELECT count(*) FROM \"ForgottenAppointments\" f WHERE f::text NOT ILIKE '%weg%'"));
    }

    [Fact]
    public async Task Measured_work_wins_from_an_appointment_with_yourself_but_not_from_a_meeting()
    {
        app.SkipIfUnavailable();
        Add("Werken aan " + TestApp.ClientNameA, 0, 60);
        Add("Overleg", 120, 60, "a@jansen.test");
        var alice = await ConnectedAsync();
        var me = await app.UserIdAsync(TestApp.AliceA);
        foreach (var (from, to) in new[] { (0, 40), (120, 180) })
            await app.ScalarAsync<int>($"""
                INSERT INTO "ActivityEvents" ("Id", "TenantId", "UserId", "Source", "StartedAt", "EndedAt", "App", "Title", "Signals", "CreatedAt", "CreatedBy")
                VALUES ('{Guid.NewGuid()}', '{TestApp.FirmA}', '{me}', 0, '{Nine.AddMinutes(from):O}', '{Nine.AddMinutes(to):O}', 'Excel', 'iets anders', ARRAY[]::text[], now(), 'test') RETURNING 1
                """);
        await BuildAsync(alice);
        Assert.Equal([(0d, 40, "Excel"), (40d, 20, "Appointment"), (120d, 60, "Meeting")],
            (await InboxAsync(alice)).Select(s => ((s.StartedAt - Nine).TotalMinutes, s.Minutes, s.Activities.Single().App!)));
    }

    [Fact]
    public async Task A_calendar_opens_only_for_its_owner()
    {
        app.SkipIfUnavailable();
        Add("Van Alice", 0, 30, "a@jansen.test");
        var alice = await ConnectedAsync();
        await BuildAsync(alice);

        var reads = Microsoft.Reads.Count;
        foreach (var other in new[] { TestApp.BobA, TestApp.PaulaA })
        {
            var client = await app.SignInAsync(other);
            Assert.Equal("NotConnected", (await BuildAsync(client)).Calendar);
            Assert.Empty(await TitlesAsync(client));
        }
        Assert.Equal(reads, Microsoft.Reads.Count);

        // Nor is it read for days the firm no longer keeps.
        Assert.Equal("NotConnected", (await BuildAsync(alice, Day.AddDays(-400))).Calendar);
        Assert.Equal(reads, Microsoft.Reads.Count);
    }

    [Fact]
    public async Task The_inbox_works_without_Microsoft_and_says_that_meetings_may_be_missing()
    {
        app.SkipIfUnavailable();
        Add("Blijft", 0, 30, "a@jansen.test");
        var alice = await ConnectedAsync();
        await BuildAsync(alice);

        foreach (var status in new[] { HttpStatusCode.TooManyRequests, HttpStatusCode.InternalServerError, HttpStatusCode.Forbidden, HttpStatusCode.Redirect })
        {
            Microsoft.GraphStatus = status;
            Assert.Equal("Unavailable", (await BuildAsync(alice)).Calendar);
        }
        Microsoft.GraphStatus = HttpStatusCode.OK;
        Microsoft.Garbled = true;
        Assert.Equal("Unavailable", (await BuildAsync(alice)).Calendar);
        Microsoft.Garbled = false;
        Assert.Equal(["Blijft"], await TitlesAsync(alice)); // half an answer deletes nothing

        // Withdrawn at Microsoft: the token is refused, and so is a new one.
        Microsoft.GraphStatus = HttpStatusCode.Unauthorized;
        Microsoft.Error = "invalid_grant";
        Assert.Equal("ReconnectNeeded", (await BuildAsync(alice)).Calendar);
        Assert.Equal("ReconnectNeeded", (await BuildAsync(alice)).Calendar);
    }

    [Fact]
    public async Task Disconnecting_while_the_calendar_is_read_keeps_nothing_of_it()
    {
        app.SkipIfUnavailable();
        Add("Te laat", 0, 30, "a@jansen.test");
        var alice = await ConnectedAsync();
        Microsoft.WhileReading = async () => (await alice.DeleteAsync("/api/microsoft365", Ct)).EnsureSuccessStatusCode();
        await BuildAsync(alice);
        Assert.Empty(await TitlesAsync(alice));
        Microsoft.WhileReading = null;
        Assert.Equal("NotConnected", (await BuildAsync(alice)).Calendar);
    }

    [Fact]
    public async Task A_full_day_is_read_to_the_end()
    {
        app.SkipIfUnavailable();
        for (var i = 0; i < 130; i++) Add($"Overleg {i:000}", i, 1, "a@jansen.test");
        var alice = await ConnectedAsync();
        Assert.Equal("Read", (await BuildAsync(alice)).Calendar);
        Assert.Equal(130, (await BlocksAsync(alice)).Length);
    }
}
