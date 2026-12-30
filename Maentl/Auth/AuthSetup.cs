using System.Security.Claims;
using System.Threading.RateLimiting;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Maentl.Auth
{
    public static class AppClaims
    {
        public const string TenantId = "tenant_id";
        public const string DisplayName = "display_name";
        public const string AuthMethod = "amr";
        public const string Mfa = "mfa";

        /// <summary>The UserSession row this cookie belongs to.</summary>
        public const string SessionId = "sid";

        /// <summary>When the second factor was last given, in Unix seconds (see StepUp).</summary>
        public const string SecondFactorAt = "mfa_at";

        /// <summary>Set only in device tokens (desktop app, extension).</summary>
        public const string DeviceId = "device_id";
        public const string DeviceKind = "device_kind";
    }

    public static class Policies
    {
        /// <summary>Signed in with a password, MFA possibly still to be set up. Only for /bff/* session endpoints.</summary>
        public const string Session = "session";

        /// <summary>
        /// Sending captured activity: an enrolled, not revoked device with the "ingest" scope, or a
        /// user signed in with MFA; in both cases the user must be active and do work. Device tokens reach nothing else: they carry no MFA claim, so the
        /// default policy refuses them everywhere outside /api/ingest.
        /// </summary>
        public const string Ingest = "ingest";
    }

    public static class RateLimits
    {
        /// <summary>Signing in, codes, invitations and pairing.</summary>
        public const string Auth = "auth";
        /// <summary>Devices asking for a token, each about every 15 minutes. Apart, so they never use up the sign-ins of their office.</summary>
        public const string Devices = "devices";

        // Per connection, and a whole office can be behind one: at nine o'clock 100 people send 200 requests (password
        // and code). Guessing is stopped per person (GuessLimit).
        public const int AuthPerMinute = 300;
        public const int DevicesPerMinute = 300;
    }

    public static class AuthSchemes
    {
        /// <summary>Picks the bearer token (desktop app, extension) or the session cookie (browser).</summary>
        public const string CookieOrBearer = "cookie-or-bearer";
    }

    public static class ClaimsPrincipalExtensions
    {
        public static string GetEmail(this ClaimsPrincipal user) =>
            user.FindFirstValue(Claims.Email) ?? throw new InvalidOperationException("No email claim.");

        public static Guid GetUserId(this ClaimsPrincipal user) =>
            Guid.Parse(user.FindFirstValue(Claims.Subject) ?? throw new InvalidOperationException("No subject claim."));

        public static Guid? GetTenantId(this ClaimsPrincipal user) =>
            Guid.TryParse(user.FindFirstValue(AppClaims.TenantId), out var id) ? id : null;

        public static bool HasMfa(this ClaimsPrincipal user) =>
            user.HasClaim(AppClaims.AuthMethod, AppClaims.Mfa);

        public static Guid? GetSessionId(this ClaimsPrincipal user) =>
            Guid.TryParse(user.FindFirstValue(AppClaims.SessionId), out var id) ? id : null;

        public static Guid? GetDeviceId(this ClaimsPrincipal user) =>
            Guid.TryParse(user.FindFirstValue(AppClaims.DeviceId), out var id) ? id : null;
    }

    /// <summary>Tenant and user of the current HTTP request, from the authenticated principal only.</summary>
    public sealed class RequestTenantProvider(IHttpContextAccessor accessor) : ITenantProvider, ITenantOverride
    {
        private (Guid TenantId, Guid? UserId, string? Email)? _actingAs;

        private ClaimsPrincipal? User =>
            accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user : null;

        public void ActAs(Guid tenantId, Guid? userId, string? userEmail)
        {
            if (User is not null) throw new InvalidOperationException("A signed-in request already has a tenant.");
            _actingAs = (tenantId, userId, userEmail);
        }

        public Guid? TenantId => _actingAs?.TenantId ?? User?.GetTenantId();

        public Guid? UserId => _actingAs is { } a ? a.UserId : Guid.TryParse(User?.FindFirstValue(Claims.Subject), out var id) ? id : null;

        public string? UserEmail => _actingAs is { } a ? a.Email : User?.FindFirstValue(Claims.Email);

        public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    }

    /// <summary>
    /// Adds tenant and display name to the session cookie and tokens. No roles: what someone may do is
    /// read from the database on every request (BL.Access), never from something issued earlier.
    /// </summary>
    public sealed class AppClaimsPrincipalFactory(
        UserManager<AppUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        IOptions<IdentityOptions> options)
        : UserClaimsPrincipalFactory<AppUser, IdentityRole<Guid>>(userManager, roleManager, options)
    {
        protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
        {
            var identity = await base.GenerateClaimsAsync(user);
            identity.AddClaim(new Claim(AppClaims.TenantId, user.TenantId.ToString()));
            identity.AddClaim(new Claim(AppClaims.DisplayName, user.DisplayName));
            if (!identity.HasClaim(c => c.Type == Claims.Email) && user.Email is not null)
                identity.AddClaim(new Claim(Claims.Email, user.Email));
            return identity;
        }
    }

    /// <summary>Deactivated users and users of deactivated firms cannot sign in.</summary>
    public sealed class AppSignInManager(
        UserManager<AppUser> userManager,
        IHttpContextAccessor contextAccessor,
        IUserClaimsPrincipalFactory<AppUser> claimsFactory,
        IOptions<IdentityOptions> optionsAccessor,
        ILogger<SignInManager<AppUser>> logger,
        Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider schemes,
        IUserConfirmation<AppUser> confirmation,
        MaentlDbContext db)
        : SignInManager<AppUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
    {
        public override async Task<bool> CanSignInAsync(AppUser user)
        {
            if (!user.IsActive) return false;
            var tenant = await db.Tenants.FindAsync(user.TenantId);
            return tenant is { IsActive: true } && await base.CanSignInAsync(user);
        }
    }

    public sealed class IngestRequirement : IAuthorizationRequirement;

    /// <summary>
    /// A device token must have the ingest scope and belong to a device that is still enrolled
    /// (checked in the database on every request, so revoking works at once). Without a device,
    /// the caller must be a user who signed in with MFA.
    /// </summary>
    public sealed class IngestRequirementHandler(BL.Devices.IDeviceService devices, BL.Access.IAccessService access) : AuthorizationHandler<IngestRequirement>
    {
        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, IngestRequirement requirement)
        {
            var user = context.User;
            if (!await access.CanAsync(Permission.OwnWork)) return;
            if (user.GetDeviceId() is { } deviceId)
            {
                if (OpenIddict.Abstractions.OpenIddictExtensions.HasScope(user, OpenIddictSetup.IngestScope)
                    && await devices.IsActiveAsync(deviceId))
                    context.Succeed(requirement);
                return;
            }
            if (user.HasMfa()) context.Succeed(requirement);
        }
    }

    public static class AuthServiceCollectionExtensions
    {
        /// <summary>Where people open the web app. The first is the one that goes in links.</summary>
        public static string[] WebAppOrigins(IConfiguration config, string domain) =>
            config.GetSection("Passkeys:Origins").Get<string[]>() is { Length: > 0 } origins ? origins : [$"https://{domain}"];

        public static IServiceCollection AddAppAuth(this IServiceCollection services, IWebHostEnvironment env, IConfiguration config)
        {
            services.AddHttpContextAccessor();
            services.TryAddSingleton(TimeProvider.System);
            services.AddScoped<RequestTenantProvider>();
            services.AddScoped<ITenantProvider>(sp => sp.GetRequiredService<RequestTenantProvider>());
            services.AddScoped<ITenantOverride>(sp => sp.GetRequiredService<RequestTenantProvider>());

            // Identity: users, PBKDF2 password hashing, lockout, TOTP authenticator.
            services.AddIdentity<AppUser, IdentityRole<Guid>>(o =>
                {
                    // NIST SP 800-63B: length over composition rules.
                    o.Password.RequiredLength = 12;
                    o.Password.RequiredUniqueChars = 4;
                    o.Password.RequireDigit = false;
                    o.Password.RequireLowercase = false;
                    o.Password.RequireUppercase = false;
                    o.Password.RequireNonAlphanumeric = false;

                    o.Lockout.AllowedForNewUsers = true;
                    o.Lockout.MaxFailedAccessAttempts = 5;
                    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

                    o.User.RequireUniqueEmail = true;

                    // Same claim types as the tokens OpenIddict issues.
                    o.ClaimsIdentity.UserIdClaimType = Claims.Subject;
                    o.ClaimsIdentity.UserNameClaimType = Claims.Name;
                    o.ClaimsIdentity.RoleClaimType = Claims.Role;
                    o.ClaimsIdentity.EmailClaimType = Claims.Email;
                })
                .AddEntityFrameworkStores<MaentlDbContext>()
                .AddUserStore<ProtectedSecretsUserStore>() // recovery codes as hashes only, authenticator secrets encrypted
                .AddSignInManager<AppSignInManager>()
                .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
                .AddPasswordValidator<EasyPasswords>()
                .AddDefaultTokenProviders()
                .AddTokenProvider<SingleUseAuthenticatorProvider>(TokenOptions.DefaultAuthenticatorProvider); // each code works once

            // Invitations are the only use of these tokens.
            services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = BL.Services.UserService.InvitationLifetime);

            // Browser session: one HttpOnly, Secure, SameSite=Strict, host-only cookie.
            services.ConfigureApplicationCookie(o =>
            {
                o.Cookie.Name = "__Host-maentl";
                o.Cookie.HttpOnly = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.Path = "/";
                o.ExpireTimeSpan = TimeSpan.FromMinutes(30); // idle timeout
                o.SlidingExpiration = true;

                // An API answers 401/403; it never redirects to a login page.
                o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };

                // A new sign-in opens a session in the database, with an absolute end. Renewing the
                // cookie of a session that has one (step-up) keeps it.
                o.Events.OnSigningIn = async ctx =>
                {
                    if (ctx.Principal?.Identity is not ClaimsIdentity identity || ctx.Principal.GetSessionId() is not null) return;
                    if (ctx.Principal.GetTenantId() is not { } tenantId) throw new InvalidOperationException("A session needs a firm.");
                    var session = await ctx.HttpContext.RequestServices.GetRequiredService<SessionGuard>().OpenAsync(tenantId, ctx.Principal.GetUserId());
                    identity.AddClaim(new Claim(AppClaims.SessionId, session.Id.ToString()));
                    // A new session with MFA means the second factor was given just now.
                    if (ctx.Principal.HasMfa()) identity.AddClaim(StepUp.Now(ctx.HttpContext.RequestServices.GetRequiredService<TimeProvider>()));
                };
                var validateStamp = o.Events.OnValidatePrincipal;
                o.Events.OnValidatePrincipal = async ctx =>
                {
                    // On every request, so nobody keeps a session that was ended a moment ago.
                    if (ctx.Principal is null || !await ctx.HttpContext.RequestServices.GetRequiredService<SessionGuard>().IsCurrentAsync(ctx.Principal))
                    {
                        ctx.RejectPrincipal();
                        await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                        return;
                    }
                    await validateStamp(ctx);
                };
            });

            services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, o =>
            {
                o.Cookie.Name = "__Host-maentl-2fa";
                o.Cookie.HttpOnly = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.Path = "/";
                o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            });

            // Whether a session still counts is checked on every request (SessionGuard). This only
            // refreshes the name and address in the cookie now and then.
            services.Configure<SecurityStampValidatorOptions>(o =>
            {
                o.ValidationInterval = TimeSpan.FromMinutes(5);
                o.OnRefreshingPrincipal = ctx =>
                {
                    // Keep what belongs to the session and not to the user when the principal is rebuilt.
                    foreach (var type in new[] { AppClaims.AuthMethod, AppClaims.SessionId, AppClaims.SecondFactorAt })
                        if (ctx.CurrentPrincipal?.FindFirst(type) is { } claim && ctx.NewPrincipal?.Identity is ClaimsIdentity identity && !identity.HasClaim(c => c.Type == type))
                            identity.AddClaim(new Claim(type, claim.Value));
                    return Task.CompletedTask;
                };
            });

            // Passkeys: only for this site, only from its own pages, and always with the device's own
            // check (fingerprint, face or PIN), which makes one a complete sign-in of two factors.
            var passkeyDomain = config["Passkeys:ServerDomain"];
            if (string.IsNullOrWhiteSpace(passkeyDomain))
                passkeyDomain = OpenIddictSetup.IsLocal(env) ? "localhost" : throw new InvalidOperationException("Passkeys:ServerDomain is not set (the host name of the web app).");
            var passkeyOrigins = WebAppOrigins(config, passkeyDomain);
            services.Configure<IdentityPasskeyOptions>(o =>
            {
                o.ServerDomain = passkeyDomain;
                o.UserVerificationRequirement = "required";
                o.ResidentKeyRequirement = "required"; // signs in without typing an e-mail address
                o.AuthenticatorTimeout = TimeSpan.FromMinutes(2);
                o.ValidateOrigin = ctx => ValueTask.FromResult(!ctx.CrossOrigin && passkeyOrigins.Contains(ctx.Origin, StringComparer.Ordinal));
            });

            // Cookie keys survive restarts and are shared between instances, encrypted in the database.
            services.AddKeyProtection(env, config);

            services.AddOpenIddictServer(env, config);

            // Browser requests use the cookie; desktop app and extension send a bearer token.
            services.AddAuthentication(o =>
                {
                    o.DefaultScheme = AuthSchemes.CookieOrBearer;
                    o.DefaultAuthenticateScheme = AuthSchemes.CookieOrBearer;
                    o.DefaultChallengeScheme = AuthSchemes.CookieOrBearer;
                    o.DefaultForbidScheme = AuthSchemes.CookieOrBearer;
                })
                .AddPolicyScheme(AuthSchemes.CookieOrBearer, "Cookie or bearer token", o =>
                {
                    o.ForwardDefaultSelector = ctx =>
                        ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                            ? OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme
                            : IdentityConstants.ApplicationScheme;
                });

            // Deny by default: an endpoint without a rule of its own is closed to everyone. The default
            // policy (MFA and a tenant) applies underneath every [RequirePermission].
            static AuthorizationPolicyBuilder FullAccess(AuthorizationPolicyBuilder p) => p
                .RequireAuthenticatedUser()
                .RequireClaim(AppClaims.AuthMethod, AppClaims.Mfa)
                .RequireClaim(AppClaims.TenantId);

            services.AddAuthorizationBuilder()
                .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireAssertion(_ => false).Build())
                .SetDefaultPolicy(FullAccess(new AuthorizationPolicyBuilder()).Build())
                .AddPolicy(Policies.Session, p => p.RequireAuthenticatedUser())
                .AddPolicy(Policies.Ingest, p => p
                    .RequireAuthenticatedUser()
                    .RequireClaim(AppClaims.TenantId)
                    .AddRequirements(new IngestRequirement()));
            services.AddScoped<SessionGuard>();
            services.AddSingleton<GuessLimit>();
            services.AddScoped<BL.Access.IAccessService, BL.Access.AccessService>();
            services.AddScoped<IAuthorizationHandler, PermissionHandler>();
            services.AddSingleton<IAuthorizationHandler, StepUpHandler>();
            services.AddSingleton<IAuthorizationMiddlewareResultHandler, StepUpResultHandler>();
            services.AddScoped<IAuthorizationHandler, IngestRequirementHandler>();

            // Limits on sign-in and token endpoints, per connection (ClientNetwork).
            static RateLimitPartition<string> PerMinute(HttpContext http, int permits) => RateLimitPartition.GetFixedWindowLimiter(
                ClientNetwork.Of(http.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
            var auth = config.GetValue("RateLimits:AuthPerMinute", RateLimits.AuthPerMinute);
            var devices = config.GetValue("RateLimits:DevicesPerMinute", RateLimits.DevicesPerMinute);
            services.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                o.OnRejected = async (refused, _) =>
                {
                    refused.HttpContext.Response.Headers.RetryAfter = "60";
                    await refused.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
                    {
                        HttpContext = refused.HttpContext,
                        ProblemDetails = new() { Status = StatusCodes.Status429TooManyRequests, Title = "Too many tries from your network. Wait a minute and try again." },
                    });
                };
                o.AddPolicy(RateLimits.Auth, http => PerMinute(http, auth));
                o.AddPolicy(RateLimits.Devices, http => PerMinute(http, devices));
            });

            return services;
        }
    }
}
