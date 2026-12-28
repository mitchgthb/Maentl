using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BL;
using BL.Microsoft365;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Identity.Client;

namespace Maentl.Auth
{
    /// <summary>Midiora's app registration at Microsoft. Without a ClientId nobody can switch Microsoft 365 on.</summary>
    /// <param name="RedirectUri">The page of the web app Microsoft sends people back to: https, and its path is /microsoft365.</param>
    /// <param name="Certificate">Proves that a request comes from Midiora. No client secret: that would travel with every request.</param>
    public sealed record MicrosoftApp(string ClientId, Uri RedirectUri, X509Certificate2 Certificate)
    {
        public const string Section = "Microsoft365";
        public const string Path = "/microsoft365";

        public static MicrosoftApp? Load(IConfiguration config, bool local)
        {
            var id = config[$"{Section}:ClientId"];
            if (string.IsNullOrWhiteSpace(id)) return null;
            if (!Guid.TryParseExact(id, "D", out _)) throw new InvalidOperationException($"{Section}:ClientId is not an application (client) id.");
            if (!Uri.TryCreate(config[$"{Section}:RedirectUri"], UriKind.Absolute, out var uri) || uri.PathAndQuery != Path || uri.Fragment.Length > 0
                || !(uri.Scheme == Uri.UriSchemeHttps || (local && uri is { Scheme: "http", Host: "localhost" })))
                throw new InvalidOperationException($"{Section}:RedirectUri must be the https address of the web app followed by {Path}.");
            var certificate = OpenIddictSetup.LoadCertificate(config, $"{Section}:Certificate");
            return certificate.HasPrivateKey ? new MicrosoftApp(id, uri, certificate)
                : throw new InvalidOperationException($"{Section}:Certificate needs its private key (a .pfx file that holds both).");
        }
    }

    /// <summary>The only way out to Microsoft's sign-in: that one host, no redirects, and answers of a sensible size and time.</summary>
    public sealed class MicrosoftHttp(HttpMessageHandler? inner = null) : IMsalHttpClientFactory
    {
        public const string Host = "login.microsoftonline.com";

