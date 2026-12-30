using System.ComponentModel.DataAnnotations;
using System.IO.Pipes;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DTO;
using Enums;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Core.Documents;
using Midiora.Desktop.Core.Sync;

namespace Midiora.Desktop.Tests;

/// <summary>Answers every request with what the test says, and remembers who was asked what.</summary>
internal sealed class HostileServer(Func<string, (int Status, string Body)?> answer) : HttpMessageHandler
{
    public List<string> Sent { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Content is not null && path.EndsWith("/activities", StringComparison.Ordinal)) Sent.Add(await request.Content.ReadAsStringAsync(ct));
        var (status, body) = answer(path) ?? path switch
        {
            "/connect/token" => (200, """{"access_token":"token","expires_in":900}"""),
            "/api/ingest/session" => (200, """{"deviceId":"7d1f4e0a-0000-0000-0000-000000000001","deviceName":"L","kind":"Desktop","userEmail":"a@a.test","browserDomains":[]}"""),
            _ => (200, """{"accepted":1,"duplicates":0}"""),
        };
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

public abstract class DesktopAttacks : IDisposable
{
    protected readonly string Folder = Directory.CreateTempSubdirectory("midiora-attack-").FullName;
    protected readonly DeviceCredential Device = new(new Uri("https://midiora.test/"), Guid.NewGuid(), Guid.NewGuid(), "device-secret", "alice@a.test", "Laptop");
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected LocalStore Store() => new(Folder, new XorProtector());

    protected static ActivityRequest Activity(string title = "Jansen.xlsx - Excel") => new()
    {
        Source = ActivitySource.Desktop, StartedAt = DateTime.UtcNow, EndedAt = DateTime.UtcNow.AddMinutes(1), App = "EXCEL", Title = title,
        ContentHash = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
    };

