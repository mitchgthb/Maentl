using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;

namespace Maentl.Tests.Integration;

/// <summary>Business rules of the week 3 model, against the real API and database.</summary>
public sealed class DomainTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record EntryBody(Guid Id, int ActualMinutes, decimal? ChargedAmount, string Status);
    private sealed record ActivityBody(Guid Id, string? Title);
    private sealed record BatchBody(int Accepted, int Duplicates);
    private sealed record AuditBody(string Action, string EntityType, string EntityId, string? ActorEmail);
    private sealed record ImportRow(int Row, string? ClientNumber, string Status, string[] Messages);
    private sealed record ImportBody(bool DryRun, int Created, int Updated, int Errors, string[] Warnings, ImportRow[] Rows);
    private sealed record ClientBody(Guid Id, string ClientNumber, string Name, string? KvkNumber, string? VatNumber, string[] EmailDomains, ContactBody[] Contacts);
    private sealed record ContactBody(string Name, string? Email);
    private sealed record DossierBody(Guid Id, string Title);

    [Fact]
    public async Task Pickers_search_clients_and_dossiers_word_by_word_within_the_firm()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        async Task<Guid[]> Dossiers(string search) =>
            [.. (await alice.GetFromJsonAsync<DossierBody[]>($"/api/dossiers?search={Uri.EscapeDataString(search)}", Ct))!.Select(d => d.Id)];

        // Client name, client number, service and year, in any order and case.
        Assert.Contains(app.DossierAId, await Dossiers("jansen ib 2025"));
        Assert.Contains(app.DossierAId, await Dossiers("2025 1001"));
        Assert.DoesNotContain(app.DossierAId, await Dossiers("jansen 2024"));
        Assert.Empty(await Dossiers("%"));                                    // typed wildcards are literal
        Assert.DoesNotContain(app.DossierBId, await Dossiers("ib-aangifte")); // never another firm's
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.GetAsync($"/api/dossiers?search={new string('a', 101)}", Ct)).StatusCode);

        var clients = (await alice.GetFromJsonAsync<ClientBody[]>("/api/clients?search=1001%20JANSEN", Ct))!;
        Assert.Equal("1001", Assert.Single(clients).ClientNumber);
        // Marks on letters make no difference, whoever typed them.
        Assert.Equal("1001", Assert.Single((await alice.GetFromJsonAsync<ClientBody[]>("/api/clients?search=" + Uri.EscapeDataString("jÁnsën"), Ct))!).ClientNumber);
        Assert.Contains(app.DossierAId, await Dossiers("jänsen ïb"));
        Assert.Empty((await alice.GetFromJsonAsync<ClientBody[]>("/api/clients?search=_", Ct))!);
    }

    private async Task<EntryBody> CreateEntryAsync(HttpClient client, int minutes, string basis = "Standard")
    {
        var response = await client.PostAsJsonAsync("/api/time-entries",
            new { dossierId = app.DossierAId, workDate = "2026-11-02", actualMinutes = minutes, chargeBasis = basis, isBillable = true }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<EntryBody>(Json, Ct))!;
    }

    [Fact]
    public async Task Charge_is_computed_by_the_server_from_the_catalogue()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);

        // Standard fee: the fixed fee, whatever the actual minutes. The minutes stay the truth.
        var standard = await CreateEntryAsync(alice, minutes: 35);
        Assert.Equal(35, standard.ActualMinutes);
        Assert.Equal(TestApp.FixedFeeA, standard.ChargedAmount);

        // Hourly: actual minutes × rate (125/h): 30 min = 62.50.
        var hourly = await CreateEntryAsync(alice, minutes: 30, basis: "Hourly");
        Assert.Equal(62.50m, hourly.ChargedAmount);
    }

    [Fact]
    public async Task Confirmed_time_is_final_in_the_api_and_in_the_database()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var entry = await CreateEntryAsync(alice, minutes: 45);

        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsync($"/api/time-entries/{entry.Id}/confirm", null, Ct)).StatusCode);

        var edit = await alice.PutAsJsonAsync($"/api/time-entries/{entry.Id}",
            new { dossierId = app.DossierAId, workDate = "2026-11-02", actualMinutes = 90, chargeBasis = "Standard" }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.DeleteAsync($"/api/time-entries/{entry.Id}", Ct)).StatusCode);

        // Even the database owner cannot change the minutes of a confirmed entry.
        await using var conn = new NpgsqlConnection(app.OwnerConnection);
        await conn.OpenAsync(Ct);
        await using var update = new NpgsqlCommand($"""UPDATE "TimeEntries" SET "ActualMinutes" = 90 WHERE "Id" = '{entry.Id}'""", conn);
        var error = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task Managers_approve_other_peoples_confirmed_time_never_their_own()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var bob = await app.SignInAsync(TestApp.BobA);

        var aliceEntry = await CreateEntryAsync(alice, minutes: 20);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/time-entries/{aliceEntry.Id}/approve", null, Ct)).StatusCode); // a draft is not visible to others
        await alice.PostAsync($"/api/time-entries/{aliceEntry.Id}/confirm", null, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PostAsync($"/api/time-entries/{aliceEntry.Id}/approve", null, Ct)).StatusCode); // consultant
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync($"/api/time-entries/{aliceEntry.Id}/approve", null, Ct)).StatusCode);

        var bobEntry = await CreateEntryAsync(bob, minutes: 20);
        await bob.PostAsync($"/api/time-entries/{bobEntry.Id}/confirm", null, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync($"/api/time-entries/{bobEntry.Id}/approve", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Colleagues_cannot_read_or_change_each_others_time_or_activity()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var dave = await SignInDaveWithMfaAsync();

        var entry = await CreateEntryAsync(alice, minutes: 15);
        Assert.Equal(HttpStatusCode.NotFound, (await dave.GetAsync($"/api/time-entries/{entry.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dave.DeleteAsync($"/api/time-entries/{entry.Id}", Ct)).StatusCode);

        var now = DateTime.UtcNow;
        var batch = await alice.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[] { new { source = "Desktop", startedAt = now.AddMinutes(-30), endedAt = now.AddMinutes(-10), app = "Excel", title = "Alice private" } },
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);

        var range = $"from={now.AddHours(-1):O}&to={now.AddHours(1):O}";
        var mine = await alice.GetFromJsonAsync<ActivityBody[]>($"/api/activities?{Uri.EscapeDataString(range).Replace("%3D", "=").Replace("%26", "&")}", Ct);
        var activity = Assert.Single(mine!, a => a.Title == "Alice private");

        var theirs = await dave.GetFromJsonAsync<ActivityBody[]>($"/api/activities?{Uri.EscapeDataString(range).Replace("%3D", "=").Replace("%26", "&")}", Ct);
        Assert.DoesNotContain(theirs!, a => a.Title == "Alice private");
        Assert.Equal(HttpStatusCode.NotFound, (await dave.DeleteAsync($"/api/activities/{activity.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Agent_input_is_validated_and_duplicates_are_dropped()
    {
        app.SkipIfUnavailable();
        var alice = await app.SignInAsync(TestApp.AliceA);
        var now = DateTime.UtcNow;
        var hash = new string('a', 64);

        var future = await alice.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[] { new { source = "Browser", startedAt = now.AddDays(2) } },
        }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);

        var badHash = await alice.PostAsJsonAsync("/api/ingest/activities", new
        {
            activities = new[] { new { source = "Browser", startedAt = now.AddMinutes(-5), contentHash = "<script>" } },
        }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badHash.StatusCode);

        var twice = new { activities = new[] { new { source = "Browser", startedAt = now.AddMinutes(-5), contentHash = hash } } };
        var first = await (await alice.PostAsJsonAsync("/api/ingest/activities", twice, Ct)).Content.ReadFromJsonAsync<BatchBody>(Ct);
        var second = await (await alice.PostAsJsonAsync("/api/ingest/activities", twice, Ct)).Content.ReadFromJsonAsync<BatchBody>(Ct);
        Assert.Equal(new BatchBody(1, 0), first);
        Assert.Equal(new BatchBody(0, 1), second);
    }

    [Fact]
    public async Task Changes_are_audited_append_only_and_per_firm()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        var created = await bob.PostAsJsonAsync("/api/clients", new { clientNumber = "AUD-1", name = "Audit Test BV" }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var client = (await created.Content.ReadFromJsonAsync<ClientBody>(Ct))!;

        await using var conn = new NpgsqlConnection(app.OwnerConnection);
        await conn.OpenAsync(Ct);
        await using (var count = new NpgsqlCommand(
            $"""SELECT count(*) FROM "AuditEvents" WHERE "EntityType" = 'Client' AND "EntityId" = '{client.Id}' AND "Action" = 'Created' AND "ActorEmail" = '{TestApp.BobA}'""", conn))
            Assert.Equal(1L, (long)(await count.ExecuteScalarAsync(Ct))!);

        // Nobody can rewrite history, not even the database owner.
        await using var tamper = new NpgsqlCommand("""UPDATE "AuditEvents" SET "ActorEmail" = 'someone-else'""", conn);
        var error = await Assert.ThrowsAsync<PostgresException>(() => tamper.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);

        // Firm B's admin does not see firm A's audit trail.
        var carol = await app.SignInAsync(TestApp.CarolB);
        var carolAudit = await carol.GetFromJsonAsync<AuditBody[]>("/api/audit?take=500", Ct);
        Assert.DoesNotContain(carolAudit!, a => a.EntityId == client.Id.ToString());
    }

    private sealed record FolderClientBody(Guid Id, string Name, string[] FolderPatterns);

    [Fact]
    public async Task Client_import_keeps_folder_names_whole_and_skips_bad_ones()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        var csv = """
            Klantnummer;Naam;Mappen
            2101;"Folder Test BV";"2101 Folder Test, FT-2101|a/b"
            """;
        csv += string.Concat(Enumerable.Repeat("\n2101;Folder Test BV;2101 Folder Test", 200)) + "\n2101;Folder Test BV;The last one";
        var result = await PostImportAsync(bob, csv, "folders.csv", dryRun: false);
        Assert.Equal(1, result.Created);
        Assert.Contains(result.Rows, r => r.Messages.Any(m => m.Contains("a/b", StringComparison.Ordinal)));

        var client = Assert.Single((await bob.GetFromJsonAsync<FolderClientBody[]>("/api/clients?search=2101", Ct))!);
        Assert.Equal(["2101 Folder Test", "FT-2101", "The last one"], client.FolderPatterns);
    }

    /// <summary>
    /// A workbook keeps a text once and can point at it from every row. Three kilobytes then became
    /// gigabytes of messages about it: the answer must stay in proportion, whatever the file repeats.
    /// </summary>
    [Fact]
    public async Task Client_import_answers_briefly_about_a_long_cell_in_every_row()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        string Row(string number, string folder) => $"""<row><c r="A1" t="s"><v>{number}</v></c><c r="B1" t="s"><v>4</v></c><c r="C1" t="s"><v>{folder}</v></c></row>""";
        string Texts(string text) => $"<si><t>klantnummer</t></si><si><t>naam</t></si><si><t>mappen</t></si><si><t>2201</t></si><si><t>Long BV</t></si><si><t>{text}</t></si>";
        var header = """<row><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>2</v></c></row>""";
        string Rows(string row, int times) => header + string.Concat(Enumerable.Repeat(row, times));

        foreach (var (name, workbook) in new[]
        {
            ("many bad folders in a long cell", InputLimitsTests.Workbook(Texts(string.Concat(Enumerable.Repeat("a,", 16_000))), Rows(Row("3", "5"), 9_000))),
            ("many bad folders in a shorter cell", InputLimitsTests.Workbook(Texts(string.Concat(Enumerable.Repeat("a,", 2_000))), Rows(Row("3", "5"), 9_000))),
            ("a long text as the client number", InputLimitsTests.Workbook(Texts(new string('é', 32_000)), Rows(Row("5", "3"), 9_000))),
        })
        {
            using var form = Form(workbook, "x.xlsx");
            var response = await bob.PostAsync("/api/clients/import?dryRun=true", form, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var length = (await response.Content.ReadAsByteArrayAsync(Ct)).Length;
            Assert.True(length < 8_000_000, $"{name}: {length} bytes");
        }
    }

    [Fact]
    public async Task Client_import_keeps_at_most_fifty_contacts_of_a_client()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        var csv = "klantnummer;naam;email\n" + string.Concat(Enumerable.Range(0, 60).Select(i => $"2202;Many Contacts BV;p{i}@many.nl\n"));
        var result = await PostImportAsync(bob, csv, "contacts.csv", dryRun: true);
        Assert.Equal(1, result.Created);
        Assert.Equal(10, Assert.Single(result.Rows).Messages.Count(m => m.Contains("at most 50 contacts", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Client_import_dry_run_then_commit()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        const string csv = """
            Klantnummer;Naam;KvK;BTW-nummer;Website;Contactpersoon;E-mail;BSN
            2001;"Visser & Zn BV";1234567;nl 8123.45.678.b01;https://www.visser-zn.nl/contact;Jan Visser;jan@visser-zn.nl;
            2001;"Visser & Zn BV";;;;Els Visser;els@gmail.com;
            2002;Smit Advies;87654321;;gmail.com;;;
            ;No number;;;;;;
            """;

        var dry = await PostImportAsync(bob, csv, "clients.csv", dryRun: true);
        Assert.True(dry.DryRun);
        Assert.Equal(2, dry.Created);
        Assert.Equal(1, dry.Errors);
        Assert.Contains(dry.Warnings, w => w.Contains("BSN"));
        Assert.Contains(dry.Rows, r => r.ClientNumber == "2002" && r.Messages.Any(m => m.Contains("public mail provider")));
        Assert.DoesNotContain(await ListClientNumbersAsync(bob), n => n == "2001");

        var commit = await PostImportAsync(bob, csv, "clients.csv", dryRun: false);
        Assert.Equal(2, commit.Created);

        var clients = await bob.GetFromJsonAsync<ClientBody[]>("/api/clients?search=Visser", Ct);
        var visser = Assert.Single(clients!);
        Assert.Equal("01234567", visser.KvkNumber);            // leading zero restored
        Assert.Equal("NL812345678B01", visser.VatNumber);      // normalised
        Assert.Equal(["visser-zn.nl"], visser.EmailDomains);   // from website and contact; gmail.com never
        Assert.Equal(2, visser.Contacts.Length);

        // Importing again updates instead of duplicating.
        var again = await PostImportAsync(bob, csv, "clients.csv", dryRun: false);
        Assert.Equal(0, again.Created);
        Assert.Equal(2, again.Updated);
    }

    [Fact]
    public async Task Client_import_reads_xlsx_and_refuses_consultants()
    {
        app.SkipIfUnavailable();
        var bob = await app.SignInAsync(TestApp.BobA);
        var xlsx = XlsxBuilder.Build([["klantnummer", "naam", "domeinen"], ["3001", "Excel Klant BV", "excelklant.nl"]]);

        var result = await PostImportAsync(bob, xlsx, "clients.xlsx", dryRun: true);
        Assert.Equal(1, result.Created);

        var alice = await app.SignInAsync(TestApp.AliceA);
        using var form = Form(xlsx, "clients.xlsx");
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PostAsync("/api/clients/import?dryRun=true", form, Ct)).StatusCode);
    }

    private async Task<ImportBody> PostImportAsync(HttpClient client, string csv, string name, bool dryRun) =>
        await PostImportAsync(client, Encoding.UTF8.GetBytes(csv.Replace("\n", "\r\n")), name, dryRun);

    private async Task<ImportBody> PostImportAsync(HttpClient client, byte[] content, string name, bool dryRun)
    {
        using var form = Form(content, name);
        var response = await client.PostAsync($"/api/clients/import?dryRun={dryRun}", form, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ImportBody>(Ct))!;
    }

    private static MultipartFormDataContent Form(byte[] content, string name)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return new MultipartFormDataContent { { file, "file", name } };
    }

    private async Task<string[]> ListClientNumbersAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<ClientBody[]>("/api/clients", Ct))!.Select(c => c.ClientNumber).ToArray();

    private async Task<HttpClient> SignInDaveWithMfaAsync()
    {
        // Dave has no MFA yet: enrol through the API like a real user would.
        var client = app.CreateClient();
        await client.PostAsJsonAsync("/bff/login", new { email = TestApp.DaveA, password = TestApp.Password }, Ct);
        var setup = await client.GetFromJsonAsync<JsonElement>("/bff/mfa/setup", Ct);
        if (setup.ValueKind == JsonValueKind.Object && setup.TryGetProperty("sharedKey", out _))
        {
            var enable = await client.PostAsJsonAsync("/bff/mfa/enable", new { code = await app.CurrentTotpAsync(TestApp.DaveA) }, Ct);
            Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
            return client;
        }
        return await app.SignInAsync(TestApp.DaveA);
    }
}

/// <summary>Builds a minimal .xlsx (inline strings) for tests.</summary>
internal static class XlsxBuilder
{
    public static byte[] Build(string[][] rows)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/xml"/></Types>""");
            Write(zip, "xl/workbook.xml", """<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Klanten" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Write(zip, "xl/_rels/workbook.xml.rels", """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""");
            var sheet = new StringBuilder("""<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
            for (var r = 0; r < rows.Length; r++)
            {
                sheet.Append($"<row r=\"{r + 1}\">");
                for (var c = 0; c < rows[r].Length; c++)
                    sheet.Append($"<c r=\"{(char)('A' + c)}{r + 1}\" t=\"inlineStr\"><is><t>{System.Security.SecurityElement.Escape(rows[r][c])}</t></is></c>");
                sheet.Append("</row>");
            }
            sheet.Append("</sheetData></worksheet>");
            Write(zip, "xl/worksheets/sheet1.xml", sheet.ToString());
        }
        return buffer.ToArray();
    }

    public static void Write(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
