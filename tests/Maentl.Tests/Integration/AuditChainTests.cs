using System.Net;
using System.Net.Http.Json;
using Maentl.Commands;
using Maentl.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Maentl.Tests.Integration;

/// <summary>
/// The audit log only grows, and tampering shows, also by the owner of the database. Each test gets a
/// database of its own, because it breaks the log on purpose.
/// </summary>
public sealed class AuditChainTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Verification(bool Valid, long Events, long? FirstBroken, long? AnchoredEvents, DateTime? AnchoredAt);

    private static async Task WithAsync(Func<TestApp, HttpClient, Task> test)
    {
        await using var app = new TestApp();
        await app.InitializeAsync();
        app.SkipIfUnavailable();
        // Several events at the same time: they still get one number each.
        var sam = await app.SignInAsync(TestApp.SamA);
        var created = await Task.WhenAll(Enumerable.Range(0, 12).Select(i =>
            sam.PostAsJsonAsync("/api/clients", new { clientNumber = $"C{i}", name = $"Client {i}" }, Ct)));
        Assert.All(created, r => r.EnsureSuccessStatusCode());
        await test(app, await app.SignInAsync(TestApp.AdamA));
    }

    private static async Task<Verification> VerifyAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<Verification>("/api/audit/verification", Ct))!;

    private static Task AnchorAsync(TestApp app) => app.Factory.Services.GetRequiredService<AuditAnchorWorker>().RunOnceAsync(Ct);

    private static async Task RunAsync(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The owner of the database, with the trigger out of the way.</summary>
    private static Task TamperAsync(TestApp app, string sql) => RunAsync(app.OwnerConnection, $"""
        ALTER TABLE "AuditEvents" DISABLE TRIGGER USER; {sql}; ALTER TABLE "AuditEvents" ENABLE TRIGGER USER;
        """);

    private const string FirmA = "\"TenantId\" = 'a1111111-1111-1111-1111-111111111111'";

    [Theory]
    [InlineData("UPDATE \"AuditEvents\" SET \"ActorEmail\" = 'someone@else.test' WHERE \"Seq\" = 5 AND " + FirmA, 5)]
    [InlineData("UPDATE \"AuditEvents\" SET \"After\" = '{}' WHERE \"Seq\" = 1 AND " + FirmA, 1)]
    [InlineData("UPDATE \"AuditEvents\" SET \"At\" = \"At\" - interval '1 microsecond' WHERE \"Seq\" = 7 AND " + FirmA, 7)]
    [InlineData("DELETE FROM \"AuditEvents\" WHERE \"Seq\" = 4 AND " + FirmA, 4)]
    [InlineData("DELETE FROM \"AuditEvents\" WHERE \"Seq\" = 1 AND " + FirmA, 1)]
    public async Task A_changed_or_removed_event_shows(string sql, long broken) => await WithAsync(async (app, admin) =>
    {
        var before = await VerifyAsync(admin);
        Assert.True(before is { Valid: true, Events: >= 12, FirstBroken: null });
        await TamperAsync(app, sql);
        var after = await VerifyAsync(admin);
        Assert.False(after.Valid);
        Assert.Equal(broken, after.FirstBroken);

        await AnchorAsync(app); // a broken log is not written down as good
        Assert.Null((await VerifyAsync(admin)).AnchoredEvents);
    });

    [Fact]
    public async Task A_shortened_or_rewritten_log_does_not_fit_the_anchor() => await WithAsync(async (app, admin) =>
    {
        await AnchorAsync(app);
        var sound = await VerifyAsync(admin);
        Assert.True(sound.Valid);
        Assert.Equal(sound.Events, sound.AnchoredEvents);
        Assert.DoesNotContain("@", await File.ReadAllTextAsync(app.AnchorFile, Ct)); // ids, numbers and hashes only

        // The log grows on: still fits.
        (await admin.PostAsJsonAsync("/api/teams", new { name = "New", members = Array.Empty<object>() }, Ct)).EnsureSuccessStatusCode();
        Assert.True((await VerifyAsync(admin)).Valid);

        // Without its last events the chain itself is fine; only the anchor knows.
        await TamperAsync(app, $"DELETE FROM \"AuditEvents\" WHERE \"Seq\" > {sound.Events - 2} AND {FirmA}");
        var cut = await VerifyAsync(admin);
        Assert.Equal((false, sound.Events - 1), (cut.Valid, cut.FirstBroken));
        await AnchorAsync(app);
        Assert.Equal(sound.AnchoredAt, (await VerifyAsync(admin)).AnchoredAt); // the good anchor stays

        // New events make it as long as before, with other contents.
        for (var i = 0; i < 3; i++)
            (await admin.PostAsJsonAsync("/api/teams", new { name = $"Filler {i}", members = Array.Empty<object>() }, Ct)).EnsureSuccessStatusCode();
        Assert.False((await VerifyAsync(admin)).Valid);
    });

    private static async Task<(int Code, string Text)> AfterRestoreAsync(TestApp app)
    {
        var output = new StringWriter();
        return (await FirmCommands.RunAsync(["after-restore"], app.Factory.Services, "https://app.midiora.test", output), output.ToString());
    }

    [Fact]
    public async Task After_a_restore_the_shorter_log_counts_again_and_what_people_ended_stays_ended() => await WithAsync(async (app, admin) =>
    {
        await AnchorAsync(app);
        var backedUp = (await VerifyAsync(admin)).Events;
        for (var i = 0; i < 3; i++)
            (await admin.PostAsJsonAsync("/api/teams", new { name = $"Later {i}", members = Array.Empty<object>() }, Ct)).EnsureSuccessStatusCode();
        await AnchorAsync(app);

        // What the database looks like when the older backup is back: also with a connection someone has ended since.
        var directory = Guid.NewGuid();
        await TamperAsync(app, $"""
            DELETE FROM "AuditEvents" WHERE "Seq" > {backedUp} AND {FirmA};
            INSERT INTO "MicrosoftDirectories" ("TenantId", "DirectoryId", "SwitchedOnAt") VALUES ('{TestApp.FirmA}', '{directory}', now());
            INSERT INTO "MicrosoftConnections" ("Id", "TenantId", "UserId", "DirectoryId", "MicrosoftUserId", "AccountName", "Tokens", "ReconnectNeeded", "ConnectedAt", "CreatedAt", "CreatedBy")
            VALUES (gen_random_uuid(), '{TestApp.FirmA}', '{await app.UserIdAsync(TestApp.AliceA)}', '{directory}', gen_random_uuid(), 'a@b.test', 'CfDJ8abc', false, now(), now(), 'test')
            """);
        Assert.False((await VerifyAsync(admin)).Valid);

        var (code, text) = await AfterRestoreAsync(app);
        Assert.Equal(0, code);
        Assert.Contains("Audit log sound, 3 known events lost, 1 Microsoft 365 connections ended", text);
        Assert.Equal(0, await app.ScalarAsync<long>("SELECT count(*) FROM \"MicrosoftConnections\""));
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/audit/verification", Ct)).StatusCode); // the session is over

        admin = await app.SignInAsync(TestApp.AdamA);
        var after = await VerifyAsync(admin);
        Assert.True(after.Valid);
        Assert.Equal(after.Events, after.AnchoredEvents);
        Assert.Contains("LostEvents", await admin.GetStringAsync("/api/audit?EntityType=Restore", Ct));
    });

    [Fact]
    public async Task A_restore_is_no_excuse_for_a_log_that_was_changed() => await WithAsync(async (app, admin) =>
    {
        await AnchorAsync(app);
        var sound = (await VerifyAsync(admin)).Events;
        // Cut off, and filled up again with other events: sound in itself, and longer than the anchor.
        await TamperAsync(app, $"DELETE FROM \"AuditEvents\" WHERE \"Seq\" > {sound - 2} AND {FirmA}");
        for (var i = 0; i < 3; i++)
            (await admin.PostAsJsonAsync("/api/teams", new { name = $"Filler {i}", members = Array.Empty<object>() }, Ct)).EnsureSuccessStatusCode();

        var (code, text) = await AfterRestoreAsync(app);
        Assert.Equal(1, code);
        Assert.Contains("AUDIT LOG WAS CHANGED", text);
        Assert.False((await VerifyAsync(await app.SignInAsync(TestApp.AdamA))).Valid);
    });

    [Fact]
    public async Task The_api_can_only_add_and_only_in_its_own_name() => await WithAsync(async (app, admin) =>
    {
        async Task RefusedAsync(string sql)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(app.AppConnection,
                $"SELECT set_config('app.tenant_id', '{TestApp.FirmA}', false), set_config('app.user_id', '', false); {sql}"));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState); // no right to, before any trigger
        }
        string Insert(string actor) => $"""
            INSERT INTO "AuditEvents" ("TenantId", "At", "ActorUserId", "Action", "EntityType", "EntityId", "Seq", "Hash")
            VALUES ('{TestApp.FirmA}', '2020-01-01', {actor}, 'Created', 'Test', 'x', 999, 'made up')
            """;
        await RefusedAsync("UPDATE \"AuditEvents\" SET \"Action\" = 'Updated'");
        await RefusedAsync("DELETE FROM \"AuditEvents\"");
        await RefusedAsync("TRUNCATE \"AuditEvents\"");
        await RefusedAsync(Insert($"'{Guid.NewGuid()}'"));

        // Its own number, time and hash are not taken over.
        var events = (await VerifyAsync(admin)).Events;
        await RunAsync(app.AppConnection, $"SELECT set_config('app.tenant_id', '{TestApp.FirmA}', false), set_config('app.user_id', '', false); {Insert("NULL")}");
        Assert.Equal(events + 1, await app.ScalarAsync<long>("SELECT \"Seq\" FROM \"AuditEvents\" WHERE \"EntityType\" = 'Test' AND \"At\" > now() - interval '1 minute'"));
        Assert.Equal((true, events + 1), ((await VerifyAsync(admin)).Valid, (await VerifyAsync(admin)).Events));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await app.SignInAsync(TestApp.PaulaA)).GetAsync("/api/audit/verification", Ct)).StatusCode);
    });
}
