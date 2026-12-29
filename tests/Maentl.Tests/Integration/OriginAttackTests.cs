using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using DTO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Maentl.Tests.Integration;

/// <summary>
/// Round 3 of the vulnerability plan, the part that needs no browser: another website that asks for our data
/// (CORS), another subdomain that listens to the live updates, and requests with a body that nobody reads, so
/// that the next request on that connection could be read wrongly (browser desync). In a real browser: BrowserAttackTests.
/// </summary>
[Collection(Alone.Name)]
public sealed partial class OriginAttackTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private List<(string Method, string Path)> Endpoints() =>
        app.Factory.Services.GetRequiredService<IEnumerable<EndpointDataSource>>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Where(e => !e.RoutePattern.RawText!.Contains("{*"))
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET", "POST"])
                .Select(m => (m, "/" + Parameter().Replace(e.RoutePattern.RawText!, Guid.Empty.ToString()).TrimStart('/'))))
            .Distinct().ToList();

    [GeneratedRegex(@"\{[^}]*\}", RegexOptions.None, RegexTimeout.Milliseconds)]
    private static partial Regex Parameter();

    // ---------- CORS ----------

    private static readonly string[] Strangers =
    [
        "https://evil.test", "null", "http://localhost", "https://localhost:444", "https://evil.localhost", "https://localhost.evil.test",
        "https://evil-localhost", "https://app.midiora.test.evil.test", "https://evilapp.midiora.test", "https://sub.app.midiora.test",
        "http://app.midiora.test", "https://app.midiora.test:444", "https://midiora.test", "https://app.midiora.test@evil.test", "file://", "*",
    ];

    [Fact]
    public async Task No_other_website_may_read_an_answer_or_send_a_real_request()
    {
        app.SkipIfUnavailable();
        const string friend = "https://app.midiora.test";
        await using var configured = app.Factory.WithWebHostBuilder(b => b.UseSetting("Cors:AllowedOrigins:0", friend));
        var endpoints = Endpoints();
        Assert.True(endpoints.Count > 80, $"Only {endpoints.Count} addresses found: the search itself is broken.");
        var wrong = new List<string>();
        foreach (var (name, factory) in new[] { ("as delivered", app.Factory), ("with one friend", configured) })
        {
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            // Every address for two strangers, and every stranger at two addresses.
            var tries = endpoints.SelectMany(e => Strangers.Take(2).Select(s => (e.Method, e.Path, Origin: s)))
                .Concat(Strangers.SelectMany(s => new[] { ("GET", "/bff/user", s), ("POST", "/api/time-entries", s) }));
            foreach (var (method, path, origin) in tries)
            {
                foreach (var preflight in new[] { false, true })
                {
                    using var response = await AskAsync(client, method, path, origin, preflight);
                    var allowed = response.Headers.Where(h => h.Key.StartsWith("Access-Control-Allow", StringComparison.OrdinalIgnoreCase)).Select(h => h.Key);
                    if (allowed.Any()) wrong.Add($"{name}: {origin} {method} {path} preflight={preflight}: {string.Join(", ", allowed)}");
                }
            }
        }
        Assert.Empty(wrong);

        // The check can tell the difference: the one that is on the list does get in.
        using var known = configured.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var yes = await AskAsync(known, "GET", "/bff/user", friend, preflight: false);
        Assert.Equal(friend, Assert.Single(yes.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient client, string method, string path, string origin, bool preflight)
    {
        var request = new HttpRequestMessage(preflight ? HttpMethod.Options : new HttpMethod(method), path);
        request.Headers.TryAddWithoutValidation("Origin", origin);
        if (preflight)
        {
            request.Headers.Add("Access-Control-Request-Method", method);
            request.Headers.Add("Access-Control-Request-Headers", "x-csrf,content-type");
        }
        else if (method is "POST" or "PUT" or "PATCH") request.Content = JsonContent.Create(new { });
        return client.SendAsync(request, Ct);
    }

    [Theory]
    [InlineData("*"), InlineData("null"), InlineData("https://*.midiora.test"), InlineData("https://app.midiora.test/"), InlineData("https://a@app.midiora.test"), InlineData("app.midiora.test")]
    public async Task A_careless_setting_does_not_open_the_api_to_every_website(string setting)
    {
        app.SkipIfUnavailable();
        await using var careless = app.Factory.WithWebHostBuilder(b => b.UseSetting("Cors:AllowedOrigins:0", setting));
        foreach (var origin in Strangers)
        {
            HttpResponseMessage response;
            try
            {
                var client = careless.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
                response = await AskAsync(client, "GET", "/bff/user", origin, preflight: false);
            }
            catch (InvalidOperationException) { return; } // refuses to start, or to answer: just as good
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"), $"{setting} let {origin} in.");
        }
    }

    // ---------- Live updates from another site ----------

    private WebApplicationFactory<Program> Start(out int port, Action<IWebHostBuilder>? more = null)
    {
        app.SkipIfUnavailable();
        var server = app.Factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("AllowedHosts", "localhost").UseUrls("http://127.0.0.1:0");
            more?.Invoke(b);
        });
        server.UseKestrel(0);
        server.StartServer();
        port = server.ClientOptions.BaseAddress.Port;
        return server;
    }

    private async Task<string> CookieAsync(string email)
    {
        var client = app.CreateClient();
        (await client.PostAsJsonAsync("/bff/login", new { email, password = TestApp.Password }, Ct)).EnsureSuccessStatusCode();
        var mfa = await client.PostAsJsonAsync("/bff/login/mfa", new { code = await app.CurrentTotpAsync(email) }, Ct);
        mfa.EnsureSuccessStatusCode();
        return mfa.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("__Host-maentl=", StringComparison.Ordinal)).Split(';')[0];
    }

    [Fact]
    public async Task Only_our_own_page_opens_the_live_updates()
    {
        await using var server = Start(out var port);
        var cookie = await CookieAsync(TestApp.AliceA);
        Task<string> OpenAsync(string? origin) => FirstLineAsync(port,
            $"GET /hubs/work HTTP/1.1\r\nHost: localhost:{port}\r\nCookie: {cookie}\r\n{(origin is null ? "" : $"Origin: {origin}\r\n")}"
            + "Connection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: AAAAAAAAAAAAAAAAAAAAAA==\r\n\r\n");
        Task<string> NegotiateAsync(string origin) => FirstLineAsync(port,
            $"POST /hubs/work/negotiate?negotiateVersion=1 HTTP/1.1\r\nHost: localhost:{port}\r\nCookie: {cookie}\r\nOrigin: {origin}\r\nX-CSRF: 1\r\nContent-Length: 0\r\n\r\n");

        Assert.Equal("101", await OpenAsync($"http://localhost:{port}"));
        Assert.Equal("200", await NegotiateAsync($"http://localhost:{port}"));

        var wrong = new List<string>();
        foreach (var origin in Strangers.Append($"http://evil.localhost:{port}").Append($"http://localhost:{port}.evil.test").Append($"http://localhost:{port + 1}"))
        {
            if (await OpenAsync(origin) is not "403" and var opened) wrong.Add($"{origin}: {opened}");
            if (await NegotiateAsync(origin) is not "403" and var negotiated) wrong.Add($"{origin} negotiate: {negotiated}");
        }
        Assert.Empty(wrong);
    }

    // ---------- Browser desync ----------

    [GeneratedRegex(@"HTTP/1\.1 (\d{3})", RegexOptions.None, RegexTimeout.Milliseconds)]
    private static partial Regex StatusLine();

    /// <summary>
    /// Sends the parts one by one, with time for an early answer in between. Then waits for this many answers, and a
    /// moment longer for one too many. "closed" at the end: the server hung up; "silent": it did neither within 30 seconds.
    /// </summary>
    private static async Task<string[]> TalkAsync(int port, int expected, params string[] parts)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, Ct);
        var stream = client.GetStream();
        var text = new StringBuilder();
        var buffer = new byte[16 * 1024];
        string[] Statuses(params string[] end) => [.. StatusLine().Matches(text.ToString()).Select(m => m.Groups[1].Value), .. end];
        try
        {
            for (var i = 0; i < parts.Length; i++)
            {
                await stream.WriteAsync(Encoding.Latin1.GetBytes(parts[i]), Ct);
                var last = i == parts.Length - 1;
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                wait.CancelAfter(last ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(1));
                var enough = false;
                try
                {
                    while (true)
                    {
                        if (!enough && Statuses().Length >= (last ? expected : 1)) { enough = true; wait.CancelAfter(300); }
                        var read = await stream.ReadAsync(buffer, wait.Token);
                        if (read == 0) return Statuses("closed");
                        text.Append(Encoding.Latin1.GetString(buffer, 0, read));
                    }
                }
                catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
                {
                    if (last && !enough) return Statuses("silent");
                }
            }
        }
        catch (IOException) { return Statuses("closed"); }
        return Statuses();
    }

    private static async Task<string> FirstLineAsync(int port, string request) => (await TalkAsync(port, 1, request))[0];

    [Fact]
    public async Task A_body_that_nobody_reads_never_becomes_the_next_request()
    {
        var root = Directory.CreateTempSubdirectory("midiora-desync-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            File.WriteAllText(Path.Combine(root, "index.html"), "<!doctype html><title>Midiora</title>");
            File.WriteAllText(Path.Combine(root, "assets", "a.js"), "export {}");
            // One sign-in a minute: after that the limit answers before anything reads the body.
            await using var server = Start(out var port, b => b.UseWebRoot(root).UseSetting("RateLimits:AuthPerMinute", "1"));

            const string host = "Host: localhost\r\n";
            const string hidden = "GET /assets/a.js HTTP/1.1\r\n" + host + "X-A: ";        // would be answered with 200
            const string next = "GET /bff/user HTTP/1.1\r\n" + host + "\r\n";               // is answered with 401
            Assert.Equal(["200", "401"], await TalkAsync(port, 2, hidden + "b\r\n\r\n" + next)); // the check can tell them apart

            List<(string Method, string Path)> writes = Endpoints().Where(e => e.Method is "POST" or "PUT" or "PATCH")
                .Concat(new[] { "/", "/assets/a.js", "/assets/nothing.js", "/login", "/invitation", "/api/nothing-here", "/hubs/work", "/.well-known/x", "/%2e%2e/x", "/x?y=/../z" }.Select(p => ("POST", p)))
                .Concat([("OPTIONS", "/"), ("OPTIONS", "/api/clients"), ("TRACE", "/"), ("HEAD", "/assets/a.js"), ("GET", "/assets/a.js"), ("PROPFIND", "/")]).ToList();
            Assert.True(writes.Count > 50, $"Only {writes.Count} addresses found.");

            var tries = writes.SelectMany(w => new[] { "", "X-CSRF: 1\r\n" }.SelectMany(csrf => new[] { "text/plain", "application/json", "application/x-www-form-urlencoded" }.SelectMany(type =>
            {
                var head = $"{w.Method} {w.Path} HTTP/1.1\r\n{host}{csrf}Content-Type: {type}\r\n";
                var whole = head + $"Content-Length: {hidden.Length}\r\n\r\n";
                var filler = new string('x', 200_000) + "\r\n\r\n";
                return new (string Name, string[] Parts)[]
                {
                    ("at once", [whole + hidden + next]),
                    ("body after the answer", [whole, hidden + next]),
                    ("chunked", [head + "Transfer-Encoding: chunked\r\n\r\n" + $"{hidden.Length:x}\r\n{hidden}\r\n0\r\n\r\n" + next]),
                    ("long", [head + $"Content-Length: {filler.Length + hidden.Length}\r\n\r\n" + filler + hidden + next]),
                }.Where(_ => type == "text/plain" || _.Name == "at once").Select(t => (Name: $"{w.Method} {w.Path} {type} csrf={csrf.Length > 0} {t.Name}", t.Parts));
            }))).ToList();

            var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
            var both = 0;
            await Parallel.ForEachAsync(tries, new ParallelOptions { MaxDegreeOfParallelism = 48, CancellationToken = Ct }, async (t, _) =>
            {
                var answers = await TalkAsync(port, 2, t.Parts);
                // One answer and the connection closed, or two with the second to the real next request.
                var good = answers is ["closed"] or [_, "closed"] or [_, "401"] or [_, "401", "closed"];
                if (answers is [_, "401", ..]) Interlocked.Increment(ref both);
                if (!good) wrong.Add($"{t.Name}: {string.Join(" ", answers)}");
            });
            Assert.True(wrong.IsEmpty, string.Join("\n", wrong.Order()));
            Assert.True(both > tries.Count / 3, $"Only {both} of {tries.Count} connections stayed open: nothing was really tried.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
