using System.Net;
using System.Text;
using Maentl.Auth;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Net.Http.Headers;

namespace Maentl.Infrastructure
{
    /// <summary>
    /// How Midiora speaks HTTP. Request smuggling needs two servers that read the same bytes as
    /// different requests. So: the API serves the web app itself (one server, one parser, one set of
    /// headers), and whatever another server could read differently is refused and its connection
    /// closed, also where the HTTP standard would allow it.
    /// </summary>
    public static class HttpHardening
    {
        public static void AddHttpHardening(this WebApplicationBuilder builder)
        {
            // A header line ends with CR LF. Accepting LF alone is optional, and where servers start to differ.
            AppContext.SetSwitch("Microsoft.AspNetCore.Server.Kestrel.DisableHttp1LineFeedTerminators", true);
            // Kestrel's ways back to the lenient reading stay shut, whatever the configuration of the machine says.
            AppContext.SetSwitch("Microsoft.AspNetCore.Server.Kestrel.EnableInsecureChunkedRequestParsing", false);
            AppContext.SetSwitch("Microsoft.AspNetCore.Server.Kestrel.AllowKeepAliveAfterCLTE", false);

            builder.WebHost.ConfigureKestrel(o =>
            {
                o.AddServerHeader = false;
                o.RequestHeaderEncodingSelector = name =>
                    name.Equals(HeaderNames.ContentLength, StringComparison.OrdinalIgnoreCase) ? DigitsOnly.Instance : null;
            });

            var local = OpenIddictSetup.IsLocal(builder.Environment);
            var hosts = builder.Configuration["AllowedHosts"];
            if (!local && (string.IsNullOrWhiteSpace(hosts) || hosts.Contains('*')))
                throw new InvalidOperationException("AllowedHosts is not set: the host name of the web app, without wildcards (for example app.midiora.nl).");

            // Behind a proxy, only that proxy may say who the client is (rate limits, audit log) and that
            // the connection was HTTPS. Not set: X-Forwarded-* from anyone is ignored.
            var proxies = builder.Configuration.GetSection("Proxy:TrustedNetworks").Get<string[]>() ?? [];
            builder.Services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.KnownProxies.Clear();
                o.KnownIPNetworks.Clear();
                foreach (var network in proxies) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
                o.ForwardLimit = 1;
                o.ForwardedHeaders = proxies.Length == 0 ? ForwardedHeaders.None : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            });
        }

        /// <summary>First in the pipeline: nothing else looks at a request that was refused here.</summary>
        public static void UseHttpHardening(this WebApplication app)
        {
            app.UseMiddleware<SecurityHeadersMiddleware>();
            app.UseForwardedHeaders(); // only sets who asks, so that a refusal in the log names the visitor and not our own proxy
            app.UseMiddleware<UnambiguousRequestMiddleware>();
        }

        /// <summary>
        /// The built web app, when it is part of this deployment (wwwroot; the container image has it).
        /// In development Vite serves it instead.
        /// </summary>
        public static void UseWebApp(this WebApplication app)
        {
            if (!app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists) return;

            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = ctx =>
                    // Names under /assets contain a hash of the content: a new version has a new name.
                    ctx.Context.Response.Headers.CacheControl =
                        ctx.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
            });

            // Every page of the web app is the same file; its router shows the right one.
            string[] server = ["/api", "/bff", "/connect", "/hubs", "/openapi", "/.well-known"];
            app.MapFallback(async http =>
            {
                var page = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method);
                if (!page || server.Any(prefix => http.Request.Path.StartsWithSegments(prefix)))
                {
                    http.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
                http.Response.ContentType = "text/html; charset=utf-8";
                http.Response.Headers.CacheControl = "no-cache";
                await http.Response.SendFileAsync(app.Environment.WebRootFileProvider.GetFileInfo("index.html"));
            }).AllowAnonymous().WithName("webApp");
        }

        /// <summary>
        /// Content-Length is digits. Kestrel also takes "+2", which another server may read as no length
        /// at all; anything but a digit becomes a letter here, and Kestrel then refuses the request.
        /// </summary>
        private sealed class DigitsOnly : Encoding
        {
            public static readonly DigitsOnly Instance = new();

            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
            {
                for (var i = 0; i < byteCount; i++)
                    chars[charIndex + i] = bytes[byteIndex + i] is >= (byte)'0' and <= (byte)'9' and var digit ? (char)digit : 'x';
                return byteCount;
            }

            public override int GetCharCount(byte[] bytes, int index, int count) => count;
            public override int GetMaxCharCount(int byteCount) => byteCount;
            public override int GetByteCount(char[] chars, int index, int count) => count;
            public override int GetMaxByteCount(int charCount) => charCount;
            public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => throw new NotSupportedException();
        }
    }

    /// <summary>
    /// Refuses requests whose length, or whose connection, two servers could understand differently.
    /// Kestrel has already refused malformed ones; these are well-formed but never sent by the web
    /// app, the tray app or the extension.
    /// </summary>
    public sealed class UnambiguousRequestMiddleware(RequestDelegate next, ILogger<UnambiguousRequestMiddleware> log)
    {
        public Task InvokeAsync(HttpContext http)
        {
            if (Problem(http) is not { } problem) return next(http);

            // Worth an alert: no client of ours does this. Never the request itself, only which rule and from where.
            log.LogWarning("Refused an ambiguous request from {Address}: {Problem}", http.Connection.RemoteIpAddress, problem);
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            // Whatever follows on this connection is not trusted to be a request.
            if (HttpProtocol.IsHttp11(http.Request.Protocol)) http.Response.Headers.Connection = "close";
            return http.Response.WriteAsJsonAsync(new { title = "Bad request." });
        }

        /// <summary>The live updates opened over HTTP/2.</summary>
        public static bool IsLiveUpdate(HttpContext http) =>
            http.Features.Get<IHttpExtendedConnectFeature>() is { IsExtendedConnect: true, Protocol: "websocket" } && http.Request.Path.StartsWithSegments("/hubs");

        private static string? Problem(HttpContext http)
        {
            var request = http.Request;
            var headers = request.Headers;

            if (headers.TryGetValue(HeaderNames.TransferEncoding, out var encoding))
            {
                if (encoding.Count != 1 || !string.Equals(encoding[0], "chunked", StringComparison.OrdinalIgnoreCase)) return "transfer encoding other than chunked";
                if (HttpProtocol.IsHttp10(request.Protocol)) return "chunked in HTTP/1.0";
                // Kestrel moves a Content-Length that came with it to this name.
                if (headers.ContentLength is not null || headers.ContainsKey("X-Content-Length")) return "two body lengths";
            }

            // Over HTTP/2 a WebSocket starts with CONNECT and a stream instead of an upgrade. For the live updates only.
            if (IsLiveUpdate(http)) return null;

            var bodyExpected = HttpMethods.IsPost(request.Method) || HttpMethods.IsPut(request.Method) || HttpMethods.IsPatch(request.Method);
            if (!bodyExpected && http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true) return "body on a method without one";

            // A proxy that believes in an upgrade stops looking at what follows. Only the live updates have one.
            if (headers.TryGetValue(HeaderNames.Upgrade, out var upgrade)
                && !(upgrade.Count == 1 && string.Equals(upgrade[0], "websocket", StringComparison.OrdinalIgnoreCase)
                     && HttpMethods.IsGet(request.Method) && request.Path.StartsWithSegments("/hubs")))
                return "upgrade";

            return null;
        }
    }

    /// <summary>The same headers on every response, page and API alike, errors included.</summary>
    public sealed class SecurityHeadersMiddleware(RequestDelegate next, IWebHostEnvironment env)
    {
        // Only files and calls from this site itself; no inline script or style, no plugins, never in a frame.
        // Trusted Types: the browser refuses text that a script tries to turn into HTML or code.
        public const string ContentSecurityPolicy =
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; " +
            "base-uri 'none'; form-action 'self'; frame-ancestors 'none'; require-trusted-types-for 'script'; trusted-types 'none'";

        private readonly bool _https = !OpenIddictSetup.IsLocal(env);

        public Task InvokeAsync(HttpContext http)
        {
            // At the start of the response, so an error page that cleared the headers has them too.
            http.Response.OnStarting(() =>
            {
                var headers = http.Response.Headers;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer"; // invitation links carry a token
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                headers["Permissions-Policy"] =
                    "camera=(), microphone=(), geolocation=(), payment=(), usb=(), display-capture=(), publickey-credentials-get=(self), publickey-credentials-create=(self)";
                // Everything is personal unless it says otherwise: no cache, in the browser or on the way, keeps it.
                if (headers.CacheControl.Count == 0) headers.CacheControl = "no-store";
                // Browsers ignore it over plain HTTP, so it is sent always, also when a proxy ends the HTTPS.
                if (_https) headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
                return Task.CompletedTask;
            });
            return next(http);
        }
    }
}