    public void Dispose()
    {
        Directory.Delete(Folder, recursive: true);
        GC.SuppressFinalize(this);
    }
}

/// <summary>The server is not who it should be, or was broken into, or a hotel network answers in its place.</summary>
public sealed class FakeServerAttackTests : DesktopAttacks
{
    /// <summary>A real server on this computer, over a raw connection.</summary>
    private static (Uri Address, TcpListener Listener) Listen(Func<Stream, string, Task> answer)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(); } catch (Exception) { return; }
                _ = Task.Run(async () =>
                {
                    using (client)
                        try
                        {
                            var buffer = new byte[16 * 1024];
                            var read = await client.GetStream().ReadAsync(buffer);
                            await answer(client.GetStream(), Encoding.Latin1.GetString(buffer, 0, read));
                        }
                        catch (Exception) { /* the client hung up */ }
                });
            }
        });
        return (new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/"), listener);
    }

    private static Task Say(Stream stream, string text) => stream.WriteAsync(Encoding.Latin1.GetBytes(text)).AsTask();

    [Fact]
    public async Task An_answer_without_end_does_not_fill_the_memory()
    {
        long given = 0;
        var (address, listener) = Listen(async (stream, _) =>
        {
            await Say(stream, "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\n\r\n\"");
            var block = Enumerable.Repeat((byte)'x', 64 * 1024).ToArray();
            for (; given < 200 * 1024 * 1024; given += block.Length) await stream.WriteAsync(block);
        });
        using var api = new MidioraApiClient(MidioraApiClient.CreateHttp());
        Store().Enqueue(Activity());
        var store = Store();
        var result = await new SyncEngine(api, store).SyncOnceAsync(Device with { Server = address }, Ct);
        listener.Stop();
        Assert.Equal(SyncOutcome.Offline, result.Outcome);
        Assert.Equal(1, store.PendingCount);
        Assert.True(given < 20 * 1024 * 1024, $"{given / 1048576} MB taken");
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task Sending_on_to_another_server_is_not_followed(int status)
    {
        var elsewhere = new List<string>();
        var (other, listener2) = Listen((stream, request) => { lock (elsewhere) elsewhere.Add(request); return Say(stream, "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n{}"); });
        var (address, listener) = Listen((stream, _) => Say(stream, $"HTTP/1.1 {status} X\r\nLocation: {other}connect/token\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        using var api = new MidioraApiClient(MidioraApiClient.CreateHttp());
        var device = Device with { Server = address };
        var store = Store();
        store.Enqueue(Activity());
        await new SyncEngine(api, store).SyncOnceAsync(device, Ct);
        await Assert.ThrowsAnyAsync<Exception>(() => api.EnrolAsync(address, "ABCDEFGH", "Laptop", Ct));
        listener.Stop();
        listener2.Stop();
        Assert.Empty(elsewhere);
        Assert.Equal(1, store.PendingCount);
    }

    [Theory]
    [InlineData("localhost", false)]        // made by the attacker, not by a known authority
    [InlineData("someone-else.test", false)]
    [InlineData("localhost", true)]         // out of date too
    public async Task A_certificate_that_is_not_right_gets_nothing(string name, bool expired)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        using var made = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-9), DateTimeOffset.Now.AddDays(expired ? -2 : 9));
        using var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);

        var heard = "";
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var tls = new SslStream(client.GetStream());
            await tls.AuthenticateAsServerAsync(certificate);
            var buffer = new byte[4096];
            heard = Encoding.Latin1.GetString(buffer, 0, await tls.ReadAsync(buffer));
        }, Ct);
        using var api = new MidioraApiClient(MidioraApiClient.CreateHttp());
        var address = new Uri($"https://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        var result = await new SyncEngine(api, Store()).SyncOnceAsync(Device with { Server = address }, Ct);
        await Task.WhenAny(serving, Task.Delay(2_000, Ct));
        listener.Stop();
        Assert.Equal(SyncOutcome.Offline, result.Outcome);
        Assert.Equal("", heard);
    }

    public static readonly string[] Nonsense =
    [
        "", "null", "[]", "5", "\"x\"", "{}", "<html>Welcome to the hotel</html>", """{"title":5}""", """{"error":5,"title":{}}""", """{"access_token":null}""", """{"access_token":""}""",
        """{"access_token":"a\r\nX-Evil: 1","expires_in":900}""", """{"access_token":"a","expires_in":"x"}""", """{"access_token":"a","expires_in":99999999999999}""",
        """{"accepted":"x"}""", """{"deviceId":"x"}""", """{"kind":"Teapot"}""", new string('[', 100_000),
    ];

    /// <summary>Whatever comes back, a round ends in an outcome, and what waited still waits unless the server refused it by name.</summary>
    [Theory]
    [InlineData("/connect/token")]
    [InlineData("/api/ingest/session")]
    [InlineData("/api/ingest/activities")]
    public async Task Nonsense_answers_lose_nothing(string where)
    {
        var problems = new List<string>();
        await Parallel.ForEachAsync(Nonsense, Ct, async (body, _) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(Folder, Guid.NewGuid().ToString("N"))).FullName;
            foreach (var status in new[] { 200, 204, 302, 401, 404, 405, 407, 409, 411, 418, 429, 500, 503 })
            {
                if (status is 200 or 204 && body.StartsWith("""{"access_token":"a","expires""", StringComparison.Ordinal)) continue; // a good token; only its end is odd
                var store = new LocalStore(folder, new XorProtector());
                store.Clear();
                store.SaveCredential(Device);
                store.Enqueue(Activity());
                store.Enqueue(Activity());
                using var api = new MidioraApiClient(new HttpClient(new HostileServer(path => path == where ? (status, body) : null)));
                var name = $"{status} {(body.Length > 40 ? body[..40] : body)}";
                try
                {
                    var result = await new SyncEngine(api, store).SyncOnceAsync(Device, Ct);
                    if (store.PendingCount != 2) lock (problems) problems.Add($"{name}: {store.PendingCount} of 2 left ({result.Outcome})");
                }
                catch (Exception e) { lock (problems) problems.Add($"{name}: {e.GetType().Name}"); }
            }
        });
        Assert.True(problems.Count == 0, $"{problems.Count}:\n" + string.Join("\n", problems));
    }

    /// <summary>What Midiora itself refuses, with a reason, does go: one bad block must not hold up the rest for ever.</summary>
    [Theory]
    [InlineData(400, """{"title":"Signal must look like kind:value."}""", 0)]
    [InlineData(403, """{"title":"This device cannot send Call activity."}""", 0)]
    [InlineData(413, "", 0)]
    [InlineData(400, "<html>Bad request</html>", 1)] // a proxy
    [InlineData(403, "<html>Blocked by your network</html>", 1)]
    public async Task Only_a_refusal_by_Midiora_removes_a_block(int status, string body, int left)
    {
        var store = Store();
        store.Enqueue(Activity());
        using var api = new MidioraApiClient(new HttpClient(new HostileServer(path => path.EndsWith("activities", StringComparison.Ordinal) ? (status, body) : null)));
        await new SyncEngine(api, store).SyncOnceAsync(Device, Ct);
        Assert.Equal(left, store.PendingCount);
    }

    /// <summary>Midiora refuses a disconnected device with an empty 403 while its token still runs: then it must ask at once.</summary>
    [Fact]
    public async Task An_empty_refusal_is_checked_with_a_new_token()
    {
        var revoked = false;
        using var api = new MidioraApiClient(new HttpClient(new HostileServer(path => !revoked ? null
            : path == "/connect/token" ? (400, """{"error":"invalid_grant"}""") : (403, ""))));
        var engine = new SyncEngine(api, Store());
        Assert.Equal(SyncOutcome.NothingToSend, (await engine.SyncOnceAsync(Device, Ct)).Outcome);
        revoked = true;
        Assert.Equal(SyncOutcome.Revoked, (await engine.SyncOnceAsync(Device, Ct)).Outcome);
    }

    [Fact]
    public async Task Nonsense_when_pairing_gives_a_message()
    {
        foreach (var body in Nonsense)
        {
            using var api = new MidioraApiClient(new HttpClient(new HostileServer(_ => (200, body))));
            var e = await Assert.ThrowsAnyAsync<Exception>(() => api.EnrolAsync(Device.Server, "ABCDEFGH", "Laptop", Ct));
            Assert.True(e is HttpRequestException, $"{body[..Math.Min(40, body.Length)]}: {e.GetType().Name}");
        }
    }

    /// <summary>The server's words are shown in a window and a balloon.</summary>
    [Fact]
    public async Task Text_of_the_server_is_kept_short_and_on_one_line()
    {
        var title = JsonSerializer.Serialize(new { title = "Call 0900-1234\r\n\u202E" + new string('x', 100_000) });
        using var api = new MidioraApiClient(new HttpClient(new HostileServer(_ => (400, title))));
        var e = await Assert.ThrowsAnyAsync<Exception>(() => api.EnrolAsync(Device.Server, "ABCDEFGH", "Laptop", Ct));
        Assert.True(e.Message.Length <= 200, $"{e.Message.Length} characters");
        Assert.DoesNotContain(e.Message, c => char.IsControl(c) || c == '\u202E');
    }

    [Fact]
    public async Task The_list_of_programs_of_a_hostile_server_stays_within_bounds()
    {
        var apps = Enumerable.Range(0, 5_000).Select(i => (string?)$"app{i}").Prepend(null).Prepend(new string('x', 100_000)).Prepend("bad\nname");
        var session = JsonSerializer.Serialize(new { deviceId = Guid.NewGuid(), deviceName = "L", kind = "Desktop", userEmail = "a@a.test", browserDomains = Array.Empty<string>(), excludedApps = apps });
        using var api = new MidioraApiClient(new HttpClient(new HostileServer(path => path.EndsWith("session", StringComparison.Ordinal) ? (200, session) : null)));
        var store = Store();
        await new SyncEngine(api, store).SyncOnceAsync(Device, Ct);
        Assert.True(store.ExcludedApps.Count <= AppNames.Max, $"{store.ExcludedApps.Count} names");
        Assert.All(store.ExcludedApps, a => Assert.True(a is { Length: > 0 and <= 200 } && !a.Any(char.IsControl)));
    }

    [Theory]
    [InlineData("http://localhost.evil.test")]
    [InlineData("http://127.0.0.1.evil.test")]
    [InlineData("http://localhost@evil.test")]
    [InlineData("https://midiora.nl@evil.test")]
    [InlineData("https://midiora.nl\\@evil.test/#x")]
    [InlineData("https://midiora.nl/#https://evil.test")]
    [InlineData("https://midiora.nl/?next=evil")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("\\\\evil.test\\share")]
    [InlineData("ms-msdt:/id")]
    [InlineData("ftp://midiora.nl")]
    [InlineData("https://")]
    public void Misleading_addresses_are_refused(string address) =>
        Assert.Throws<ArgumentException>(() => MidioraApiClient.ValidateServer(address));
}

