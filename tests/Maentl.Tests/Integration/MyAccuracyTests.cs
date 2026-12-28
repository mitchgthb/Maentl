using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BL.Suggestions;

namespace Maentl.Tests.Integration;

/// <summary>The My accuracy page: only about the person who asks, and the notes leave nothing behind.</summary>
public sealed class MyAccuracyTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Day = FirmClock.Today.AddDays(-1);
    private static readonly DateTime Nine = FirmClock.At(Day, new TimeOnly(9, 0))!.Value;

    private async Task<Guid> SuggestAsync(string email, int from, int minutes, Guid? client, Guid? dossier = null)
    {
        var id = Guid.NewGuid();
        await app.ScalarAsync<int>($"""
            INSERT INTO "Suggestions" ("Id", "TenantId", "UserId", "StartedAt", "EndedAt", "Minutes", "ActivityEventIds", "ClientId", "DossierId", "Confidence", "Reason", "Status", "EditedByUser", "CreatedAt", "CreatedBy")
            VALUES ('{id}', '{TestApp.FirmA}', '{await app.UserIdAsync(email)}', '{Nine.AddMinutes(from):O}', '{Nine.AddMinutes(from + minutes):O}', {minutes},
                    ARRAY[]::uuid[], {(client is null ? "NULL" : $"'{client}'")}, {(dossier is null ? "NULL" : $"'{dossier}'")}, 0.9, 'Reason of {email}', 0, false, now(), 'test') RETURNING 1
            """);
        return id;
    }

    private static MultipartFormDataContent Notes(string rows, string name = "notes.csv") =>
        new() { { new ByteArrayContent(Encoding.UTF8.GetBytes("datum;van;tot;klant;wat\r\n" + rows)), "file", name } };

    private static string Period => $"from={Day:yyyy-MM-dd}&to={Day:yyyy-MM-dd}";

    [Fact]
    public async Task Suggestions_are_compared_with_bookings_and_notes_for_the_asking_user_only()
    {
        app.SkipIfUnavailable();
        var right = await SuggestAsync(TestApp.AliceA, 0, 30, app.ClientAId, app.DossierAId);
        var longer = await SuggestAsync(TestApp.AliceA, 30, 30, app.ClientAId, app.DossierAId);
        var unknown = await SuggestAsync(TestApp.AliceA, 60, 20, null);
        var notWork = await SuggestAsync(TestApp.AliceA, 120, 10, app.ClientAId);
        await SuggestAsync(TestApp.BobA, 0, 55, app.ClientAId);

        var alice = await app.SignInAsync(TestApp.AliceA);
        (await alice.PostAsJsonAsync($"/api/suggestions/{right}/accept", new { dossierId = app.DossierAId }, Ct)).EnsureSuccessStatusCode();
        (await alice.PostAsJsonAsync($"/api/suggestions/{longer}/accept", new { dossierId = app.DossierAId, actualMinutes = 40 }, Ct)).EnsureSuccessStatusCode();
        (await alice.PostAsJsonAsync($"/api/suggestions/{unknown}/accept", new { dossierId = app.DossierAId }, Ct)).EnsureSuccessStatusCode();
        (await alice.PostAsync($"/api/suggestions/{notWork}/reject", null, Ct)).EnsureSuccessStatusCode();

        var mine = await alice.GetFromJsonAsync<JsonElement>($"/api/my-accuracy?{Period}", Ct);
        Assert.Equal((4, 1), (mine.GetProperty("decided").GetInt32(), mine.GetProperty("unchanged").GetInt32()));
        Assert.Equal(["Unchanged", "TimeChanged", "ClientMissing", "NotWork"],
            mine.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("outcome").GetString()));
        Assert.DoesNotContain(TestApp.BobA, mine.GetRawText());

        // The notes: what was suggested counts, not what was made of it. Ten minutes at the end were never captured.
        var response = await alice.PostAsync("/api/my-accuracy/notes",
            Notes($"{Day:d-M-yyyy};9:00;10:30;{TestApp.ClientNameA};Geheime notitie\r\n{Day:d-M-yyyy};14:00;14:30;Onbekend;x\r\n"), Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, text);
        var result = JsonDocument.Parse(text).RootElement;
        var day = Assert.Single(result.GetProperty("days").EnumerateArray());
        Assert.Equal([90, 60, 0, 20, 10, 10, 4],
            new[] { "noted", "right", "wrongClient", "noClient", "missed", "extra", "suggestions" }.Select(p => day.GetProperty(p).GetInt32()));
        Assert.Equal(3, Assert.Single(result.GetProperty("problems").EnumerateArray()).GetProperty("row").GetInt32());
        Assert.DoesNotContain(TestApp.BobA, text);

        Assert.Equal(0, await app.ScalarAsync<long>("SELECT count(*) FROM \"AuditEvents\" l WHERE l::text LIKE '%Geheime notitie%'"));
        Assert.Equal(0, await app.ScalarAsync<long>("SELECT count(*) FROM \"TimeEntries\" t WHERE t::text LIKE '%Geheime notitie%'"));
    }

    [Fact]
    public async Task A_client_of_another_firm_is_unknown()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var response = await alice.PostAsync("/api/my-accuracy/notes", Notes($"{Day:d-M-yyyy};9:00;10:00;{TestApp.ClientNameB};"), Ct);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Contains("not in Midiora", Assert.Single(result.GetProperty("problems").EnumerateArray()).GetProperty("message").GetString());
    }

    [Fact]
    public async Task Wrong_files_and_periods_are_refused()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        async Task RefusedAsync(HttpContent content) =>
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync("/api/my-accuracy/notes", content, Ct)).StatusCode);
        await RefusedAsync(Notes("", "notes.exe"));
        await RefusedAsync(Notes("", "notes.xlsx"));
        await RefusedAsync(new MultipartFormDataContent { { new ByteArrayContent([]), "file", "notes.csv" } });
        await RefusedAsync(Notes(new string('x', 1024 * 1024)));
        foreach (var period in new[] { "", "from=2026-01-01&to=2026-03-01", "from=2026-02-01&to=2026-01-01", "from=x&to=y" })
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.GetAsync($"/api/my-accuracy?{period}", Ct)).StatusCode);
    }
}
