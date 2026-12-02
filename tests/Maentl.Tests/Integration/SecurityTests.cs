using System.Net;
using System.Net.Http.Json;
using Npgsql;

namespace Maentl.Tests.Integration;

/// <summary>
/// Attacks the real API and database: no session, a session without MFA, another firm's
/// data, missing CSRF header, brute force. Every case must fail closed.
/// </summary>
public sealed class SecurityTests(TestApp app) : IClassFixture<TestApp>
{
    private sealed record ProjectBody(int Id, string Name);

    [Fact]
    public async Task Api_without_session_is_unauthorized()
    {
        app.SkipIfUnavailable();
        var response = await app.CreateClient().GetAsync("/api/projects", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Session_without_mfa_can_only_reach_session_endpoints()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();

        var login = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.DaveA, password = TestApp.Password }, ct);
        Assert.Equal("mfa_enrollment_required", (await login.Content.ReadFromJsonAsync<TestApp.StatusBody>(ct))!.Status);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/bff/user", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/bff/mfa/setup", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/projects", ct)).StatusCode);
    }

    [Fact]
    public async Task Wrong_mfa_code_does_not_sign_in()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();

        await client.PostAsJsonAsync("/bff/login", new { email = TestApp.AliceA, password = TestApp.Password }, ct);
        var mfa = await client.PostAsJsonAsync("/bff/login/mfa", new { code = "000000" }, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, mfa.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/projects", ct)).StatusCode);
    }

    [Fact]
    public async Task Each_firm_sees_only_its_own_projects()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var alice = await app.SignInAsync(TestApp.AliceA);
        var aliceProjects = await alice.GetFromJsonAsync<ProjectBody[]>("/api/projects", ct);
        Assert.Contains(aliceProjects!, p => p.Name == TestApp.ProjectA);
        Assert.DoesNotContain(aliceProjects!, p => p.Name == TestApp.ProjectB);

        var carol = await app.SignInAsync(TestApp.CarolB);
        var carolProjects = await carol.GetFromJsonAsync<ProjectBody[]>("/api/projects", ct);
        Assert.Contains(carolProjects!, p => p.Name == TestApp.ProjectB);
        Assert.DoesNotContain(carolProjects!, p => p.Name == TestApp.ProjectA);
    }

    [Fact]
    public async Task Another_firms_record_by_id_is_not_found_for_read_change_or_delete()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var bob = await app.SignInAsync(TestApp.BobA); // manager in firm A: allowed to change projects

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/projects/{app.ProjectBId}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PutAsync($"/api/projects/archive/{app.ProjectBId}", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/projects/{app.ProjectBId}", ct)).StatusCode);

        // Firm B's project is untouched.
        var carol = await app.SignInAsync(TestApp.CarolB);
        Assert.Equal(HttpStatusCode.OK, (await carol.GetAsync($"/api/projects/{app.ProjectBId}", ct)).StatusCode);
    }

    [Fact]
    public async Task New_records_belong_to_the_callers_firm()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var bob = await app.SignInAsync(TestApp.BobA);

        var created = await bob.PostAsJsonAsync("/api/projects", new { name = "Created by Bob", ownerEmail = TestApp.BobA }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var carol = await app.SignInAsync(TestApp.CarolB);
        var carolProjects = await carol.GetFromJsonAsync<ProjectBody[]>("/api/projects", ct);
        Assert.DoesNotContain(carolProjects!, p => p.Name == "Created by Bob");
    }

    [Fact]
    public async Task Colleagues_personal_calendar_event_is_not_found()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var alice = await app.SignInAsync(TestApp.AliceA);
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/calendar/{app.AliceEventId}", ct)).StatusCode);

        var bob = await app.SignInAsync(TestApp.BobA); // same firm, different person
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/calendar/{app.AliceEventId}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/calendar/{app.AliceEventId}", ct)).StatusCode);
    }

    [Fact]
    public async Task Consultant_cannot_use_manager_endpoints()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var alice = await app.SignInAsync(TestApp.AliceA);

        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/api/users", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await alice.PostAsJsonAsync("/api/projects", new { name = "x", ownerEmail = TestApp.AliceA }, ct)).StatusCode);
    }

    [Fact]
    public async Task User_list_contains_only_own_firm()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var bob = await app.SignInAsync(TestApp.BobA);

        var body = await bob.GetStringAsync("/api/users", ct);
        Assert.Contains(TestApp.AliceA, body);
        Assert.DoesNotContain(TestApp.CarolB, body);
    }

    [Fact]
    public async Task State_changing_request_without_csrf_header_is_rejected()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient(csrfHeader: false);

        var response = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.AliceA, password = TestApp.Password }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_passwords()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var client = app.CreateClient();

        for (var i = 0; i < 5; i++)
            await client.PostAsJsonAsync("/bff/login", new { email = TestApp.LockA, password = "wrong-password-123" }, ct);

        var correct = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.LockA, password = TestApp.Password }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
    }

    [Fact]
    public async Task Row_level_security_blocks_other_tenants_even_without_query_filters()
    {
        app.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        await using var conn = new NpgsqlConnection(app.AppConnection);
        await conn.OpenAsync(ct);

        async Task<long> CountAsync(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            return (long)(await cmd.ExecuteScalarAsync(ct))!;
        }

        // No tenant set: the restricted role sees nothing at all.
        Assert.Equal(0, await CountAsync("""SELECT count(*) FROM "Projects" """));

        // Tenant A set: raw SQL (no EF filter) still sees only firm A.
        await using (var set = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{TestApp.FirmA}', false)", conn))
            await set.ExecuteNonQueryAsync(ct);
        Assert.Equal(0, await CountAsync($"""SELECT count(*) FROM "Projects" WHERE "TenantId" = '{TestApp.FirmB}' """));
        Assert.True(await CountAsync("""SELECT count(*) FROM "Projects" """) >= 1);

        // Writing a row for firm B while acting as firm A is refused by the policy's WITH CHECK.
        await using var insert = new NpgsqlCommand($"""
            INSERT INTO "Projects" ("Name", "OwnerEmail", "Status", "IsArchived", "TenantId", "CreatedAt", "CreatedBy")
            VALUES ('smuggled', 'x@a.test', 0, false, '{TestApp.FirmB}', now(), 'attacker')
            """, conn);
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