        private readonly HttpClient _client = new(new OneHost(inner ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        }))
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = 1024 * 1024,
        };

        public HttpClient GetHttpClient() => _client;

        private sealed class OneHost(HttpMessageHandler inner) : DelegatingHandler(inner)
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
                request.RequestUri is { Scheme: "https", Host: Host, IsDefaultPort: true }
                    ? base.SendAsync(request, ct)
                    : throw new HttpRequestException($"Refused a request to {request.RequestUri?.Host}.");
        }
    }

    /// <summary>
    /// Microsoft's own library (MSAL) does the protocol: authorization code with PKCE, proven with our
    /// certificate. Always the firm's own directory, never "common": other firms' and personal accounts
    /// cannot sign in.
    /// </summary>
    public sealed class MicrosoftIdentity(MicrosoftApp? app, IMsalHttpClientFactory http, ILogger<MicrosoftIdentity> log) : IMicrosoftIdentity
    {
        private const string Graph = "https://graph.microsoft.com/";

        /// <summary>Everything Midiora asks for: basic details, no text, no attachments, and nothing it could change.</summary>
        public static readonly IReadOnlyList<string> Permissions = ["Calendars.ReadBasic", "Mail.ReadBasic"];

        /// <summary>Come with every sign-in: who it is, and staying connected.</summary>
        private static readonly string[] SignInScopes = ["openid", "profile", "email", "offline_access"];

        private static readonly string[] Scopes = [.. Permissions.Select(p => Graph + p)];

        public bool IsConfigured => app is not null;

        private MicrosoftApp Registration => app ?? throw new InvalidOperationException("Microsoft 365 is not configured.");

        public string ApprovalUrl(Guid directoryId) => QueryHelpers.AddQueryString(
            $"https://{MicrosoftHttp.Host}/{directoryId}/v2.0/adminconsent",
            new Dictionary<string, string?>
            {
                ["client_id"] = Registration.ClientId,
                ["scope"] = string.Join(' ', Scopes),
                ["redirect_uri"] = Registration.RedirectUri + "/approved",
            });

        public async Task<MicrosoftSignIn> StartAsync(Guid directoryId, CancellationToken ct = default)
        {
            var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var url = await Client(directoryId).GetAuthorizationRequestUrl(Scopes)
                .WithPkce(out var verifier)
                .WithPrompt(Prompt.SelectAccount)
                .ExecuteAsync(ct);
            // The answer comes back after the #, which browsers send to no server, so the code is in no log.
            return new MicrosoftSignIn(QueryHelpers.AddQueryString(url.AbsoluteUri, new Dictionary<string, string?>
            {
                ["response_mode"] = "fragment",
                ["state"] = state,
            }), state, verifier);
        }

        public async Task<MicrosoftAccount> RedeemAsync(Guid directoryId, string code, string codeVerifier, CancellationToken ct = default)
        {
            byte[] cache = [];
            var client = Client(directoryId, saved: c => cache = c);
            AuthenticationResult result;
            try
            {
                result = await client.AcquireTokenByAuthorizationCode(Scopes, code).WithPkceCodeVerifier(codeVerifier).ExecuteAsync(ct);
            }
            catch (MsalServiceException e) when (e.ErrorCode == MsalError.InvalidGrantError)
            {
                Log(e);
                throw DomainException.Invalid("Microsoft did not accept this sign-in. Connect again.");
            }
            catch (Exception e) when (Unreachable(e, ct))
            {
                Log(e);
                throw DomainException.Conflict("Microsoft could not complete the sign-in. Try again later.");
            }

            if (!Guid.TryParse(result.TenantId, out var directory) || !Guid.TryParse(result.UniqueId, out var user)
                || result.Account?.HomeAccountId?.Identifier is not { Length: > 0 } account || cache.Length == 0)
                throw DomainException.Conflict("Microsoft did not say who signed in. Try again later.");

            RequireExactly(result.Scopes);
            var name = result.Account.Username;
            return new MicrosoftAccount(directory, user, string.IsNullOrWhiteSpace(name) || name.Length > 256 ? "Microsoft account" : name, new MicrosoftTokens(account, cache));
        }

        public async Task<MicrosoftAccess?> RefreshAsync(Guid directoryId, MicrosoftTokens tokens, bool renew, CancellationToken ct = default)
        {
            var cache = tokens.Cache;
            var client = Client(directoryId, tokens.Cache, c => cache = c);
            try
            {
                if (await client.GetAccountAsync(tokens.AccountId) is not { } account) return null;
                var result = await client.AcquireTokenSilent(Scopes, account).WithForceRefresh(renew).ExecuteAsync(ct);
                RequireExactly(result.Scopes);
                return new MicrosoftAccess(result.AccessToken, tokens with { Cache = cache });
            }
            catch (MsalUiRequiredException e)
            {
                Log(e); // withdrawn at Microsoft, a new password, or the firm's own sign-in rules
                return null;
            }
            catch (Exception e) when (Unreachable(e, ct))
            {
                Log(e);
                throw DomainException.Conflict("Microsoft could not be reached. Try again later.");
            }
        }

        /// <summary>Less would not work; more means the registration or the firm's approval is too wide, and that token is not kept.</summary>
        private void RequireExactly(IEnumerable<string> granted)
        {
            var got = granted.Select(s => s.StartsWith(Graph, StringComparison.OrdinalIgnoreCase) ? s[Graph.Length..] : s)
                .Except(SignInScopes, StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (got.SetEquals(Permissions)) return;
            log.LogError("Microsoft gave other permissions than asked for: {Permissions}", string.Join(' ', got.Order()));
            throw DomainException.Conflict(got.IsSupersetOf(Permissions)
                ? "Microsoft gave Midiora more access than it asks for, so nothing was stored. Ask your firm's IT to approve only the two permissions."
                : "Midiora did not get both permissions. Ask your firm's IT to approve Midiora first.");
        }

        private static bool Unreachable(Exception e, CancellationToken ct) =>
            e is MsalException or HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested);

        /// <summary>Only Microsoft's error code and reference: its messages can hold names and addresses.</summary>
        private void Log(Exception e) => log.LogWarning("Microsoft sign-in failed: {Type} {Code} {Status} {Correlation}", e.GetType().Name,
            (e as MsalException)?.ErrorCode, (e as MsalServiceException)?.StatusCode, (e as MsalException)?.CorrelationId);

        /// <summary>One client per person and call, so nobody's tokens are ever in memory next to someone else's.</summary>
        private IConfidentialClientApplication Client(Guid directoryId, byte[]? cache = null, Action<byte[]>? saved = null)
        {
            var client = ConfidentialClientApplicationBuilder.Create(Registration.ClientId)
                .WithAuthority(AzureCloudInstance.AzurePublic, directoryId)
                .WithInstanceDiscovery(false) // Microsoft's own cloud, and no other
                .WithRedirectUri(Registration.RedirectUri.AbsoluteUri)
                .WithCertificate(Registration.Certificate)
                .WithHttpClientFactory(http)
                .WithLegacyCacheCompatibility(false)
                .Build();
            client.UserTokenCache.SetBeforeAccess(a => a.TokenCache.DeserializeMsalV3(cache, shouldClearExistingCache: true));
            client.UserTokenCache.SetAfterAccess(a =>
            {
                if (!a.HasStateChanged) return;
                cache = a.TokenCache.SerializeMsalV3();
                saved?.Invoke(cache);
            });
            return client;
        }
    }
}
