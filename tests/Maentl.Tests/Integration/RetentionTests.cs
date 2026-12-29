using System.Net;
using System.Net.Http.Json;
using BL.Work;
using BL.Retention;
using DTO;
using Enums;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>
/// Retention of raw activity: the firm's setting (who may read and change it, its bounds, the
/// audit trail), the purge (only old rows, only the firm's own, suggestions handled) and ingest
/// refusing activity that is already past the period.
/// </summary>
public sealed class RetentionTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record SettingsBody(string FirmName, int ActivityRetentionDays, int MinRetentionDays, int MaxRetentionDays);

    [Fact]
    public async Task Everyone_sees_the_retention_period_and_only_firm_admins_change_it()
    {
        app.SkipIfUnavailable();

        var alice = await app.SignInAsync(TestApp.AliceA);
        var settings = await alice.GetFromJsonAsync<SettingsBody>("/api/firm/settings", Ct);
        Assert.Equal(new SettingsBody("Firm A", 60, 7, 365), settings);

        var bob = await app.SignInAsync(TestApp.BobA); // manager, not admin
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PutAsJsonAsync("/api/firm/settings", new { activityRetentionDays = 30 }, Ct)).StatusCode);

        var carol = await app.SignInAsync(TestApp.CarolB); // admin of firm B
        Assert.Equal(HttpStatusCode.BadRequest, (await carol.PutAsJsonAsync("/api/firm/settings", new { activityRetentionDays = 3 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await carol.PutAsJsonAsync("/api/firm/settings", new { activityRetentionDays = 1000 }, Ct)).StatusCode);

        // Other tests change firm B's settings too, before or after this one.
        Task<long> ChangesByCarol() => app.ScalarAsync<long>(
            $"SELECT count(*) FROM \"AuditEvents\" WHERE \"TenantId\" = '{TestApp.FirmB}' AND \"EntityType\" = 'Tenant' AND \"ActorEmail\" = '{TestApp.CarolB}'");
        var before = await ChangesByCarol();
        var changed = await carol.PutAsJsonAsync("/api/firm/settings", new { activityRetentionDays = 30 }, Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(30, (await changed.Content.ReadFromJsonAsync<SettingsBody>(Ct))!.ActivityRetentionDays);

        // Only firm B changed, and the change is in firm B's audit log.
        Assert.Equal(60, await app.ScalarAsync<int>($"SELECT \"ActivityRetentionDays\" FROM \"Tenants\" WHERE \"Id\" = '{TestApp.FirmA}'"));
        Assert.Equal(before + 1, await ChangesByCarol());

        // The database refuses a nonsense period even without the API.
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() =>
            app.ScalarAsync<int>($"UPDATE \"Tenants\" SET \"ActivityRetentionDays\" = 0 WHERE \"Id\" = '{TestApp.FirmB}' RETURNING 1"));
    }

    private sealed record DomainsBody(string[] BrowserDomains);

    [Fact]
    public async Task Firm_admins_set_the_sites_the_extension_records_in_detail()
    {
        app.SkipIfUnavailable();
        var carol = await app.SignInAsync(TestApp.CarolB);

        var defaults = await carol.GetFromJsonAsync<DomainsBody>("/api/firm/settings", Ct);
        Assert.Contains("belastingdienst.nl", defaults!.BrowserDomains);

        // Typed loosely: addresses, wildcards, www and duplicates all become plain domains.
        var saved = await carol.PutAsJsonAsync("/api/firm/settings",
            new { browserDomains = new[] { "https://www.Nextens.nl/login?x=1", "*.kvk.nl", "kvk.nl", " " } }, Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(["kvk.nl", "nextens.nl"], (await saved.Content.ReadFromJsonAsync<DomainsBody>(Ct))!.BrowserDomains);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await carol.PutAsJsonAsync("/api/firm/settings", new { browserDomains = new[] { "not a domain" } }, Ct)).StatusCode);

        var bob = await app.SignInAsync(TestApp.BobA);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await bob.PutAsJsonAsync("/api/firm/settings", new { browserDomains = new[] { "kvk.nl" } }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Purge_deletes_only_this_firms_activity_older_than_the_period()
    {
        app.SkipIfUnavailable();

        var alice = await UserIdAsync(TestApp.AliceA);
        var carol = await UserIdAsync(TestApp.CarolB);
        var oldA = await InsertActivityAsync(TestApp.FirmA, alice, daysAgo: 100);
        var recentA = await InsertActivityAsync(TestApp.FirmA, alice, daysAgo: 10);
        var oldB = await InsertActivityAsync(TestApp.FirmB, carol, daysAgo: 100);
        var openOld = await InsertSuggestionAsync(TestApp.FirmA, alice, daysAgo: 100, SuggestionStatus.Open, oldA);
        var acceptedOld = await InsertSuggestionAsync(TestApp.FirmA, alice, daysAgo: 100, SuggestionStatus.Accepted, oldA);
        var openRecent = await InsertSuggestionAsync(TestApp.FirmA, alice, daysAgo: 10, SuggestionStatus.Open, recentA);
        foreach (var (hash, days) in new[] { ('a', 100), ('b', 10) }) // appointments Alice deleted
            await app.ScalarAsync<int>($"INSERT INTO \"ForgottenAppointments\" (\"Id\", \"TenantId\", \"UserId\", \"KeyHash\", \"StartedAt\", \"CreatedAt\", \"CreatedBy\") VALUES ('{Guid.NewGuid()}', '{TestApp.FirmA}', '{alice}', '{new string(hash, 64)}', now() - interval '{days} days', now(), 'test') RETURNING 1");

        RetentionResult result;
        using (var scope = app.Factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(TestApp.FirmA, null, ActivityRetentionService.Actor);
            result = await scope.ServiceProvider.GetRequiredService<IActivityRetentionService>().PurgeAsync(DateTime.UtcNow);
        }

        Assert.Equal(1, result.Activities);
        Assert.Equal(1, result.Suggestions);
        Assert.Equal(1, result.SuggestionsUnlinked);

        Assert.False(await ExistsAsync("ActivityEvents", oldA));
        Assert.True(await ExistsAsync("ActivityEvents", recentA));
        Assert.True(await ExistsAsync("ActivityEvents", oldB)); // another firm: not touched
        Assert.False(await ExistsAsync("Suggestions", openOld));
        Assert.True(await ExistsAsync("Suggestions", acceptedOld)); // kept as the record of what was accepted...
        Assert.Equal(0, await app.ScalarAsync<int>($"SELECT cardinality(\"ActivityEventIds\") FROM \"Suggestions\" WHERE \"Id\" = '{acceptedOld}'")); // ...without links
        Assert.True(await ExistsAsync("Suggestions", openRecent));

        Assert.Equal(new string('b', 64), await app.ScalarAsync<string>("SELECT string_agg(\"KeyHash\", ' ') FROM \"ForgottenAppointments\""));

        // Counts in the audit log, nothing of the deleted content.
        var logged = await app.ScalarAsync<string>(
            $"SELECT \"After\"::text FROM \"AuditEvents\" WHERE \"TenantId\" = '{TestApp.FirmA}' AND \"EntityId\" = 'retention' ORDER BY \"Id\" DESC LIMIT 1");
        Assert.Equal("1", await app.ScalarAsync<string>(
            $"SELECT \"After\"::jsonb ->> 'Activities' FROM \"AuditEvents\" WHERE \"TenantId\" = '{TestApp.FirmA}' AND \"EntityId\" = 'retention' ORDER BY \"Id\" DESC LIMIT 1"));
        Assert.DoesNotContain("Retention test", logged);
    }

    [Fact]
    public async Task Ingest_does_not_store_activity_older_than_the_period()
    {
        app.SkipIfUnavailable();
        await app.ScalarAsync<int>($"UPDATE \"Tenants\" SET \"ActivityRetentionDays\" = 7 WHERE \"Id\" = '{TestApp.FirmA}' RETURNING 1");
        try
        {
            var alice = await UserIdAsync(TestApp.AliceA);
            var now = DateTime.UtcNow;
            using var scope = app.Factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantOverride>().ActAs(TestApp.FirmA, alice, TestApp.AliceA);
            var result = await scope.ServiceProvider.GetRequiredService<IActivityService>().IngestAsync(new ActivityBatchRequest
            {
                Activities =
                [
                    new ActivityRequest { Source = ActivitySource.Desktop, StartedAt = now.AddDays(-10), EndedAt = now.AddDays(-10).AddMinutes(5), Title = "Expired block" },
                    new ActivityRequest { Source = ActivitySource.Desktop, StartedAt = now.AddDays(-1), EndedAt = now.AddDays(-1).AddMinutes(5), Title = "Fresh block" },
                ],
            }, deviceId: null);

            Assert.Equal(new ActivityBatchResult(1, 0, 1), result);
            Assert.Equal(0L, await app.ScalarAsync<long>("SELECT count(*) FROM \"ActivityEvents\" WHERE \"Title\" = 'Expired block'"));
        }
        finally
        {
            await app.ScalarAsync<int>($"UPDATE \"Tenants\" SET \"ActivityRetentionDays\" = 60 WHERE \"Id\" = '{TestApp.FirmA}' RETURNING 1");
        }
    }

    private Task<Guid> UserIdAsync(string email) =>
        app.ScalarAsync<Guid>($"SELECT \"Id\" FROM \"AspNetUsers\" WHERE \"Email\" = '{email}'");

    private Task<bool> ExistsAsync(string table, Guid id) =>
        app.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM \"{table}\" WHERE \"Id\" = '{id}')");

    private Task<Guid> InsertActivityAsync(Guid firm, Guid user, int daysAgo) =>
        app.ScalarAsync<Guid>($"""
            INSERT INTO "ActivityEvents" ("Id", "TenantId", "UserId", "Source", "StartedAt", "EndedAt", "App", "Title", "CreatedAt", "CreatedBy")
            VALUES (gen_random_uuid(), '{firm}', '{user}', 0, now() - interval '{daysAgo} days', now() - interval '{daysAgo} days' + interval '5 minutes',
                    'EXCEL', 'Retention test', now(), 'test')
            RETURNING "Id"
            """);

    private Task<Guid> InsertSuggestionAsync(Guid firm, Guid user, int daysAgo, SuggestionStatus status, Guid activity) =>
        app.ScalarAsync<Guid>($"""
            INSERT INTO "Suggestions" ("Id", "TenantId", "UserId", "StartedAt", "EndedAt", "Minutes", "ActivityEventIds", "Confidence", "Reason", "Status", "CreatedAt", "CreatedBy")
            VALUES (gen_random_uuid(), '{firm}', '{user}', now() - interval '{daysAgo} days', now() - interval '{daysAgo} days' + interval '5 minutes',
                    5, ARRAY['{activity}']::uuid[], 0.5, 'Retention test', {(int)status}, now(), 'test')
            RETURNING "Id"
            """);
}
