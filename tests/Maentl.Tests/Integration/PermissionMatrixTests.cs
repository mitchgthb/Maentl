using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BL.Access;
using Enums;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>
/// Who may reach which endpoint: every endpoint of the running API, tried as every role. The table
/// is written by hand, apart from the code it checks. A new endpoint without a line here fails the
/// first test, so nobody can add one without deciding who it is for.
/// </summary>
public sealed partial class PermissionMatrixTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Employee = "Employee", Assistant = "Assistant", Manager = "Manager", Partner = "Partner", Admin = "Admin";

    private static readonly Dictionary<string, string> Users = new()
    {
        [Employee] = TestApp.AliceA, [Assistant] = TestApp.SamA, [Manager] = TestApp.BobA,
        [Partner] = TestApp.PaulaA, [Admin] = TestApp.AdamA,
    };

    private static readonly string[] Everyone = [Employee, Assistant, Manager, Partner, Admin];
    private static readonly string[] Workers = [Employee, Assistant, Manager, Partner];
    private static readonly string[] ClientEditors = [Assistant, Manager, Partner];
    private static readonly string[] Leaders = [Manager, Partner];
    private static readonly string[] Partners = [Partner];
    private static readonly string[] Admins = [Admin];

    private static readonly Dictionary<string, string[]> Matrix = new()
    {
        // Lists to pick from
        ["listClients"] = Everyone, ["getClient"] = Everyone, ["listDossiers"] = Everyone, ["getDossier"] = Everyone,
        ["listServiceTypes"] = Everyone, ["listColleagues"] = Everyone, ["getFirmSettings"] = Everyone, ["getMyData"] = Everyone,

        // Own work
        ["listMyActivities"] = Workers, ["deleteMyActivity"] = Workers, ["deleteMyActivities"] = Workers,
        ["listMyTimeDecisions"] = Workers, ["pauseMyCapture"] = Workers, ["resumeMyCapture"] = Workers, ["forgetWhatMyInboxLearned"] = Workers,
        ["listMySuggestions"] = Workers, ["buildMySuggestions"] = Workers, ["acceptSuggestion"] = Workers,
        ["splitSuggestion"] = Workers, ["rejectSuggestion"] = Workers,
        ["getPilotReport"] = Partners, ["getMyAccuracy"] = Workers, ["compareMyNotes"] = Workers, ["myNotesTemplate"] = Workers,
        ["listMyTimeEntries"] = Workers, ["getTimeEntry"] = Workers, ["createTimeEntry"] = Workers,
        ["updateTimeEntry"] = Workers, ["confirmTimeEntry"] = Workers, ["deleteTimeEntry"] = Workers,
        ["listReturnedTimeEntries"] = Workers, ["getTimeTodo"] = Workers,
        ["createEnrolmentCode"] = Workers, ["listMyDevices"] = Workers, ["revokeDevice"] = Workers, ["setDossierStatus"] = Workers,
        ["ingestActivities"] = Workers, ["getDeviceSession"] = Workers,
        ["getMyMicrosoft365"] = Workers, ["startMyMicrosoft365"] = Workers, ["completeMyMicrosoft365"] = Workers,
        ["checkMyMicrosoft365"] = Workers, ["disconnectMyMicrosoft365"] = Workers,
        ["/hubs/work"] = Workers, ["/hubs/work/negotiate"] = Workers,

        // The firm's data
        ["createClient"] = ClientEditors, ["updateClient"] = ClientEditors, ["importClients"] = ClientEditors,
        ["clientImportTemplate"] = ClientEditors, ["createDossier"] = ClientEditors, ["updateDossier"] = ClientEditors,
        ["createServiceType"] = Partners, ["updateServiceType"] = Partners,
        ["setServicePrice"] = Partners, ["cancelServicePrice"] = Partners,

        // Other people's time
        ["listFirmTimeEntries"] = Leaders, ["listTimeColleagues"] = Leaders, ["approveTimeEntry"] = Leaders, // whose: TeamTests
        ["approveTimeEntries"] = Leaders, ["returnTimeEntries"] = Leaders, ["getTeamWeek"] = Leaders, // LeadershipTests
        ["getFirmOverview"] = Partners, ["exportTimeEntries"] = Partners, ["listTimeExports"] = Partners,

        // Configuration
        ["getFirmSetup"] = [Partner, Admin], ["getMySetup"] = Workers, // what each sees: SetupTests
        ["listUsers"] = Admins, ["saveUser"] = Admins, ["deactivateUser"] = Admins, ["reactivateUser"] = Admins,
        ["resetUserMfa"] = Admins, ["inviteUser"] = Admins, ["exportAuditEvents"] = Admins, ["updateFirmSettings"] = Admins,
        ["listTeams"] = Admins, ["createTeam"] = Admins, ["updateTeam"] = Admins, ["deleteTeam"] = Admins,
        ["listFirmDevices"] = Admins, ["revokeFirmDevice"] = Admins, ["listAuditEvents"] = Admins, ["verifyAuditLog"] = Admins,

        ["getFirmMicrosoft365"] = Admins, ["switchOnFirmMicrosoft365"] = Admins, ["switchOffFirmMicrosoft365"] = Admins,

        // Your own sign-in
        ["bffStepUp"] = Everyone, ["bffStepUpPasskeyOptions"] = Everyone, ["bffStepUpPasskey"] = Everyone,
        ["bffPasskeys"] = Everyone, ["bffPasskeyOptions"] = Everyone, ["bffPasskeyAdd"] = Everyone, ["bffPasskeyRemove"] = Everyone,
    };

    /// <summary>Need a second factor from the last five minutes on top (StepUpTests tries it on one of them).</summary>
    private static readonly string[] StepUp =
    [
        "saveUser", "deactivateUser", "reactivateUser", "resetUserMfa", "inviteUser", "exportAuditEvents", "exportTimeEntries", "updateFirmSettings", "createTeam", "updateTeam", "deleteTeam", "revokeFirmDevice",
        "switchOnFirmMicrosoft365", "switchOffFirmMicrosoft365",
        "bffPasskeyOptions", "bffPasskeyAdd", "bffPasskeyRemove",
    ];

    /// <summary>Reachable without signing in.</summary>
    private static readonly string[] Public =
        ["bffInvitation", "bffLogin", "bffLoginMfa", "bffLoginRecovery", "bffPasskeyLoginOptions", "bffPasskeyLogin", "bffUser", "enrolDevice", "/connect/token"];

    /// <summary>Reachable after the password, before MFA is set up.</summary>
    private static readonly string[] PasswordOnly = ["bffLogout", "bffMfaSetup", "bffMfaEnable"];

    /// <summary>All a paired device can reach.</summary>
    private static readonly string[] Device = ["ingestActivities", "getDeviceSession"];

    private sealed record Endpoint(string Key, string Method, string Path);

    [GeneratedRegex(@"\{(\w+)[^}]*\}")]
    private static partial Regex RouteParameter();

    private List<Endpoint> Endpoints() =>
        app.Factory.Services.GetRequiredService<IEnumerable<EndpointDataSource>>()
            .SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Select(e =>
            {
                var pattern = "/" + e.RoutePattern.RawText!.Trim('/');
                return new Endpoint(
                    e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName
                        ?? e.Metadata.GetMetadata<IRouteNameMetadata>()?.RouteName ?? pattern,
                    e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? "GET",
                    RouteParameter().Replace(pattern, m => Guid.NewGuid().ToString()));
            })
            .DistinctBy(e => e.Key).ToList();

    // Ids that do not exist and empty bodies: past the door this gives 400 or 404, so nothing changes.
    private static async Task<HttpStatusCode> TryAsync(HttpClient client, Endpoint endpoint)
    {
        using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), endpoint.Path);
        if (endpoint.Method is not ("GET" or "DELETE"))
            request.Content = endpoint.Key is "importClients" or "compareMyNotes"
                ? new MultipartFormDataContent { { new StringContent("x"), "other" } }
                : new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        return response.StatusCode;
    }

    [Fact]
    public void Every_endpoint_is_in_the_matrix()
    {
        app.SkipIfUnavailable();
        Assert.Equal(
            Matrix.Keys.Concat(Public).Concat(PasswordOnly).Order(StringComparer.Ordinal),
            Endpoints().Select(e => e.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Exactly_these_endpoints_want_a_fresh_second_factor()
    {
        app.SkipIfUnavailable();
        // Everything an admin or employee may do, tried again when their code is six minutes old.
        var clients = new[] { (Admin, await app.SignInAsync(TestApp.AdamA)), (Partner, await app.SignInAsync(TestApp.PaulaA)) };
        app.Clock.Ahead += TimeSpan.FromMinutes(6);
        var asked = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (role, client) in clients)
            foreach (var endpoint in Endpoints().Where(e => Matrix.GetValueOrDefault(e.Key)?.Contains(role) == true))
                if (await TryAsync(client, endpoint) == HttpStatusCode.Forbidden) asked.Add(endpoint.Key);
        Assert.Equal(StepUp.Order(StringComparer.Ordinal), asked);
    }

    [Theory]
    [InlineData(Employee), InlineData(Assistant), InlineData(Manager), InlineData(Partner), InlineData(Admin)]
    public async Task Each_role_reaches_exactly_its_own_endpoints(string role)
    {
        app.SkipIfUnavailable();
        var client = await app.SignInAsync(Users[role]);
        var wrong = new List<string>();
        foreach (var endpoint in Endpoints().Where(e => Matrix.ContainsKey(e.Key)))
        {
            var status = await TryAsync(client, endpoint);
            var ok = Matrix[endpoint.Key].Contains(role)
                ? status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) && (int)status < 500
                : status == HttpStatusCode.Forbidden;
            if (!ok) wrong.Add($"{endpoint.Key}: {(int)status}");
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public async Task Without_a_complete_sign_in_every_door_is_closed()
    {
        app.SkipIfUnavailable();
        var anonymous = app.CreateClient();
        var passwordOnly = await app.SignInAsync(TestApp.DaveA); // has not set up MFA
        var wrong = new List<string>();
        foreach (var endpoint in Endpoints().Where(e => !Public.Contains(e.Key)))
        {
            if (await TryAsync(anonymous, endpoint) is var a and not HttpStatusCode.Unauthorized) wrong.Add($"anonymous {endpoint.Key}: {(int)a}");
            if (PasswordOnly.Contains(endpoint.Key)) continue;
            if (await TryAsync(passwordOnly, endpoint) is var p and not HttpStatusCode.Forbidden) wrong.Add($"no MFA {endpoint.Key}: {(int)p}");
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public async Task A_device_token_opens_only_the_ingest_endpoints()
    {
        app.SkipIfUnavailable();
        var device = await DeviceAsync(await app.SignInAsync(TestApp.PaulaA)); // even the device of a partner
        var wrong = new List<string>();
        foreach (var endpoint in Endpoints().Where(e => Matrix.ContainsKey(e.Key)))
        {
            var status = await TryAsync(device, endpoint);
            var ok = Device.Contains(endpoint.Key)
                ? status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) && (int)status < 500
                : status == HttpStatusCode.Forbidden;
            if (!ok) wrong.Add($"{endpoint.Key}: {(int)status}");
        }
        Assert.Empty(wrong);
    }

    private sealed record CodeBody(string Code);
    private sealed record CredentialBody(Guid TenantId, Guid DeviceId, string DeviceSecret);

    private async Task<HttpClient> DeviceAsync(HttpClient user)
    {
        var code = await (await user.PostAsync("/api/devices/enrolment-codes", null, Ct)).Content.ReadFromJsonAsync<CodeBody>(Ct);
        var enrol = await app.CreateClient().PostAsJsonAsync("/api/devices/enrol",
            new { code = code!.Code, name = "Matrix laptop", kind = "Desktop", platform = "test" }, Ct);
        var credential = (await enrol.Content.ReadFromJsonAsync<CredentialBody>(Ct))!;
        var token = await app.CreateClient(csrfHeader: false).PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:midiora:params:oauth:grant-type:device_credential", ["client_id"] = "maentl-desktop",
            ["tenant_id"] = credential.TenantId.ToString(), ["device_id"] = credential.DeviceId.ToString(), ["device_secret"] = credential.DeviceSecret,
        }), Ct);
        var client = app.CreateClient(csrfHeader: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString());
        return client;
    }

    // ---------- Rules on top of the matrix ----------

    private static object User(string email, params string[] roles) => new { email, displayName = email, roles };

    [Fact]
    public async Task Role_changes_and_deactivation_count_from_the_next_request()
    {
        app.SkipIfUnavailable();
        var adam = await app.SignInAsync(TestApp.AdamA);
        var recover = await app.SignInAsync(TestApp.RecoverA); // an employee
        var device = await DeviceAsync(recover);

        Assert.Equal(HttpStatusCode.Forbidden, (await recover.GetAsync("/api/users", Ct)).StatusCode);

        (await adam.PostAsJsonAsync("/api/users", User(TestApp.RecoverA, "Admin"), Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await recover.GetAsync("/api/users", Ct)).StatusCode); // a role change ends the session
        recover = await app.SignInAsync(TestApp.RecoverA);
        Assert.Equal(HttpStatusCode.OK, (await recover.GetAsync("/api/users", Ct)).StatusCode);
        // No work role any more: own work and the paired device stop too.
        Assert.Equal(HttpStatusCode.Forbidden, (await recover.GetAsync("/api/suggestions", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync("/api/ingest/session", Ct)).StatusCode);

        // Two roles: the permissions of both.
        (await adam.PostAsJsonAsync("/api/users", User(TestApp.RecoverA, "Admin", "Consultant"), Ct)).EnsureSuccessStatusCode();
        recover = await app.SignInAsync(TestApp.RecoverA);
        Assert.Equal(HttpStatusCode.OK, (await recover.GetAsync("/api/users", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recover.GetAsync("/api/suggestions", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await adam.PostAsync($"/api/users/{await app.UserIdAsync(TestApp.RecoverA)}/deactivate", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await recover.GetAsync("/api/clients", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await recover.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.GetAsync("/api/ingest/session", Ct)).StatusCode);

        // Every grant is in the audit log, with who did it.
        Assert.Equal(3L, await app.ScalarAsync<long>($"""
            SELECT count(*) FROM "AuditEvents" a JOIN "AspNetUsers" u ON a."EntityId" = u."Id"::text
            WHERE a."EntityType" = 'User' AND u."Email" = '{TestApp.RecoverA}' AND a."ActorEmail" = '{TestApp.AdamA}'
            """));
    }

    [Fact]
    public async Task Nobody_changes_their_own_roles_and_everyone_has_at_least_one()
    {
        app.SkipIfUnavailable();
        var adam = await app.SignInAsync(TestApp.AdamA);
        Assert.Equal(HttpStatusCode.Forbidden, (await adam.PostAsJsonAsync("/api/users", User(TestApp.AdamA, "Admin", "Partner"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adam.PostAsJsonAsync("/api/users", User(TestApp.AdamA, "Consultant"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adam.PostAsJsonAsync("/api/users", User(TestApp.AdamA, "Admin"), Ct)).StatusCode); // same roles: only the name
        Assert.Equal(HttpStatusCode.BadRequest, (await adam.PostAsJsonAsync("/api/users", User("new@a.test"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await adam.PostAsJsonAsync("/api/users", User("new@a.test", "Owner"), Ct)).StatusCode);
    }

    private sealed record EntryBody(Guid Id, string Status);
    private sealed record AuditBody(string Action, string EntityType, string EntityId, string? Before, string? After, bool DetailsHidden);

    [Fact]
    public async Task Others_see_time_only_once_confirmed_and_an_admin_never_does()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var bob = await app.SignInAsync(TestApp.BobA);
        var adam = await app.SignInAsync(TestApp.AdamA);

        var created = await alice.PostAsJsonAsync("/api/time-entries",
            new { dossierId = app.DossierAId, workDate = "2026-11-05", actualMinutes = 37, chargeBasis = "Hourly", isBillable = true, description = "Secret remark" }, Ct);
        var entry = (await created.Content.ReadFromJsonAsync<EntryBody>(Ct))!;
        const string firm = "/api/time-entries/firm?from=2026-11-05&to=2026-11-05";

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/time-entries/{entry.Id}", Ct)).StatusCode);
        Assert.DoesNotContain(await bob.GetFromJsonAsync<EntryBody[]>(firm, Ct) ?? [], e => e.Id == entry.Id);

        (await alice.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync($"/api/time-entries/{entry.Id}", Ct)).StatusCode);
        Assert.Contains(await bob.GetFromJsonAsync<EntryBody[]>(firm, Ct) ?? [], e => e.Id == entry.Id);

        // The audit log keeps whole rows. The admin sees that the entry changed, not what is in it.
        var log = await adam.GetFromJsonAsync<AuditBody[]>($"/api/audit?entityType=TimeEntry&entityId={entry.Id}", Ct);
        Assert.Equal(2, log!.Length);
        Assert.All(log, a => Assert.True(a is { Before: null, After: null, DetailsHidden: true }));
        Assert.DoesNotContain("Secret remark", await adam.GetStringAsync("/api/audit?take=500", Ct));

        // An admin who is also a partner may see time, so sees it here too.
        var carol = await app.SignInAsync(TestApp.CarolB);
        (await carol.PostAsJsonAsync("/api/time-entries",
            new { dossierId = app.DossierBId, workDate = "2026-11-05", actualMinutes = 12, chargeBasis = "Hourly" }, Ct)).EnsureSuccessStatusCode();
        Assert.All((await carol.GetFromJsonAsync<AuditBody[]>("/api/audit?entityType=TimeEntry", Ct))!, a => Assert.NotNull(a.After));
    }

    [Fact]
    public void An_admin_has_no_work_permissions_and_every_role_has_a_bundle()
    {
        var admin = RolePermissions.For([UserRole.Admin]);
        Assert.DoesNotContain(Permission.OwnWork, admin);
        Assert.DoesNotContain(Permission.TimeView, admin);
        Assert.DoesNotContain(Permission.TimeApprove, admin);
        Assert.DoesNotContain(Permission.FirmTime, admin);
        Assert.DoesNotContain(Permission.FirmTime, RolePermissions.For([UserRole.Manager]));
        Assert.All(Enum.GetValues<UserRole>(), r => Assert.NotEmpty(RolePermissions.For([r])));
        Assert.Empty(RolePermissions.For([]));
    }
}
