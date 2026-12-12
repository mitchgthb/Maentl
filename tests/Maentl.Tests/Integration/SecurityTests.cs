using System.Net;
using System.Net.Http.Json;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Npgsql;

namespace Maentl.Tests.Integration;

/// <summary>
/// Attacks the real API and database: no session, a session without MFA, another firm's
/// data, missing CSRF header, brute force. Every case must fail closed.
/// </summary>
public sealed class SecurityTests(TestApp app) : IClassFixture<TestApp>
{
    private sealed record ClientBody(Guid Id, string Name, string ClientNumber);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Api_without_session_is_unauthorized()
    {
        app.SkipIfUnavailable();
        var response = await app.CreateClient().GetAsync("/api/clients", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Session_without_mfa_can_only_reach_session_endpoints()
    {
        app.SkipIfUnavailable();
        var client = app.CreateClient();

        var login = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.DaveA, password = TestApp.Password }, Ct);
        Assert.Equal("mfa_enrollment_required", (await login.Content.ReadFromJsonAsync<TestApp.StatusBody>(Ct))!.Status);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/bff/mfa/setup", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/clients", Ct)).StatusCode);
    }

    [Fact]
    public async Task Wrong_mfa_code_does_not_sign_in()
    {
        app.SkipIfUnavailable();
        var client = app.CreateClient();

        await client.PostAsJsonAsync("/bff/login", new { email = TestApp.AliceA, password = TestApp.Password }, Ct);
        var mfa = await client.PostAsJsonAsync("/bff/login/mfa", new { code = "000000" }, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, mfa.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/clients", Ct)).StatusCode);
    }

    [Fact]
    public async Task Each_firm_sees_only_its_own_clients()
    {
        app.SkipIfUnavailable();

        var alice = await app.SignInAsync(TestApp.AliceA);
        var aliceClients = await alice.GetFromJsonAsync<ClientBody[]>("/api/clients", Ct);
        Assert.Contains(aliceClients!, c => c.Name == TestApp.ClientNameA);
        Assert.DoesNotContain(aliceClients!, c => c.Name == TestApp.ClientNameB);

        var carol = await app.SignInAsync(TestApp.CarolB);
        var carolClients = await carol.GetFromJsonAsync<ClientBody[]>("/api/clients", Ct);
        Assert.Contains(carolClients!, c => c.Name == TestApp.ClientNameB);
        Assert.DoesNotContain(carolClients!, c => c.Name == TestApp.ClientNameA);
    }

    [Fact]
    public async Task Another_firms_records_by_id_are_not_found()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA); // manager in firm A: allowed to change clients

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/clients/{app.ClientBId}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PutAsJsonAsync($"/api/clients/{app.ClientBId}",
            new { clientNumber = "1001", name = "Taken over" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/dossiers/{app.DossierBId}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PatchAsJsonAsync($"/api/dossiers/{app.DossierBId}/status",
            new { status = "Filed" }, Ct)).StatusCode);

        // Firm B's client is untouched.
        var carol = await app.SignInAsync(TestApp.CarolB);
        var clientB = await carol.GetFromJsonAsync<ClientBody>($"/api/clients/{app.ClientBId}", Ct);
        Assert.Equal(TestApp.ClientNameB, clientB!.Name);
    }

    [Fact]
    public async Task Cannot_link_to_another_firms_client_or_dossier()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);

        var dossier = await bob.PostAsJsonAsync("/api/dossiers",
            new { clientId = app.ClientBId, serviceTypeId = app.ServiceTypeAId, taxYear = 2026, chargeBasis = "Standard", status = "InProgress" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, dossier.StatusCode);

        var entry = await bob.PostAsJsonAsync("/api/time-entries",
            new { dossierId = app.DossierBId, workDate = "2026-11-02", actualMinutes = 30, chargeBasis = "Hourly" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, entry.StatusCode);
    }

    [Fact]
    public async Task Database_refuses_cross_firm_links_even_for_the_owner()
    {
        app.SkipIfUnavailable();

        // The owner bypasses row-level security; the composite (TenantId, Id) foreign key still holds.
        await using var conn = new NpgsqlConnection(app.OwnerConnection);
        await conn.OpenAsync(Ct);
        await using var insert = new NpgsqlCommand($"""
            INSERT INTO "Dossiers" ("Id", "TenantId", "ClientId", "ServiceTypeId", "TaxYear", "ChargeBasis", "Status", "CreatedAt", "CreatedBy")
            VALUES (gen_random_uuid(), '{TestApp.FirmA}', '{app.ClientBId}', '{app.ServiceTypeAId}', 2030, 0, 0, now(), 'attacker')
            """, conn);
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
    }

    [Fact]
    public async Task Consultant_cannot_use_manager_endpoints()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);

        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/api/users", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await alice.PostAsJsonAsync("/api/clients", new { clientNumber = "X1", name = "x" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/api/time-entries/firm?from=2026-01-01&to=2026-12-31", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/api/audit", Ct)).StatusCode);
    }

    [Fact]
    public async Task User_list_contains_only_own_firm()
    {
        app.SkipIfUnavailable();
        var adam = await app.SignInAsync(TestApp.AdamA);
        var alice = await app.SignInAsync(TestApp.AliceA);

        foreach (var body in new[] { await adam.GetStringAsync("/api/users", Ct), await alice.GetStringAsync("/api/users/colleagues", Ct) })
        {
            Assert.Contains(TestApp.AliceA, body);
            Assert.DoesNotContain(TestApp.CarolB, body);
        }
        // Colleagues get names only.
        Assert.DoesNotContain("roles", await alice.GetStringAsync("/api/users/colleagues", Ct));
    }

    [Fact]
    public async Task Recovery_code_signs_in_once_and_is_stored_only_as_a_hash()
    {
        app.SkipIfUnavailable();
        var codes = await app.NewRecoveryCodesAsync(TestApp.RecoverA);
        Assert.All(codes, c => Assert.Matches("^[A-Z0-9]{5}-[A-Z0-9]{5}$", c));

        // The database never holds a usable code.
        var (stored, _) = await app.StoredRecoveryCodesAsync(TestApp.RecoverA);
        Assert.All(codes, c => Assert.DoesNotContain(c, stored!));

        async Task<HttpResponseMessage> RecoverAsync(HttpClient client, string code)
        {
            var login = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.RecoverA, password = TestApp.Password }, Ct);
            Assert.Equal("mfa_required", (await login.Content.ReadFromJsonAsync<TestApp.StatusBody>(Ct))!.Status);
            return await client.PostAsJsonAsync("/bff/login/recovery", new { code }, Ct);
        }

        // Typed as people do: lowercase, without the dash, with spaces around it.
        var typed = " " + codes[0].Replace("-", "").ToLowerInvariant() + " ";
        var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await RecoverAsync(client, typed)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/clients", Ct)).StatusCode);

        // Exactly as shown also works (another code), and a used code is spent.
        Assert.Equal(HttpStatusCode.OK, (await RecoverAsync(app.CreateClient(), codes[1])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RecoverAsync(app.CreateClient(), codes[0])).StatusCode);
        Assert.Equal(8, (await app.StoredRecoveryCodesAsync(TestApp.RecoverA)).Count);
    }

    [Fact]
    public async Task Plain_text_recovery_codes_from_before_hashing_still_work_and_get_hashed()
    {
        app.SkipIfUnavailable();
        await app.StorePlainRecoveryCodesAsync(TestApp.RecoverA, "AAAAA-BBBBB", "CCCCC-DDDDD");

        var client = app.CreateClient();
        await client.PostAsJsonAsync("/bff/login", new { email = TestApp.RecoverA, password = TestApp.Password }, Ct);
        var recover = await client.PostAsJsonAsync("/bff/login/recovery", new { code = "AAAAA-BBBBB" }, Ct);
        Assert.Equal(HttpStatusCode.OK, recover.StatusCode);

        var (stored, count) = await app.StoredRecoveryCodesAsync(TestApp.RecoverA);
        Assert.Equal(1, count);
        Assert.DoesNotContain("CCCCC-DDDDD", stored!); // the remaining code is now a hash
    }

    [Fact]
    public async Task State_changing_request_without_csrf_header_is_rejected()
    {
        app.SkipIfUnavailable();
        var client = app.CreateClient(csrfHeader: false);

        var response = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.AliceA, password = TestApp.Password }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_passwords()
    {
        app.SkipIfUnavailable();
        var client = app.CreateClient();

        for (var i = 0; i < 5; i++)
            await client.PostAsJsonAsync("/bff/login", new { email = TestApp.LockA, password = "wrong-password-123" }, Ct);

        var correct = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.LockA, password = TestApp.Password }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
    }

    [Fact]
    public async Task Every_tenant_table_has_forced_row_level_security()
    {
        app.SkipIfUnavailable();

        // Every entity with a TenantId must be listed (and therefore protected).
        var tenantEntities = typeof(ITenantOwned).Assembly.GetTypes()
            .Where(t => typeof(ITenantOwned).IsAssignableFrom(t) && t is { IsClass: true, IsAbstract: false })
            .Select(t => t.Name)
            .ToList();
        Assert.Equal(tenantEntities.Count, MaentlDbContext.TenantTables.Length);

        await using var conn = new NpgsqlConnection(app.OwnerConnection);
        await conn.OpenAsync(Ct);
        foreach (var table in MaentlDbContext.TenantTables)
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT relrowsecurity AND relforcerowsecurity FROM pg_class WHERE relname = @t", conn);
            cmd.Parameters.AddWithValue("t", table);
            Assert.True((bool?)await cmd.ExecuteScalarAsync(Ct) == true, $"{table} has no forced row-level security.");
        }
    }

    [Fact]
    public async Task Row_level_security_blocks_other_tenants_even_without_query_filters()
    {
        app.SkipIfUnavailable();

        await using var conn = new NpgsqlConnection(app.AppConnection);
        await conn.OpenAsync(Ct);

        async Task<long> CountAsync(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            return (long)(await cmd.ExecuteScalarAsync(Ct))!;
        }

        // No tenant set: the restricted role sees nothing at all.
        Assert.Equal(0, await CountAsync("""SELECT count(*) FROM "Clients" """));

        // Tenant A set: raw SQL (no EF filter) still sees only firm A.
        await using (var set = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{TestApp.FirmA}', false)", conn))
            await set.ExecuteNonQueryAsync(Ct);
        Assert.Equal(0, await CountAsync($"""SELECT count(*) FROM "Clients" WHERE "TenantId" = '{TestApp.FirmB}' """));
        Assert.True(await CountAsync("""SELECT count(*) FROM "Clients" """) >= 1);

        // Writing a row for firm B while acting as firm A is refused by the policy's WITH CHECK.
        await using var insert = new NpgsqlCommand($$"""
            INSERT INTO "Clients" ("Id", "TenantId", "ClientNumber", "Name", "EmailDomains", "FolderPatterns", "IsActive", "CreatedAt", "CreatedBy")
            VALUES (gen_random_uuid(), '{{TestApp.FirmB}}', 'X-1', 'smuggled', '{}', '{}', true, now(), 'attacker')
            """, conn);
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
