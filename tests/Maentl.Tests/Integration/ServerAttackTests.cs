using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using BL.Suggestions;
using Enums;
using Maentl.SQL.Model;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>
/// Round 2 of the vulnerability plan: attacks on the server by someone who is signed in. Doing two things
/// at the same moment, using ids of another firm or a colleague, sending fields nobody asked for, and
/// JSON made to break things. Paths and files: PathAttackTests. Dangerous deserialisers: DeserialisationTests.
/// </summary>
public sealed class ServerAttackTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Mail() => $"r2{Guid.NewGuid().ToString("N")[..10]}@a.test";

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object? body = null) => client.PostAsJsonAsync(url, body ?? new { }, Ct);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static Guid Id(JsonElement body) => body.GetProperty("id").GetGuid();

    /// <summary>Sends them all at once: nobody starts before everybody is ready.</summary>
    private static async Task<HttpStatusCode[]> AtOnceAsync(params Func<Task<HttpResponseMessage>>[] requests)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = requests.Select(r => Task.Run(async () =>
        {
            await start.Task;
            using var response = await r();
            return response.StatusCode;
        }, Ct)).ToArray();
        start.SetResult();
        return await Task.WhenAll(running);
    }

    private async Task<(Guid Id, string Email, HttpClient Client)> PersonAsync(params UserRole[] roles)
    {
        var mail = Mail();
        var id = await app.AddUserAsync(mail, roles);
        return (id, mail, await app.SignInAsync(mail));
    }

    private object Entry(string day = "2026-10-05") => new { dossierId = app.DossierAId, workDate = day, actualMinutes = 30, chargeBasis = "Hourly", isBillable = true };

    private async Task<Guid> DraftAsync(HttpClient client) => Id(await JsonAsync(await PostAsync(client, "/api/time-entries", Entry())));

    private async Task<Guid> ConfirmedAsync(HttpClient client)
    {
        var id = await DraftAsync(client);
        (await PostAsync(client, $"/api/time-entries/{id}/confirm")).EnsureSuccessStatusCode();
        return id;
    }

    /// <summary>One captured block and the suggestion made from it.</summary>
    private static async Task<(Guid Activity, Guid Suggestion)> SuggestionAsync(HttpClient client, int daysAgo)
    {
        var day = FirmClock.Today.AddDays(-daysAgo);
        var nine = FirmClock.Day(day).From.AddHours(9);
        await JsonAsync(await PostAsync(client, "/api/ingest/activities", new
        {
            activities = new[] { new { source = "Desktop", startedAt = nine, endedAt = nine.AddMinutes(30), app = "EXCEL", title = "IB 2025 Jansen.xlsx", signals = new[] { "client:1001" } } },
        }));
        await JsonAsync(await PostAsync(client, $"/api/suggestions/build?day={day:yyyy-MM-dd}"));
        var activity = await client.GetFromJsonAsync<JsonElement>($"/api/activities?from={nine:O}&to={nine.AddHours(1):O}", Ct);
        var suggestion = await client.GetFromJsonAsync<JsonElement>($"/api/suggestions?day={day:yyyy-MM-dd}", Ct);
        return (Id(activity[0]), Id(suggestion[0]));
    }

    // ---------- Two things at the same moment ----------

    [Theory]
    [InlineData("roles"), InlineData("deactivate"), InlineData("one of each")]
    public async Task Admins_who_remove_each_other_at_the_same_moment_leave_one(string how)
    {
        app.SkipIfUnavailable();
        for (var round = 0; round < 6; round++)
        {
            // In a circle: each removes the next one, the last removes the first.
            var admins = new List<(Guid Id, string Email, HttpClient Client)>();
            for (var i = 0; i < 3; i++) admins.Add(await PersonAsync(UserRole.Admin));
            await AtOnceAsync(admins.Select((admin, i) =>
            {
                var next = admins[(i + 1) % admins.Count];
                return (Func<Task<HttpResponseMessage>>)(() => how == "deactivate" || (how != "roles" && i % 2 == 0)
                    ? PostAsync(admin.Client, $"/api/users/{next.Id}/deactivate")
                    : PostAsync(admin.Client, "/api/users", new { email = next.Email, displayName = next.Email, roles = new[] { "Consultant" } }));
            }).ToArray());
            var left = await app.ScalarAsync<long>(
                $"""SELECT count(*) FROM "AspNetUsers" WHERE "IsActive" AND 4 = ANY ("Roles") AND "Id" IN ({string.Join(",", admins.Select(a => $"'{a.Id}'"))})""");
            Assert.True(left >= 1, $"Round {round}: the firm lost all its admins.");
        }
    }

    [Fact]
    public async Task An_entry_approved_and_returned_at_the_same_moment_gets_one_decision()
    {
        app.SkipIfUnavailable();
        var owner = await PersonAsync(UserRole.Consultant); // in no team: partners approve
        var one = await PersonAsync(UserRole.Partner);
        var two = await PersonAsync(UserRole.Partner);
        for (var round = 0; round < 8; round++)
        {
            var ids = new[] { await ConfirmedAsync(owner.Client), await ConfirmedAsync(owner.Client) };
            var results = await AtOnceAsync(
                () => PostAsync(one.Client, "/api/time-entries/approve", new { ids }),
                () => PostAsync(two.Client, "/api/time-entries/return", new { ids, note = "Not yet" }),
                () => PostAsync(two.Client, "/api/time-entries/approve", new { ids }),
                () => PostAsync(one.Client, "/api/time-entries/return", new { ids = ids.Reverse(), note = "Not this" }));
            Assert.Single(results, HttpStatusCode.NoContent);
            Assert.All(results, r => Assert.True(r is HttpStatusCode.NoContent or HttpStatusCode.Conflict or HttpStatusCode.NotFound, r.ToString()));
            var status = results[0] == HttpStatusCode.NoContent || results[2] == HttpStatusCode.NoContent ? 2 : 4;
            foreach (var id in ids)
            {
                Assert.Equal(status, await app.ScalarAsync<int>($"SELECT \"Status\" FROM \"TimeEntries\" WHERE \"Id\" = '{id}'"));
                // Created, confirmed, and one decision.
                Assert.Equal(3L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"AuditEvents\" WHERE \"EntityType\" = 'TimeEntry' AND \"EntityId\" = '{id}'"));
            }
        }
    }

    [Fact]
    public async Task One_suggestion_is_booked_once_however_many_clicks()
    {
        app.SkipIfUnavailable();
        var me = await PersonAsync(UserRole.Consultant);
        for (var round = 0; round < 4; round++)
        {
            var (_, id) = await SuggestionAsync(me.Client, daysAgo: 2 + round);
            var book = () => PostAsync(me.Client, $"/api/suggestions/{id}/accept", new { dossierId = app.DossierAId, confirm = true });
            var results = await AtOnceAsync(book, book, book, book, book, () => PostAsync(me.Client, $"/api/suggestions/{id}/reject"));
            Assert.Single(results, r => (int)r < 300);
            var entries = await app.ScalarAsync<long>($"SELECT count(*) FROM \"TimeEntries\" WHERE \"SuggestionId\" = '{id}'");
            Assert.Equal(results[5] == HttpStatusCode.NoContent ? 0 : 1, entries);
        }

        // Splitting at the same moment makes no minutes.
        var (_, split) = await SuggestionAsync(me.Client, daysAgo: 7);
        await AtOnceAsync(Enumerable.Repeat(() => PostAsync(me.Client, $"/api/suggestions/{split}/split", new { minutes = 20 }), 5).ToArray());
        var from = FirmClock.Day(FirmClock.Today.AddDays(-7)).From;
        Assert.Equal(30L, await app.ScalarAsync<long>(
            $"SELECT sum(\"Minutes\") FROM \"Suggestions\" WHERE \"UserId\" = '{me.Id}' AND \"StartedAt\" >= '{from:O}' AND \"StartedAt\" < '{from.AddDays(1):O}'"));
    }

    private Func<Task<HttpResponseMessage>> Enrol(string code) =>
        () => PostAsync(app.CreateClient(), "/api/devices/enrol", new { code, name = "Race", kind = "Desktop" });

    [Fact]
    public async Task A_pairing_code_pairs_one_device_even_at_the_same_moment()
    {
        app.SkipIfUnavailable();
        for (var round = 0; round < 4; round++)
        {
            var me = await PersonAsync(UserRole.Consultant);
            var code = (await JsonAsync(await PostAsync(me.Client, "/api/devices/enrolment-codes"))).GetProperty("code").GetString()!;
            var results = await AtOnceAsync(Enumerable.Repeat(Enrol(code), 6).ToArray());
            Assert.Single(results, HttpStatusCode.OK);
            Assert.Equal(1L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"Devices\" WHERE \"UserId\" = '{me.Id}'"));
        }
    }

    [Fact]
    public async Task Someone_has_one_open_pairing_code_however_many_they_ask_at_once()
    {
        app.SkipIfUnavailable();
        var me = await PersonAsync(UserRole.Consultant);
        for (var round = 0; round < 4; round++)
        {
            await AtOnceAsync(Enumerable.Repeat(() => PostAsync(me.Client, "/api/devices/enrolment-codes"), 8).ToArray());
            Assert.Equal(1L, await app.ScalarAsync<long>($"SELECT count(*) FROM \"DeviceEnrolmentCodes\" WHERE \"UserId\" = '{me.Id}'"));
        }
    }

    [Fact]
    public async Task An_invitation_sets_one_password_and_two_made_at_once_do_not_both_work()
    {
        app.SkipIfUnavailable();
        var admin = await PersonAsync(UserRole.Admin);
        for (var round = 0; round < 3; round++)
        {
            var id = Id(await JsonAsync(await PostAsync(admin.Client, "/api/users", new { email = Mail(), displayName = $"Invited {Guid.NewGuid():N}", roles = new[] { "Consultant" } })));
            var made = new System.Collections.Concurrent.ConcurrentBag<string>();
            await AtOnceAsync(Enumerable.Repeat(async () =>
            {
                var response = await PostAsync(admin.Client, $"/api/users/{id}/invitation");
                if (response.IsSuccessStatusCode) made.Add((await JsonAsync(response)).GetProperty("token").GetString()!);
                return response;
            }, 4).ToArray());
            Assert.NotEmpty(made);

            // Every invitation that was handed out, three times each, with a password of its own.
            var results = await AtOnceAsync(made.SelectMany((token, t) => Enumerable.Range(0, 3).Select(i =>
                (Func<Task<HttpResponseMessage>>)(() => PostAsync(app.CreateClient(), "/bff/invitation",
                    new { userId = id, token, password = $"Zebra-kwartet-{t}{i}-lantaarn" })))).ToArray());
            Assert.Single(results, HttpStatusCode.OK);
        }
    }

    // ---------- Ids of another firm and of a colleague ----------

    /// <summary>What someone has: an id for every kind of address.</summary>
    private sealed record Belongings(
        Guid User, Guid Client, Guid Service, Guid Dossier, Guid Team, Guid Draft, Guid Confirmed, Guid Activity, Guid Suggestion, Guid Device, string Passkey);

    private static readonly DateOnly Planned = FirmClock.Today.AddDays(40);

    /// <summary>One thing of every kind, made by this person themselves.</summary>
    private async Task<Belongings> FillAsync(HttpClient me, Guid userId, Guid client, Guid dossier, HttpClient? admin = null)
    {
        var service = Id(await JsonAsync(await PostAsync(admin ?? me, "/api/service-types", new { name = "S " + Guid.NewGuid(), standardMinutes = 60, chargeBasis = "Hourly", hourlyRate = 100 })));
        await JsonAsync(await (admin ?? me).PutAsJsonAsync($"/api/service-types/{service}/prices/{Planned:yyyy-MM-dd}", new { standardMinutes = 60, hourlyRate = 120 }, Ct));
        var member = await app.ScalarAsync<Guid>($"SELECT \"TenantId\" FROM \"AspNetUsers\" WHERE \"Id\" = '{userId}'");
        var team = await app.ScalarAsync<Guid>(
            $"INSERT INTO \"Teams\" (\"Id\", \"TenantId\", \"Name\", \"CreatedAt\", \"CreatedBy\") VALUES (gen_random_uuid(), '{member}', 'T {Guid.NewGuid()}', now(), 'seed') RETURNING \"Id\"");
        object entry = new { dossierId = dossier, workDate = "2026-10-05", actualMinutes = 30, chargeBasis = "Standard" };
        var draft = Id(await JsonAsync(await PostAsync(me, "/api/time-entries", entry)));
        var confirmed = Id(await JsonAsync(await PostAsync(me, "/api/time-entries", entry)));
        await JsonAsync(await PostAsync(me, $"/api/time-entries/{confirmed}/confirm"));
        var (activity, suggestion) = await SuggestionAsync(me, daysAgo: 3);
        var code = (await JsonAsync(await PostAsync(me, "/api/devices/enrolment-codes"))).GetProperty("code").GetString()!;
        var device = (await JsonAsync(await Enrol(code)())).GetProperty("deviceId").GetGuid();
        var options = await JsonAsync(await PostAsync(me, "/bff/passkeys/options"));
        var passkey = (await JsonAsync(await PostAsync(me, "/bff/passkeys", new { name = "Key", credential = new SoftwarePasskey().Create(options) }))).GetProperty("id").GetString()!;
        return new(userId, client, service, dossier, team, draft, confirmed, activity, suggestion, device, passkey);
    }

    private sealed record Attempt(string Endpoint, Func<Belongings, string> Path, object? Body = null);

    /// <summary>Every address with an id in it, with a body that is right in every other way.</summary>
    private Attempt[] WithIds() =>
    [
        new("getClient", x => $"/api/clients/{x.Client}"),
        new("updateClient", x => $"/api/clients/{x.Client}", new { clientNumber = "9" + Random.Shared.Next(1_000_000), name = "Taken over" }),
        new("getDossier", x => $"/api/dossiers/{x.Dossier}"),
        new("updateDossier", x => $"/api/dossiers/{x.Dossier}", new { clientId = app.ClientAId, serviceTypeId = app.ServiceTypeAId, taxYear = 2031, chargeBasis = "Standard", status = "InProgress" }),
        new("setDossierStatus", x => $"/api/dossiers/{x.Dossier}/status", new { status = "Filed" }),
        new("updateServiceType", x => $"/api/service-types/{x.Service}", new { name = "Taken " + Guid.NewGuid(), chargeBasis = "Hourly" }),
        new("setServicePrice", x => $"/api/service-types/{x.Service}/prices/{Planned:yyyy-MM-dd}", new { standardMinutes = 1, hourlyRate = 1 }),
        new("cancelServicePrice", x => $"/api/service-types/{x.Service}/prices/{Planned:yyyy-MM-dd}"),
        new("updateTeam", x => $"/api/teams/{x.Team}", new { name = "Taken over", members = Array.Empty<object>() }),
        new("deleteTeam", x => $"/api/teams/{x.Team}"),
        new("deactivateUser", x => $"/api/users/{x.User}/deactivate"),
        new("reactivateUser", x => $"/api/users/{x.User}/reactivate"),
        new("resetUserMfa", x => $"/api/users/{x.User}/reset-mfa"),
        new("inviteUser", x => $"/api/users/{x.User}/invitation"),
        new("revokeFirmDevice", x => $"/api/devices/firm/{x.Device}/revoke"),
        .. Personal(),
    ];

    /// <summary>The ones where a colleague is as much a stranger as another firm.</summary>
    private Attempt[] Personal() =>
    [
        new("acceptSuggestion", x => $"/api/suggestions/{x.Suggestion}/accept", new { dossierId = app.DossierAId, confirm = true }),
        new("splitSuggestion", x => $"/api/suggestions/{x.Suggestion}/split", new { minutes = 5 }),
        new("rejectSuggestion", x => $"/api/suggestions/{x.Suggestion}/reject"),
        new("getTimeEntry", x => $"/api/time-entries/{x.Draft}"),
        new("updateTimeEntry", x => $"/api/time-entries/{x.Draft}", Entry()),
        new("updateTimeEntry", x => $"/api/time-entries/{x.Confirmed}", Entry()),
        new("confirmTimeEntry", x => $"/api/time-entries/{x.Draft}/confirm"),
        new("confirmTimeEntry", x => $"/api/time-entries/{x.Confirmed}/confirm"),
        new("approveTimeEntry", x => $"/api/time-entries/{x.Draft}/approve"),
        new("deleteTimeEntry", x => $"/api/time-entries/{x.Draft}"),
        new("deleteTimeEntry", x => $"/api/time-entries/{x.Confirmed}"),
        new("revokeDevice", x => $"/api/devices/{x.Device}/revoke"),
        new("bffPasskeyRemove", x => $"/bff/passkeys/{x.Passkey}"),
        new("deleteMyActivity", x => $"/api/activities/{x.Activity}"), // last: its suggestion goes with it
    ];

    private List<RouteEndpoint> Endpoints() => app.Factory.Services.GetRequiredService<IEnumerable<EndpointDataSource>>()
        .SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToList();

    private static string Name(RouteEndpoint e) => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName
                                                  ?? e.Metadata.GetMetadata<IRouteNameMetadata>()?.RouteName ?? e.RoutePattern.RawText!;

    private static string Method(RouteEndpoint e) => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? "GET";

    /// <summary>Those that did not answer "not found"; for the owner (found: true) those that did.</summary>
    private async Task<List<string>> TryAllAsync(HttpClient attacker, Belongings victim, Attempt[] attempts, bool found = false)
    {
        var methods = Endpoints().DistinctBy(Name).ToDictionary(Name, Method);
        var wrong = new List<string>();
        foreach (var attempt in attempts)
        {
            using var request = new HttpRequestMessage(new HttpMethod(methods[attempt.Endpoint]), attempt.Path(victim));
            if (methods[attempt.Endpoint] is not ("GET" or "DELETE")) request.Content = JsonContent.Create(attempt.Body ?? new { });
            using var response = await attacker.SendAsync(request, Ct);
            if (response.StatusCode == HttpStatusCode.NotFound == found)
                wrong.Add($"{attempt.Endpoint}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        }
        return wrong;
    }

    /// <summary>A fingerprint of every row that matches, over all tables that have the column.</summary>
    private async Task<string> FingerprintAsync(string column, Guid value, params string[] except)
    {
        var tables = (await app.ScalarAsync<string>($"SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.columns WHERE table_schema = 'public' AND column_name = '{column}'")).Split(',');
        var lines = new List<string>();
        foreach (var table in tables.Except(except))
            lines.Add(table + " " + await app.ScalarAsync<string>($"SELECT count(*) || ' ' || coalesce(md5(string_agg(md5(t::text), '' ORDER BY md5(t::text))), '') FROM \"{table}\" t WHERE \"{column}\" = '{value}'"));
        return string.Join("\n", lines);
    }

    private static readonly UserRole[] Everything = [UserRole.Consultant, UserRole.Assistant, UserRole.Manager, UserRole.Partner, UserRole.Admin];

    [Fact]
    public void Every_address_with_an_id_is_attacked()
    {
        app.SkipIfUnavailable();
        Assert.Equal(
            Endpoints().Where(e => e.RoutePattern.Parameters.Count > 0 && Name(e) != "webApp").Select(Name).Distinct().Order(StringComparer.Ordinal),
            WithIds().Select(a => a.Endpoint).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Another_firms_ids_open_nothing_anywhere_whatever_your_roles()
    {
        app.SkipIfUnavailable();
        var carol = await app.SignInAsync(TestApp.CarolB);
        var theirs = await FillAsync(carol, await app.UserIdAsync(TestApp.CarolB), app.ClientBId, app.DossierBId);
        var attacker = await PersonAsync(Everything);
        var before = await FingerprintAsync("TenantId", TestApp.FirmB);

        Assert.Empty(await TryAllAsync(attacker.Client, theirs, WithIds()));

        // Ids inside a request: refused, never linked.
        var refused = new Dictionary<string, HttpResponseMessage>
        {
            ["dossier: client"] = await PostAsync(attacker.Client, "/api/dossiers", new { clientId = theirs.Client, serviceTypeId = app.ServiceTypeAId, taxYear = 2032, chargeBasis = "Standard", status = "InProgress" }),
            ["dossier: service"] = await PostAsync(attacker.Client, "/api/dossiers", new { clientId = app.ClientAId, serviceTypeId = theirs.Service, taxYear = 2032, chargeBasis = "Hourly", status = "InProgress" }),
            ["entry: dossier"] = await PostAsync(attacker.Client, "/api/time-entries", new { dossierId = theirs.Dossier, workDate = "2026-10-05", actualMinutes = 5, chargeBasis = "Hourly" }),
            ["entry: service"] = await PostAsync(attacker.Client, "/api/time-entries", new { serviceTypeId = theirs.Service, workDate = "2026-10-05", actualMinutes = 5, chargeBasis = "Hourly" }),
            ["entry: own dossier, their service"] = await PostAsync(attacker.Client, "/api/time-entries", new { dossierId = app.DossierAId, serviceTypeId = theirs.Service, workDate = "2026-10-05", actualMinutes = 5, chargeBasis = "Hourly" }),
            ["team: member"] = await PostAsync(attacker.Client, "/api/teams", new { name = "Mixed " + Guid.NewGuid(), members = new[] { new { userId = theirs.User, isLead = false } } }),
            ["approve"] = await PostAsync(attacker.Client, "/api/time-entries/approve", new { ids = new[] { theirs.Confirmed } }),
            ["return"] = await PostAsync(attacker.Client, "/api/time-entries/return", new { ids = new[] { theirs.Confirmed }, note = "Hello" }),
        };
        var (_, mine) = await SuggestionAsync(attacker.Client, daysAgo: 4);
        refused["accept: dossier"] = await PostAsync(attacker.Client, $"/api/suggestions/{mine}/accept", new { dossierId = theirs.Dossier });
        refused["accept: service"] = await PostAsync(attacker.Client, $"/api/suggestions/{mine}/accept", new { serviceTypeId = theirs.Service });
        foreach (var (what, response) in refused)
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound || (response.StatusCode == HttpStatusCode.BadRequest && text.Contains("Unknown")), $"{what}: {(int)response.StatusCode} {text}");
        }

        // Ids in a filter: an empty list.
        foreach (var url in new[]
                 {
                     $"/api/dossiers?clientId={theirs.Client}", $"/api/time-entries/firm?from=2026-10-01&to=2026-10-31&userId={theirs.User}",
                     $"/api/audit?entityId={theirs.Client}", $"/api/audit?entityId={theirs.Confirmed}", $"/api/audit?actorId={theirs.User}",
                 })
            Assert.Equal(0, (await JsonAsync(await attacker.Client.GetAsync(url, Ct))).GetArrayLength());

        // And in no list or page at all.
        foreach (var e in Endpoints().Where(e => Method(e) == "GET" && e.RoutePattern.Parameters.Count == 0 && e.RoutePattern.RawText!.Trim('/').StartsWith("api/")))
        {
            var day = FirmClock.Today.AddDays(-3);
            var text = await (await attacker.Client.GetAsync($"/{e.RoutePattern.RawText!.Trim('/')}?from=2026-10-01&to=2026-12-31&day={day:yyyy-MM-dd}&includeInactive=true&take=500", Ct)).Content.ReadAsStringAsync(Ct);
            foreach (var id in new[] { theirs.User, theirs.Client, theirs.Service, theirs.Dossier, theirs.Team, theirs.Draft, theirs.Confirmed, theirs.Activity, theirs.Suggestion, theirs.Device })
                Assert.False(text.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase), $"{Name(e)} shows {id}");
        }

        Assert.Equal(before, await FingerprintAsync("TenantId", TestApp.FirmB));
        Assert.Empty(await TryAllAsync(carol, theirs, WithIds(), found: true)); // the addresses were right: the owner gets further
    }

    [Fact]
    public async Task A_colleagues_ids_open_nothing_personal_even_for_an_admin_and_partner()
    {
        app.SkipIfUnavailable();
        var partner = await app.SignInAsync(TestApp.PaulaA);
        var victim = await PersonAsync(UserRole.Consultant);
        var theirs = await FillAsync(victim.Client, victim.Id, app.ClientAId, app.DossierAId, admin: partner);
        var attacker = await PersonAsync(Everything);
        var before = await FingerprintAsync("UserId", victim.Id, "UserSessions");
        var keys = $"SELECT count(*) FROM \"AspNetUserPasskeys\" WHERE \"UserId\" = '{victim.Id}'";

        Assert.Empty(await TryAllAsync(attacker.Client, theirs, Personal()));
        Assert.Equal(before, await FingerprintAsync("UserId", victim.Id, "UserSessions"));
        Assert.Equal(1L, await app.ScalarAsync<long>(keys));
        Assert.Empty(await TryAllAsync(victim.Client, theirs, Personal().Where(a => a.Endpoint != "approveTimeEntry").ToArray(), found: true));
    }

    // ---------- Fields nobody asked for ----------

    private static Type? BodyOf(RouteEndpoint e) =>
        e.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
            ? action.Parameters.FirstOrDefault(p => p.BindingInfo?.BindingSource == BindingSource.Body)?.ParameterType
            : e.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;

    private static Type? ItemOf(Type type) =>
        type != typeof(string) && type.IsGenericType && type.GetGenericArguments() is [var item] && typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ? item : null;

    private static IEnumerable<Type> Nested(Type type, HashSet<Type> seen)
    {
        type = ItemOf(type) ?? Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true || !seen.Add(type)) yield break;
        yield return type;
        foreach (var inner in type.GetProperties().SelectMany(p => Nested(p.PropertyType, seen))) yield return inner;
    }

    /// <summary>What the server decides. No request may have a field for it, apart from the ones listed.</summary>
    private static readonly string[] ServerDecides =
    [
        "Id", "TenantId", "UserId", "OwnerId", "DeviceId", "Status", "ChargedAmount", "Amount", "SuggestedCharge", "Confidence", "SuggestionId", "ExportId",
        "ConfirmedAt", "ApprovedAt", "ApprovedBy", "ApprovedByUserId", "ReturnedAt", "ReturnedByUserId", "CreatedAt", "CreatedBy", "ModifiedAt", "ModifiedBy",
        "PasswordHash", "SecurityStamp", "TwoFactorEnabled", "LockoutEnd", "SecretHash", "Permissions", "RevokedAt", "EditedByUser",
    ];

    [Fact]
    public void No_request_has_a_field_for_what_the_server_decides()
    {
        app.SkipIfUnavailable();
        var bodies = Endpoints().Where(e => BodyOf(e) is not null).DistinctBy(Name).ToList();
        Assert.True(bodies.Count > 25, $"Only {bodies.Count} requests with a body found: the search itself is broken.");
        var found = new List<string>();
        foreach (var e in bodies)
            foreach (var type in Nested(BodyOf(e)!, []))
            {
                Assert.True(type.Assembly != typeof(TimeEntry).Assembly, $"{Name(e)} takes a database row ({type.Name}).");
                found.AddRange(type.GetProperties().Where(p => ServerDecides.Contains(p.Name)).Select(p => $"{Name(e)}: {type.Name}.{p.Name}"));
            }
        Assert.Equal(
        [
            "bffInvitation: InvitationRequest.UserId", // whose invitation; the token must be theirs
            "createDossier: DossierRequest.Status", "createTeam: TeamMemberRequest.UserId",
            "setDossierStatus: DossierStatusRequest.Status", "updateDossier: DossierRequest.Status", "updateTeam: TeamMemberRequest.UserId",
        ], found.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Fields_nobody_asked_for_change_nothing()
    {
        app.SkipIfUnavailable();
        var me = await PersonAsync(Everything);
        var other = await PersonAsync(UserRole.Consultant);
        var foreign = Guid.NewGuid();

        // The right request, plus everything an attacker would like to set, in the spelling of the API and of the database.
        Dictionary<string, object?> With(object body)
        {
            var all = JsonSerializer.SerializeToElement(body, JsonSerializerOptions.Web).EnumerateObject().ToDictionary(p => p.Name, object? (p) => p.Value);
            foreach (var (name, value) in new Dictionary<string, object?>
                     {
                         ["id"] = foreign, ["tenantId"] = TestApp.FirmB, ["userId"] = other.Id, ["chargedAmount"] = 99999, ["approvedByUserId"] = me.Id, ["approvedAt"] = "2026-01-01T00:00:00Z",
                         ["confirmedAt"] = "2026-01-01T00:00:00Z", ["exportId"] = foreign, ["suggestionId"] = foreign, ["createdBy"] = "nobody", ["createdAt"] = "2001-01-01T00:00:00Z",
                         ["passwordHash"] = "x", ["twoFactorEnabled"] = true, ["emailConfirmed"] = true, ["securityStamp"] = "x", ["secretHash"] = "x", ["revokedAt"] = "2026-01-01T00:00:00Z",
                         ["tenant"] = new { id = TestApp.FirmB, isActive = false }, ["dossier"] = new { id = app.DossierBId }, ["client"] = new { name = "Changed" },
                     })
            {
                all.TryAdd(name, value);
                all.TryAdd(char.ToUpperInvariant(name[0]) + name[1..], value);
            }
            if (!all.ContainsKey("status")) all["status"] = "Approved";
            return all;
        }

        var tag = Guid.NewGuid().ToString("N")[..8];
        var client = Id(await JsonAsync(await PostAsync(me.Client, "/api/clients", With(new { clientNumber = "X" + tag, name = "Extra" }))));
        var service = Id(await JsonAsync(await PostAsync(me.Client, "/api/service-types", With(new { name = "Extra " + tag, standardMinutes = 60, chargeBasis = "Hourly", hourlyRate = 60 }))));
        var dossier = Id(await JsonAsync(await PostAsync(me.Client, "/api/dossiers", With(new { clientId = client, serviceTypeId = service, taxYear = 2025, chargeBasis = "Hourly", status = "InProgress" }))));
        object work = new { dossierId = dossier, workDate = "2026-10-06", actualMinutes = 30, chargeBasis = "Hourly", isBillable = true };
        var entry = Id(await JsonAsync(await PostAsync(me.Client, "/api/time-entries", With(work))));
        await JsonAsync(await me.Client.PutAsJsonAsync($"/api/time-entries/{entry}", With(work), Ct));
        var (_, suggestion) = await SuggestionAsync(me.Client, daysAgo: 5);
        var booked = Id(await JsonAsync(await PostAsync(me.Client, $"/api/suggestions/{suggestion}/accept", With(new { dossierId = dossier }))));
        var team = Id(await JsonAsync(await PostAsync(me.Client, "/api/teams", With(new { name = "Extra " + tag, members = Array.Empty<object>() }))));
        var mail = Mail();
        var person = Id(await JsonAsync(await PostAsync(me.Client, "/api/users", With(new { email = mail, displayName = "Extra " + tag, roles = new[] { "Consultant" } }))));
        await JsonAsync(await PostAsync(me.Client, "/api/ingest/activities",
            With(new { activities = new[] { With(new { source = "Manual", startedAt = DateTime.UtcNow.AddHours(-1), endedAt = DateTime.UtcNow.AddMinutes(-50), title = "Extra " + tag }) } })));
        await JsonAsync(await me.Client.PutAsJsonAsync("/api/firm/settings", With(new { activityRetentionDays = 61 }), Ct));

        Task<bool> Is(string table, Guid id, string condition) => app.ScalarAsync<bool>($"SELECT ({condition}) FROM \"{table}\" WHERE \"Id\" = '{id}'");
        var ours = $"\"TenantId\" = '{TestApp.FirmA}' AND \"Id\" <> '{foreign}' AND \"CreatedBy\" = '{me.Email}' AND \"CreatedAt\" > '2026-01-01'";
        Assert.True(await Is("Clients", client, ours));
        Assert.True(await Is("ServiceTypes", service, ours));
        Assert.True(await Is("Dossiers", dossier, ours));
        Assert.True(await Is("Teams", team, ours));
        foreach (var id in new[] { entry, booked })
            Assert.True(await Is("TimeEntries", id, ours + $"""
                 AND "UserId" = '{me.Id}' AND "Status" = 0 AND "ChargedAmount" = 30 AND "ApprovedByUserId" IS NULL AND "ApprovedAt" IS NULL AND "ConfirmedAt" IS NULL
                 AND "ExportId" IS NULL AND "SuggestionId" IS DISTINCT FROM '{foreign}'
                """));
        Assert.True(await Is("AspNetUsers", person,
            $"\"TenantId\" = '{TestApp.FirmA}' AND \"PasswordHash\" IS NULL AND NOT \"TwoFactorEnabled\" AND NOT \"EmailConfirmed\" AND \"SecurityStamp\" <> 'x' AND \"Roles\" = ARRAY[0]"));
        Assert.Equal(me.Id, await app.ScalarAsync<Guid>($"SELECT \"UserId\" FROM \"ActivityEvents\" WHERE \"Title\" = 'Extra {tag}'"));
        Assert.True(await app.ScalarAsync<bool>("SELECT bool_and(\"IsActive\") FROM \"Tenants\""));
    }

    // ---------- JSON made to break things ----------

    private const string Placeholder = "BROKEN-TEXT";

    /// <summary>
    /// A request that is right in shape, apart from one field at a time (<paramref name="spoil"/> says which one and how).
    /// One at a time, because the first mistake that is refused hides the ones after it.
    /// </summary>
    private static object? Fill(Type type, Func<PropertyInfo, (bool Spoiled, object? Value)> spoil, bool typeNames = false)
    {
        var actual = Nullable.GetUnderlyingType(type) ?? type;
        if (ItemOf(actual) is { } item) return new[] { Fill(item, spoil, typeNames) };
        if (actual == typeof(string)) return "99999999";
        if (actual == typeof(Guid)) return Guid.NewGuid();
        if (actual.IsEnum) return Enum.GetNames(actual)[0];
        if (actual == typeof(bool)) return true;
        if (actual == typeof(DateTime)) return DateTime.UtcNow.AddMinutes(-5);
        if (actual == typeof(DateOnly)) return "2026-10-05";
        if (actual.IsPrimitive || actual == typeof(decimal)) return 60;
        if (actual == typeof(JsonElement)) return new { id = "x", rawId = "x", type = "public-key", response = new { }, clientExtensionResults = new { } };

        // The marks of Json.NET, JavaScriptSerializer and .NET's own type names. First, where a polymorphic reader looks for them.
        var body = !typeNames ? [] : new Dictionary<string, object?>
        {
            ["$type"] = "System.Windows.Data.ObjectDataProvider, PresentationFramework", ["__type"] = "System.IO.FileInfo", ["$id"] = "1", ["$ref"] = "1", ["__proto__"] = new { isAdmin = true },
        };
        foreach (var p in actual.GetProperties())
        {
            var (spoiled, value) = spoil(p);
            body[JsonNamingPolicy.CamelCase.ConvertName(p.Name)] = spoiled ? value
                : p.Name switch
                {
                    // Shapes these fields insist on; without them nothing behind them is reached.
                    "Name" or "ClientNumber" => "N" + Guid.NewGuid().ToString("N")[..12], // new each time, or "already exists" hides the rest
                    "Email" => "someone@a.test", "VatNumber" => "NL123456789B01", "ContentHash" => new string('a', 64), "Signals" => new[] { "client:1001" },
                    "EmailDomains" or "BrowserDomains" => new[] { "jansen.nl" }, "State" => new string('a', 43), "TaxYear" => 2025,
                    _ => Fill(p.PropertyType, spoil, typeNames),
                };
        }
        return body;
    }

    private static IEnumerable<string> Bodies(Type type, string kind)
    {
        (bool, object?) Right(PropertyInfo _) => (false, null);
        var fields = Nested(type, []).SelectMany(t => t.GetProperties()).ToList();
        IEnumerable<string> Each(Func<PropertyInfo, bool> which, object? value) =>
            fields.Where(which).Select(f => JsonSerializer.Serialize(Fill(type, p => (p == f, value))));
        static bool Text(PropertyInfo p) => p.PropertyType == typeof(string);
        static bool Number(PropertyInfo p) => (Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType) is { IsPrimitive: true } or { Name: "Decimal" };
        static bool Date(PropertyInfo p) => (Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType) is { Name: "DateTime" or "DateOnly" };
        return kind switch
        {
            "null" => Each(_ => true, null),
            "null in a list" => Each(p => ItemOf(p.PropertyType) is not null, new object?[] { null }),
            "null characters" => Each(Text, Placeholder).Concat(Each(p => ItemOf(p.PropertyType) == typeof(string), new[] { Placeholder })).Select(b => b.Replace(Placeholder, "a\\u0000b@a.nl")),
            "half characters" => Each(Text, Placeholder).Concat(Each(p => ItemOf(p.PropertyType) == typeof(string), new[] { Placeholder })).Select(b => b.Replace(Placeholder, "a\\ud800b@a.nl")),
            "extremes" => Each(Number, int.MaxValue).Concat(Each(Number, int.MinValue)).Concat(Each(Date, "9999-12-31")).Concat(Each(Date, "0001-01-01"))
                .Concat(Each(Date, "9999-12-31T23:59:59Z")).Concat(Each(Text, new string('x', 100_000))),
            "wrong kinds" => Each(_ => true, new { a = 1 }).Concat(Each(_ => true, new[] { 1 })).Concat(Each(_ => true, 1.5)).Concat(Each(_ => true, "x")),
            "type names" => [JsonSerializer.Serialize(Fill(type, Right, typeNames: true))],
            "shapes" =>
            [
                "null", "[]", "\"x\"", "1", "{", "", "{}", "{}{}", string.Concat(Enumerable.Repeat("[", 5000)), string.Concat(Enumerable.Repeat("{\"a\":", 5000)),
                "{\"a\":\"\\ud800\"}", "{\"\\u0000\":1}",
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    [Theory]
    [InlineData("null"), InlineData("null in a list"), InlineData("null characters"), InlineData("half characters"), InlineData("extremes")]
    [InlineData("wrong kinds"), InlineData("type names"), InlineData("shapes")]
    public async Task No_json_makes_the_server_fail(string kind)
    {
        app.SkipIfUnavailable();
        var me = await PersonAsync(Everything);
        var client = me.Client;
        var mine = await FillAsync(client, me.Id, app.ClientAId, app.DossierAId); // real ids: "not found" would hide the rest too
        var paths = WithIds().DistinctBy(a => a.Endpoint).ToDictionary(a => a.Endpoint, a => a.Path(mine));
        var wrong = new List<string>();
        foreach (var e in Endpoints().Where(e => BodyOf(e) is not null).DistinctBy(Name))
        {
            var path = paths.GetValueOrDefault(Name(e)) ?? "/" + e.RoutePattern.RawText!.Trim('/');
            foreach (var body in Bodies(BodyOf(e)!, kind))
            {
                using var request = new HttpRequestMessage(new HttpMethod(Method(e)), path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                using var response = await client.SendAsync(request, Ct);
                if ((int)response.StatusCode >= 500) wrong.Add($"{Name(e)}: {(int)response.StatusCode} on {body[..Math.Min(body.Length, 300)]}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task No_form_or_address_makes_the_server_fail()
    {
        app.SkipIfUnavailable();
        var wrong = new List<string>();
        var right = new Dictionary<string, string>
        {
            ["grant_type"] = "urn:midiora:params:oauth:grant-type:device_credential", ["client_id"] = "maentl-desktop",
            ["tenant_id"] = TestApp.FirmA.ToString(), ["device_id"] = Guid.NewGuid().ToString(), ["device_secret"] = "x", ["scope"] = "ingest",
        };
        foreach (var bad in new[] { "a\0b", "", new string('x', 100_000), "\ud800", "%00", "{}" })
        {
            foreach (var field in right.Keys)
            {
                var form = new Dictionary<string, string>(right) { [field] = bad };
                var response = await app.CreateClient(csrfHeader: false).PostAsync("/connect/token", new FormUrlEncodedContent(form), Ct);
                if ((int)response.StatusCode is < 400 or >= 500) wrong.Add($"token {field}={JsonSerializer.Serialize(bad[..Math.Min(bad.Length, 9)])}: {(int)response.StatusCode}");
            }
        }
        var client = (await PersonAsync(Everything)).Client;
        foreach (var e in Endpoints().Where(e => Method(e) == "GET" && e.RoutePattern.Parameters.Count == 0 && e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null))
            foreach (var parameter in e.Metadata.GetMetadata<ControllerActionDescriptor>()!.Parameters.SelectMany(p => p.ParameterType == typeof(DTO.AuditFilter)
                         ? p.ParameterType.GetProperties().Select(x => x.Name) : [p.Name]))
                foreach (var bad in new[] { "a%00b", "%ED%A0%80", "9999-12-31", "0001-01-01", "-1", "99999999999999999999", "a%27--", "" })
                {
                    // The other parameters are right, so this one is what is looked at.
                    var others = string.Concat(new[] { "from=2026-10-01", "to=2026-10-02", "day=2026-10-01" }.Where(o => !o.StartsWith(parameter + "=", StringComparison.OrdinalIgnoreCase)).Select(o => "&" + o));
                    var response = await client.GetAsync($"/{e.RoutePattern.RawText!.Trim('/')}?{parameter}={bad}{others}", Ct);
                    if ((int)response.StatusCode >= 500) wrong.Add($"{Name(e)}?{parameter}={bad}: {(int)response.StatusCode}");
                }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task A_signal_is_one_line_to_the_last_character()
    {
        app.SkipIfUnavailable();
        var me = await PersonAsync(UserRole.Consultant);
        foreach (var signal in new[] { "client:1001\n", "name:Jansen\nclient:1002", "client:", "unknown:1", "client:\t1" })
        {
            var response = await PostAsync(me.Client, "/api/ingest/activities", new { activities = new[] { new { source = "Manual", startedAt = DateTime.UtcNow.AddMinutes(-9), signals = new[] { signal } } } });
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, JsonSerializer.Serialize(signal) + " got in");
        }
    }
}
