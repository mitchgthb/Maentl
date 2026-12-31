using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Enums;

namespace Maentl.Tests.Integration;

/// <summary>What the admin screens do: invitations, resetting a lost phone, letting people back in, reading and exporting the audit log.</summary>
public sealed class AdminTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string NewPassword = "a-first-password-of-my-own";

    private sealed record UserBody(Guid Id, string Email, bool IsActive, bool MfaEnabled, bool HasPassword, DateOnly? LastSignInOn);
    private sealed record InvitationBody(Guid UserId, string Token, DateTime ExpiresAt);
    private sealed record AuditBody(long Id, DateTime At, string? ActorEmail, string EntityType, string EntityId, string? Before, string? After);

    private static string Mail(string name) => $"{name}-{Guid.NewGuid().ToString("N")[..8]}@a.test";

    private static async Task<UserBody> UserAsync(HttpClient admin, string mail) =>
        (await admin.GetFromJsonAsync<UserBody[]>("/api/users", Ct))!.Single(u => u.Email == mail);

    private static async Task<UserBody> CreateAsync(HttpClient admin, string mail)
    {
        var response = await admin.PostAsJsonAsync("/api/users", new { email = mail, displayName = mail, roles = new[] { "Consultant" } }, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UserBody>(Ct))!;
    }

    private static async Task<HttpStatusCode> DoAsync(HttpClient admin, Guid id, string action) =>
        (await admin.PostAsync($"/api/users/{id}/{action}", null, Ct)).StatusCode;

    private static async Task<InvitationBody> InviteAsync(HttpClient admin, Guid id)
    {
        var response = await admin.PostAsync($"/api/users/{id}/invitation", null, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<InvitationBody>(Ct))!;
    }

    private static async Task<HttpStatusCode> AcceptAsync(HttpClient client, Guid id, string token, string password = NewPassword) =>
        (await client.PostAsJsonAsync("/bff/invitation", new { userId = id, token, password }, Ct)).StatusCode;

    [Fact]
    public async Task Two_people_in_a_firm_never_have_the_same_name()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var name = "Jan de Vries " + Guid.NewGuid().ToString("N")[..8];
        Task<HttpResponseMessage> Save(HttpClient by, string mail, string called, string role = "Consultant") =>
            by.PostAsJsonAsync("/api/users", new { email = mail, displayName = called, roles = new[] { role } }, Ct);
        var (first, second) = (Mail("jan"), Mail("jan"));
        Assert.Equal(HttpStatusCode.OK, (await Save(admin, first, name)).StatusCode);

        // Not in other capitals or with spaces nobody can see either.
        foreach (var same in new[] { name, name.ToUpperInvariant(), $"  {name.Replace(" ", "  ")} ", name.Replace(' ', '\u00a0') })
        {
            var refused = await Save(admin, second, same);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("already someone called", await refused.Content.ReadAsStringAsync(Ct));
        }
        Assert.DoesNotContain((await admin.GetFromJsonAsync<UserBody[]>("/api/users", Ct))!, u => u.Email == second);

        // With something added it is fine, but not changed back afterwards. Their own name is not in the way of a new role.
        Assert.Equal(HttpStatusCode.OK, (await Save(admin, second, name + " (Tax)")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Save(admin, second, name)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Save(admin, first, name, "Assistant")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Save(admin, first, name.ToUpperInvariant())).StatusCode);

        // Someone who left still has their time in the lists. Another firm's people are neither in the way nor given away.
        Assert.Equal(HttpStatusCode.NoContent, await DoAsync(admin, (await UserAsync(admin, first)).Id, "deactivate"));
        Assert.Contains("reactivate them", await (await Save(admin, Mail("jan"), name)).Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, (await Save(await app.SignInAsync(TestApp.CarolB), Mail("jan"), name)).StatusCode);
    }

    [Fact]
    public async Task An_invitation_sets_the_first_password_once_and_still_wants_mfa()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var mail = Mail("new");
        var person = await CreateAsync(admin, mail);
        Assert.False(person.HasPassword);
        Assert.Null(person.LastSignInOn);

        var old = await InviteAsync(admin, person.Id);
        var invitation = await InviteAsync(admin, person.Id);
        Assert.InRange(invitation.ExpiresAt, DateTime.UtcNow.AddDays(2.9), DateTime.UtcNow.AddDays(3));
        // Only the newest, only for this person, with a good password, and not over someone else's session.
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), person.Id, old.Token));
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), await app.UserIdAsync(TestApp.AliceA), invitation.Token));
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), person.Id, "x" + invitation.Token));
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), person.Id, invitation.Token, "short"));
        Assert.Equal(HttpStatusCode.Conflict, await AcceptAsync(admin, person.Id, invitation.Token));

        var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await AcceptAsync(client, person.Id, invitation.Token));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/bff/mfa/setup", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/clients", Ct)).StatusCode); // no second factor yet
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), person.Id, invitation.Token, "another-password-2"));

        // Someone who has a password cannot be invited again: that would let an admin take over the account.
        Assert.Equal(HttpStatusCode.Conflict, await DoAsync(admin, person.Id, "invitation"));
        var after = await UserAsync(admin, mail);
        Assert.True(after is { HasPassword: true, MfaEnabled: false, LastSignInOn: not null });
        Assert.DoesNotContain(invitation.Token, await admin.GetStringAsync("/api/audit?take=500", Ct));
    }

    [Fact]
    public async Task An_invitation_ends_when_the_person_is_deactivated()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var person = await CreateAsync(admin, Mail("gone"));
        var invitation = await InviteAsync(admin, person.Id);
        Assert.Equal(HttpStatusCode.NoContent, await DoAsync(admin, person.Id, "deactivate"));
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), person.Id, invitation.Token));
        Assert.Equal(HttpStatusCode.Conflict, await DoAsync(admin, person.Id, "invitation"));
        Assert.Equal(HttpStatusCode.NoContent, await DoAsync(admin, person.Id, "reactivate"));
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), person.Id, invitation.Token)); // the old one stays dead
    }

    [Fact]
    public async Task A_reset_removes_the_old_phone_and_passkeys_and_ends_sessions()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var mail = Mail("lost");
        var id = await app.AddUserAsync(mail, UserRole.Consultant);
        await app.NewRecoveryCodesAsync(mail);
        var session = await app.SignInAsync(mail);
        var key = new SoftwarePasskey();
        var options = await (await session.PostAsJsonAsync("/bff/passkeys/options", new { }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        (await session.PostAsJsonAsync("/bff/passkeys", new { name = "Lost phone", credential = key.Create(options) }, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, await DoAsync(admin, id, "reset-mfa"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/clients", Ct)).StatusCode);
        Assert.Equal(0L, await app.ScalarAsync<long>($"""SELECT (SELECT count(*) FROM "AspNetUserTokens" WHERE "UserId" = '{id}') + (SELECT count(*) FROM "AspNetUserPasskeys" WHERE "UserId" = '{id}')"""));
        Assert.False((await UserAsync(admin, mail)).MfaEnabled);

        // The password alone gets them to the setup page only.
        var again = await app.SignInAsync(mail);
        Assert.Equal(HttpStatusCode.Forbidden, (await again.GetAsync("/api/clients", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync("/bff/mfa/setup", Ct)).StatusCode);
    }

    [Fact]
    public async Task Nothing_works_on_yourself_or_on_another_firm()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var me = await app.UserIdAsync(TestApp.AdamA);
        Assert.Equal(HttpStatusCode.Forbidden, await DoAsync(admin, me, "deactivate"));
        Assert.Equal(HttpStatusCode.Forbidden, await DoAsync(admin, me, "reset-mfa"));
        Assert.Equal(HttpStatusCode.Conflict, await DoAsync(admin, me, "invitation"));
        var carol = await app.UserIdAsync(TestApp.CarolB);
        foreach (var action in new[] { "deactivate", "reactivate", "reset-mfa", "invitation" })
            Assert.Equal(HttpStatusCode.NotFound, await DoAsync(admin, carol, action));
        Assert.NotNull(await app.SignInAsync(TestApp.CarolB));
    }

    [Fact]
    public async Task Someone_let_back_in_signs_in_as_before()
    {
        app.SkipIfUnavailable();
        var admin = await app.SignInAsync(TestApp.AdamA);
        var mail = Mail("back");
        var id = await app.AddUserAsync(mail, UserRole.Consultant);
        Assert.Equal(HttpStatusCode.NoContent, await DoAsync(admin, id, "deactivate"));
        Assert.Equal(HttpStatusCode.NoContent, await DoAsync(admin, id, "reactivate"));
        Assert.Equal(HttpStatusCode.OK, (await (await app.SignInAsync(mail)).GetAsync("/api/clients", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_audit_log_filters_and_pages()
    {
        app.SkipIfUnavailable();
        var mail = Mail("actor");
        var actor = await app.AddUserAsync(mail, UserRole.Admin);
        var admin = await app.SignInAsync(mail);
        for (var i = 0; i < 3; i++) await CreateAsync(admin, Mail("logged"));

        Task<AuditBody[]?> Get(string query) => admin.GetFromJsonAsync<AuditBody[]>("/api/audit?" + query, Ct);
        var mine = (await Get($"actorId={actor}&entityType=User"))!;
        Assert.Equal(3, mine.Length);
        Assert.All(mine, a => Assert.Equal(mail, a.ActorEmail));
        var first = (await Get($"actorId={actor}&take=2"))!;
        Assert.Equal(mine[2].Id, Assert.Single((await Get($"actorId={actor}&before={first[^1].Id}&take=2"))!).Id);

        var day = BL.Suggestions.FirmClock.LocalDate(mine[0].At);
        Assert.Equal(3, (await Get($"actorId={actor}&from={day:yyyy-MM-dd}&to={day.AddDays(1):yyyy-MM-dd}"))!.Length);
        Assert.Empty((await Get($"actorId={actor}&from={day.AddDays(2):yyyy-MM-dd}"))!);
        foreach (var bad in new[] { "from=0001-01-01", "to=9999-12-31", "from=2026-02-01&to=2026-01-01", "actorId=x", "entityType=a%27b", "before=0" })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/audit?" + bad, Ct)).StatusCode);
    }

    [Fact]
    public async Task An_export_is_recorded_and_holds_nobodys_time()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        const string secret = "Secret work for the export test";
        (await alice.PostAsJsonAsync("/api/time-entries", new
        {
            serviceTypeId = app.InternalCategoryAId, workDate = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd"), actualMinutes = 30, isBillable = false, description = secret,
        }, Ct)).EnsureSuccessStatusCode();

        var admin = await app.SignInAsync(TestApp.AdamA);
        DateOnly from = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), to = from.AddDays(4);
        var response = await admin.PostAsJsonAsync("/api/audit/export", new { from, to }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        var csv = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"TimeEntry\"", csv);
        Assert.DoesNotContain(secret, csv);

        var log = (await admin.GetFromJsonAsync<AuditBody[]>("/api/audit?entityType=AuditExport", Ct))!;
        Assert.Equal(from.ToString("yyyy-MM-dd"), JsonDocument.Parse(log[0].After!).RootElement.GetProperty("From").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/audit/export", new { from }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/audit/export", new { from, to, entityType = "a b" }, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+31", "\"'+31\"")]
    [InlineData("-1", "\"'-1\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("a \"b\"; c", "\"a \"\"b\"\"; c\"")]
    [InlineData(null, "")]
    public void A_cell_is_never_a_formula(string? value, string expected) => Assert.Equal(expected, BL.Csv.Cell(value));
}
