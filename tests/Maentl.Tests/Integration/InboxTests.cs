using System.Net;
using System.Net.Http.Json;
using BL.Suggestions;
using BL.Work;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>
/// The timesheet inbox end to end: captured activity becomes suggestions with the right client,
/// dossier and charge; accepting makes a time entry exactly once; split and reject are kept when
/// the day is rebuilt; and nobody but the owner can see or act on suggestions.
/// </summary>
public sealed class InboxTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record ActivityBody(string Source, string? App, string? Title, string? Reference, int Minutes);
    private sealed record SuggestionBody(Guid Id, int Minutes, Guid? ClientId, string? ClientName, Guid? DossierId, string? DossierTitle,
        decimal? SuggestedCharge, double Confidence, string Reason, string Status, bool EditedByUser, ActivityBody[] Activities);
    private sealed record BuildBody(DateOnly Day, int Created, int Kept, int Removed);
    private sealed record EntryBody(Guid Id, Guid? DossierId, DateOnly WorkDate, int ActualMinutes, decimal? ChargedAmount, string Status, bool IsBillable);

    [Fact]
    public async Task Activity_becomes_suggestions_that_the_user_accepts_splits_and_rejects()
    {
        app.SkipIfUnavailable();
        var day = FirmClock.Today.AddDays(-2);
        var nine = FirmClock.Day(day).From.AddHours(9);
        await IngestForAliceAsync(
            new ActivityRequest { Source = ActivitySource.Desktop, StartedAt = nine, EndedAt = nine.AddMinutes(30), App = "EXCEL",
                Title = "IB 2025 Jansen.xlsx", Reference = @"K:\Klanten\1001 Jansen\IB 2025.xlsx", Signals = ["client:1001"] },
            new ActivityRequest { Source = ActivitySource.Desktop, StartedAt = nine.AddMinutes(45), EndedAt = nine.AddMinutes(65), App = "chrome",
                Title = "Other browsing" });

        var alice = await app.SignInAsync(TestApp.AliceA);
        var built = await BuildAsync(alice, day);
        Assert.Equal((2, 0, 0), (built.Created, built.Kept, built.Removed));

        var list = await ListAsync(alice, day);
        var jansen = list.Single(s => s.ClientId == app.ClientAId);
        Assert.Equal((30, app.DossierAId, 62.50m), (jansen.Minutes, jansen.DossierId, jansen.SuggestedCharge)); // 30 min × €125 hourly
        Assert.Equal(TestApp.ClientNameA, jansen.ClientName);
        Assert.StartsWith("Client number 1001", jansen.Reason);
        Assert.EndsWith(@"IB 2025.xlsx", jansen.Activities.Single().Reference);
        var other = list.Single(s => s.ClientId is null);
        Assert.Equal((20, 0.0, "Open"), (other.Minutes, other.Confidence, other.Status));

        // Building again changes nothing the user may be looking at.
        Assert.Equal((0, 2, 0), Counts(await BuildAsync(alice, day)));

        // Accept and confirm in one click: a final time entry, made once.
        var accepted = await alice.PostAsJsonAsync($"/api/suggestions/{jansen.Id}/accept", new { dossierId = app.DossierAId, confirm = true }, Ct);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var entry = (await accepted.Content.ReadFromJsonAsync<EntryBody>(Ct))!;
        Assert.Equal((app.DossierAId, day, 30, 62.50m, "Confirmed"), (entry.DossierId, entry.WorkDate, entry.ActualMinutes, entry.ChargedAmount, entry.Status));
        Assert.Equal(HttpStatusCode.Conflict,
            (await alice.PostAsJsonAsync($"/api/suggestions/{jansen.Id}/accept", new { dossierId = app.DossierAId }, Ct)).StatusCode);
        Assert.Equal(1L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"TimeEntries\" WHERE \"SuggestionId\" = '{jansen.Id}'"));

        // Split the rest: 5 minutes to book elsewhere. Both parts survive a rebuild, and accepted time is not suggested again.
        var split = await alice.PostAsJsonAsync($"/api/suggestions/{other.Id}/split", new { minutes = 5 }, Ct);
        Assert.Equal(HttpStatusCode.OK, split.StatusCode);
        var parts = (await split.Content.ReadFromJsonAsync<SuggestionBody[]>(Ct))!;
        Assert.Equal([15, 5], parts.Select(p => p.Minutes).ToArray());
        Assert.All(parts, p => Assert.True(p.EditedByUser));
        Assert.Equal((0, 0, 0), Counts(await BuildAsync(alice, day)));

        // Internal time from one part (never billable), reject the other.
        var internalEntry = await alice.PostAsJsonAsync($"/api/suggestions/{parts[1].Id}/accept",
            new { serviceTypeId = app.InternalCategoryAId, isBillable = true }, Ct);
        Assert.Equal(HttpStatusCode.OK, internalEntry.StatusCode);
        var draft = (await internalEntry.Content.ReadFromJsonAsync<EntryBody>(Ct))!;
        Assert.Equal(("Draft", false, 5), (draft.Status, draft.IsBillable, draft.ActualMinutes));
        Assert.Equal(HttpStatusCode.NoContent, (await alice.PostAsync($"/api/suggestions/{parts[0].Id}/reject", null, Ct)).StatusCode);

        // Deleting the draft puts its suggestion back in the inbox.
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/time-entries/{draft.Id}", Ct)).StatusCode);
        Assert.Equal("Open", (await ListAsync(alice, day)).Single(s => s.Id == parts[1].Id).Status);
    }

    [Fact]
    public async Task Suggestions_are_private_to_their_owner()
    {
        app.SkipIfUnavailable();
        var day = FirmClock.Today.AddDays(-3);
        var ten = FirmClock.Day(day).From.AddHours(10);
        await IngestForAliceAsync(new ActivityRequest { Source = ActivitySource.Desktop, StartedAt = ten, EndedAt = ten.AddMinutes(15),
            App = "WINWORD", Title = "Brief Jansen", Signals = ["domain:jansen.test"] });

        var alice = await app.SignInAsync(TestApp.AliceA);
        await BuildAsync(alice, day);
        var mine = (await ListAsync(alice, day)).Single();
        Assert.Equal(app.ClientAId, mine.ClientId);

        // A manager of the same firm sees none of it and cannot act on it; nor can another firm.
        var bob = await app.SignInAsync(TestApp.BobA);
        Assert.Empty(await ListAsync(bob, day));
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync($"/api/suggestions/{mine.Id}/accept", new { }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/suggestions/{mine.Id}/reject", null, Ct)).StatusCode);
        var carol = await app.SignInAsync(TestApp.CarolB);
        Assert.Equal(HttpStatusCode.NotFound, (await carol.PostAsJsonAsync($"/api/suggestions/{mine.Id}/split", new { minutes = 5 }, Ct)).StatusCode);

        // Bob's own build of that day finds nothing of Alice's.
        Assert.Equal(0, (await BuildAsync(bob, day)).Created);

        // Accepting onto another firm's dossier is refused: it does not exist for firm A.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await alice.PostAsJsonAsync($"/api/suggestions/{mine.Id}/accept", new { dossierId = app.DossierBId }, Ct)).StatusCode);
        Assert.Equal("Open", (await ListAsync(alice, day)).Single().Status);

        // No suggestions for days that have not happened yet.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await alice.PostAsync($"/api/suggestions/build?day={FirmClock.Today.AddDays(2):yyyy-MM-dd}", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Accepting_teaches_the_inbox_which_client_a_document_or_page_belongs_to()
    {
        app.SkipIfUnavailable();
        ActivityRequest Assessment(DateOnly day, string query) => new()
        {
            Source = ActivitySource.Desktop, StartedAt = FirmClock.Day(day).From.AddHours(11), EndedAt = FirmClock.Day(day).From.AddHours(11).AddMinutes(20),
            App = "Acrobat", Title = "Aanslag IB 2025 - Adobe Acrobat Reader", Reference = $"https://mijn.belastingdienst.test/aanslagen?{query}",
        };
        var (first, later) = (FirmClock.Today.AddDays(-5), FirmClock.Today.AddDays(-4));
        await IngestForAliceAsync(Assessment(first, "id=1"));

        // Nothing says which client this is.
        var alice = await app.SignInAsync(TestApp.AliceA);
        await BuildAsync(alice, first);
        var unknown = (await ListAsync(alice, first)).Single();
        Assert.Null(unknown.ClientId);

        // The user books it to Jansen's dossier: that is remembered, as hashes only. The other tests also teach
        // Alice's inbox about Jansen, and may run first: only what this booking adds counts.
        var taught = $"SELECT count(*) FROM \"AttributionMemories\" WHERE \"ClientId\" = '{app.ClientAId}' AND \"KeyHash\" ~ '^[0-9a-f]{{64}}$' AND \"Count\" = 1 AND \"UserId\" = '{await app.UserIdAsync(TestApp.AliceA)}'";
        var before = await app.ScalarAsync<long>(taught);
        Assert.Equal(HttpStatusCode.OK,
            (await alice.PostAsJsonAsync($"/api/suggestions/{unknown.Id}/accept", new { dossierId = app.DossierAId }, Ct)).StatusCode);
        Assert.Equal(before + 2, await app.ScalarAsync<long>(taught));
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"AttributionMemories\" WHERE \"KeyHash\" ILIKE '%aanslag%'"));

        // The same document another day is suggested for Jansen, saying why.
        await IngestForAliceAsync(Assessment(later, "id=2"));
        await BuildAsync(alice, later);
        var learned = (await ListAsync(alice, later)).Single();
        Assert.Equal((app.ClientAId, app.DossierAId, 0.65), (learned.ClientId, learned.DossierId, learned.Confidence));
        Assert.StartsWith($"You booked this to {TestApp.ClientNameA} before (1x)", learned.Reason);

        // What Alice taught is hers: Bob's inbox does not use it.
        await IngestForAsync(TestApp.BobA, Assessment(later, "id=3"));
        var bob = await app.SignInAsync(TestApp.BobA);
        await BuildAsync(bob, later);
        Assert.Null((await ListAsync(bob, later)).Single().ClientId);
    }

    [Fact]
    public async Task Correcting_a_draft_replaces_what_it_taught_and_deleting_it_takes_that_back()
    {
        app.SkipIfUnavailable();
        // Someone of their own, so nothing the other tests taught gets in the way.
        const string Mail = "corrects@a.test";
        var user = await app.AddUserAsync(Mail, UserRole.Consultant);
        var other = await SecondClientAsync();
        var (first, later) = (FirmClock.Today.AddDays(-5), FirmClock.Today.AddDays(-4));
        ActivityRequest Letter(DateOnly day) => new()
        {
            Source = ActivitySource.Desktop, StartedAt = FirmClock.Day(day).From.AddHours(11), EndedAt = FirmClock.Day(day).From.AddHours(11).AddMinutes(20),
            App = "WINWORD", Title = "Bezwaarschrift concept.docx - Word", Reference = @"C:\Werk\Bezwaarschrift concept.docx",
        };
        async Task<string> MemoryAsync() => await app.ScalarAsync<string>($"""
            SELECT coalesce(string_agg(DISTINCT CASE "ClientId" WHEN '{app.ClientAId}' THEN 'Jansen' ELSE 'other' END || ' ' || "Count", ', '), '')
            FROM "AttributionMemories" WHERE "UserId" = '{user}'
            """);
        async Task<EntryBody> SentAsync(Task<HttpResponseMessage> request)
        {
            var response = await request;
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<EntryBody>(Ct))!;
        }
        object Body(Guid? dossier, int minutes = 20, Guid? service = null) =>
            new { dossierId = dossier, serviceTypeId = service, workDate = first, actualMinutes = minutes, chargeBasis = "Hourly", isBillable = dossier is not null };

        await IngestForAsync(Mail, Letter(first));
        var client = await app.SignInAsync(Mail);
        await BuildAsync(client, first);
        var suggestion = (await ListAsync(client, first)).Single();

        // Saved as a draft for the wrong client.
        var draft = await SentAsync(client.PostAsJsonAsync($"/api/suggestions/{suggestion.Id}/accept", new { dossierId = app.DossierAId }, Ct));
        Assert.Equal("Jansen 1", await MemoryAsync());

        // Other minutes teach nothing; another client replaces the lesson.
        await SentAsync(client.PutAsJsonAsync($"/api/time-entries/{draft.Id}", Body(app.DossierAId, minutes: 25), Ct));
        Assert.Equal("Jansen 1", await MemoryAsync());
        await SentAsync(client.PutAsJsonAsync($"/api/time-entries/{draft.Id}", Body(other.DossierId), Ct));
        Assert.Equal("other 1", await MemoryAsync());

        // Another day the same document is suggested for the corrected client.
        await IngestForAsync(Mail, Letter(later));
        await BuildAsync(client, later);
        var learned = (await ListAsync(client, later)).Single();
        Assert.Equal((other.ClientId, 0.65), (learned.ClientId, learned.Confidence));

        // No client after all, then a client again.
        await SentAsync(client.PutAsJsonAsync($"/api/time-entries/{draft.Id}", Body(null, service: app.InternalCategoryAId), Ct));
        Assert.Equal("", await MemoryAsync());
        await SentAsync(client.PutAsJsonAsync($"/api/time-entries/{draft.Id}", Body(app.DossierAId), Ct));
        Assert.Equal("Jansen 1", await MemoryAsync());

        // A deleted draft goes back to the inbox and takes back what it taught, so booking it again counts once.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/time-entries/{draft.Id}", Ct)).StatusCode);
        Assert.Equal("", await MemoryAsync());
        await SentAsync(client.PostAsJsonAsync($"/api/suggestions/{suggestion.Id}/accept", new { dossierId = app.DossierAId }, Ct));
        Assert.Equal("Jansen 1", await MemoryAsync());

        // A second booking of the same document is only one of two: correcting it leaves the first.
        var second = await SentAsync(client.PostAsJsonAsync($"/api/suggestions/{learned.Id}/accept", new { dossierId = app.DossierAId }, Ct));
        Assert.Equal("Jansen 2", await MemoryAsync());
        await SentAsync(client.PutAsJsonAsync($"/api/time-entries/{second.Id}", Body(other.DossierId), Ct));
        Assert.Equal("Jansen 1, other 1", await MemoryAsync());
    }

    [Fact]
    public async Task Clearing_what_the_inbox_learned_forgets_it_everywhere_and_only_for_yourself()
    {
        app.SkipIfUnavailable();
        const string Mail = "forgets@a.test", Colleague = "remembers@a.test";
        var (me, other) = (await app.AddUserAsync(Mail, UserRole.Consultant), await app.AddUserAsync(Colleague, UserRole.Consultant));
        var days = Enumerable.Range(4, 4).Select(back => FirmClock.Today.AddDays(-back)).ToArray(); // newest first
        ActivityRequest Letter(DateOnly day) => new()
        {
            Source = ActivitySource.Desktop, StartedAt = FirmClock.Day(day).From.AddHours(11), EndedAt = FirmClock.Day(day).From.AddHours(11).AddMinutes(20),
            App = "WINWORD", Title = "Notitie zonder naam.docx - Word", Reference = @"C:\Werk\Notitie zonder naam.docx",
        };
        async Task<HttpClient> TeachAsync(string who)
        {
            await IngestForAsync(who, [.. days.Select(Letter)]);
            var client = await app.SignInAsync(who);
            await BuildAsync(client, days[^1]);
            var first = (await ListAsync(client, days[^1])).Single();
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/suggestions/{first.Id}/accept", new { dossierId = app.DossierAId }, Ct)).StatusCode);
            foreach (var day in days[..^1]) await BuildAsync(client, day);
            return client;
        }
        async Task<int> LearnedAsync(HttpClient who) => (await who.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/my-data", Ct)).GetProperty("learned").GetInt32();
        Task<long> RowsAsync(Guid user) => app.ScalarAsync<long>($"SELECT count(*) FROM \"AttributionMemories\" WHERE \"UserId\" = '{user}'");
        Task<long> SaysSoAsync(Guid user) => app.ScalarAsync<long>($"SELECT count(*) FROM \"Suggestions\" WHERE \"UserId\" = '{user}' AND \"Status\" = 0 AND \"Reason\" LIKE '%You booked this to%'");

        var (mine, theirs) = (await TeachAsync(Mail), await TeachAsync(Colleague));
        Assert.Equal((2, 2L, 3L), (await LearnedAsync(mine), await RowsAsync(me), await SaysSoAsync(me)));
        // Split by the user: their own work, which stays.
        var split = (await ListAsync(mine, days[0])).Single();
        Assert.Equal(HttpStatusCode.OK, (await mine.PostAsJsonAsync($"/api/suggestions/{split.Id}/split", new { minutes = 5 }, Ct)).StatusCode);

        // Naming someone else changes nothing: it is always about the caller. While the inbox is rebuilt, and twice at once.
        var answers = await Task.WhenAll(
            mine.DeleteAsync($"/api/my-data/learned?userId={other}", Ct), mine.DeleteAsync("/api/my-data/learned", Ct),
            mine.PostAsync($"/api/suggestions/build?day={days[1]:yyyy-MM-dd}", null, Ct));
        Assert.All(answers, a => Assert.True(a.IsSuccessStatusCode, a.StatusCode.ToString()));

        Assert.Equal((0, 0L), (await LearnedAsync(mine), await RowsAsync(me)));
        foreach (var day in days[1..^1]) Assert.Null((await ListAsync(mine, day)).Single().ClientId); // without opening the day again
        var parts = await ListAsync(mine, days[0]); // the part split off never had a client
        Assert.Equal((2, 1), (parts.Length, parts.Count(s => s.ClientId == app.ClientAId)));
        Assert.Equal(1L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"TimeEntries\" WHERE \"UserId\" = '{me}' AND \"DossierId\" = '{app.DossierAId}'"));
        Assert.Equal((2, 3L), (await LearnedAsync(theirs), await SaysSoAsync(other)));

        // Without the header another website cannot send, nothing happens; and nobody hears of the clearing.
        theirs.DefaultRequestHeaders.Remove("X-CSRF");
        Assert.False((await theirs.DeleteAsync("/api/my-data/learned", Ct)).IsSuccessStatusCode);
        Assert.Equal(2L, await RowsAsync(other));
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"AuditEvents\" WHERE \"EntityType\" ILIKE '%memor%'"));

        // It learns again from the next booking.
        var next = (await ListAsync(mine, days[1])).Single();
        Assert.Equal(HttpStatusCode.OK, (await mine.PostAsJsonAsync($"/api/suggestions/{next.Id}/accept", new { dossierId = app.DossierAId }, Ct)).StatusCode);
        Assert.Equal(2, await LearnedAsync(mine));
    }

    private async Task<(Guid ClientId, Guid DossierId)> SecondClientAsync()
    {
        await using var db = new MaentlDbContext(new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(app.OwnerConnection).Options);
        var client = new Client { TenantId = TestApp.FirmA, ClientNumber = "7302", Name = "Smit Holding", CreatedBy = "seed" };
        var dossier = new Dossier { TenantId = TestApp.FirmA, Client = client, ServiceTypeId = app.ServiceTypeAId, TaxYear = 2025, CreatedBy = "seed" };
        db.AddRange(client, dossier);
        await db.SaveChangesAsync(Ct);
        return (client.Id, dossier.Id);
    }

    private Task IngestForAliceAsync(params ActivityRequest[] activities) => IngestForAsync(TestApp.AliceA, activities);

    private async Task IngestForAsync(string email, params ActivityRequest[] activities)
    {
        var user = await app.ScalarAsync<Guid>($"SELECT \"Id\" FROM \"AspNetUsers\" WHERE \"Email\" = '{email}'");
        using var scope = app.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(TestApp.FirmA, user, email);
        var result = await scope.ServiceProvider.GetRequiredService<IActivityService>()
            .IngestAsync(new ActivityBatchRequest { Activities = [.. activities] }, deviceId: null);
        Assert.Equal(activities.Length, result.Accepted);
    }

    private static async Task<BuildBody> BuildAsync(HttpClient client, DateOnly day)
    {
        var response = await client.PostAsync($"/api/suggestions/build?day={day:yyyy-MM-dd}", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BuildBody>(Ct))!;
    }

    private static async Task<SuggestionBody[]> ListAsync(HttpClient client, DateOnly day) =>
        (await client.GetFromJsonAsync<SuggestionBody[]>($"/api/suggestions?day={day:yyyy-MM-dd}", Ct))!;

    private static (int, int, int) Counts(BuildBody b) => (b.Created, b.Kept, b.Removed);
}
