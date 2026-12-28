using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BL.Suggestions;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>The pilot report from switching it on to the partner's page, and what the database refuses.</summary>
public sealed class PilotReportDataTests(TestApp app) : IClassFixture<TestApp>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Monday = PilotReport.FirstMonday(FirmClock.Today.AddDays(-20));
    private static readonly DateTime Counted = FirmClock.Day(Monday.AddDays(PilotReport.DaysUntilCounted)).From.AddHours(3);

    public async ValueTask InitializeAsync()
    {
        if (!app.Available) return;
        foreach (var table in new[] { "ReportWeeks", "TimeEntries", "Suggestions" })
            await app.ScalarAsync<long>($"WITH gone AS (DELETE FROM \"{table}\" RETURNING 1) SELECT count(*) FROM gone");
        await app.ScalarAsync<long>("WITH x AS (UPDATE \"Tenants\" SET \"PilotReportFrom\" = NULL, \"ActivityRetentionDays\" = 60 RETURNING 1) SELECT count(*) FROM x");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task SwitchOnAsync(HttpClient admin, DateOnly? since = null)
    {
        (await admin.PutAsJsonAsync("/api/firm/settings", new { pilotReport = true }, Ct)).EnsureSuccessStatusCode();
        await app.ScalarAsync<int>($"UPDATE \"Tenants\" SET \"PilotReportFrom\" = '{since ?? Monday:yyyy-MM-dd}' WHERE \"Id\" = '{TestApp.FirmA}' RETURNING 1");
    }

    private Task<int> SuggestAsync(Guid user, SuggestionStatus status, string reason = "Geheime reden", Guid? firm = null) => app.ScalarAsync<int>($"""
        INSERT INTO "Suggestions" ("Id", "TenantId", "UserId", "StartedAt", "EndedAt", "Minutes", "ActivityEventIds", "Confidence", "Reason", "Status", "EditedByUser", "CreatedAt", "CreatedBy")
        VALUES ('{Guid.NewGuid()}', '{firm ?? TestApp.FirmA}', '{user}', '{FirmClock.Day(Monday.AddDays(1)).From.AddHours(9):O}', '{FirmClock.Day(Monday.AddDays(1)).From.AddHours(10):O}', 60,
                ARRAY[]::uuid[], 0.9, '{reason}', {(int)status}, false, now(), 'test') RETURNING 1
        """);

    private async Task<int> CountAsync(DateTime? now = null)
    {
        using var scope = app.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(TestApp.FirmA, null, PilotReportService.Actor);
        return await scope.ServiceProvider.GetRequiredService<IPilotReportService>().CountAsync(now ?? Counted);
    }

    private Task<long> RowsAsync() => app.ScalarAsync<long>("SELECT count(*) FROM \"ReportWeeks\"");

    private async Task<Guid[]> PeopleAsync() =>
        [await app.UserIdAsync(TestApp.AliceA), await app.UserIdAsync(TestApp.BobA), await app.UserIdAsync(TestApp.SamA), await app.UserIdAsync(TestApp.PaulaA), await app.UserIdAsync(TestApp.DaveA)];

    [Fact]
    public async Task Nothing_is_counted_until_the_firm_switches_it_on_and_off_deletes_it()
    {
        app.SkipIfUnavailable();
        foreach (var person in await PeopleAsync()) await SuggestAsync(person, SuggestionStatus.Rejected);
        Assert.Equal(0, await CountAsync());
        var (adam, paula) = (await app.SignInAsync(TestApp.AdamA), await app.SignInAsync(TestApp.PaulaA));
        Assert.Equal(JsonValueKind.Null, (await paula.GetFromJsonAsync<JsonElement>("/api/pilot-report", Ct)).GetProperty("from").ValueKind);

        Task<long> LoggedAsync() => app.ScalarAsync<long>(
            $"SELECT count(*) FROM \"AuditEvents\" WHERE \"ActorEmail\" = '{TestApp.AdamA}' AND \"After\"::text LIKE '%PilotReportFrom%{FirmClock.Today:yyyy-MM-dd}%'");
        var logged = await LoggedAsync();

        // Switched on today: weeks before today never count, whatever is still stored of them.
        (await adam.PutAsJsonAsync("/api/firm/settings", new { pilotReport = true }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal((0, 0L), (await CountAsync(), await RowsAsync()));
        Assert.Equal(logged + 1, await LoggedAsync());

        await SwitchOnAsync(adam);
        Assert.Equal((1, 1L), (await CountAsync(), await RowsAsync())); // one source only: no breakdown

        (await adam.PutAsJsonAsync("/api/firm/settings", new { pilotReport = false }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task Partners_see_the_firms_totals_and_a_counted_week_never_changes()
    {
        app.SkipIfUnavailable();
        await SwitchOnAsync(await app.SignInAsync(TestApp.AdamA));
        foreach (var person in await PeopleAsync()) await SuggestAsync(person, SuggestionStatus.Rejected);
        var carol = await app.UserIdAsync(TestApp.CarolB);
        await SuggestAsync(carol, SuggestionStatus.Rejected, firm: TestApp.FirmB); // another firm

        Assert.Equal(0, await CountAsync(Counted.AddDays(-1))); // still three days to finish the week
        Assert.Equal(1, await CountAsync());

        await SuggestAsync(await app.UserIdAsync(TestApp.AliceA), SuggestionStatus.Rejected);
        Assert.Equal(0, await CountAsync(Counted.AddDays(1)));

        var paula = await app.SignInAsync(TestApp.PaulaA);
        var text = await paula.GetStringAsync("/api/pilot-report", Ct);
        var week = Assert.Single(JsonDocument.Parse(text).RootElement.GetProperty("weeks").EnumerateArray());
        var total = week.GetProperty("total");
        Assert.Equal((5, 5, 300), (total.GetProperty("people").GetInt32(), total.GetProperty("notWork").GetInt32(), total.GetProperty("suggestedMinutes").GetInt32()));
        Assert.DoesNotContain("Geheime reden", text);
        foreach (var person in await PeopleAsync()) Assert.DoesNotContain(person.ToString(), text);

        // The other firm's partner sees their own report, which is off.
        var other = await (await app.SignInAsync(TestApp.CarolB)).GetFromJsonAsync<JsonElement>("/api/pilot-report", Ct);
        Assert.Empty(other.GetProperty("weeks").EnumerateArray());
    }

    [Fact]
    public async Task Four_people_give_an_empty_week_also_when_the_fifth_comes_later()
    {
        app.SkipIfUnavailable();
        await SwitchOnAsync(await app.SignInAsync(TestApp.AdamA));
        var people = await PeopleAsync();
        foreach (var person in people[..4]) await SuggestAsync(person, SuggestionStatus.Rejected);
        await SuggestAsync(people[4], SuggestionStatus.Open);
        Assert.Equal(1, await CountAsync());
        await SuggestAsync(people[4], SuggestionStatus.Rejected);
        Assert.Equal(0, await CountAsync());

        var week = Assert.Single((await (await app.SignInAsync(TestApp.PaulaA)).GetFromJsonAsync<JsonElement>("/api/pilot-report", Ct)).GetProperty("weeks").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, week.GetProperty("total").ValueKind);
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT sum(\"People\" + \"NotWork\" + \"Open\" + \"Days\") FROM \"ReportWeeks\""));
    }

    [Fact]
    public async Task Activity_must_be_kept_long_enough_to_count_a_whole_week()
    {
        app.SkipIfUnavailable();
        var adam = await app.SignInAsync(TestApp.AdamA);
        async Task<HttpStatusCode> SaveAsync(object settings) => (await adam.PutAsJsonAsync("/api/firm/settings", settings, Ct)).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await SaveAsync(new { pilotReport = true, activityRetentionDays = 13 }));
        Assert.Equal(HttpStatusCode.OK, await SaveAsync(new { pilotReport = true, activityRetentionDays = 14 }));
        Assert.Equal(HttpStatusCode.BadRequest, await SaveAsync(new { activityRetentionDays = 13 }));
        Assert.Equal(HttpStatusCode.OK, await SaveAsync(new { pilotReport = false, activityRetentionDays = 13 }));
        Assert.Equal(HttpStatusCode.OK, await SaveAsync(new { activityRetentionDays = 60 }));

        // Weeks that already lost suggestions are left out, not counted wrong.
        await SwitchOnAsync(adam);
        await app.ScalarAsync<int>($"UPDATE \"Tenants\" SET \"ActivityRetentionDays\" = 14 WHERE \"Id\" = '{TestApp.FirmA}' RETURNING 1");
        Assert.Equal(0, await CountAsync(FirmClock.Day(Monday.AddDays(16)).From.AddHours(3)));
    }

    [Fact]
    public async Task The_database_refuses_small_groups_changes_and_rows_written_by_people()
    {
        app.SkipIfUnavailable();
        Task<int> InsertAsync(string monday, int source, int people, int unchanged) => app.ScalarAsync<int>($"""
            INSERT INTO "ReportWeeks" ("TenantId", "Monday", "Source", "People", "Unchanged", "TimeChanged", "DossierMissing", "DossierChanged", "ClientMissing", "ClientChanged",
                "Split", "NotWork", "SuggestedMinutes", "BookedMinutes", "CorrectedMinutes", "NoClientMinutes", "Open", "Days", "DaysFinished")
            VALUES ('{TestApp.FirmA}', '{monday}', {source}, {people}, {unchanged}, 0,0,0,0,0,0,0,0,0,0,0,0,0,0) RETURNING 1
            """);
        foreach (var (monday, source, people, unchanged) in new[] { ("2026-11-30", 0, 4, 1), ("2026-11-30", 0, 0, 1), ("2026-11-30", 1, 0, 0), ("2026-12-01", 0, 5, 1), ("2026-11-30", 9, 5, 1), ("2026-11-30", 0, 5, -1) })
            await Assert.ThrowsAsync<Npgsql.PostgresException>(() => InsertAsync(monday, source, people, unchanged));

        ReportWeek Row() => new() { TenantId = TestApp.FirmA, Monday = Monday, Source = ReportSource.Total, People = 5, Unchanged = 5 };
        async Task AsAsync(Guid? user, Func<MaentlDbContext, Task> work)
        {
            using var scope = app.Factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(TestApp.FirmA, user, "test");
            await work(scope.ServiceProvider.GetRequiredService<MaentlDbContext>());
        }
        var paula = await app.UserIdAsync(TestApp.PaulaA);
        await Assert.ThrowsAsync<DbUpdateException>(() => AsAsync(paula, db => { db.ReportWeeks.Add(Row()); return db.SaveChangesAsync(Ct); }));
        await AsAsync(null, db => { db.ReportWeeks.Add(Row()); return db.SaveChangesAsync(Ct); });
        await AsAsync(null, async db => Assert.Equal(0, await db.ReportWeeks.ExecuteUpdateAsync(s => s.SetProperty(w => w.Unchanged, 1), Ct)));
        Assert.Equal(1, await RowsAsync());
    }
}
