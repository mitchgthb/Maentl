namespace Maentl.Infrastructure
{
    /// <summary>The other websites that may use the API with someone's session (Cors:AllowedOrigins). Normally none.</summary>
    public sealed class SiteOrigins
    {
        public string[] Allowed { get; }

        /// <summary>
        /// Only whole, exact addresses. "null" is what every sandboxed page of any website calls itself, and a
        /// wildcard trusts whoever gets hold of a subdomain: a setting like that stops the start.
        /// </summary>
        public SiteOrigins(string[] allowed, bool local)
        {
            foreach (var origin in allowed)
                if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || !(uri.Scheme == Uri.UriSchemeHttps || (local && uri.Scheme == Uri.UriSchemeHttp))
                    || uri.GetLeftPart(UriPartial.Authority) != origin || origin.Contains('*') || uri.UserInfo.Length > 0)
                    throw new InvalidOperationException($"Cors:AllowedOrigins holds \"{origin}\": use a whole address without wildcards or a path, such as https://app.midiora.nl.");
            Allowed = allowed;
        }

        /// <summary>
        /// Whether the page that sends this request is ours. Browsers always name the page in Origin when it opens
        /// a WebSocket. The host decides, and HTTPS counts also when a proxy ended it before it reached us.
        /// </summary>
        public bool IsOurs(HttpRequest request)
        {
            var origin = request.Headers.Origin;
            if (origin.Count == 0) return true; // not a browser, or a page reading its own site
            if (origin.Count != 1 || origin[0] is not { } page) return false;
            if (Allowed.Contains(page, StringComparer.Ordinal)) return true;
            return page.Equals($"https://{request.Host}", StringComparison.OrdinalIgnoreCase)
                || page.Equals($"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Live updates are opened by our own page only. CORS does not apply to a WebSocket, and the session cookie
    /// does travel along from another subdomain of ours, so without this such a page could listen along.
    /// </summary>
    public sealed class LiveUpdateOriginMiddleware(RequestDelegate next, SiteOrigins origins)
    {
        public Task InvokeAsync(HttpContext http)
        {
            if (!http.Request.Path.StartsWithSegments("/hubs") || origins.IsOurs(http.Request)) return next(http);
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return http.Response.WriteAsJsonAsync(new { title = "Not allowed from this website." });
        }
    }
}
