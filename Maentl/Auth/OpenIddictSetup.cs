using System.Collections.Immutable;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Primitives;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Maentl.Auth
{
    /// <summary>
    /// OpenID Connect server for the native clients (desktop tray app, browser extension):
    /// authorization code + PKCE, short access tokens, rotating refresh tokens.
    /// The web app does not use tokens; it uses the session cookie.
    /// </summary>
    public static class OpenIddictSetup
    {
        public const string ApiScope = "api";
        public const string DesktopClientId = "maentl-desktop";
        public const string ExtensionClientId = "maentl-extension";

        /// <summary>Scope of device tokens: sending captured activity, nothing else.</summary>
        public const string IngestScope = "ingest";

        /// <summary>
        /// Enrolled devices exchange their own credential (tenant_id, device_id, device_secret) for a
        /// short-lived access token. No user password or MFA code ever lives on the device.
        /// </summary>
        public const string DeviceGrantType = "urn:midiora:params:oauth:grant-type:device_credential";

        /// <summary>Environments where throwaway signing keys and plain HTTP are acceptable.</summary>
        public static bool IsLocal(IWebHostEnvironment env) =>
            env.IsDevelopment() || env.IsEnvironment("Testing") || Maentl.Infrastructure.BuildTime.GeneratingOpenApi;

        public static IServiceCollection AddOpenIddictServer(this IServiceCollection services, IWebHostEnvironment env, IConfiguration config)
        {
            services.AddOpenIddict()
                .AddCore(o => o.UseEntityFrameworkCore().UseDbContext<MaentlDbContext>())
                .AddServer(o =>
                {
                    o.SetAuthorizationEndpointUris("connect/authorize")
                     .SetTokenEndpointUris("connect/token");

                    o.AllowAuthorizationCodeFlow()
                     .RequireProofKeyForCodeExchange()
                     .AllowRefreshTokenFlow()
                     .AllowCustomFlow(DeviceGrantType);

                    o.RegisterScopes(Scopes.OfflineAccess, ApiScope, IngestScope);

                    o.SetAccessTokenLifetime(TimeSpan.FromMinutes(15))
                     .SetRefreshTokenLifetime(TimeSpan.FromDays(14));

                    if (IsLocal(env))
                    {
                        o.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
                    }
                    else
                    {
                        // Real keys come from the secret store; never generated at runtime.
                        o.AddSigningCertificate(LoadCertificate(config, "OpenIddict:SigningCertificate"))
                         .AddEncryptionCertificate(LoadCertificate(config, "OpenIddict:EncryptionCertificate"));
                    }

                    var aspNetCore = o.UseAspNetCore()
                        .EnableAuthorizationEndpointPassthrough()
                        .EnableTokenEndpointPassthrough();
                    if (IsLocal(env))
                        aspNetCore.DisableTransportSecurityRequirement();
                })
                .AddValidation(o =>
                {
                    o.UseLocalServer();
                    o.UseAspNetCore();
                });

            return services;
        }

        internal static X509Certificate2 LoadCertificate(IConfiguration config, string section)
        {
            var path = config[$"{section}:Path"];
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException($"{section}:Path is not configured.");
            return X509CertificateLoader.LoadPkcs12FromFile(path, config[$"{section}:Password"]);
        }

        /// <summary>Registers (or updates) the first-party native clients. Safe to run on every start.</summary>
        public static async Task RegisterClientsAsync(IServiceProvider services, IConfiguration config)
        {
            var manager = services.GetRequiredService<IOpenIddictApplicationManager>();

            var desktop = new OpenIddictApplicationDescriptor
            {
                ClientId = DesktopClientId,
                DisplayName = "Midiora desktop app",
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Implicit, // our own app: no consent screen
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken,
                    Permissions.Prefixes.GrantType + DeviceGrantType,
                    Permissions.ResponseTypes.Code,
                    Permissions.Prefixes.Scope + ApiScope,
                    Permissions.Prefixes.Scope + Scopes.OfflineAccess,
                    Permissions.Prefixes.Scope + IngestScope,
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange },
            };
            desktop.RedirectUris.Add(new Uri(config["OpenIddict:DesktopRedirectUri"] ?? "http://127.0.0.1:53712/callback"));

            // The extension only ever uses its device credential.
            var extension = new OpenIddictApplicationDescriptor
            {
                ClientId = ExtensionClientId,
                DisplayName = "Midiora browser extension",
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Implicit,
                Permissions =
                {
                    Permissions.Endpoints.Token,
                    Permissions.Prefixes.GrantType + DeviceGrantType,
                    Permissions.Prefixes.Scope + IngestScope,
                },
            };

            foreach (var descriptor in new[] { desktop, extension })
            {
                if (await manager.FindByClientIdAsync(descriptor.ClientId!) is { } existing)
                    await manager.UpdateAsync(existing, descriptor);
                else
                    await manager.CreateAsync(descriptor);
            }
        }

        public static void MapOpenIddictEndpoints(this IEndpointRouteBuilder app)
        {
            app.MapMethods("/connect/authorize", [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync).AllowAnonymous().ExcludeFromDescription();
            app.MapPost("/connect/token", TokenAsync).AllowAnonymous().RequireRateLimiting(RateLimits.Auth).ExcludeFromDescription();
        }

        // The user signs in through the web app (password + MFA); the cookie then authorizes the native client.
        private static async Task<IResult> AuthorizeAsync(HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn)
        {
            var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("Not an OpenID Connect request.");

            var session = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if (!session.Succeeded || !session.Principal.HasMfa())
            {
                var parameters = http.Request.HasFormContentType
                    ? http.Request.Form.Select(p => KeyValuePair.Create(p.Key, p.Value))
                    : http.Request.Query.Select(p => KeyValuePair.Create(p.Key, p.Value));
                var returnUrl = http.Request.PathBase + http.Request.Path + QueryString.Create(parameters);
                return Results.Redirect("/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
            }

            var user = await users.GetUserAsync(session.Principal);
            if (user is null || !await signIn.CanSignInAsync(user))
                return Forbid(Errors.AccessDenied, "The user cannot sign in.");

            var principal = await CreateTokenPrincipalAsync(signIn, user, session.Principal.GetSessionId(), request.GetScopes());
            return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        // Code and refresh-token exchanges: re-check the user every time, so deactivation or a
        // password change (new security stamp) stops refresh tokens from working. So does the end of the
        // session they came from.
        private static async Task<IResult> TokenAsync(HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn)
        {
            var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("Not an OpenID Connect request.");
            if (request.GrantType == DeviceGrantType)
                return await DeviceTokenAsync(request, http.RequestServices.GetRequiredService<BL.Devices.IDeviceService>(), signIn);
            if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
                return Forbid(Errors.UnsupportedGrantType, "Grant type not supported.");

            var result = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            var user = result.Principal is null ? null : await users.FindByIdAsync(result.Principal.GetClaim(Claims.Subject) ?? "");
            if (user is null || !await signIn.CanSignInAsync(user)
                || !await http.RequestServices.GetRequiredService<SessionGuard>().IsCurrentAsync(result.Principal!))
            {
                return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
            }

            var principal = await CreateTokenPrincipalAsync(signIn, user, result.Principal!.GetSessionId(), result.Principal!.GetScopes());
            return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        // A device token: the user it belongs to, the device, and only the ingest scope. It has no
        // MFA claim, so it opens /api/ingest and nothing else. No refresh token: the device asks
        // again with its credential, which is re-checked (revoked device, deactivated user) each time.
        private static async Task<IResult> DeviceTokenAsync(
            OpenIddictRequest request, BL.Devices.IDeviceService devices, SignInManager<AppUser> signIn)
        {
            static IResult Refused() => Forbid(Errors.InvalidGrant, "The device is not enrolled or was revoked. Pair it again in Midiora.");

            if (!Guid.TryParse((string?)request["tenant_id"], out var tenantId)
                || !Guid.TryParse((string?)request["device_id"], out var deviceId)
                || (string?)request["device_secret"] is not { Length: > 0 and <= 200 } secret)
                return Refused();

            var match = await devices.AuthenticateAsync(tenantId, deviceId, secret);
            if (match is null || !await signIn.CanSignInAsync(match.User)) return Refused();

            var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
            identity.SetClaim(Claims.Subject, match.User.Id.ToString())
                    .SetClaim(Claims.Email, match.User.Email)
                    .SetClaim(Claims.Name, match.User.DisplayName)
                    .SetClaim(AppClaims.TenantId, tenantId.ToString())
                    .SetClaim(AppClaims.DeviceId, match.Device.Id.ToString())
                    .SetClaim(AppClaims.DeviceKind, match.Device.Kind.ToString());
            identity.SetScopes(IngestScope);
            identity.SetDestinations(_ => [Destinations.AccessToken]);
            return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        private static async Task<ClaimsPrincipal> CreateTokenPrincipalAsync(
            SignInManager<AppUser> signIn, AppUser user, Guid? sessionId, ImmutableArray<string> requestedScopes)
        {
            var principal = await signIn.CreateUserPrincipalAsync(user);
            var identity = (ClaimsIdentity)principal.Identity!;

            // Tokens are only issued after a password + MFA sign-in.
            identity.SetClaim(AppClaims.AuthMethod, AppClaims.Mfa);
            identity.SetClaim(AppClaims.SessionId, (sessionId ?? throw new InvalidOperationException("No session.")).ToString());
            identity.SetClaim(AppClaims.SessionHash, SessionGuard.Hash(user.SecurityStamp!));
            identity.SetScopes(requestedScopes.Intersect([ApiScope, Scopes.OfflineAccess]));
            identity.SetDestinations(claim => claim.Type switch
            {
                "AspNet.Identity.SecurityStamp" => [], // kept inside the refresh token only
                Claims.Subject or Claims.Name or Claims.Email
                    or AppClaims.TenantId or AppClaims.DisplayName or AppClaims.AuthMethod or AppClaims.SessionId or AppClaims.SessionHash => [Destinations.AccessToken],
                _ => [],
            });
            return principal;
        }

        private static IResult Forbid(string error, string description) => Results.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
            }),
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }
}
