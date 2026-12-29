using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Maentl.Tests.Integration;

/// <summary>
/// The security headers, and requests that two servers could read differently (request smuggling).
/// Over a real Kestrel and a raw socket: a normal HTTP client refuses to send most of these.
/// </summary>
public sealed partial class HttpHardeningTests(TestApp app) : IClassFixture<TestApp>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _webRoot = Directory.CreateTempSubdirectory("midiora-web-").FullName;
    private WebApplicationFactory<Program>? _server;

    public void Dispose()
    {
        _server?.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }

    /// <summary>The API with the web app in it, as in the container image, listening on a port of its own.</summary>
    private int Start()
    {
        app.SkipIfUnavailable();
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><title>Midiora</title>");
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-abc.js"), "export {}");
        _server = app.Factory.WithWebHostBuilder(b => b.UseWebRoot(_webRoot).UseSetting("AllowedHosts", "localhost").UseUrls("http://127.0.0.1:0"));
        _server.UseKestrel(0);
        _server.StartServer();
        return _server.ClientOptions.BaseAddress.Port;
    }

    [GeneratedRegex(@"HTTP/1\.1 (\d{3})")]
    private static partial Regex StatusLine();

    /// <summary>Sends the bytes as they are. Returns the status of every answer, and whether the server then hung up.</summary>
    private static async Task<(string Answers, bool Closed, string Raw)> SendAsync(int port, string bytes)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port, Ct);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.Latin1.GetBytes(bytes), Ct);
        var text = new StringBuilder();
        var buffer = new byte[16 * 1024];
        var closed = false;
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        try
        {
            while (true)
            {
                quiet.CancelAfter(TimeSpan.FromSeconds(text.Length == 0 ? 60 : 1.5)); // the first answer waits for a server that just started
                var read = await stream.ReadAsync(buffer, quiet.Token);
                if (read == 0) { closed = true; break; }
                text.Append(Encoding.Latin1.GetString(buffer, 0, read));
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested) { } // open and silent
        catch (IOException) { closed = true; }
        return (string.Join(" ", StatusLine().Matches(text.ToString()).Select(m => m.Groups[1].Value)), closed, text.ToString());
    }

    private const string Host = "Host: localhost\r\n";
    private const string Post = "POST /bff/login HTTP/1.1\r\n" + Host + "X-CSRF: 1\r\nContent-Type: application/json\r\n";
    private const string Get = "GET /bff/user HTTP/1.1\r\n" + Host;
    private const string Chunked = "\r\n2\r\n{}\r\n0\r\n\r\n";

    /// <summary>The request an attacker wants to slip through behind another one.</summary>
    private const string Smuggled = Get + "\r\n";

    [Fact]
    public async Task What_two_servers_could_read_differently_is_refused_and_the_connection_closed()
    {
        var port = Start();
        var attacks = new Dictionary<string, string>
        {
            ["length and chunked"] = Post + "Content-Length: 4\r\nTransfer-Encoding: chunked\r\n" + Chunked,
            ["chunked and length"] = Post + "Transfer-Encoding: chunked\r\nContent-Length: 4\r\n" + Chunked,
            ["two lengths"] = Post + "Content-Length: 2\r\nContent-Length: 3\r\n\r\n{}",
            ["the same length twice"] = Post + "Content-Length: 2\r\nContent-Length: 2\r\n\r\n{}",
            ["length list"] = Post + "Content-Length: 2, 2\r\n\r\n{}",
            ["length with a plus"] = Post + "Content-Length: +2\r\n\r\n{}",
            ["negative length"] = Post + "Content-Length: -2\r\n\r\n{}",
            ["length in hex"] = Post + "Content-Length: 0x2\r\n\r\n{}",
            ["length of twenty digits"] = Post + "Content-Length: 18446744073709551618\r\n\r\n{}",
            ["identity"] = Post + "Transfer-Encoding: identity\r\nContent-Length: 2\r\n\r\n{}",
            ["gzip, chunked"] = Post + "Transfer-Encoding: gzip, chunked\r\n" + Chunked,
            ["chunked, identity"] = Post + "Transfer-Encoding: chunked, identity\r\n" + Chunked,
            ["chunked twice"] = Post + "Transfer-Encoding: chunked\r\nTransfer-Encoding: chunked\r\n" + Chunked,
            ["xchunked"] = Post + "Transfer-Encoding: xchunked\r\n" + Chunked,
            ["space before the colon"] = Post + "Transfer-Encoding : chunked\r\n" + Chunked,
            ["vertical tab"] = Post + "Transfer-Encoding: \u000bchunked\r\n" + Chunked,
            ["folded header"] = Post + "X-A: b\r\n Transfer-Encoding: chunked\r\n" + Chunked,
            ["null in a header"] = Post + "X-A: b\0c\r\n\r\n",
            ["carriage return in a header"] = Post + "X-A: b\rContent-Length: 2\r\n\r\n{}",
            ["bare line feeds"] = "GET /bff/user HTTP/1.1\nHost: localhost\n\n",
            ["one bare line feed"] = "GET /bff/user HTTP/1.1\r\nHost: localhost\nX-A: b\r\n\r\n",
            ["bare line feed in a chunk"] = Post + "Transfer-Encoding: chunked\r\n\r\n2;x\n{}\r\n0\r\n\r\n",
            ["chunk longer than it says"] = Post + "Transfer-Encoding: chunked\r\n\r\n2\r\n{}XX0\r\n\r\n",
            ["chunked in HTTP/1.0"] = Post.Replace("HTTP/1.1", "HTTP/1.0") + "Transfer-Encoding: chunked\r\n" + Chunked,
            ["GET with a body"] = Get + "Content-Length: 5\r\n\r\nhello",
            ["GET with a chunked body"] = Get + "Transfer-Encoding: chunked\r\n" + Chunked,
            ["DELETE with a body"] = "DELETE /api/activities HTTP/1.1\r\n" + Host + "X-CSRF: 1\r\nContent-Length: 5\r\n\r\nhello",
            ["two hosts"] = Get + "Host: evil.test\r\n\r\n",
            ["another host in the request line"] = "GET http://evil.test/bff/user HTTP/1.1\r\n" + Host + "\r\n",
            ["upgrade to HTTP/2"] = Get + "Connection: Upgrade, HTTP2-Settings\r\nUpgrade: h2c\r\nHTTP2-Settings: AAMAAABk\r\n\r\n",
            ["WebSocket where there is none"] = Get + "Connection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: AAAAAAAAAAAAAAAAAAAAAA==\r\n\r\n",
        };

        var results = await Task.WhenAll(attacks.Select(async a => (a.Key, Result: await SendAsync(port, a.Value + Smuggled))));
        // One answer, a refusal, and the request behind it never gets one.
        Assert.All(results, r => Assert.True(r.Result is { Answers: "400", Closed: true }, $"{r.Key}: {r.Result.Answers}, closed: {r.Result.Closed}"));

        Assert.Equal("400", (await SendAsync(port, "GET /bff/user HTTP/1.1\r\nHost: evil.test\r\n\r\n")).Answers);
    }

    [Fact]
    public async Task What_our_own_clients_send_still_works()
    {
        var port = Start();
        // Sign-in fails with these empty details (401), so both requests were read, each as itself.
        foreach (var body in new[] { "Content-Length: 2\r\n\r\n{}", "Transfer-Encoding: chunked\r\n" + Chunked, "Transfer-Encoding: CHUNKED\r\n" + Chunked })
        {
            var (answers, closed, _) = await SendAsync(port, Post + body + Smuggled);
            Assert.Equal(("401 401", false), (answers, closed));
        }
        Assert.Equal("401 401", (await SendAsync(port, Get + "Content-Length: 0\r\n\r\n" + Smuggled)).Answers);
        // The live updates may ask for an upgrade; without signing in they get no further.
        Assert.Equal("401", (await SendAsync(port, Get.Replace("/bff/user", "/hubs/work")
            + "Connection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: AAAAAAAAAAAAAAAAAAAAAA==\r\n\r\n")).Answers);
    }

    [Fact]
    public async Task Pages_files_answers_and_errors_carry_the_same_headers()
    {
        var port = Start();
        async Task<string> Fetch(string path, int status, string method = "GET", string? cache = null)
        {
            var (answers, _, raw) = await SendAsync(port, $"{method} {path} HTTP/1.1\r\n{Host}\r\n");
            Assert.Equal(status.ToString(), answers);
            var head = raw[..raw.IndexOf("\r\n\r\n", StringComparison.Ordinal)];
            foreach (var expected in new[]
                     {
                         "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self';", "frame-ancestors 'none'", "require-trusted-types-for 'script'",
                         "X-Content-Type-Options: nosniff", "X-Frame-Options: DENY", "Referrer-Policy: no-referrer",
                         "Cross-Origin-Opener-Policy: same-origin", "Cross-Origin-Resource-Policy: same-origin", "Permissions-Policy: camera=()",
                         "Cache-Control: " + (cache ?? "no-store"),
                     })
                Assert.True(head.Contains(expected), $"{path} misses {expected}:\n{head}");
            Assert.DoesNotContain("unsafe-", head);
            Assert.DoesNotContain("\r\nServer:", head);
            return raw;
        }

        Assert.Contains("<title>Midiora</title>", await Fetch("/", 200, cache: "no-cache"));
        Assert.Contains("<title>Midiora</title>", await Fetch("/people", 200, cache: "no-cache")); // the web app's own address
        await Fetch("/assets/index-abc.js", 200, cache: "public, max-age=31536000, immutable");
        await Fetch("/bff/user", 401);
        await Fetch("/api/time-entries?from=2026-01-01&to=2026-01-02", 401);
        // A mistake in an API address is a 404, never the web page; and a page is only ever read.
        Assert.DoesNotContain("<title>", await Fetch("/api/nothing-here", 404));
        await Fetch("/people", 400, method: "POST"); // no X-CSRF header
    }

    [Fact]
    public void Outside_development_the_host_name_is_required_and_only_the_named_proxy_is_believed()
    {
        app.SkipIfUnavailable();
        foreach (var hosts in new[] { "*", "", "*.midiora.test" })
        {
            using var open = app.Factory.WithWebHostBuilder(b => b.UseEnvironment("Production").UseSetting("AllowedHosts", hosts));
            Assert.Contains("AllowedHosts", Assert.ThrowsAny<InvalidOperationException>(() => open.Services).Message);
        }

        ForwardedHeadersOptions Options(WebApplicationFactory<Program> factory) => factory.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
        Assert.Equal(ForwardedHeaders.None, Options(app.Factory).ForwardedHeaders);
        using var behind = app.Factory.WithWebHostBuilder(b => b.UseSetting("Proxy:TrustedNetworks:0", "10.1.2.0/28"));
        var options = Options(behind);
        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
        Assert.Empty(options.KnownProxies);
        Assert.Equal("10.1.2.0/28", Assert.Single(options.KnownIPNetworks).ToString());
    }
}