/// <summary>Its own files damaged, locked, or put there by something else; and unpairing at a bad moment.</summary>
public sealed class OwnFilesAttackTests : DesktopAttacks
{
    private static readonly string[] Files = ["device.bin", "queue.bin", "firm.bin", "pause.bin"];

    private void Put(string file, string json) => File.WriteAllBytes(Path.Combine(Folder, file), new XorProtector().Protect(Encoding.UTF8.GetBytes(json)));

    /// <summary>Everything the app does with its files in a normal day.</summary>
    private void Use()
    {
        var store = Store();
        var state = new AgentState(store);
        _ = (state.Status, state.IsPaused, state.PausedUntil, state.Pending);
        if (state.Device is { } device)
        {
            Assert.True(device.Server.Scheme is "https" or "http" && device.Secret.Length > 0, $"{device.Server}");
            _ = new Uri(device.Server, "api/x");
        }
        _ = AppNames.IsOn(store.ExcludedApps, "signal");
        store.Exclude(["signal"]);
        store.Enqueue(Activity());
        var (pending, sent) = store.Snapshot();
        foreach (var a in pending.Concat(sent)) _ = (a.StartedAt, a.App, string.Join(",", a.Signals ?? []));
        store.Complete(store.PeekPending(200), sent: true);
        store.Clear();
    }

