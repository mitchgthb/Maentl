using BL.Access;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Maentl.Tests.Integration;

/// <summary>
/// What the database refuses by itself. These tests skip the API and send SQL as the API's own
/// restricted role, as a bug or an injection in the API would: whose rows it can reach, and which
/// values it can store.
/// </summary>
public sealed class DatabaseRulesTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<Guid> IdAsync(string email) => app.ScalarAsync<Guid>($"""SELECT "Id" FROM "AspNetUsers" WHERE "Email" = '{email}'""");

    /// <summary>A connection of the API's role, working for this person (or for nobody).</summary>
    private async Task<NpgsqlConnection> AsAsync(Guid? user, Guid? firm = null)
    {
        var conn = new NpgsqlConnection(app.AppConnection);
        await conn.OpenAsync(Ct);
        await using var set = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, false), set_config('app.user_id', @u, false)", conn);
        set.Parameters.AddWithValue("t", (firm ?? TestApp.FirmA).ToString());
        set.Parameters.AddWithValue("u", user?.ToString() ?? "");
        await set.ExecuteNonQueryAsync(Ct);
        return conn;
    }

    private static async Task<int> RunAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> CountAsync(NpgsqlConnection conn, string from)
    {
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM " + from, conn);
        return (long)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static async Task RefusedAsync(string state, NpgsqlConnection conn, string sql) =>
        Assert.Equal(state, (await Assert.ThrowsAsync<PostgresException>(() => RunAsync(conn, sql))).SqlState);

    private static string InsertActivity(Guid id, Guid user) => $"""
        INSERT INTO "ActivityEvents" ("Id", "TenantId", "UserId", "Source", "StartedAt", "EndedAt", "Title", "CreatedAt", "CreatedBy")
        VALUES ('{id}', '{TestApp.FirmA}', '{user}', 0, now() - interval '1 hour', now(), 'Private', now(), 'test')
        """;

    private static string InsertSuggestion(Guid id, Guid user) => $"""
        INSERT INTO "Suggestions" ("Id", "TenantId", "UserId", "StartedAt", "EndedAt", "Minutes", "ActivityEventIds", "Confidence", "Reason", "Status", "CreatedAt", "CreatedBy")
        VALUES ('{id}', '{TestApp.FirmA}', '{user}', now() - interval '1 hour', now(), 60, ARRAY[]::uuid[], 0.5, 'test', 0, now(), 'test')
        """;

    private string InsertMemory(Guid id, Guid user) => $"""
        INSERT INTO "AttributionMemories" ("Id", "TenantId", "UserId", "KeyHash", "ClientId", "Count", "LastSeenAt", "CreatedAt", "CreatedBy")
        VALUES ('{id}', '{TestApp.FirmA}', '{user}', '{id:N}{id:N}', '{app.ClientAId}', 1, now(), now(), 'test')
        """;

    private static string InsertForgotten(Guid id, Guid user) => $"""
        INSERT INTO "ForgottenAppointments" ("Id", "TenantId", "UserId", "KeyHash", "StartedAt", "CreatedAt", "CreatedBy")
        VALUES ('{id}', '{TestApp.FirmA}', '{user}', '{id:N}{id:N}', now(), now(), 'test')
        """;

    private static string InsertPause(Guid id, Guid user) => $"""
        INSERT INTO "CapturePauses" ("Id", "TenantId", "UserId", "StartedAt", "EndsAt", "CreatedAt", "CreatedBy")
        VALUES ('{id}', '{TestApp.FirmA}', '{user}', now() - interval '1 hour', now(), now(), 'test')
        """;

    private static readonly Guid Directory = Guid.Parse("d1111111-1111-4111-8111-111111111111");

    private static string InsertDirectory => $"""
        INSERT INTO "MicrosoftDirectories" ("TenantId", "DirectoryId", "SwitchedOnAt") VALUES ('{TestApp.FirmA}', '{Directory}', now()) ON CONFLICT DO NOTHING;
        """;

    // As two statements in one: the count returned is that of both.
    private static string InsertConnection(Guid id, Guid user) => $"""
        INSERT INTO "MicrosoftConnections" ("Id", "TenantId", "UserId", "DirectoryId", "MicrosoftUserId", "AccountName", "Tokens", "ReconnectNeeded", "ConnectedAt", "CreatedAt", "CreatedBy")
        VALUES ('{id}', '{TestApp.FirmA}', '{user}', '{Directory}', '{id}', 'a@b.test', 'CfDJ8abc', false, now(), now(), 'test')
        """;

    private static string InsertTime(Guid id, Guid user, TimeEntryStatus status, Guid? approver = null) => $"""
        INSERT INTO "TimeEntries" ("Id", "TenantId", "UserId", "WorkDate", "ActualMinutes", "ChargeBasis", "ChargedAmount", "IsBillable", "Status", "ConfirmedAt", "ApprovedByUserId", "ApprovedAt", "CreatedAt", "CreatedBy")
        VALUES ('{id}', '{TestApp.FirmA}', '{user}', '2026-09-01', 30, 0, 50, true, {(int)status}, {(status == TimeEntryStatus.Draft ? "NULL" : "now()")},
                {(approver is null ? "NULL, NULL" : $"'{approver}', now()")}, now(), 'test')
        """;

    // ---------- Whose rows ----------

    [Fact]
    public async Task Personal_rows_open_only_for_their_owner_whatever_the_query()
    {
        app.SkipIfUnavailable();
        Guid alice = await IdAsync(TestApp.AliceA), bob = await IdAsync(TestApp.BobA), paula = await IdAsync(TestApp.PaulaA), adam = await IdAsync(TestApp.AdamA);

        await using (var admin = await AsAsync(adam)) await RunAsync(admin, InsertDirectory);
        foreach (var (table, insert) in new (string, Func<Guid, Guid, string>)[]
                 { ("ActivityEvents", InsertActivity), ("Suggestions", InsertSuggestion), ("AttributionMemories", InsertMemory), ("CapturePauses", InsertPause), ("MicrosoftConnections", InsertConnection), ("ForgottenAppointments", InsertForgotten) })
        {
            var row = Guid.NewGuid();
            await using (var own = await AsAsync(alice))
            {
                Assert.Equal(1, await RunAsync(own, insert(row, alice)));
                Assert.Equal(1, await CountAsync(own, $"\"{table}\" WHERE \"Id\" = '{row}'"));
                await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, own, insert(Guid.NewGuid(), bob)); // nothing in someone else's name
                await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, own, $"UPDATE \"{table}\" SET \"UserId\" = '{bob}' WHERE \"Id\" = '{row}'");
            }
            // Her lead, a partner, the admin, and a connection that forgot to say who it works for.
            foreach (var other in new Guid?[] { bob, paula, adam, null })
            {
                await using var conn = await AsAsync(other);
                Assert.Equal(0, await CountAsync(conn, $"\"{table}\" WHERE \"UserId\" = '{alice}'"));
                Assert.Equal(0, await CountAsync(conn, $"\"{table}\" WHERE \"UserId\" = '{alice}' OR 1 = 1 AND \"UserId\" <> '{other ?? Guid.Empty}'"));
                Assert.Equal(0, await RunAsync(conn, $"UPDATE \"{table}\" SET \"CreatedBy\" = 'x' WHERE \"Id\" = '{row}'"));
                Assert.Equal(0, await RunAsync(conn, $"DELETE FROM \"{table}\" WHERE \"Id\" = '{row}'"));
            }
        }
    }

    [Fact]
    public async Task What_a_dossiers_fee_was_used_for_is_read_by_the_firm_and_written_only_with_your_own_time()
    {
        app.SkipIfUnavailable();
        var (alice, sam, id) = (await IdAsync(TestApp.AliceA), await IdAsync(TestApp.SamA), Guid.NewGuid());
        var insert = $"""
            INSERT INTO "FeeUses" ("TenantId", "TimeEntryId", "DossierId", "ServiceTypeId", "Minutes", "HasFee")
            VALUES ('{TestApp.FirmA}', '{id}', '{app.DossierAId}', '{app.ServiceTypeAId}', 30, true)
            """;
        var row = $"\"FeeUses\" WHERE \"TimeEntryId\" = '{id}'";
        await using var own = await AsAsync(alice);
        await RunAsync(own, InsertTime(id, alice, TimeEntryStatus.Draft));
        await using (var colleague = await AsAsync(sam)) await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, colleague, insert);
        await RunAsync(own, insert);
        Assert.Equal(0, await RunAsync(own, $"UPDATE \"FeeUses\" SET \"Minutes\" = 1 WHERE \"TimeEntryId\" = '{id}'"));

        await using (var colleague = await AsAsync(sam))
        {
            Assert.Equal(1, await CountAsync(colleague, row));
            Assert.Equal(0, await RunAsync(colleague, "DELETE FROM " + row));
        }
        await using (var otherFirm = await AsAsync(await IdAsync(TestApp.CarolB), TestApp.FirmB)) Assert.Equal(0, await CountAsync(otherFirm, row));

        // It goes with the entry.
        await RunAsync(own, $"DELETE FROM \"TimeEntries\" WHERE \"Id\" = '{id}'");
        Assert.Equal(0, await CountAsync(own, row));
    }

    [Fact]
    public async Task Every_table_with_a_persons_rows_has_a_rule_for_them()
    {
        app.SkipIfUnavailable();
        // Visible in the firm by design: who is in which team, and the device list (no captured content).
        string[] shared = ["Device", "TeamMember"];
        var personal = typeof(ITenantOwned).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ITenantOwned).IsAssignableFrom(t) && t.GetProperty("UserId") is not null && !shared.Contains(t.Name))
            .Select(t => t.Name).Order().ToArray();
        Assert.Equal(["ActivityEvent", "AttributionMemory", "CapturePause", "ForgottenAppointment", "MicrosoftConnection", "Suggestion", "TimeEntry"], personal);

        foreach (var table in MaentlDbContext.PersonalTables)
            Assert.Equal(1L, await app.ScalarAsync<long>($"SELECT count(*) FROM pg_policies WHERE tablename = '{table}' AND policyname = 'owner_only' AND permissive = 'RESTRICTIVE' AND cmd = 'ALL'"));
        Assert.Equal(4L, await app.ScalarAsync<long>("SELECT count(DISTINCT cmd) FROM pg_policies WHERE tablename = 'TimeEntries' AND permissive = 'RESTRICTIVE'"));
    }

    [Fact]
    public async Task The_database_and_the_api_agree_on_who_sees_and_approves_whom()
    {
        app.SkipIfUnavailable();
        static string Mail(string name) => $"{name}-{Guid.NewGuid().ToString("N")[..8]}@a.test";
        var lead = await app.AddUserAsync(Mail("lead"), UserRole.Manager);
        var lead2 = await app.AddUserAsync(Mail("lead2"), UserRole.Manager);
        var gone = await app.AddUserAsync(Mail("gone"), UserRole.Manager);
        var partnerAdmin = await app.AddUserAsync(Mail("pa"), UserRole.Partner, UserRole.Admin);
        var gonePartner = await app.AddUserAsync(Mail("gp"), UserRole.Partner);
        var noRole = await app.AddUserAsync(Mail("norole"), UserRole.Consultant); // marked as lead without the role for it
        Guid[] members = [await app.AddUserAsync(Mail("m1"), UserRole.Consultant), await app.AddUserAsync(Mail("m2"), UserRole.Assistant), await app.AddUserAsync(Mail("m3"), UserRole.Consultant)];

        await using var db = new MaentlDbContext(new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(app.OwnerConnection).Options);
        Team Team(string name, params (Guid User, bool Lead)[] people) => new()
        {
            TenantId = TestApp.FirmA, Name = name + Guid.NewGuid().ToString("N")[..6], CreatedBy = "test",
            Members = [.. people.Select(p => new TeamMember { TenantId = TestApp.FirmA, UserId = p.User, IsLead = p.Lead, CreatedBy = "test" })],
        };
        db.Teams.AddRange(
            Team("one", (lead, true), (members[0], false), (lead2, false), (partnerAdmin, false)),
            Team("two", (lead2, true), (gone, true), (members[0], false), (lead, false)),
            Team("orphans", (gone, true), (members[1], false)),
            Team("marked", (noRole, true), (members[2], false)));
        await db.SaveChangesAsync(Ct);
        await db.Users.Where(u => u.Id == gone || u.Id == gonePartner).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false), Ct);

        var people = await db.Users.Where(u => u.TenantId == TestApp.FirmA).Select(u => new ScopePerson(u.Id, u.Roles, u.IsActive)).ToListAsync(Ct);
        var memberships = await db.TeamMembers.IgnoreQueryFilters().Where(m => m.TenantId == TestApp.FirmA)
            .Select(m => new ScopeMembership(m.TeamId, m.UserId, m.IsLead)).ToListAsync(Ct);

        var approvals = 0;
        foreach (var me in people.Where(p => p.IsActive)) // someone deactivated gets no request this far
        {
            var scope = TimeScope.Resolve(me.Id, people, memberships);
            var rows = new Dictionary<Guid, (bool See, bool Approve)>();
            await using (var conn = await AsAsync(me.Id))
            await using (var cmd = new NpgsqlCommand("SELECT user_id, can_see, can_approve FROM app_time_people()", conn))
            await using (var reader = await cmd.ExecuteReaderAsync(Ct))
                while (await reader.ReadAsync(Ct)) rows.Add(reader.GetGuid(0), (reader.GetBoolean(1), reader.GetBoolean(2)));

            foreach (var person in people)
            {
                var (see, approve) = rows.GetValueOrDefault(person.Id);
                Assert.True(see == scope.Sees(person.Id) && approve == scope.MayApprove(person.Id),
                    $"{string.Join("+", me.Roles)} {me.Id} about {string.Join("+", person.Roles)} {person.Id}: database ({see}, {approve}), API ({scope.Sees(person.Id)}, {scope.MayApprove(person.Id)})");
                if (approve) approvals++;
            }
        }
        Assert.True(approvals > 10); // the comparison was about something

        await using var deactivated = await AsAsync(gonePartner);
        Assert.Equal(0, await CountAsync(deactivated, "app_time_people()"));
    }

    [Fact]
    public async Task A_partner_approves_their_own_time_only_as_the_only_one_and_with_the_setting_on()
    {
        app.SkipIfUnavailable();
        await using var db = new MaentlDbContext(new DbContextOptionsBuilder<MaentlDbContext>().UseNpgsql(app.OwnerConnection).Options);
        var firm = new Tenant { Name = "Small firm" };
        db.Tenants.Add(firm);
        AppUser Person(string name, params UserRole[] roles) => new() { TenantId = firm.Id, UserName = name + "@small.test", Email = name + "@small.test", DisplayName = name, Roles = [.. roles] };
        AppUser partner = Person("solo", UserRole.Partner), second = Person("second", UserRole.Partner), lead = Person("solo-lead", UserRole.Manager),
            employee = Person("solo-employee", UserRole.Consultant), admin = Person("solo-admin", UserRole.Admin);
        AppUser[] everyone = [partner, second, lead, employee, admin];
        string Entry(Guid id) => InsertTime(id, partner.Id, TimeEntryStatus.Confirmed).Replace(TestApp.FirmA.ToString(), firm.Id.ToString());
        db.Users.AddRange(everyone);
        await db.SaveChangesAsync(Ct);

        foreach (var on in new[] { false, true })
            foreach (var secondActive in new[] { false, true })
            {
                (firm.PartnerSelfApproval, second.IsActive) = (on, secondActive);
                await db.SaveChangesAsync(Ct);
                var people = everyone.Select(u => new ScopePerson(u.Id, u.Roles, u.IsActive)).ToList();
                foreach (var me in everyone.Where(u => u.IsActive))
                {
                    var scope = TimeScope.Resolve(me.Id, people, [], on);
                    Assert.Equal(me == partner && on && !secondActive, scope.MayApprove(me.Id));
                    await using var conn = await AsAsync(me.Id, firm.Id);
                    foreach (var other in everyone)
                        Assert.Equal(scope.MayApprove(other.Id) ? 1 : 0, await CountAsync(conn, $"app_time_people() WHERE user_id = '{other.Id}' AND can_approve"));
                }

                // And what that means for the entry itself, without the API in between.
                await using var own = await AsAsync(partner.Id, firm.Id);
                foreach (var decision in new[] { "\"Status\" = 2, \"ApprovedByUserId\" = \"UserId\", \"ApprovedAt\" = now()", "\"Status\" = 4, \"ConfirmedAt\" = NULL, \"ReturnNote\" = 'x', \"ReturnedByUserId\" = \"UserId\", \"ReturnedAt\" = now()" })
                {
                    var entry = Guid.NewGuid();
                    await RunAsync(own, Entry(entry));
                    Assert.Equal(on && !secondActive ? 1 : 0, await RunAsync(own, $"UPDATE \"TimeEntries\" SET {decision} WHERE \"Id\" = '{entry}'"));
                }
            }
    }

    [Fact]
    public async Task Time_of_others_can_be_read_once_confirmed_and_only_approved()
    {
        app.SkipIfUnavailable();
        Guid alice = await IdAsync(TestApp.AliceA), bob = await IdAsync(TestApp.BobA), sam = await IdAsync(TestApp.SamA), adam = await IdAsync(TestApp.AdamA);
        Guid draft = Guid.NewGuid(), confirmed = Guid.NewGuid(), sams = Guid.NewGuid(), bobs = Guid.NewGuid();
        await using (var own = await AsAsync(alice))
        {
            await RunAsync(own, InsertTime(draft, alice, TimeEntryStatus.Draft));
            await RunAsync(own, InsertTime(confirmed, alice, TimeEntryStatus.Confirmed));
            await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, own, InsertTime(Guid.NewGuid(), bob, TimeEntryStatus.Draft));
            await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, own, InsertTime(Guid.NewGuid(), alice, TimeEntryStatus.Approved, bob)); // born approved
            // Her own confirmed entry: not even its amount, and no approval in Bob's name.
            Assert.Equal(0, await RunAsync(own, $"UPDATE \"TimeEntries\" SET \"ChargedAmount\" = 9999 WHERE \"Id\" = '{confirmed}'"));
            Assert.Equal(0, await RunAsync(own, $"UPDATE \"TimeEntries\" SET \"Status\" = 2, \"ApprovedAt\" = now(), \"ApprovedByUserId\" = '{bob}' WHERE \"Id\" = '{confirmed}'"));
            await RefusedAsync(PostgresErrorCodes.CheckViolation, own, $"UPDATE \"TimeEntries\" SET \"Status\" = 2, \"ConfirmedAt\" = now(), \"ApprovedAt\" = now(), \"ApprovedByUserId\" = '{bob}' WHERE \"Id\" = '{draft}'");
            Assert.Equal(0, await RunAsync(own, $"DELETE FROM \"TimeEntries\" WHERE \"Id\" = '{confirmed}'"));
        }
        await using (var own = await AsAsync(sam)) await RunAsync(own, InsertTime(sams, sam, TimeEntryStatus.Confirmed));
        await using (var own = await AsAsync(bob)) await RunAsync(own, InsertTime(bobs, bob, TimeEntryStatus.Confirmed));

        await using (var lead = await AsAsync(bob))
        {
            Assert.Equal(1, await CountAsync(lead, $"\"TimeEntries\" WHERE \"Id\" IN ('{draft}', '{confirmed}', '{sams}')")); // Alice's confirmed one
            string Approve(Guid id, Guid by, string extra = "") =>
                $"UPDATE \"TimeEntries\" SET \"Status\" = 2, \"ApprovedAt\" = now(), \"ApprovedByUserId\" = '{by}'{extra} WHERE \"Id\" = '{id}'";
            Assert.Equal(0, await RunAsync(lead, Approve(sams, bob)));
            Assert.Equal(0, await RunAsync(lead, Approve(bobs, bob)));
            await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, lead, Approve(confirmed, adam)); // in someone else's name
            await RefusedAsync(PostgresErrorCodes.CheckViolation, lead, Approve(confirmed, bob, ", \"ChargedAmount\" = 1"));
            await RefusedAsync(PostgresErrorCodes.CheckViolation, lead, Approve(confirmed, bob, ", \"Description\" = 'rewritten'"));
            Assert.Equal(1, await RunAsync(lead, Approve(confirmed, bob)));
            Assert.Equal(0, await RunAsync(lead, $"UPDATE \"TimeEntries\" SET \"Status\" = 1, \"ApprovedAt\" = NULL, \"ApprovedByUserId\" = NULL WHERE \"Id\" = '{confirmed}'"));
        }
        foreach (var nobody in new Guid?[] { adam, null })
        {
            await using var conn = await AsAsync(nobody);
            Assert.Equal(0, await CountAsync(conn, "\"TimeEntries\""));
        }
        await using var otherFirm = await AsAsync(bob, TestApp.FirmB);
        Assert.Equal(0, await CountAsync(otherFirm, "\"TimeEntries\""));
    }

    [Fact]
    public async Task Returning_and_exporting_change_nothing_else_and_only_by_who_may()
    {
        app.SkipIfUnavailable();
        Guid alice = await IdAsync(TestApp.AliceA), bob = await IdAsync(TestApp.BobA), paula = await IdAsync(TestApp.PaulaA), adam = await IdAsync(TestApp.AdamA);
        Guid entry = Guid.NewGuid(), pauls = Guid.NewGuid(), bobs = Guid.NewGuid();
        await using var own = await AsAsync(alice);
        await using var lead = await AsAsync(bob);
        await using var partner = await AsAsync(paula);
        await using var admin = await AsAsync(adam);
        await RunAsync(own, InsertTime(entry, alice, TimeEntryStatus.Confirmed));
        await RunAsync(partner, InsertTime(pauls, paula, TimeEntryStatus.Confirmed));
        await RunAsync(lead, InsertTime(bobs, bob, TimeEntryStatus.Confirmed));

        string Return(Guid id, Guid by, string extra = "") => $"UPDATE \"TimeEntries\" SET \"Status\" = 4, \"ConfirmedAt\" = NULL, \"ReturnNote\" = 'why', \"ReturnedAt\" = now(), \"ReturnedByUserId\" = '{by}'{extra} WHERE \"Id\" = '{id}'";
        string Set(Guid id, string values) => $"UPDATE \"TimeEntries\" SET {values} WHERE \"Id\" = '{id}'";

        Assert.Equal(0, await RunAsync(own, Return(entry, alice))); // not by herself
        Assert.Equal(0, await RunAsync(partner, Return(entry, paula))); // Alice has a lead
        Assert.Equal(0, await RunAsync(lead, Return(bobs, bob)));
        await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, lead, Return(entry, paula)); // in someone else's name
        await RefusedAsync(PostgresErrorCodes.CheckViolation, lead, Return(entry, bob, ", \"ActualMinutes\" = 1"));
        await RefusedAsync(PostgresErrorCodes.CheckViolation, lead, Set(entry, $"\"Status\" = 4, \"ConfirmedAt\" = NULL, \"ReturnedAt\" = now(), \"ReturnedByUserId\" = '{bob}'")); // without a note
        Assert.Equal(1, await RunAsync(lead, Return(entry, bob)));

        // Now it is Alice's again: not Bob's, and not changed while it still says "returned".
        Assert.Equal(0, await RunAsync(lead, Set(entry, "\"ActualMinutes\" = 1")));
        await RefusedAsync(PostgresErrorCodes.CheckViolation, own, Set(entry, "\"ActualMinutes\" = 45"));
        await RefusedAsync(PostgresErrorCodes.CheckViolation, own, Set(entry, "\"Status\" = 0, \"ReturnNote\" = 'well done'"));
        Assert.Equal(1, await RunAsync(own, Set(entry, "\"Status\" = 0, \"ActualMinutes\" = 45")));
        Assert.Equal(0, await CountAsync(lead, $"\"TimeEntries\" WHERE \"Id\" = '{entry}'"));
        Assert.Equal(1, await RunAsync(own, Set(entry, "\"Status\" = 1, \"ConfirmedAt\" = now()")));

        var export = $"\"Status\" = 3, \"ExportId\" = '{Guid.NewGuid()}'";
        await RefusedAsync(PostgresErrorCodes.CheckViolation, lead, Set(entry, export)); // not approved, and not a partner
        Assert.Equal(1, await RunAsync(lead, Set(entry, $"\"Status\" = 2, \"ApprovedAt\" = now(), \"ApprovedByUserId\" = '{bob}'")));
        foreach (var conn in new[] { own, lead, admin }) Assert.Equal(0, await RunAsync(conn, Set(entry, export)));
        await RefusedAsync(PostgresErrorCodes.CheckViolation, partner, Set(entry, export + ", \"ChargedAmount\" = 1"));
        await RefusedAsync(PostgresErrorCodes.CheckViolation, partner, Set(entry, export + $", \"ApprovedByUserId\" = '{paula}'"));
        Assert.Equal(1, await RunAsync(partner, Set(entry, export)));
        Assert.Equal(0, await RunAsync(partner, Set(entry, "\"ExportId\" = gen_random_uuid()")));

        // A partner's own approved time: the export may mark it, nothing more.
        await using (var pim = await AsAsync(await app.AddUserAsync($"pim{Guid.NewGuid():N}@a.test", UserRole.Partner)))
            Assert.Equal(1, await RunAsync(pim, $"UPDATE \"TimeEntries\" SET \"Status\" = 2, \"ApprovedAt\" = now(), \"ApprovedByUserId\" = app_current_user() WHERE \"Id\" = '{pauls}'"));
        await RefusedAsync(PostgresErrorCodes.CheckViolation, partner, Set(pauls, export + ", \"ChargedAmount\" = 9999"));
        await RefusedAsync(PostgresErrorCodes.InsufficientPrivilege, own, $"INSERT INTO \"TimeEntries\" SELECT * FROM \"TimeEntries\" WHERE \"Id\" = '{entry}'");
    }

    // ---------- Which values ----------

    [Theory]
    [InlineData("TimeEntries", "\"ActualMinutes\" = -30")]
    [InlineData("TimeEntries", "\"ActualMinutes\" = 1441")]
    [InlineData("TimeEntries", "\"ChargedAmount\" = -0.01")]
    [InlineData("TimeEntries", "\"ChargedAmount\" = 'NaN'")]
    [InlineData("TimeEntries", "\"IsBillable\" = false")] // still has an amount
    [InlineData("TimeEntries", "\"WorkDate\" = '1999-12-31'")]
    [InlineData("TimeEntries", "\"WorkDate\" = 'infinity'")]
    [InlineData("TimeEntries", "\"Status\" = 7")]
    [InlineData("TimeEntries", "\"Status\" = 1")] // confirmed, but never by anyone at any time
    [InlineData("TimeEntries", "\"Status\" = 2, \"ConfirmedAt\" = now()")] // approved by nobody
    [InlineData("TimeEntries", "\"Status\" = 2, \"ConfirmedAt\" = now(), \"ApprovedAt\" = now(), \"ApprovedByUserId\" = \"UserId\"")] // by themselves
    [InlineData("TimeEntries", "\"Description\" = E'a\\u0007b'")]
    [InlineData("TimeEntries", "\"Description\" = E'a\\u202Eb'")]
    [InlineData("Clients", "\"KvkNumber\" = '1234567A'")]
    [InlineData("Clients", "\"KvkNumber\" = ''")]
    [InlineData("Clients", "\"VatNumber\" = 'NL12345678B01'")]
    [InlineData("Clients", "\"ClientNumber\" = '1001; DROP'")]
    [InlineData("Clients", "\"Name\" = '   '")]
    [InlineData("Clients", "\"Name\" = E'Jansen\\nBV'")]
    [InlineData("Clients", "\"EmailDomains\" = ARRAY['jansen.test', 'not a domain']")]
    [InlineData("Clients", "\"EmailDomains\" = ARRAY[NULL]::text[]")]
    [InlineData("Clients", "\"FolderPatterns\" = ARRAY['C:\\Users']")]
    [InlineData("ServiceTypes", "\"ChargeBasis\" = 5")]
    [InlineData("FeeUses", "\"Minutes\" = 0")]
    [InlineData("MicrosoftDirectories", "\"DirectoryId\" = '9188040d-6c67-4c5b-b112-36a304b66dad'")]
    [InlineData("MicrosoftConnections", "\"Tokens\" = 'eyJhbGciOiJSUzI1NiJ9'")] // a readable token
    [InlineData("ServicePrices", "\"HourlyRate\" = -1")]
    [InlineData("ServicePrices", "\"FixedFee\" = 1000001")]
    [InlineData("ServicePrices", "\"StandardMinutes\" = 0")]
    [InlineData("ServicePrices", "\"ValidFrom\" = '1999-12-31'")]
    [InlineData("Dossiers", "\"TaxYear\" = 1999")]
    [InlineData("Dossiers", "\"Deadline\" = '2101-01-01'")]
    [InlineData("Dossiers", "\"Status\" = 99")]
    [InlineData("AspNetUsers", "\"Roles\" = ARRAY[9]")]
    [InlineData("AspNetUsers", "\"Roles\" = ARRAY[]::integer[]")]
    [InlineData("AspNetUsers", "\"Email\" = 'no address'")]
    [InlineData("AspNetUsers", "\"Email\" = NULL")]
    [InlineData("Tenants", "\"BrowserDomains\" = ARRAY['<script>']")]
    [InlineData("Tenants", "\"ExcludedApps\" = ARRAY['signal', '<script>']")]
    [InlineData("Tenants", "\"ExcludedApps\" = ARRAY[' ']")]
    [InlineData("Teams", "\"Name\" = ''")]
    [InlineData("ActivityEvents", "\"EndedAt\" = \"StartedAt\" - interval '1 minute'")]
    [InlineData("ActivityEvents", "\"EndedAt\" = \"StartedAt\" + interval '25 hours'")]
    [InlineData("ActivityEvents", "\"Signals\" = ARRAY['bsn:123456782']")]
    [InlineData("Suggestions", "\"Minutes\" = 0")]
    [InlineData("Suggestions", "\"Confidence\" = 'NaN'")]
    [InlineData("AttributionMemories", "\"KeyHash\" = 'the title itself'")]
    [InlineData("ForgottenAppointments", "\"KeyHash\" = 'Tandarts'")]
    [InlineData("CapturePauses", "\"EndsAt\" = \"StartedAt\" - interval '1 minute'")]
    public async Task The_database_refuses_values_that_make_no_sense(string table, string set)
    {
        app.SkipIfUnavailable();
        var alice = await IdAsync(TestApp.AliceA);
        var id = Guid.NewGuid();
        var insert = table switch
        {
            "TimeEntries" => InsertTime(id, alice, TimeEntryStatus.Draft),
            "ActivityEvents" => InsertActivity(id, alice),
            "Suggestions" => InsertSuggestion(id, alice),
            "AttributionMemories" => InsertMemory(id, alice),
            "CapturePauses" => InsertPause(id, alice),
            "ForgottenAppointments" => InsertForgotten(id, alice),
            "MicrosoftConnections" => InsertConnection(id, alice),
            "MicrosoftDirectories" => InsertDirectory,
            "FeeUses" => InsertTime(id, alice, TimeEntryStatus.Draft) + $"""
                ; INSERT INTO "FeeUses" ("TenantId", "TimeEntryId", "DossierId", "ServiceTypeId", "Minutes", "HasFee")
                VALUES ('{TestApp.FirmA}', '{id}', '{app.DossierAId}', '{app.ServiceTypeAId}', 30, true)
                """,
            _ => null,
        };
        var row = table == "MicrosoftDirectories" ? "true" : insert is not null ? $"\"{(table == "FeeUses" ? "TimeEntryId" : "Id")}\" = '{id}'" : table switch
        {
            "Clients" => $"\"Id\" = '{app.ClientAId}'",
            "ServiceTypes" => $"\"Id\" = '{app.ServiceTypeAId}'",
            "ServicePrices" => $"\"ServiceTypeId\" = '{app.ServiceTypeAId}'",
            "Dossiers" => $"\"Id\" = '{app.DossierAId}'",
            "AspNetUsers" => $"\"Id\" = '{alice}'",
            "Tenants" => $"\"Id\" = '{TestApp.FirmA}'",
            _ => "true",
        };

        // As the owner, so it is the check that refuses and not row-level security.
        await using var owner = new NpgsqlConnection(app.OwnerConnection);
        await owner.OpenAsync(Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        if (table == "MicrosoftConnections")
        {
            await RunAsync(owner, InsertDirectory);
            await RunAsync(owner, $"DELETE FROM \"{table}\" WHERE \"UserId\" = '{alice}'"); // one per person; another test may have made it
        }
        if (insert is not null) await RunAsync(owner, insert);
        Assert.Equal(1, await CountAsync(owner, $"(SELECT 1 FROM \"{table}\" WHERE {row} LIMIT 1) AS r")); // there is a row to refuse
        await RefusedAsync(PostgresErrorCodes.CheckViolation, owner, $"UPDATE \"{table}\" SET {set} WHERE {row}");
    }

    [Fact]
    public void The_database_checks_the_same_shapes_as_the_api()
    {
        Assert.Equal(Patterns.ClientNumber, ValueChecks.ClientNumber);
        Assert.Equal(Patterns.Kvk, ValueChecks.Kvk);
        Assert.Equal(Patterns.Vat, ValueChecks.Vat);
        Assert.Equal(Patterns.Phone, ValueChecks.Phone);
        Assert.Equal(Patterns.Domain, ValueChecks.Domain);
        Assert.Equal(TextPatterns.Email, ValueChecks.Email);
    }
}
