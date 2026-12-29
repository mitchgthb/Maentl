using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Maentl.Auth
{
    /// <summary>
    /// Gives paired devices (desktop tray app, browser extension) their short access tokens, and nothing
    /// else: there is no way to turn a person's session or password into a token. The web app does not use
    /// tokens; it uses the session cookie.
    /// </summary>
    public static class OpenIddictSetup
    {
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
                    o.SetTokenEndpointUris("connect/token");
                    // Nobody needs to look these up: only this server reads its tokens.
                    o.SetConfigurationEndpointUris(Array.Empty<string>())
                     .SetJsonWebKeySetEndpointUris(Array.Empty<string>());

                    o.AllowCustomFlow(DeviceGrantType);
                    o.RegisterScopes(IngestScope);
                    o.SetAccessTokenLifetime(TimeSpan.FromMinutes(15));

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

            // Devices only ever use their own credential.
            static OpenIddictApplicationDescriptor Device(string id, string name) => new()
            {
                ClientId = id,
                DisplayName = name,
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Implicit,
                Permissions =
                {
                    Permissions.Endpoints.Token,
                    Permissions.Prefixes.GrantType + DeviceGrantType,
                    Permissions.Prefixes.Scope + IngestScope,
                },
            };

            foreach (var descriptor in new[] { Device(DesktopClientId, "Midiora desktop app"), Device(ExtensionClientId, "Midiora browser extension") })
            {
                if (await manager.FindByClientIdAsync(descriptor.ClientId!) is { } existing)
                    await manager.UpdateAsync(existing, descriptor);
                else
                    await manager.CreateAsync(descriptor);
            }
        }

        public static void MapOpenIddictEndpoints(this IEndpointRouteBuilder app)
        {
            app.MapPost("/connect/token", TokenAsync).AllowAnonymous().RequireRateLimiting(RateLimits.Devices).ExcludeFromDescription();
        }

        private static async Task<IResult> TokenAsync(HttpContext http, SignInManager<AppUser> signIn)
        {
            var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("Not an OpenID Connect request.");
            return request.GrantType == DeviceGrantType
                ? await DeviceTokenAsync(request, http.RequestServices.GetRequiredService<BL.Devices.IDeviceService>(), signIn)
                : Forbid(Errors.UnsupportedGrantType, "Grant type not supported.");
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

        private static IResult Forbid(string error, string description) => Results.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
            }),
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }
}