    [Fact]
    public void Damaged_contents_never_stop_the_app()
    {
        string[] contents =
        [
            "", "null", "{}", "[]", "[null]", "5", "\"x\"", "{", new string('[', 100_000), """{"pending":null,"sent":null}""", """{"pending":[null],"sent":[null]}""",
            """{"pending":[{}],"sent":[{"signals":[null]}]}""", """{"pending":[{"startedAt":"0001-01-01T00:00:00Z","endedAt":"9999-12-31T23:59:59Z"}]}""",
            """{"server":null,"secret":null}""", """{"server":"api/x","secret":"s"}""", """{"server":"file:///C:/Windows/System32/calc.exe","secret":"s"}""",
            """{"server":"http://evil.test/","secret":"s"}""", """{"server":"https://midiora.test/"}""", """{"until":"9999-12-31T23:59:59+00:00"}""", """{"webUntil":"x"}""",
        ];
        var problems = new List<string>();
        foreach (var file in Files)
            foreach (var content in contents)
            {
                Put(file, content);
                try { Use(); }
                catch (Exception e) { problems.Add($"{file} {(content.Length > 50 ? content[..50] : content)}: {e.GetType().Name}"); }
                foreach (var left in Directory.GetFiles(Folder)) File.Delete(left);
            }
        Assert.True(problems.Count == 0, $"{problems.Count}:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void A_folder_in_the_place_of_a_file_does_not_stop_the_app()
    {
        foreach (var file in Files)
        {
            var place = Directory.CreateDirectory(Path.Combine(Folder, file));
            var state = new AgentState(Store());
            Assert.Null(state.Device);
            _ = (state.Pending, Store().ExcludedApps.Count);
            place.Delete();
        }
    }

    /// <summary>A virus scanner or backup holds the file for a moment: that is not damage, and what waits must not be thrown away.</summary>
    [Fact]
    public async Task A_file_that_is_in_use_for_a_moment_is_not_taken_for_empty()
    {
        var store = Store();
        store.SaveCredential(Device);
        store.Enqueue(Activity("Before"));
        var held = Directory.GetFiles(Folder).Select(f => new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)).ToList();
        var release = Task.Run(async () => { await Task.Delay(300); held.ForEach(h => h.Dispose()); }, Ct);
        var again = Store();
        var state = new AgentState(again);
        Assert.NotNull(state.Device);
        again.Enqueue(Activity("After"));
        await release;
        Assert.Equal(2, Store().PendingCount);
    }

    [Fact]
    public void Someone_else_who_pairs_does_not_send_what_waited_of_the_one_before()
    {
        var store = Store();
        store.SaveCredential(Device);
        store.Enqueue(Activity("Of Alice"));
        Put("device.bin", "damaged");

        var after = Store();
        new AgentState(after).Paired(Device with { DeviceId = Guid.NewGuid(), UserEmail = "bob@a.test" });
        Assert.Equal(0, after.PendingCount);
        Assert.Equal(0, Store().PendingCount);
    }

    [Fact]
    public async Task Unpairing_while_sending_leaves_nothing_behind()
    {
        var store = Store();
        var state = new AgentState(store);
        state.Paired(Device);
        store.Enqueue(Activity());
        var server = new HostileServer(path =>
        {
            if (!path.EndsWith("session", StringComparison.Ordinal)) return null;
            state.Unpaired(null); // the user clicks it just now
            return (200, """{"deviceId":"7d1f4e0a-0000-0000-0000-000000000001","deviceName":"L","kind":"Desktop","userEmail":"a@a.test","browserDomains":[],"excludedApps":["signal"],"readDocuments":true,"paused":true}""");
        });
        using var api = new MidioraApiClient(new HttpClient(server));
        state.Synced(await new SyncEngine(api, store).SyncOnceAsync(Device, Ct));
        store.Enqueue(Activity("The block that just ended")); // the capture loop had not noticed yet
        Assert.Empty(server.Sent);
        Assert.Empty(Directory.GetFiles(Folder));
        state.Paired(Device with { UserEmail = "bob@a.test" });
        Assert.False(state.IsPaused);
        Assert.Equal(0, store.PendingCount);
    }

    [Fact]
    public void Unpairing_also_removes_a_half_written_file()
    {
        var store = Store();
        store.SaveCredential(Device);
        File.WriteAllText(Path.Combine(Folder, "queue.bin.tmp"), "the computer went off here");
        store.Clear();
        Assert.Empty(Directory.GetFiles(Folder));
    }

    /// <summary>A restart, by Windows Update for example, must not start recording what someone paused.</summary>
    [Fact]
    public void A_pause_survives_a_restart()
    {
        new AgentState(Store()).Paired(Device);
        Assert.False(new AgentState(Store()).IsPaused);
        new AgentState(Store()).Pause(null);
        Assert.True(new AgentState(Store()).IsPaused);
        new AgentState(Store()).Resume();
        Assert.False(new AgentState(Store()).IsPaused);
        new AgentState(Store()).Pause(TimeSpan.FromHours(1));
        Assert.True(new AgentState(Store()).IsPaused);
        new AgentState(Store()).Pause(TimeSpan.FromMilliseconds(1));
        Thread.Sleep(20);
        Assert.False(new AgentState(Store()).IsPaused);

        var session = new DeviceSessionResponse(Guid.NewGuid(), "L", DeviceKind.Desktop, "a@a.test", null, [], Paused: true);
        new AgentState(Store()).Synced(new SyncResult(SyncOutcome.NothingToSend, 0, 0, null, session));
        Assert.True(new AgentState(Store()).IsPausedInWeb); // no network after the restart: still paused
        new AgentState(Store()).Synced(new SyncResult(SyncOutcome.NothingToSend, 0, 0, null, session with { Paused = false }));
        Assert.False(new AgentState(Store()).IsPaused);
    }
}

/// <summary>Other programs and web pages choose their own window title and file name.</summary>
public sealed class HostileProgramAttackTests : DesktopAttacks
{
    [Fact]
    public void Strange_names_and_titles_become_something_the_server_accepts()
    {
        string[] strange =
        [
            "\0\0", "a\0b", "a\r\nb", "\uD800", "a\uDC00b", new string('x', 499) + "😀", new string('x', 199) + "😀", "\u202Egpj.exe", "\u200B\u200B", "\uFFFF", "{{7*7}}", "' OR 1=1 --",
            "1112\u200B22333", "<script>alert(1)</script>", new string('é', 5_000), "https://bank.nl/x?token=geheim", "111222333",
        ];
        foreach (var text in strange)
        {
            var block = new WorkBlock { App = text, Title = text, StartedAt = DateTime.UtcNow, EndedAt = DateTime.UtcNow.AddMinutes(1), DocumentPath = text };
            var request = ActivitySegmenter.ToRequest(block, Device.DeviceId);
            var problems = new List<ValidationResult>();
            Assert.True(Validator.TryValidateObject(request, new ValidationContext(request), problems, validateAllProperties: true), $"{text}: {problems.FirstOrDefault()}");
            var sent = JsonSerializer.Deserialize<ActivityRequest>(JsonSerializer.Serialize(request, MidioraApiClient.Json), MidioraApiClient.Json)!;
            foreach (var value in new[] { sent.App, sent.Title, sent.Reference })
                Assert.False(value is not null && (value.Contains('\0') || value.Contains("geheim") || value.Contains("111222333")), $"{text}: {value}");
        }
    }

    /// <summary>A shortcut can point at a device or another program's pipe instead of a file.</summary>
    [Theory]
    [InlineData(@"\\.\pipe\")]
    [InlineData(@"\\?\pipe\")]
    [InlineData(@"\\localhost\pipe\")]
    public async Task A_shortcut_to_a_pipe_is_not_opened(string prefix)
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = $"midiora-{Guid.NewGuid():N}.txt";
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var touched = pipe.WaitForConnectionAsync(Ct);
        var scan = Task.Run(() => new DocumentScanner(new Fixed(prefix + name), new CaptureOptions(), () => true).Scan(name, CancellationToken.None), Ct);
        await Task.WhenAny(scan, Task.Delay(8_000, Ct));
        Assert.True(scan.IsCompleted, "still waiting for it");
        Assert.False(touched.IsCompleted, "opened");
    }

    private sealed class Fixed(string path) : IDocumentLocator
    {
        public string? Find(string documentName) => path;
    }
}
