using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BL.Firms;
using BL.Suggestions;
using DTO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>
/// A whole working day of a new firm, in a real browser with the real web app: the admin sets up the firm, a partner
/// the services, an assistant the clients, an employee works and books, the team lead approves and returns, the
/// partner exports, and the admin lets someone go. All on one computer, one after the other, so that signing out
/// has to leave nothing behind for the next person.
/// </summary>
[Collection(Alone.Name)]
public sealed class WorkingDayTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Password = "four quiet words outside";
    private const string Eva = "eva@day.test", Paula = "paula@day.test", Bob = "bob@day.test", Sam = "sam@day.test", Alice = "alice@day.test";

    private static readonly DateOnly Yesterday = FirmClock.Today.AddDays(-1);
    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd");

    [Fact]
    public async Task A_working_day_from_the_first_invitation_to_the_export()
    {
        app.SkipIfUnavailable();
        Assert.SkipUnless(File.Exists(Path.Combine(BrowserAttackTests.WebApp, "index.html")), "The web app is not built: npm run build in Maentl.SPA.");
        Assert.SkipUnless(Chrome.Installed is not null, "Chrome or Edge is not installed.");
        await using var server = app.Factory.WithWebHostBuilder(b => b.UseWebRoot(BrowserAttackTests.WebApp).UseSetting("AllowedHosts", "app.midiora.test").UseUrls("https://127.0.0.1:0")
            .UseSetting("Kestrel:Certificates:Default:Path", app.KeyCertificate.Path).UseSetting("Kestrel:Certificates:Default:Password", app.KeyCertificate.Password));
        server.UseKestrel(0);
        server.StartServer();
        await using var browser = await Chrome.StartAsync();
        await browser.SendAsync("Page.addScriptToEvaluateOnNewDocument", new() { ["source"] = BrowserAttackTests.Watcher + "\n" + Screen.Recorder });
        // An ordinary laptop, in the Netherlands.
        await browser.SendAsync("Emulation.setDeviceMetricsOverride", new() { ["width"] = 1366, ["height"] = 768, ["deviceScaleFactor"] = 1, ["mobile"] = false });
        await browser.SendAsync("Emulation.setTimezoneOverride", new() { ["timezoneId"] = "Europe/Amsterdam" });
        var downloads = Directory.CreateTempSubdirectory("midiora-day-").FullName;
        await browser.SendAsync("Browser.setDownloadBehavior", new() { ["behavior"] = "allow", ["downloadPath"] = downloads });
        var screen = new Screen(browser, $"https://app.midiora.test:{server.ClientOptions.BaseAddress.Port}");
        try
        {
            var links = await AdminSetsUpAsync(screen);
            await PartnerSetsPricesAsync(screen, links[Paula]);
            await AssistantAddsClientsAsync(screen, links[Sam], downloads);
            await EmployeeWorksAsync(screen, links[Alice]);
            await LeadApprovesAsync(screen, links[Bob]);
            await EmployeeCorrectsAsync(screen);
            await LeadApprovesTheCorrectionAsync(screen);
            await PartnerClosesTheMonthAsync(screen, downloads);
            await AdminEndsTheDayAsync(screen);
        }
        finally { Directory.Delete(downloads, recursive: true); }
        Assert.True(screen.Wrong.Count == 0, string.Join("\n", screen.Wrong.Distinct()));
    }

    // ---------- Coming and going ----------

    /// <summary>The first time: the link, a password, the authenticator app, the recovery codes.</summary>
    private async Task ArriveAsync(Screen screen, string who, string mail, string link)
    {
        await screen.StartAsync(who);
        await screen.GoAsync(new Uri(link).PathAndQuery + new Uri(link).Fragment);
        await screen.SeeAsync("Welcome to Midiora");
        Assert.Equal("", (await screen.Browser.RunAsync("location.hash")).ToString()); // the key is gone from the address bar
        await screen.TypeAsync("Password", Password);
        await screen.TypeAsync("Same password again", Password + "x");
        await screen.ClickAsync("Continue");
        await screen.SeeAsync("The two passwords are not the same.");
        await screen.TypeAsync("Same password again", Password);
        await screen.ClickAsync("Continue");
        await screen.SeeAsync("Set up two-step sign-in", "Can't scan?");
        await screen.PictureAsync("two-step");
        await screen.TypeAsync("123456", await app.TotpAtAsync(mail, TimeSpan.Zero));
        await screen.ClickAsync("Turn on two-step sign-in");
        await screen.SeeAsync("Save your recovery codes");
        await screen.ClickAsync("I have saved them");
        await screen.SeeAsync("Sign out");
        await NoTroubleAsync(screen, "401 GET /bff/user"); // nobody is signed in when the link opens
    }

    private async Task SignInAsync(Screen screen, string who, string mail)
    {
        await screen.StartAsync(who);
        await screen.GoAsync("/");
        await screen.SeeAsync("Sign in to Midiora");
        await screen.TypeAsync("Email", mail);
        await screen.TypeAsync("Password", Password);
        await screen.ClickAsync("Continue");
        await screen.SeeAsync("6-digit code");
        await screen.TypeAsync("Authentication code", await app.CurrentTotpAsync(mail));
        await screen.ClickAsync("Verify");
        await screen.SeeAsync("Sign out");
        await NoTroubleAsync(screen, "401 GET /bff/user");
    }

    private static async Task SignOutAsync(Screen screen)
    {
        await NoTroubleAsync(screen);
        await screen.ClickAsync("Sign out");
        await screen.SeeAsync("Sign in to Midiora");
        // Back in the browser shows nothing of the person who left.
        await screen.GoAsync("/time");
        await screen.SeeAsync("Sign in to Midiora");
    }

    /// <summary>Requests that failed behind the screen, except the ones that belong there.</summary>
    private static async Task NoTroubleAsync(Screen screen, params string[] expected)
    {
        var lines = (await screen.TakeTroubleAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !expected.Contains(l)).ToList();
        if (lines.Count > 0) screen.Wrong.Add($"{await screen.PathAsync()}: {string.Join("; ", lines)}");
    }

    private static async Task MenuIsAsync(Screen screen, params string[] items)
    {
        var menu = (await screen.Browser.RunAsync("[...document.querySelectorAll('nav[aria-label=Main] a')].map((a) => a.childNodes[1].textContent).join(', ')")).ToString();
        Assert.Equal(string.Join(", ", items), menu);
    }

    /// <summary>Pages of someone else's job, by their address.</summary>
    private static async Task ClosedAsync(Screen screen, params string[] paths)
    {
        foreach (var path in paths)
        {
            await screen.GoAsync(path);
            await screen.SeeAsync("No access");
        }
        await NoTroubleAsync(screen);
    }

    // ---------- The day ----------

    private async Task<Dictionary<string, string>> AdminSetsUpAsync(Screen screen)
    {
        InvitationResponse invitation;
        using (var scope = app.Factory.Services.CreateScope())
            invitation = await ActivatorUtilities.CreateInstance<NewFirmService>(scope.ServiceProvider)
                .CreateAsync(new NewFirmRequest { FirmName = "Kantoor Dagwerk", AdminEmail = Eva, AdminName = "Eva de Wit", AdminIsPartner = false });
        await ArriveAsync(screen, "Admin", Eva, $"https://app.midiora.test/invitation#{invitation.UserId}.{Uri.EscapeDataString(invitation.Token)}");
        await screen.PictureAsync("first page");
        await MenuIsAsync(screen, "Set up your firm", "Firm settings");

        await screen.ClickAsync("Set up your firm");
        await screen.SeeAsync("Invite a partner", "Add services and rates");
        await screen.PictureAsync("set-up");
        await screen.ClickAsync("Invite people", near: "Invite a partner");

        var links = new Dictionary<string, string>();
        foreach (var (mail, name, role) in new[] { (Paula, "Paula Smit", "Partner"), (Bob, "Bob Visser", "Team lead"), (Sam, "Sam Mulder", "Assistant"), (Alice, "Alice Bakker", "Employee") })
        {
            await screen.ClickAsync("Invite a person");
            await screen.TypeAsync("Name", name);
            await screen.TypeAsync("Work e-mail", mail);
            if (role != "Employee")
            {
                await screen.ClickAsync("Employee:");
                await screen.ClickAsync(role + ":");
            }
            await screen.ClickAsync("Invite", near: "Work e-mail");
            await screen.SeeAsync("Invitation for " + name);
            links[mail] = (await screen.Browser.RunAsync("document.body.innerText.match(/https:\\S+\\/invitation#\\S+/)[0]")).ToString();
            if (role == "Partner") await screen.PictureAsync("invitation");
            await screen.ClickAsync("Done");
        }
        // The same address again says so.
        await screen.ClickAsync("Invite a person");
        await screen.TypeAsync("Name", "Twice");
        await screen.TypeAsync("Work e-mail", Alice.ToUpperInvariant());
        await screen.ClickAsync("Invite", near: "Work e-mail");
        await screen.SeeAsync("This person is already in the list.");
        await screen.ClickAsync("Cancel");
        await screen.PictureAsync("people");

        await screen.ClickAsync("Teams");
        await screen.ClickAsync("New team");
        await screen.TypeAsync("Name", "Tax");
        foreach (var name in new[] { "Bob Visser", "Alice Bakker", "Sam Mulder" }) await screen.PickAsync("Add a person", name[..5], name);
        await screen.SeeAsync("Without a lead, only a partner can approve");
        await screen.ClickAsync("Leads this team", near: "Bob Visser");
        await screen.PictureAsync("team");
        await screen.ClickAsync("Save");
        await screen.SeeAsync("Tax", "Bob Visser");

        await screen.ClickAsync("General");
        await screen.TypeAsync("Programs, one per line", "spotify\nkeepass");
        await screen.ClickAsync("Save programs");
        await screen.ClickAsync("Read the first pages of open documents");
        Assert.Equal("False", (await screen.Browser.RunAsync("window.__find('input[type=checkbox]', 'Read the first pages of open documents', null).checked")).ToString());
        await screen.PictureAsync("general");
        await screen.GoAsync("/settings/general");
        Assert.Equal("keepass\nspotify", string.Join("\n", (await screen.Browser.RunAsync("[...document.querySelectorAll('textarea')].map((t) => t.value).find((v) => v.includes('spotify')) ?? 'gone'")).ToString().Split('\n').Order()));

        foreach (var tab in new[] { "Devices", "Services and rates", "Microsoft 365", "Audit log", "People" }) { await screen.ClickAsync(tab); await screen.PictureAsync("tab " + tab); }
        await ClosedAsync(screen, "/inbox", "/time", "/approvals", "/reports/export");
        await SignOutAsync(screen);
        return links;
    }

    private async Task PartnerSetsPricesAsync(Screen screen, string link)
    {
        await ArriveAsync(screen, "Partner", Paula, link);
        await MenuIsAsync(screen, "Set up your firm", "Inbox", "My time", "Clients", "Dossiers", "Approvals", "Reports", "Firm settings");
        await screen.SeeAsync("Your first day");
        await screen.PictureAsync("first inbox");
        await screen.ClickAsync("Set up your firm");
        await screen.ClickAsync("Add services");

        await screen.ClickAsync("New service");
        await screen.TypeAsync("Name", "Belastingadvies");
        await screen.SetAsync("Charge basis", "Hourly");
        await screen.TypeAsync("Standard minutes", "60");
        await screen.TypeAsync("Hourly rate (€)", "120.00");
        await screen.PictureAsync("new service");
        await screen.ClickAsync("Save");
        await screen.SeeAsync("Belastingadvies");
        await screen.ClickAsync("New service");
        await screen.TypeAsync("Name", "IB-aangifte");
        await screen.SetAsync("Charge basis", "Standard");
        await screen.TypeAsync("Standard minutes", "90");
        await screen.TypeAsync("Hourly rate (€)", "120.00");
        await screen.TypeAsync("Standard fee (€)", "275.00");
        await screen.ClickAsync("Charge the standard fee once per dossier");
        await screen.ClickAsync("Save");
        await screen.SeeAsync("IB-aangifte");
        await screen.ClickAsync("New service");
        await screen.TypeAsync("Name", "Opleiding");
        await screen.ClickAsync("Internal category");
        await screen.TypeAsync("Standard minutes", "60");
        await screen.ClickAsync("Save");
        await screen.SeeAsync("Opleiding", "3 steps to do"); // the number in the menu follows
        await screen.PictureAsync("services");
        await ClosedAsync(screen, "/settings/people", "/settings/general", "/settings/audit");
        await SignOutAsync(screen);
    }

    private async Task AssistantAddsClientsAsync(Screen screen, string link, string folder)
    {
        await ArriveAsync(screen, "Assistant", Sam, link);
        await MenuIsAsync(screen, "Inbox", "My time", "Clients", "Dossiers");
        await screen.ClickAsync("Clients");
        await screen.ClickAsync("New client");
        await screen.TypeAsync("Client number", "1001");
        await screen.TypeAsync("Name", "Jansen Bouw BV");
        await screen.TypeAsync("KvK number", "123");
        await screen.ClickAsync("Save");
        await screen.PictureAsync("wrong KvK number");
        Assert.True((await screen.Browser.RunAsync("!!document.querySelector('form .text-destructive')")).GetBoolean(), "A KvK number of 3 digits gave no message.");
        await screen.TypeAsync("KvK number", "12345678");
        await screen.TypeAsync("Mail domains", "jansenbouw.nl");
        await screen.ClickAsync("Save");
        await screen.SeeAsync("Jansen Bouw BV", "jansenbouw.nl");

        var file = Path.Combine(folder, "klanten.csv");
        await File.WriteAllTextAsync(file, "klantnummer;naam\r\n1002;Café Zoë\r\n1003;De Vries Holding BV\r\n", Ct);
        await screen.ClickAsync("Import");
        await screen.Browser.ChooseFileAsync("input[type=file]", file);
        await screen.ClickAsync("Check file");
        await screen.SeeAsync("nothing saved yet");
        await screen.PictureAsync("import checked");
        await screen.ClickAsync("Import 2");
        await screen.SeeAsync("Imported:", "Café Zoë");
        await screen.TypeAsync("Search clients", "cafe zoe");
        await screen.SettleAsync();
        await screen.SeeAsync("Café Zoë", "1002 ");
        await screen.PictureAsync("search without accents");

        await screen.ClickAsync("Dossiers");
        foreach (var (search, client, service) in new[] { ("jansen", "Jansen Bouw BV", "Belastingadvies"), ("1003", "De Vries Holding BV", "IB-aangifte") })
        {
            await screen.ClickAsync("New dossier");
            await screen.PickAsync("Client", search, "");
            await screen.SetAsync("Service", service);
            await screen.TypeAsync("Tax year", "2025");
            await screen.ClickAsync("Save");
            await screen.SeeAsync(client);
        }
        await screen.SetAsync("Status of", "In progress", near: "Jansen Bouw BV");
        await screen.PictureAsync("dossiers");
        await screen.ClickAsync("Services and rates");
        await screen.PictureAsync("services, read only");
        await screen.NotSeeAsync("New service");
        await ClosedAsync(screen, "/approvals", "/reports/export", "/reports/team-week", "/settings/people");
        await SignOutAsync(screen);
    }

    private async Task EmployeeWorksAsync(Screen screen, string link)
    {
        await ArriveAsync(screen, "Employee", Alice, link);
        await MenuIsAsync(screen, "Inbox", "My time", "Clients", "Dossiers");

        // Her computer: the code on the screen goes into the tray app, which sends what she did yesterday.
        await screen.ClickAsync("Connect your computer");
        await screen.ClickAsync("Pair a device");
        await screen.SeeAsync("Pairing code");
        await screen.PictureAsync("pairing code");
        var code = (await screen.Browser.RunAsync("document.querySelector('main code').textContent")).ToString();
        await CaptureAsync(code);
        await screen.GoAsync("/account/devices");
        await screen.SeeAsync("Laptop Alice");
        await screen.PictureAsync("devices");

        await screen.ClickAsync("Inbox");
        await screen.ClickAsync("Previous day");
        await screen.SeeAsync("4 to review", "Jansen Bouw BV", "De Vries Holding BV", "no client found");
        await screen.PictureAsync("inbox");
        await screen.ClickAsync("What you worked on", near: "09:00");
        await screen.SeeAsync("Advies Jansen Bouw BV.docx");
        await screen.ClickAsync("Not work", near: "15:00");
        await screen.SeeAsync("3 to review");
        // Half of the long block was for something else.
        await screen.ClickAsync("Split", near: "09:00");
        await screen.TypeAsync("Minutes to split off", "20");
        await screen.ClickAsync("Split", near: "into a separate suggestion");
        await screen.SeeAsync("4 to review");
        await screen.PictureAsync("split");
        // Together the parts are the block again, also in the field that is booked.
        Assert.Equal("40, 20", (await screen.Browser.RunAsync("[...document.querySelectorAll('[aria-label=Minutes]')].slice(0, 2).map((e) => e.value).join(', ')")).ToString());
        await screen.PickAsync("Book on", "oplei", "Opleiding", near: "Split off by you");
        await screen.ClickAsync("Confirm", near: "Split off by you");
        await screen.SeeAsync("3 to review");
        await screen.ClickAsync("Confirm", near: "Advies Jansen Bouw BV.docx");
        await screen.SeeAsync("2 to review");
        await screen.ClickAsync("Save as draft", near: "11:00");
        await screen.SeeAsync("1 to review", "booked");
        await screen.PictureAsync("inbox done");

        await screen.ClickAsync("My time");
        await screen.SetAsync("From", Iso(Yesterday));
        await screen.SeeAsync("Draft", "Confirmed", "€ 80,00");
        await screen.PictureAsync("my time");
        await screen.ClickAsync("Edit");
        await screen.TypeAsync("Description", "Aangifte ingevuld");
        await screen.ClickAsync("Save changes");
        await screen.SeeAsync("Aangifte ingevuld");
        await screen.ClickAsync("Confirm", near: "Aangifte ingevuld");
        await screen.NotSeeAsync("Draft Aangifte");

        // By hand: wrong first, then right, then thrown away.
        await screen.ClickAsync("Log time");
        await screen.TypeAsync("Hours", "0");
        await screen.TypeAsync("Minutes", "0");
        await screen.ClickAsync("Save draft");
        await screen.PictureAsync("log time, wrong");
        await screen.PickAsync("Work for", "jansen", "");
        await screen.TypeAsync("Minutes", "15");
        await screen.TypeAsync("Description", "Telefoontje");
        await screen.ClickAsync("Save draft");
        await screen.SeeAsync("Telefoontje");
        await screen.ClickAsync("Delete", near: "Telefoontje");
        await screen.NotSeeAsync("Telefoontje");

        await screen.ClickAsync("Alice Bakker");
        await screen.SeeAsync("Bob Visser");
        await screen.PictureAsync("profile");
        await screen.ClickAsync("My data and privacy");
        await screen.PictureAsync("my data");
        await screen.ClickAsync("Previous day");
        await screen.ClickAsync("Delete", near: "15:00");
        await screen.NotSeeAsync("Webshop");
        await screen.SeeAsync("What your inbox learned", "Remembered now:");
        await screen.ClickAsync("Clear what it learned");
        await screen.SeeAsync("Nothing is remembered right now.");
        await screen.PictureAsync("inbox learned");
        await screen.ClickAsync("Until I resume");
        await screen.SeeAsync("Recording is paused", "Recording paused");
        await screen.ClickAsync("Resume");
        await screen.NotSeeAsync("Recording paused");
        await screen.ClickAsync("My accuracy");
        await screen.PictureAsync("accuracy");
        await ClosedAsync(screen, "/approvals", "/reports", "/settings");
        await SignOutAsync(screen);
    }

    /// <summary>What the tray app does with the code: becomes a device and sends yesterday's work with its own key.</summary>
    private async Task CaptureAsync(string code)
    {
        async Task<JsonElement> Json(HttpResponseMessage answer)
        {
            Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync(Ct));
            return await answer.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }
        var device = await Json(await app.CreateClient().PostAsJsonAsync("/api/devices/enrol", new { code, name = "Laptop Alice", kind = "Desktop", platform = "Windows 11" }, Ct));
        var token = await Json(await app.CreateClient(csrfHeader: false).PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:midiora:params:oauth:grant-type:device_credential", ["client_id"] = "maentl-desktop",
            ["tenant_id"] = device.GetProperty("tenantId").ToString(), ["device_id"] = device.GetProperty("deviceId").ToString(), ["device_secret"] = device.GetProperty("deviceSecret").ToString(),
        }), Ct));
        var tray = app.CreateClient(csrfHeader: false);
        tray.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
        var midnight = FirmClock.Day(Yesterday).From;
        object Block(double hour, int minutes, string program, string title, params string[] signals) =>
            new { source = "Desktop", startedAt = midnight.AddHours(hour), endedAt = midnight.AddHours(hour).AddMinutes(minutes), app = program, title, signals };
        await Json(await tray.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[]
            {
                Block(9, 60, "WINWORD", "Advies Jansen Bouw BV.docx", "client:1001"),
                Block(11, 45, "EXCEL", "IB 2025 De Vries.xlsx", "client:1003"),
                Block(13, 30, "OUTLOOK", "Postvak IN"),
                Block(15, 20, "chrome", "Webshop"),
            },
        }, Ct));
    }

    private async Task LeadApprovesAsync(Screen screen, string link)
    {
        await ArriveAsync(screen, "Team lead", Bob, link);
        await MenuIsAsync(screen, "Inbox", "My time", "Clients", "Dossiers", "Approvals", "Reports");
        await screen.SeeAsync("3 waiting for approval");
        await screen.ClickAsync("Approvals");
        await screen.SeeAsync("Alice Bakker", "Aangifte ingevuld");
        await screen.NotSeeAsync("Webshop", "Postvak IN"); // what was captured stays hers
        await screen.PictureAsync("approvals");
        await screen.ClickAsync("Select Alice Bakker", near: "Aangifte ingevuld");
        await screen.ClickAsync("Return with note");
        await screen.TypeAsync("What should be different?", "Graag het jaar erbij zetten.");
        await screen.PictureAsync("return");
        await screen.ClickAsync("Return", near: "Nobody changes someone else");
        await screen.NotSeeAsync("Aangifte ingevuld");
        await screen.ClickAsync("Select everything on the screen that you may approve");
        await screen.SeeAsync("2 of 2 selected");
        await screen.ClickAsync("Approve selected");
        await screen.SeeAsync("Nothing to approve in this period.");

        // His own hours, which he may not approve himself.
        await screen.ClickAsync("My time");
        await screen.ClickAsync("Log time");
        await screen.PickAsync("Work for", "jansen", "");
        await screen.SetAsync("Date", Iso(Yesterday));
        await screen.TypeAsync("Hours", "1");
        await screen.TypeAsync("Minutes", "0");
        await screen.TypeAsync("Description", "Overleg met klant");
        await screen.ClickAsync("Save draft");
        await screen.SetAsync("From", Iso(Yesterday));
        await screen.ClickAsync("Confirm", near: "Overleg met klant");
        await screen.SeeAsync("Confirmed");
        await screen.ClickAsync("Approvals");
        await screen.NotSeeAsync("Overleg met klant");

        await screen.ClickAsync("Reports");
        if (FirmClock.Today.DayOfWeek == DayOfWeek.Monday) await screen.ClickAsync("Previous week");
        await screen.SeeAsync("Alice Bakker", "Sam Mulder");
        await screen.PictureAsync("team week");
        await ClosedAsync(screen, "/reports/export", "/reports/firm-overview", "/settings/people");
        await SignOutAsync(screen);
    }

    private async Task EmployeeCorrectsAsync(Screen screen)
    {
        await SignInAsync(screen, "Employee", Alice);
        await screen.SeeAsync("1 returned");
        await screen.ClickAsync("My time");
        await screen.SeeAsync("1 entry was returned to you", "Graag het jaar erbij zetten.", "Bob Visser");
        await screen.PictureAsync("returned");
        await screen.ClickAsync("Edit", near: "Aangifte ingevuld");
        await screen.SeeAsync("Bob Visser asks: Graag het jaar erbij zetten.");
        await screen.TypeAsync("Description", "Aangifte 2025 ingevuld");
        await screen.ClickAsync("Save changes");
        await screen.ClickAsync("Confirm", near: "Aangifte 2025 ingevuld");
        await screen.NotSeeAsync("was returned to you", "1 returned");
        await SignOutAsync(screen);
    }

    private async Task LeadApprovesTheCorrectionAsync(Screen screen)
    {
        await SignInAsync(screen, "Team lead", Bob);
        await screen.SeeAsync("1 waiting for approval");
        await screen.ClickAsync("Approvals");
        await screen.ClickAsync("Select Alice Bakker", near: "Aangifte 2025 ingevuld");
        await screen.ClickAsync("Approve selected");
        await screen.SeeAsync("Nothing to approve in this period.");
        await screen.NotSeeAsync("waiting for approval 1");
        await SignOutAsync(screen);
    }

    private async Task PartnerClosesTheMonthAsync(Screen screen, string downloads)
    {
        await SignInAsync(screen, "Partner", Paula);
        await screen.ClickAsync("Approvals");
        await screen.ClickAsync("Select Bob Visser", near: "Overleg met klant");
        await screen.ClickAsync("Approve selected");
        await screen.SeeAsync("Nothing to approve in this period.");

        await screen.ClickAsync("Reports");
        await screen.SetAsync("From", Iso(Yesterday));
        await screen.SetAsync("To", Iso(FirmClock.Today));
        // 40 minutes and 1 hour at € 120, one return at € 275; 20 minutes of training.
        await screen.SeeAsync("Tax", "€ 475,00");
        await screen.PictureAsync("firm overview");
        await screen.ClickAsync("Pilot report");
        await screen.PictureAsync("pilot report");

        await screen.ClickAsync("Export");
        await screen.SetAsync("From", Iso(Yesterday));
        await screen.SetAsync("To", Iso(FirmClock.Today));
        await screen.ClickAsync("Export", near: "Also what was exported before");
        await screen.SeeAsync("Paula Smit");
        await screen.PictureAsync("export");
        var name = Path.Combine(downloads, $"midiora-time-{Iso(Yesterday)}-{Iso(FirmClock.Today)}.csv");
        for (var i = 0; i < 50 && !File.Exists(name); i++) await Task.Delay(100, Ct);
        var rows = (await File.ReadAllTextAsync(name, Ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(rows.Length == 5, "The file has these lines:\n" + string.Join("\n", rows));
        Assert.Contains(rows, r => r.Contains("Aangifte 2025 ingevuld") && r.Contains("275"));
        Assert.Contains(rows, r => r.Contains("Overleg met klant") && r.Contains("120"));

        // A higher price from tomorrow leaves today's alone.
        await screen.GoAsync("/services");
        await screen.ClickAsync("Edit", near: "Belastingadvies");
        await screen.SetAsync("New price from", Iso(FirmClock.Today.AddDays(1)));
        await screen.TypeAsync("Hourly rate (€)", "130.00", near: "New price from");
        await screen.ClickAsync("Set price");
        await screen.SeeAsync("€ 130,00", "€ 120,00");
        await screen.PictureAsync("prices");
        await SignOutAsync(screen);
    }

    private async Task AdminEndsTheDayAsync(Screen screen)
    {
        await SignInAsync(screen, "Admin", Eva);
        await MenuIsAsync(screen, "Firm settings"); // the set-up is done
        app.Clock.Ahead = TimeSpan.FromMinutes(6); // the check at sign-in is no longer fresh
        try
        {
            await screen.ClickAsync("Deactivate", near: "Alice Bakker");
            await screen.SeeAsync("Confirm it is you");
            await screen.PictureAsync("confirm it is you");
            await screen.TypeAsync("Code from your authenticator app", await app.CurrentTotpAsync(Eva));
            await screen.ClickAsync("Confirm");
            await screen.ClickAsync("Audit log");
            await screen.SeeAsync("Eva", "Paula");
            await screen.PictureAsync("audit log");
            await NoTroubleAsync(screen, "403 POST " + $"/api/users/{await app.UserIdAsync(Alice)}/deactivate");
            await SignOutAsync(screen);
        }
        finally { app.Clock.Ahead = TimeSpan.Zero; }

        await screen.StartAsync("Employee");
        await screen.TypeAsync("Email", Alice);
        await screen.TypeAsync("Password", Password);
        await screen.ClickAsync("Continue");
        await screen.NotSeeAsync("6-digit code");
        await screen.SeeAsync("Sign in to Midiora");
        await screen.PictureAsync("no longer welcome");
    }
}
