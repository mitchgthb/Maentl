using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BL.Suggestions;
using Microsoft.AspNetCore.WebUtilities;

namespace Maentl.Tests.Integration;

/// <summary>Sent mail in the inbox: what is asked of Microsoft, what is stored of the answer, and what it becomes.</summary>
public sealed class SentMailTests(TestApp app) : IClassFixture<TestApp>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Directory = Guid.Parse("d1111111-1111-4111-8111-111111111111");
    private static readonly DateOnly Day = FirmClock.Today.AddDays(-1);
    private static readonly DateTime Nine = FirmClock.Day(Day).From.AddHours(9);

    private sealed record Build(int Created, int Kept, int Removed, string Calendar, string Mail);
    private sealed record Activity(string Source, string? App, string? Title, int Minutes);
    private sealed record Suggested(Guid Id, DateTime StartedAt, DateTime EndedAt, int Minutes, Guid? ClientId, double Confidence, string Reason, string Status, Activity[] Activities);
    private sealed record Block(Guid Id, string Source, DateTime StartedAt, DateTime? EndedAt, string? App, string? Title);

    private FakeMicrosoft Microsoft => app.Microsoft;

    public async ValueTask InitializeAsync()
    {
        if (!app.Available) return;
        (Microsoft.Error, Microsoft.Down, Microsoft.Meanwhile, Microsoft.Scope) = (null, false, null, FakeMicrosoft.DefaultScope);
        (Microsoft.GraphStatus, Microsoft.MailStatus, Microsoft.WhileReading) = (HttpStatusCode.OK, HttpStatusCode.OK, null);
        Microsoft.Calendar.Clear();
        Microsoft.Sent.Clear();
        foreach (var table in new[] { "MicrosoftDirectories", "TimeEntries", "Suggestions", "ActivityEvents", "ForgottenAppointments", "CapturePauses", "AttributionMemories" })
            await app.ScalarAsync<long>($"WITH gone AS (DELETE FROM \"{table}\" RETURNING 1) SELECT count(*) FROM gone");
        var adam = await app.SignInAsync(TestApp.AdamA);
        (await adam.PutAsJsonAsync("/api/firm/microsoft365", new { directoryId = Directory }, Ct)).EnsureSuccessStatusCode();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<HttpClient> ConnectedAsync()
    {
        var client = await app.SignInAsync(TestApp.AliceA);
        var started = await (await client.PostAsync("/api/microsoft365/start", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var state = QueryHelpers.ParseQuery(new Uri(started.GetProperty("url").GetString()!).Query)["state"].ToString();
        var code = "1.AXo~" + Guid.NewGuid().ToString("N") + ".code";
        Microsoft.Codes[code] = new(Directory, Guid.NewGuid(), TestApp.AliceA);
        (await client.PostAsJsonAsync("/api/microsoft365/complete", new { code, state }, Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<Build> BuildAsync(HttpClient client)
    {
        var response = await client.PostAsync($"/api/suggestions/build?day={Day:yyyy-MM-dd}", null, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<Build>(Ct))!;
    }

    private static async Task<Suggested[]> InboxAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Suggested[]>($"/api/suggestions?day={Day:yyyy-MM-dd}", Ct))!;

    private static async Task<Block[]> MessagesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Block[]>($"/api/activities?from={Nine.AddDays(-1):O}&to={Nine.AddDays(1):O}", Ct))!.Where(b => b.Source == "Mail").ToArray();

    private FakeMicrosoft.Message Send(string subject, double created, double sent, params string[] to)
    {
        var m = new FakeMicrosoft.Message { Subject = subject, Created = Nine.AddMinutes(created), Sent = Nine.AddMinutes(sent), To = to };
        Microsoft.Sent.Add(m);
        return m;
    }

    private async Task OutlookAsync(double from, double to)
    {
        var me = await app.UserIdAsync(TestApp.AliceA);
        await app.ScalarAsync<int>($"""
            INSERT INTO "ActivityEvents" ("Id", "TenantId", "UserId", "Source", "StartedAt", "EndedAt", "App", "Title", "Reference", "Signals", "CreatedAt", "CreatedBy")
            VALUES ('{Guid.NewGuid()}', '{TestApp.FirmA}', '{me}', 1, '{Nine.AddMinutes(from):O}', '{Nine.AddMinutes(to):O}', 'Edge', 'Mail - Alice - Outlook', 'https://outlook.office.com/mail/inbox', ARRAY[]::text[], now(), 'test') RETURNING 1
            """);
    }

    [Fact]
    public async Task A_sent_message_gets_the_measured_minutes_and_only_client_addresses_are_kept()
    {
        app.SkipIfUnavailable();
        await OutlookAsync(0, 40);
        Send("Vraag BSN 111222333", 12, 26, "Piet@Jansen.test", "stranger@elsewhere.example").Bcc = ["geheim@elsewhere.example"];
        var alice = await ConnectedAsync();
        var build = await BuildAsync(alice);
        Assert.Equal(("Read", "Read"), (build.Calendar, build.Mail));

        var message = Assert.Single(await InboxAsync(alice), s => s.ClientId is not null);
        Assert.Equal((app.ClientAId, 19, Nine.AddMinutes(7), Nine.AddMinutes(26)), (message.ClientId!.Value, message.Minutes, message.StartedAt, message.EndedAt));
        Assert.Contains("Mail to jansen.test", message.Reason);
        Assert.Equal(["Browser", "Mail"], message.Activities.Select(a => a.Source).Order());
        Assert.Equal([7, 14], (await InboxAsync(alice)).Where(s => s.ClientId is null).Select(s => s.Minutes)); // the rest of Outlook

        Assert.Equal("domain:jansen.test", await app.ScalarAsync<string>("SELECT array_to_string(\"Signals\", ' ') FROM \"ActivityEvents\" WHERE \"Source\" = 2"));
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"ActivityEvents\" a WHERE a::text ~* 'stranger|piet|geheim|111222333'"));

        // Asked for: this person's own sent items of that day, without text or attachments.
        var url = Microsoft.MailReads.Last();
        var asked = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/mailFolders/sentitems/messages", url.GetLeftPart(UriPartial.Path));
        Assert.Equal("id,subject,createdDateTime,sentDateTime,toRecipients,ccRecipients,bccRecipients", asked["$select"]);
        Assert.Contains($"sentDateTime ge {FirmClock.Day(Day).From:yyyy-MM-ddTHH:mm:ssZ}", asked["$filter"].ToString());

        var again = await BuildAsync(alice);
        Assert.Equal((0, 0), (again.Created, again.Removed));
    }

    [Fact]
    public async Task Mail_without_a_client_invitations_and_other_days_are_not_stored()
    {
        app.SkipIfUnavailable();
        Send("Uitslag onderzoek", 0, 10, "huisarts@example.com");
        Send("Overleg", 10, 11, "a@jansen.test").Type = "#microsoft.graph.eventMessageRequest";
        Send("Accepted: Overleg", 12, 13, "a@jansen.test").Type = "#microsoft.graph.eventMessageResponse";
        Send("Gisteren", -24 * 60, -24 * 60 + 5, "a@jansen.test");
        Send("Straks", 48 * 60, 48 * 60 + 5, "a@jansen.test");
        Send("Tijdens pauze", 30, 35, "a@jansen.test");
        Send("Voor de klant", 60, 65, "a@jansen.test");
        var me = await app.UserIdAsync(TestApp.AliceA);
        await app.ScalarAsync<int>($"""
            INSERT INTO "CapturePauses" ("Id", "TenantId", "UserId", "StartedAt", "EndsAt", "CreatedAt", "CreatedBy")
            VALUES ('{Guid.NewGuid()}', '{TestApp.FirmA}', '{me}', '{Nine.AddMinutes(30):O}', '{Nine.AddMinutes(40):O}', now(), 'test') RETURNING 1
            """);
        var alice = await ConnectedAsync();
        await BuildAsync(alice);
        Assert.Equal(["Voor de klant"], (await MessagesAsync(alice)).Select(m => m.Title));
        Assert.Empty(await InboxAsync(alice)); // nothing was measured, so nothing is suggested
    }

    [Fact]
    public async Task Filed_mail_stays_deleted_mail_stays_away_and_booked_time_is_not_suggested_again()
    {
        app.SkipIfUnavailable();
        await OutlookAsync(0, 30);
        var first = Send("Eerste", 2, 10, "a@jansen.test");
        Send("Tweede", 12, 20, "a@jansen.test");
        var alice = await ConnectedAsync();
        await BuildAsync(alice);
        Assert.Equal([10, 10], (await InboxAsync(alice)).Where(s => s.ClientId is not null).Select(s => s.Minutes));

        // Filed in a folder: no longer in the sent items, still sent. Its time does not go to the next one.
        Microsoft.Sent.Remove(first);
        await BuildAsync(alice);
        Assert.Equal([10, 10], (await InboxAsync(alice)).Where(s => s.ClientId is not null).Select(s => s.Minutes));

        var booked = (await InboxAsync(alice)).First(s => s.ClientId is not null);
        (await alice.PostAsJsonAsync($"/api/suggestions/{booked.Id}/accept", new { dossierId = app.DossierAId, isBillable = true, confirm = false }, Ct)).EnsureSuccessStatusCode();
        await BuildAsync(alice);
        Assert.Equal(20, (await InboxAsync(alice)).Where(s => s.Status == "Open").Sum(s => s.Minutes));

        // Also not when the booked message itself is deleted afterwards: the Outlook time under it was booked.
        foreach (var m in await MessagesAsync(alice)) (await alice.DeleteAsync($"/api/activities/{m.Id}", Ct)).EnsureSuccessStatusCode();
        await BuildAsync(alice);
        Assert.Empty(await MessagesAsync(alice));
        var open = Assert.Single(await InboxAsync(alice), s => s.Status == "Open");
        Assert.Equal((null, 20), (open.ClientId, open.Minutes));
    }

    [Fact]
    public async Task Outlook_time_booked_before_the_message_was_known_is_not_suggested_again()
    {
        app.SkipIfUnavailable();
        await OutlookAsync(0, 10);
        var alice = await ConnectedAsync();
        await BuildAsync(alice);
        var plain = Assert.Single(await InboxAsync(alice));
        (await alice.PostAsJsonAsync($"/api/suggestions/{plain.Id}/accept", new { dossierId = app.DossierAId, isBillable = true, confirm = false }, Ct)).EnsureSuccessStatusCode();
        Send("Later gezien", 2, 10, "a@jansen.test");
        await BuildAsync(alice);
        Assert.Single(await MessagesAsync(alice));
        Assert.DoesNotContain(await InboxAsync(alice), s => s.Status == "Open");
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"AttributionMemories\"")); // nothing learned from the window of web mail
    }

    [Fact]
    public async Task Calendar_and_mail_can_fail_apart_and_a_full_day_is_read_to_the_end()
    {
        app.SkipIfUnavailable();
        for (var i = 0; i < 130; i++) Send($"Bericht {i:000}", i, i + 1, "a@jansen.test");
        Microsoft.Calendar.Add(new() { Subject = "Overleg", Start = Nine, End = Nine.AddMinutes(30), Others = ["a@jansen.test"] });
        var alice = await ConnectedAsync();
        Microsoft.MailStatus = HttpStatusCode.TooManyRequests;
        var build = await BuildAsync(alice);
        Assert.Equal(("Read", "Unavailable"), (build.Calendar, build.Mail));
        Assert.Single(await InboxAsync(alice));

        Microsoft.MailStatus = HttpStatusCode.OK;
        Assert.Equal("Read", (await BuildAsync(alice)).Mail);
        Assert.Equal(130, (await MessagesAsync(alice)).Length);
        Microsoft.MailStatus = HttpStatusCode.Forbidden;
        await BuildAsync(alice);
        Assert.Equal(130, (await MessagesAsync(alice)).Length); // no answer deletes nothing
    }
}
