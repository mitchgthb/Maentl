using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BL.Suggestions;
using Enums;
using Maentl.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>The pilot's "This is wrong" button. Goes when the button goes (README).</summary>
[Collection(Alone.Name)]
public sealed class WrongSuggestionTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Yesterday = FirmClock.Today.AddDays(-1);

    private WebApplicationFactory<Program> SwitchedOn(string file) => app.Factory.WithWebHostBuilder(b => b
        .UseSetting("Features:WrongSuggestion", "true").UseSetting("Features:WrongSuggestionFile", file));

    private async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> server, string mail)
    {
        var client = server.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        (await client.PostAsJsonAsync("/bff/login", new { email = mail, password = TestApp.Password }, Ct)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/bff/login/mfa", new { code = await app.CurrentTotpAsync(mail) }, Ct)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Two hours apart, so that every block becomes a suggestion of its own.</summary>
    private static async Task<List<string>> WorkAsync(HttpClient who, params string[] sources)
    {
        var (from, _) = FirmClock.Day(Yesterday);
        var activities = sources.Select((source, i) => new
        {
            source, startedAt = from.AddHours(6 + 2 * i), endedAt = from.AddHours(7 + 2 * i), app = "EXCEL.EXE", title = $"Secret title {i} 1001 Jansen", signals = new[] { "client:1001" },
        });
        (await who.PostAsJsonAsync("/api/ingest/activities", new { activities }, Ct)).EnsureSuccessStatusCode();
        (await who.PostAsync($"/api/suggestions/build?day={Yesterday:yyyy-MM-dd}", null, Ct)).EnsureSuccessStatusCode();
        var list = await who.GetFromJsonAsync<JsonElement>($"/api/suggestions?day={Yesterday:yyyy-MM-dd}&status=Open", Ct);
        return [.. list.EnumerateArray().Select(s => s.GetProperty("id").GetString()!)];
    }

    private static async Task<HttpStatusCode> SendAsync(HttpClient who, string id, string body) =>
        (await who.PostAsync("/api/wrong-suggestions/" + id, new StringContent(body, Encoding.UTF8, "application/json"), Ct)).StatusCode;

    private static async Task<string[]> FeaturesAsync(HttpClient who) =>
        [.. (await who.GetFromJsonAsync<JsonElement>("/bff/user", Ct)).GetProperty("features").EnumerateArray().Select(f => f.GetString()!)];

    [Fact]
    public async Task Off_unless_switched_on_and_then_there_is_nothing_to_reach()
    {
        app.SkipIfUnavailable();
        Assert.DoesNotContain(app.Factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>(),
            e => e.RoutePattern.RawText!.Contains("wrong", StringComparison.OrdinalIgnoreCase));
        var alice = await app.SignInAsync(TestApp.AliceA);
        Assert.Empty(await FeaturesAsync(alice));
        // The same answer as for an address that never existed.
        async Task<HttpStatusCode> At(string path, HttpMethod how) => (await alice.SendAsync(new(how, path) { Content = how == HttpMethod.Post ? JsonContent.Create(new { reason = "NotWork" }) : null }, Ct)).StatusCode;
        foreach (var how in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            var answer = await At($"/api/wrong-suggestions/{Guid.NewGuid()}", how);
            Assert.Equal(await At($"/api/never-existed/{Guid.NewGuid()}", how), answer);
            Assert.True(answer is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Only_a_reason_and_the_source_are_kept_and_only_for_your_own_suggestion()
    {
        app.SkipIfUnavailable();
        var folder = Directory.CreateTempSubdirectory("midiora-wrong-").FullName;
        try
        {
            var file = Path.Combine(folder, "counts.json");
            await using var server = SwitchedOn(file);
            var alice = await SignInAsync(server, TestApp.AliceA);
            Assert.Equal([WrongSuggestions.Feature], await FeaturesAsync(alice));
            var ids = await WorkAsync(alice, "Desktop", "Browser");
            Assert.Equal(2, ids.Count);

            // What it says before sending. Then sent, by a hasty hand, and in another tab with another reason.
            Assert.Equal("{\"source\":\"Desktop\"}", await alice.GetStringAsync("/api/wrong-suggestions/" + ids[0], Ct));
            var hasty = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SendAsync(alice, ids[0], "{\"reason\":\"WrongClient\"}")));
            Assert.All(hasty, s => Assert.Equal(HttpStatusCode.NoContent, s));
            Assert.Equal(HttpStatusCode.NoContent, await SendAsync(alice, ids[0], "{\"reason\":\"NotWork\"}"));
            Assert.Equal(HttpStatusCode.NoContent, await SendAsync(alice, ids[1], "{\"reason\":\"WrongTime\"}"));

            // Refused: no or another reason, a number, free text, and anything extra (the source is not theirs to choose).
            foreach (var body in new[] { "{}", "{\"reason\":null}", "{\"reason\":\"Jansen is wrong\"}", "{\"reason\":1}", "{\"reason\":\"1\"}", "{\"reason\":\"WrongTime, NotWork\"}", "{\"reason\":\"NotWork\",\"source\":\"Mail\"}", "", "[]" })
                Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(alice, ids[1], body));

            // Refused: a colleague, their lead, an admin without work, someone who is not signed in, and another website.
            foreach (var mail in new[] { TestApp.SamA, TestApp.BobA, TestApp.CarolB })
            {
                var other = await SignInAsync(server, mail);
                Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/wrong-suggestions/" + ids[1], Ct)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, await SendAsync(other, ids[1], "{\"reason\":\"NotWork\"}"));
            }
            Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(await SignInAsync(server, TestApp.AdamA), ids[1], "{\"reason\":\"NotWork\"}"));
            var half = server.CreateClient(new() { BaseAddress = new Uri("https://localhost") }); // password only
            half.DefaultRequestHeaders.Add("X-CSRF", "1");
            (await half.PostAsJsonAsync("/bff/login", new { email = TestApp.DaveA, password = TestApp.Password }, Ct)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(half, ids[1], "{\"reason\":\"NotWork\"}"));
            var nobody = server.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
            Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync("/api/wrong-suggestions/" + ids[1], Ct)).StatusCode);
            alice.DefaultRequestHeaders.Remove("X-CSRF");
            Assert.False(((int)await SendAsync(alice, ids[1], "{\"reason\":\"NotWork\"}")) is >= 200 and < 300);

            // All of it, to the letter: no name, firm, client, title, id or time. And the suggestion is still there.
            Assert.Equal("{\"WrongClient / Desktop\":1,\"WrongTime / Browser\":1}", string.Concat((await File.ReadAllTextAsync(file, Ct)).Split('\n', '\r')).Replace("  ", "").Replace("\": ", "\":"));
            Assert.Equal([file], Directory.GetFiles(folder));
            Assert.Equal(2, await app.ScalarAsync<long>("SELECT count(*) FROM \"Suggestions\" WHERE \"Status\" = 0"));
            Assert.Equal(0, await app.ScalarAsync<long>("SELECT count(*) FROM \"AuditEvents\" WHERE \"EntityType\" ILIKE '%wrong%'"));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task One_person_cannot_fill_it_and_a_strange_file_is_left_alone()
    {
        var folder = Directory.CreateTempSubdirectory("midiora-wrong-").FullName;
        try
        {
            var file = Path.Combine(folder, "counts.json");
            var counts = new WrongSuggestionCounts(file, TimeProvider.System);
            Task<bool> Add(Guid who) => counts.AddAsync(who, Guid.NewGuid(), WrongReason.NotWork, ReportSource.Mail, Ct);
            var busy = Guid.NewGuid();
            for (var i = 0; i < WrongSuggestions.PerPersonPerDay; i++) Assert.True(await Add(busy));
            Assert.False(await Add(busy));
            Assert.True(await Add(Guid.NewGuid()));
            // A restart goes on where it was.
            Assert.True(await new WrongSuggestionCounts(file, TimeProvider.System).AddAsync(busy, Guid.NewGuid(), WrongReason.NotWork, ReportSource.Mail, Ct));
            Assert.Contains($": {WrongSuggestions.PerPersonPerDay + 2}", await File.ReadAllTextAsync(file, Ct));

            await File.WriteAllTextAsync(file, new string(' ', 70_000), Ct);
            await Assert.ThrowsAsync<InvalidDataException>(() => Add(busy = Guid.NewGuid()));
            Assert.Equal(70_000, new FileInfo(file).Length);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_button_is_on_the_screen_only_when_it_is_switched_on(bool on)
    {
        app.SkipIfUnavailable();
        Assert.SkipUnless(File.Exists(Path.Combine(BrowserAttackTests.WebApp, "index.html")), "The web app is not built: npm run build in Maentl.SPA.");
        Assert.SkipUnless(Chrome.Installed is not null, "Chrome or Edge is not installed.");
        var folder = Directory.CreateTempSubdirectory("midiora-wrong-").FullName;
        try
        {
            var file = Path.Combine(folder, "counts.json");
            await using var server = SwitchedOn(file).WithWebHostBuilder(b => b.UseSetting("Features:WrongSuggestion", on ? "true" : "false")
                .UseWebRoot(BrowserAttackTests.WebApp).UseSetting("AllowedHosts", "app.midiora.test;localhost").UseUrls("https://127.0.0.1:0")
                .UseSetting("Kestrel:Certificates:Default:Path", app.KeyCertificate.Path).UseSetting("Kestrel:Certificates:Default:Password", app.KeyCertificate.Password));
            server.UseKestrel(0);
            server.StartServer();
            await WorkAsync(await app.SignInAsync(TestApp.BobA), "Desktop");

            await using var browser = await Chrome.StartAsync();
            await browser.SendAsync("Page.addScriptToEvaluateOnNewDocument", new() { ["source"] = BrowserAttackTests.Watcher + "\n" + Screen.Recorder });
            await browser.SendAsync("Emulation.setDeviceMetricsOverride", new() { ["width"] = 1366, ["height"] = 768, ["deviceScaleFactor"] = 1, ["mobile"] = false });
            var screen = new Screen(browser, $"https://app.midiora.test:{server.ClientOptions.BaseAddress.Port}");
            await screen.StartAsync("Bob");
            await screen.GoAsync("/");
            await screen.TypeAsync("Email", TestApp.BobA);
            await screen.TypeAsync("Password", TestApp.Password);
            await screen.ClickAsync("Continue");
            await screen.SeeAsync("6-digit code");
            await screen.TypeAsync("Authentication code", await app.CurrentTotpAsync(TestApp.BobA));
            await screen.ClickAsync("Verify");
            await screen.SeeAsync("Sign out");
            await screen.GoAsync("/inbox");
            await screen.ClickAsync("Previous day");
            await screen.SeeAsync("Not work");
            if (!on)
            {
                await screen.NotSeeAsync("This is wrong");
                return;
            }
            await screen.ClickAsync("This is wrong");
            await screen.SeeAsync("What is wrong with this suggestion?", "Reason: pick one above", "Where it came from: Programs on your computer");
            await screen.ClickAsync("Right client, wrong dossier");
            await screen.SeeAsync("Reason: Right client, wrong dossier");
            await screen.PictureAsync("this is wrong");
            await screen.ClickAsync("Send");
            await screen.SeeAsync("Sent, thank you", "Not work");
            Assert.Contains("WrongDossier / Desktop", await File.ReadAllTextAsync(file, Ct));
            Assert.True(screen.Wrong.Count == 0, string.Join("\n", screen.Wrong));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
