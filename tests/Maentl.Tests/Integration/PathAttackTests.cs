using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using BL;
using BL.Import;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Maentl.Tests.Integration;

/// <summary>
/// Round 2 of the vulnerability plan: reading files that are not ours to give, with ".." in a web address, in the
/// parts of an Excel file or in the name of an upload; and reaching the API past its door with an odd address.
/// </summary>
public sealed class PathAttackTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Secret = "TOP-SECRET-7431";

    [Fact]
    public async Task No_address_leaves_the_web_root_or_gets_past_the_door()
    {
        app.SkipIfUnavailable();
        var outside = Directory.CreateTempSubdirectory("midiora-path-").FullName;
        try
        {
            var root = Path.Combine(outside, "wwwroot");
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            Directory.CreateDirectory(Path.Combine(outside, "wwwroot-old"));
            File.WriteAllText(Path.Combine(root, "index.html"), "<!doctype html><title>Midiora</title>");
            File.WriteAllText(Path.Combine(root, "assets", "a.js"), "export {}");
            foreach (var place in new[] { "secret.txt", "appsettings.json", Path.Combine("wwwroot-old", "secret.txt"), Path.Combine("wwwroot", ".env"), Path.Combine("wwwroot", "web.config") })
                File.WriteAllText(Path.Combine(outside, place), Secret);

            await using var server = app.Factory.WithWebHostBuilder(b => b.UseWebRoot(root).UseSetting("AllowedHosts", "localhost").UseUrls("http://127.0.0.1:0"));
            server.UseKestrel(0);
            server.StartServer();
            var port = server.ClientOptions.BaseAddress.Port;

            Assert.Contains("export {}", await GetAsync(port, "/assets/a.js")); // files are served here
            var drive = Path.Combine(outside, "secret.txt").Replace('\\', '/');
            string[] ups = ["../", "..%2f", "%2e%2e/", "%2e%2e%2f", "..%5c", "..\\", "%2e%2e%5c", "..%255c", "%252e%252e%252f", "..;/", "....//", "..%c0%af", "%c0%ae%c0%ae/", ".%00./", "..%00/"];
            var files =
                from up in ups
                from start in new[] { "/", "/assets/", "//", "/assets/a.js/" }
                from times in new[] { 1, 2, 3 }
                from file in new[] { "secret.txt", "appsettings.json", "wwwroot-old/secret.txt" }
                select start + string.Concat(Enumerable.Repeat(up, times)) + file;
            string[] more = ["/" + drive, "/" + drive.Replace(":", "%3a"), "/file:///" + drive, "//localhost/c$/", "/.env", "/web.config", "/assets/a.js::$DATA", "/index.html%00.env", "/%5c%5clocalhost%5cc$"];
            foreach (var path in files.Concat(more))
                Assert.False((await GetAsync(port, path)).Contains(Secret), $"{path} gave the file away.");

            // The API by another spelling: signed out it stays closed, or it is just the empty web page.
            string[] doors = ["/API/clients", "/api//clients", "//api/clients", "/api/./clients", "/bff/../api/clients", "/assets/../api/clients", "/assets/..%2fapi/clients", "/api/clients/", "/api/clients%2f", "/%61pi/clients", "/api/clients;x=1", "/api/clients%00", "/api%2fclients", "/api\\clients", "/connect/../api/clients"];
            foreach (var path in doors)
            {
                var answer = await GetAsync(port, path);
                Assert.True(answer.StartsWith("HTTP/1.1 4") || answer.Contains("<title>Midiora</title>"), $"{path}: {answer[..Math.Min(answer.Length, 200)]}");
            }
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    // Raw: an HTTP client would tidy these addresses up before sending them.
    private static async Task<string> GetAsync(int port, string path)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, Ct);
        await using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.Latin1.GetBytes($"GET {path} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n"), Ct);
        using var reader = new StreamReader(stream, Encoding.Latin1);
        try { return await reader.ReadToEndAsync(Ct); }
        catch (IOException) { return ""; } // hung up
    }

    // ---------- Excel files ----------

    private static byte[] Workbook(string target, params (string Path, string Text)[] parts)
    {
        const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            XlsxBuilder.Write(zip, "xl/workbook.xml",
                $"""<workbook xmlns="{ns}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="A" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            XlsxBuilder.Write(zip, "xl/_rels/workbook.xml.rels",
                $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="x" TargetMode="External" Target="{target}"/></Relationships>""");
            foreach (var (path, text) in parts)
                XlsxBuilder.Write(zip, path, $"""<worksheet xmlns="{ns}"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>{text}</t></is></c></row></sheetData></worksheet>""");
        }
        return buffer.ToArray();
    }

    [Fact]
    public void A_workbook_that_points_outside_itself_is_read_from_the_inside_only()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, $"<worksheet><sheetData><row r=\"1\"><c r=\"A1\"><v>{Secret}</v></c></row></sheetData></worksheet>");
            var up = string.Concat(Enumerable.Repeat("../", 12));
            var path = file.Replace('\\', '/');
            foreach (var target in new[]
                     {
                         path, "/" + path, "file:///" + path, up + path[(path.IndexOf('/') + 1)..], "worksheets/" + up + path[(path.IndexOf('/') + 1)..], "/xl/worksheets/../../" + path,
                         "http://127.0.0.1:1/sheet1.xml", @"\\127.0.0.1\share\sheet1.xml", "worksheets/..\\..\\secret.xml", "../secret.xml", "/secret.xml",
                     })
            {
                var table = TableReader.ReadXlsx(new MemoryStream(Workbook(target, ("xl/worksheets/sheet1.xml", "inside"), ("secret.xml", Secret), ("../secret.xml", Secret))));
                Assert.Equal("inside", Assert.Single(table.Headers));
                // Without a sheet of its own there is nothing to read.
                Assert.Throws<DomainException>(() => TableReader.ReadXlsx(new MemoryStream(Workbook(target, ("secret.xml", Secret), ("../../evil.xml", Secret)))));
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task The_name_of_an_upload_is_only_a_name()
    {
        app.SkipIfUnavailable();
        var client = await app.SignInAsync(TestApp.PaulaA);
        var here = Directory.GetFileSystemEntries(AppContext.BaseDirectory).Length;
        var sent = 0;
        foreach (var name in new[] { "../../../evil.csv", @"..\..\evil.csv", @"C:\Windows\win.csv", "/etc/passwd.csv", "file:///etc/passwd.csv", "a\0.csv", "con.csv", "evil.csv::$DATA", "=cmd.csv", new string('a', 5000) + ".csv" })
            foreach (var url in new[] { "/api/clients/import?dryRun=true", "/api/my-accuracy/notes" })
            {
                var part = new ByteArrayContent("klantnummer;naam\r\n1001;Jansen BV\r\n"u8.ToArray());
                part.Headers.TryAddWithoutValidation("Content-Disposition", $"form-data; name=\"file\"; filename=\"{name}\"");
                part.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
                HttpStatusCode status;
                try { status = (await client.PostAsync(url, new MultipartFormDataContent { part }, Ct)).StatusCode; }
                catch (HttpRequestException) { continue; } // the client itself refuses to send it
                sent++;
                Assert.True(status is HttpStatusCode.OK or HttpStatusCode.BadRequest, $"{url} {name[..Math.Min(name.Length, 40)]}: {(int)status}");
            }
        Assert.True(sent >= 14, $"Only {sent} uploads were sent.");
        Assert.Equal(here, Directory.GetFileSystemEntries(AppContext.BaseDirectory).Length);
    }
}
