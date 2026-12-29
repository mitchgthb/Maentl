using System.Net;
using System.Net.Http.Json;

namespace Maentl.Tests.Integration;

/// <summary>
/// "Security at the door": the API refuses values that do not have the expected shape, whatever
/// the web app lets through. Every case here is a request a browser could not normally send.
/// </summary>
public sealed class InputValidationTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Built from code points so this file itself holds no invisible or control characters.
    private static readonly string Nul = ((char)0).ToString(), Newline = ((char)10).ToString();
    private static readonly string RightToLeft = ((char)0x202E).ToString(), ZeroWidth = ((char)0x200B).ToString();

    private async Task<HttpStatusCode> PostAsync(HttpClient client, string url, object body) =>
        (await client.PostAsJsonAsync(url, body, Ct)).StatusCode;

    [Fact]
    public async Task Clients_with_hidden_characters_or_wrong_shapes_are_refused()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        Task<HttpStatusCode> Client(object body) => PostAsync(bob, "/api/clients", body);

        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V-1", name = "Jansen" + RightToLeft + "txt.exe" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V-2", name = "Jan" + ZeroWidth + "sen" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V-3", name = "Two" + Newline + "lines" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V 4", name = "Space in number" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V-5", name = "Short KvK", kvkNumber = "1234567" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V-6", name = "Bad VAT", vatNumber = "NL12345678B01" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V-7", name = "Folder", folderPatterns = new[] { "a/b" } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new { clientNumber = "V-8", name = "Folder", folderPatterns = new[] { "ab" } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Client(new
        {
            clientNumber = "V-9", name = "Contact", contacts = new[] { new { name = "Piet", email = "piet@localhost" } },
        }));

        // The right shapes still go through, accents and all.
        Assert.Equal(HttpStatusCode.Created, await Client(new
        {
            clientNumber = "V-10", name = "Brouwerij Ölmühle & Zn. B.V.", kvkNumber = "12345670", vatNumber = "NL123456789B01",
            folderPatterns = new[] { "V-10 Ölmühle" }, contacts = new[] { new { name = "Anne-Marie 't Hart", email = "a.hart@olmuhle.nl" } },
        }));
    }

    [Fact]
    public async Task Money_years_dates_and_notes_must_have_their_shape()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        var paula = await app.SignInAsync(TestApp.PaulaA); // rates are the partners' business

        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(paula, "/api/service-types",
            new { name = "Fraction", standardMinutes = 60, chargeBasis = "Hourly", hourlyRate = 12.345m }));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(paula, "/api/service-types",
            new { name = "Numeric enum", standardMinutes = 60, chargeBasis = 1, hourlyRate = 100m })); // "Hourly", never 1

        object Dossier(int year, string? deadline = null, string? notes = null) => new
        {
            clientId = app.ClientAId, serviceTypeId = app.ServiceTypeAId, taxYear = year, deadline, chargeBasis = "Standard", status = "InProgress", notes,
        };
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(bob, "/api/dossiers", Dossier(1999)));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(bob, "/api/dossiers", Dossier(2030, deadline: "2200-01-01")));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(bob, "/api/dossiers", Dossier(2030, notes: "a" + Nul)));

        object Entry(string date, string? description = null) => new
        {
            dossierId = app.DossierAId, workDate = date, actualMinutes = 30, chargeBasis = "Hourly", isBillable = true, description,
        };
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(bob, "/api/time-entries", Entry("1999-12-31")));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(bob, "/api/time-entries", Entry("2026-11-02", "paid" + RightToLeft + "dnuf")));
        // Notes and descriptions may have several lines.
        Assert.Equal(HttpStatusCode.Created, await PostAsync(bob, "/api/time-entries", Entry("2026-11-02", "Call with client" + Newline + "follow-up")));
    }

    [Fact]
    public async Task Lists_take_only_sane_filters()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        async Task<HttpStatusCode> Get(string url) => (await bob.GetAsync(url, Ct)).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await Get("/api/dossiers?taxYear=99"));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/api/dossiers?search=" + Uri.EscapeDataString("a" + Nul)));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/api/clients?search=" + Uri.EscapeDataString("x" + RightToLeft)));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/api/time-entries?from=2026-12-01&to=2026-11-01"));  // backwards
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/api/time-entries?from=2020-01-01&to=2026-01-01"));  // years at once
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/api/time-entries/firm?from=1900-01-01&to=1900-02-01"));
        Assert.Equal(HttpStatusCode.OK, await Get("/api/time-entries?from=2026-11-01&to=2026-11-30"));
    }

    [Fact]
    public async Task Oversized_sign_in_input_is_refused_like_any_failed_sign_in()
    {
        app.SkipIfUnavailable();
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync("/bff/login", new { email = TestApp.BobA, password = new string('x', 100_000) }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode); // the password hasher never saw it
    }
}
