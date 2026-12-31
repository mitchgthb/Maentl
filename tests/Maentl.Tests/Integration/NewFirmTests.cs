using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BL.Firms;
using DTO;
using Maentl.Commands;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>
/// Making a new firm, attacked in the same way as the rest (docs, vulnerability plan): strange input, the
/// same thing twice at once, someone else's account, other firms' data, and doing it over the internet.
/// </summary>
public sealed partial class NewFirmTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Password = "a-first-password-of-my-own";
    private const string WebApp = "https://app.midiora.test";

    [GeneratedRegex(@"(https?://\S+)/invitation#([0-9a-f-]{36})\.([A-Za-z0-9%_-]{20,4000})", RegexOptions.None, RegexTimeout.Milliseconds)]
    private static partial Regex Link();

    private static string Unique(string text) => $"{text}{Guid.NewGuid().ToString("N")[..10]}";

    private async Task<(int Code, string Text)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var code = await FirmCommands.RunAsync(args, app.Factory.Services, WebApp, output);
        return (code, output.ToString());
    }

    private Task<(int Code, string Text)> NewFirmAsync(string name, string mail, params string[] more) =>
        RunAsync(["new-firm", "--name", name, "--admin-email", mail, "--admin-name", "First Admin", .. more]);

    [Fact]
    public async Task Migrate_works_only_as_the_owner_and_outside_development_only_over_an_encrypted_connection()
    {
        app.SkipIfUnavailable();
        static IConfiguration With(string? connection) => new ConfigurationBuilder()
            .AddInMemoryCollection([new("ConnectionStrings:MigrationConnection", connection)]).Build();
        var output = new StringWriter();

        Assert.Equal(1, await MigrateCommand.RunAsync(With(null), local: false, output));
        Assert.Contains("Nothing was changed", output.ToString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => MigrateCommand.RunAsync(With(app.OwnerConnection), local: false, output));
        Assert.Equal(0, await MigrateCommand.RunAsync(With(app.OwnerConnection), local: true, output));
        Assert.Contains("up to date (0 changes made)", output.ToString());
        Assert.False(MigrateCommand.Is(["migrate", "--force"])); // then it is explained instead (FirmCommands)
    }

    private static (Guid User, string Token) Invitation(string text)
    {
        var link = Link().Match(text);
        Assert.True(link.Success, text);
        return (Guid.Parse(link.Groups[2].Value), Uri.UnescapeDataString(link.Groups[3].Value));
    }

    private static async Task<HttpStatusCode> AcceptAsync(HttpClient client, (Guid User, string Token) invitation) =>
        (await client.PostAsJsonAsync("/bff/invitation", new { userId = invitation.User, token = invitation.Token, password = Password }, Ct)).StatusCode;

    /// <summary>Uses the invitation and sets up the second factor, as the new admin does in the web app.</summary>
    private async Task<HttpClient> ArriveAsync(string mail, (Guid User, string Token) invitation)
    {
        var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await AcceptAsync(client, invitation));
        // The password alone opens nothing.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/users", Ct)).StatusCode);
        (await client.GetAsync("/bff/mfa/setup", Ct)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/bff/mfa/enable", new { code = await app.TotpAtAsync(mail, TimeSpan.Zero) }, Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private Task<long> CountAsync(string table, string where = "true") => app.ScalarAsync<long>($"SELECT count(*) FROM \"{table}\" WHERE {where}");

    [Fact]
    public async Task A_new_firm_starts_empty_and_stays_apart_from_the_others()
    {
        app.SkipIfUnavailable();
        var (name, mail) = (Unique("Kantoor Jansen & Zn. "), Unique("eva") + "@new.test");
        var (code, text) = await NewFirmAsync(name, mail);
        Assert.Equal(0, code);
        Assert.Contains(WebApp + "/invitation#", text);
        var admin = await ArriveAsync(mail, Invitation(text));

        // Its own settings and one person; an admin only, so no work.
        var settings = await admin.GetFromJsonAsync<JsonElement>("/api/firm/settings", Ct);
        Assert.Equal(name, settings.GetProperty("firmName").GetString());
        var people = await admin.GetFromJsonAsync<JsonElement>("/api/users", Ct);
        Assert.Equal(mail, Assert.Single(people.EnumerateArray()).GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/time-entries", Ct)).StatusCode);
        Assert.Equal("[]", await admin.GetStringAsync("/api/clients", Ct));
        Assert.Equal("[]", await admin.GetStringAsync("/api/dossiers", Ct));

        // The other firms' people and clients do not exist for it, and it does not exist for them.
        foreach (var other in new[] { TestApp.AliceA, TestApp.CarolB })
            foreach (var action in new[] { "deactivate", "reset-mfa", "invitation" })
                Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/users/{await app.UserIdAsync(other)}/{action}", null, Ct)).StatusCode);
        foreach (var client in new[] { app.ClientAId, app.ClientBId })
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/clients/{client}", Ct)).StatusCode);
        foreach (var other in new[] { TestApp.AdamA, TestApp.CarolB })
        {
            var signedIn = await app.SignInAsync(other);
            Assert.DoesNotContain(mail, await signedIn.GetStringAsync("/api/users", Ct));
            Assert.DoesNotContain(mail, await signedIn.GetStringAsync("/api/audit?take=500", Ct));
        }

        // The firm sees who made it. The key of the invitation is not in the log.
        var log = await admin.GetStringAsync("/api/audit?take=500", Ct);
        Assert.Contains(NewFirmService.Actor, log);
        Assert.Contains("\"Tenant\"", log);
        Assert.DoesNotContain(Invitation(text).Token, log);
        Assert.True((await admin.GetFromJsonAsync<JsonElement>("/api/audit/verification", Ct)).GetProperty("valid").GetBoolean());
    }

    [Fact]
    public async Task The_first_admin_builds_the_firm_and_cannot_make_themselves_a_partner()
    {
        app.SkipIfUnavailable();
        var mail = Unique("admin") + "@new.test";
        var admin = await ArriveAsync(mail, Invitation((await NewFirmAsync(Unique("Firm "), mail)).Text));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.PostAsJsonAsync("/api/users", new { email = mail, displayName = "Me", roles = new[] { "Admin", "Partner" } }, Ct)).StatusCode);
        (await admin.PostAsJsonAsync("/api/users", new { email = Unique("p") + "@new.test", displayName = "Partner", roles = new[] { "Partner" } }, Ct)).EnsureSuccessStatusCode();

        // A firm of one person: said when it is made.
        mail = Unique("solo") + "@new.test";
        var solo = await ArriveAsync(mail, Invitation((await NewFirmAsync(Unique("Firm "), mail, "--partner")).Text));
        var me = await solo.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.Equal(["Admin", "Partner"], me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).Order());
        Assert.Equal("[]", await solo.GetStringAsync("/api/clients", Ct));
    }

    [Fact]
    public async Task The_invitation_works_once_and_only_the_newest()
    {
        app.SkipIfUnavailable();
        var mail = Unique("once") + "@new.test";
        var first = Invitation((await NewFirmAsync(Unique("Firm "), mail)).Text);
        var second = Invitation((await RunAsync("invite-again", "--admin-email", mail)).Text);
        Assert.Equal(first.User, second.User);
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), first));
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), (await app.UserIdAsync(TestApp.AliceA), second.Token)));

        // Several people with the same link at the same moment: one gets in.
        var clients = Enumerable.Range(0, 6).Select(_ => app.CreateClient()).ToArray();
        var answers = await Task.WhenAll(clients.Select(c => Task.Run(() => AcceptAsync(c, second), Ct)));
        Assert.Single(answers, HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.BadRequest, await AcceptAsync(app.CreateClient(), second));
    }

    [Fact]
    public async Task Inviting_again_is_no_way_into_a_firm_in_use()
    {
        app.SkipIfUnavailable();
        var mail = Unique("used") + "@new.test";
        var admin = await ArriveAsync(mail, Invitation((await NewFirmAsync(Unique("Firm "), mail)).Text));
        // A second admin who never signed in: from now on that is up to the firm.
        var second = Unique("second") + "@new.test";
        (await admin.PostAsJsonAsync("/api/users", new { email = second, displayName = "Second", roles = new[] { "Admin" } }, Ct)).EnsureSuccessStatusCode();
        // Not an admin, in a firm where nobody has a password: the first admin only.
        var waiting = Unique("wait") + "@new.test";
        var id = Invitation((await NewFirmAsync(Unique("Firm "), waiting)).Text).User;
        await app.ScalarAsync<int>($"UPDATE \"AspNetUsers\" SET \"Roles\" = ARRAY[0] WHERE \"Id\" = '{id}' RETURNING 1");

        var texts = new List<string>();
        foreach (var target in new[] { mail, second, waiting, TestApp.AdamA, TestApp.CarolB, TestApp.AliceA, "nobody@new.test" })
        {
            var stamp = await StampAsync(target);
            var (code, text) = await RunAsync("invite-again", "--admin-email", target);
            Assert.Equal(1, code);
            Assert.DoesNotContain("invitation#", text);
            Assert.Equal(stamp, await StampAsync(target)); // and nobody was signed out by it
            texts.Add(text);
        }
        Assert.Single(texts.Distinct()); // does not tell who has an account
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users", Ct)).StatusCode);

        // A firm that was switched off is not opened with it either.
        var off = Unique("off") + "@new.test";
        var user = Invitation((await NewFirmAsync(Unique("Firm "), off)).Text).User;
        await app.ScalarAsync<int>($"UPDATE \"Tenants\" SET \"IsActive\" = false WHERE \"Id\" = (SELECT \"TenantId\" FROM \"AspNetUsers\" WHERE \"Id\" = '{user}') RETURNING 1");
        Assert.Equal(1, (await RunAsync("invite-again", "--admin-email", off)).Code);
    }

    private Task<string> StampAsync(string mail) =>
        app.ScalarAsync<string>($"SELECT coalesce((SELECT \"SecurityStamp\" FROM \"AspNetUsers\" WHERE \"Email\" = '{mail}'), '')");

    [Theory]
    [InlineData("the same firm"), InlineData("the same address")]
    public async Task The_same_twice_at_the_same_moment_makes_one(string how)
    {
        app.SkipIfUnavailable();
        var (name, mail) = (Unique("Twice "), Unique("twice") + "@new.test");
        var firms = await CountAsync("Tenants");
        var runs = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => how == "the same firm"
            ? NewFirmAsync(i % 2 == 0 ? name : name.ToUpperInvariant(), $"{i}{mail}")
            : NewFirmAsync($"{name} {i}", i % 2 == 0 ? mail : mail.ToUpperInvariant()), Ct)));
        Assert.Single(runs, r => r.Code == 0);
        Assert.All(runs.Where(r => r.Code != 0), r => Assert.Contains("Nothing was changed", r.Text));
        Assert.Equal(firms + 1, await CountAsync("Tenants"));
        Assert.Equal(1, await CountAsync("AspNetUsers", $"lower(\"Email\") LIKE '%{mail}'"));
    }

    [Fact]
    public async Task An_account_of_another_firm_is_not_taken_over()
    {
        app.SkipIfUnavailable();
        var firms = await CountAsync("Tenants");
        foreach (var mail in new[] { TestApp.AliceA, "ALICE@A.TEST", TestApp.CarolB })
        {
            var (code, text) = await NewFirmAsync(Unique("Grab "), mail);
            Assert.Equal(1, code);
            Assert.DoesNotContain("invitation#", text);
        }
        Assert.Equal(firms, await CountAsync("Tenants"));
        Assert.Equal(TestApp.FirmA, await app.ScalarAsync<Guid>($"SELECT \"TenantId\" FROM \"AspNetUsers\" WHERE \"Email\" = '{TestApp.AliceA}'"));
        Assert.Equal(HttpStatusCode.OK, (await (await app.SignInAsync(TestApp.AliceA)).GetAsync("/api/clients", Ct)).StatusCode);
    }

    [Fact]
    public async Task Strange_input_is_refused_and_changes_nothing()
    {
        app.SkipIfUnavailable();
        const string mail = "strange@new.test";
        var (firms, users) = (await CountAsync("Tenants"), await CountAsync("AspNetUsers"));
        var names = new[] { "", "   ", "two\nlines", "bell\a", "null\0", "\u001b[2Jscreen", "Jansen\u202Egro.live", "zero\u200Bwidth", new string('x', 201) };
        var mails = new[] { "", "no-at", "a@b", "a@b.test\n", "a@b.test\nbcc: c@d.test", "a b@c.test", "<a@b.test>", "a@b.test' OR 1=1 --", "é@b.test", new string('a', 300) + "@b.test" };
        foreach (var name in names)
        {
            await RefusedAsync(1, "new-firm", "--name", name, "--admin-email", mail, "--admin-name", "Name");
            if (name.Length < 200) await RefusedAsync(1, "new-firm", "--name", Unique("F "), "--admin-email", mail, "--admin-name", name);
        }
        await RefusedAsync(1, "new-firm", "--name", Unique("F "), "--admin-email", mail, "--admin-name", new string('x', 101));
        foreach (var bad in mails)
        {
            await RefusedAsync(1, "new-firm", "--name", Unique("F "), "--admin-email", bad, "--admin-name", "Name");
            await RefusedAsync(1, "invite-again", "--admin-email", bad);
        }

        // Not understood: the explanation, not a guess.
        await RefusedAsync(2, "new-firm");
        await RefusedAsync(2, "newfirm", "--name", "x", "--admin-email", mail, "--admin-name", "Name");
        await RefusedAsync(2, "new-firm", "--name", "x", "--admin-email", mail);
        await RefusedAsync(2, "new-firm", "--name", "x", "--name", "y", "--admin-email", mail, "--admin-name", "Name");
        await RefusedAsync(2, "new-firm", "--name", "x", "--admin-email", mail, "--admin-name", "Name", "--roles", "Partner");
        await RefusedAsync(2, "new-firm", "--name", "x", "--admin-email", mail, "--admin-name", "--partner");
        await RefusedAsync(2, "invite-again", "--admin-email", mail, "--partner");
        Assert.Equal((firms, users), (await CountAsync("Tenants"), await CountAsync("AspNetUsers")));

        // Text that is code or SQL is a name like any other, and stays one.
        var odd = Unique("<img src=x onerror=hit()> '; DROP TABLE \"Clients\"; -- ");
        Assert.Equal(0, (await NewFirmAsync(odd, Unique("odd") + "@new.test")).Code);
        Assert.Equal(1, await CountAsync("Tenants", $"\"Name\" = '{odd.Replace("'", "''")}'"));

        async Task RefusedAsync(int expected, params string[] args)
        {
            var (code, text) = await RunAsync(args);
            Assert.True(code == expected, $"{string.Join(' ', args)}: {code} {text}");
            Assert.DoesNotContain(text, c => char.IsControl(c) && c is not ('\r' or '\n')); // nothing typed comes back to the screen
            Assert.DoesNotContain("invitation#", text);
        }
    }

    [Fact]
    public async Task Nobody_makes_a_firm_over_the_internet()
    {
        app.SkipIfUnavailable();
        using var scope = app.Factory.Services.CreateScope();
        Assert.Null(scope.ServiceProvider.GetService<NewFirmService>());
        var doors = app.Factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).ToList();
        Assert.True(doors.Count > 50);
        Assert.DoesNotContain(doors, d => d.Metadata.OfType<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()
            .Any(a => a.Parameters.Any(p => p.ParameterType == typeof(NewFirmRequest) || p.ParameterType == typeof(InviteAgainRequest))));

        // An admin who says which firm a new person belongs to, still adds them to their own.
        var firms = await CountAsync("Tenants");
        var admin = await app.SignInAsync(TestApp.AdamA);
        var mail = Unique("else") + "@a.test";
        (await admin.PostAsJsonAsync("/api/users", new
        {
            email = mail, displayName = "Someone", roles = new[] { "Admin" }, tenantId = TestApp.FirmB, tenant = new { name = "Mine" }, firmName = "Mine",
        }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(TestApp.FirmA, await app.ScalarAsync<Guid>($"SELECT \"TenantId\" FROM \"AspNetUsers\" WHERE \"Email\" = '{mail}'"));
        Assert.Equal(firms, await CountAsync("Tenants"));
    }

    [Theory]
    [InlineData("new-firm", true), InlineData("newfirm", true), InlineData("help", true)]
    [InlineData("--urls=http://localhost:1", false), InlineData("/urls=x", false), InlineData("urls=x", false), InlineData("--environment", false)]
    public void Only_a_first_word_is_a_command(string first, bool command)
    {
        Assert.Equal(command, FirmCommands.IsCommand([first, "x"]));
        Assert.False(FirmCommands.IsCommand([]));
    }

    [Fact]
    public async Task The_real_program_makes_the_firm_and_stops()
    {
        app.SkipIfUnavailable();
        var mail = Unique("real") + "@new.test";
        var (code, output, errors) = await ProgramAsync("new-firm", "--name", Unique("Real "), "--admin-email", mail, "--admin-name", "Réal Admin");
        Assert.True(code == 0, output + errors);
        Assert.Contains(WebApp + "/invitation#", output);
        Assert.DoesNotContain("Executed DbCommand", output); // the operator sees the link, not the log
        await ArriveAsync(mail, Invitation(output)); // the web server, another process, accepts it

        (code, output, _) = await ProgramAsync("newfirm");
        Assert.Equal(2, code);
        Assert.Contains("Midiora commands", output);
    }

    private async Task<(int Code, string Output, string Errors)> ProgramAsync(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppContext.BaseDirectory };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        foreach (var (key, value) in new Dictionary<string, string>
                 {
                     ["ASPNETCORE_ENVIRONMENT"] = "Testing", ["ConnectionStrings__DefaultConnection"] = app.AppConnection, ["Passkeys__Origins__0"] = WebApp,
                     ["DataProtection__Certificate__Path"] = app.KeyCertificate.Path, ["DataProtection__Certificate__Password"] = app.KeyCertificate.Password,
                 }) start.Environment[key] = value;
        using var process = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            var (output, errors) = (process.StandardOutput.ReadToEndAsync(limit.Token), process.StandardError.ReadToEndAsync(limit.Token));
            await process.WaitForExitAsync(limit.Token);
            return (process.ExitCode, await output, await errors);
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
    }
}
