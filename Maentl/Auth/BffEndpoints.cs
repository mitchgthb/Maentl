using System.Security.Claims;
using System.Text.Encodings.Web;
using Maentl.Hubs;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;

namespace Maentl.Auth
{
    /// <summary>
    /// Session endpoints for the web app. The browser only ever holds the HttpOnly session
    /// cookie; no token reaches JavaScript.
    /// </summary>
    public static class BffEndpoints
    {
        public sealed record LoginRequest(string Email, string Password);
        public sealed record CodeRequest(string Code);
        public sealed record InvitationRequest(Guid UserId, string Token, string Password);
        public sealed record LoginResponse(string Status);
        public sealed record SessionUser(
            Guid Id, string Name, string Email, string[] Roles, string[] Permissions, Guid? TenantId, bool Mfa, bool MfaEnrolled, bool HasPasskey, string[] Features);
        public sealed record MfaSetupResponse(string SharedKey, string AuthenticatorUri);
        public sealed record MfaEnabledResponse(string[] RecoveryCodes);

        // Same answer for every failure, so the response does not reveal whether an account exists or is locked.
        internal static IResult SignInFailed() => Results.Problem(
            title: "Sign-in failed. Check your details or try again later.",
            statusCode: StatusCodes.Status401Unauthorized);

        public static void MapBffEndpoints(this IEndpointRouteBuilder app)
        {
            var bff = app.MapGroup("/bff").WithTags("Bff");

            var login = bff.MapGroup("/login").AllowAnonymous().RequireRateLimiting(RateLimits.Auth);
            login.MapPost("/", LoginAsync).WithName("bffLogin");
            login.MapPost("/mfa", LoginMfaAsync).WithName("bffLoginMfa");
            login.MapPost("/recovery", LoginRecoveryAsync).WithName("bffLoginRecovery");

            bff.MapPost("/invitation", AcceptInvitationAsync).AllowAnonymous().RequireRateLimiting(RateLimits.Auth).WithName("bffInvitation");

            bff.MapGet("/user", GetUserAsync).AllowAnonymous().WithName("bffUser");
            bff.MapPost("/logout", LogoutAsync).RequireAuthorization(Policies.Session).WithName("bffLogout");

            var mfa = bff.MapGroup("/mfa").RequireAuthorization(Policies.Session).RequireRateLimiting(RateLimits.Auth);
            mfa.MapGet("/setup", MfaSetupAsync).WithName("bffMfaSetup");
            mfa.MapPost("/enable", MfaEnableAsync).WithName("bffMfaEnable");

            bff.MapPasskeyEndpoints();
        }

        internal static Claim MfaClaim() => new(AppClaims.AuthMethod, AppClaims.Mfa);

        // The Identity tables are not tenant-owned rows, so the automatic audit log does not see them.
        internal static AuditEvent Audit(HttpContext http, AppUser user, string action, string entityType, string? before, string? after) => new()
        {
            TenantId = user.TenantId,
            ActorUserId = user.Id,
            ActorEmail = user.Email,
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            Action = action,
            EntityType = entityType,
            EntityId = user.Id.ToString(),
            Before = before,
            After = after,
        };

        // Checked for whoever has no password to check, so that takes as long as a wrong one.
        private static readonly AppUser Nobody = new();
        private static readonly string NobodysPassword = new PasswordHasher<AppUser>().HashPassword(Nobody, Guid.NewGuid().ToString());

        private static async Task<IResult> LoginAsync(
            LoginRequest body, HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn, IPasswordHasher<AppUser> hasher, GuessLimit guesses)
        {
            // Same answer for every refusal; the limits keep oversized input away from the password hasher.
            if (string.IsNullOrWhiteSpace(body.Email) || string.IsNullOrEmpty(body.Password)
                || body.Email.Length > 256 || body.Email.Any(char.IsControl) || body.Password.Length > MaxPasswordLength) return SignInFailed();

            var from = http.Connection.RemoteIpAddress;
            var user = await users.FindByEmailAsync(body.Email);
            // Everything that refuses without looking at the password comes first, so every refusal hashes exactly once.
            if (user is not { PasswordHash: not null } || !await signIn.CanSignInAsync(user) || await users.IsLockedOutAsync(user)
                || !guesses.TryPassword(user.Id, from))
            {
                hasher.VerifyHashedPassword(Nobody, NobodysPassword, body.Password);
                return SignInFailed();
            }

            var result = await signIn.PasswordSignInAsync(user, body.Password, isPersistent: false, lockoutOnFailure: false);
            if (!result.RequiresTwoFactor && !result.Succeeded) return SignInFailed();
            guesses.PasswordWasRight(user.Id, from);
            // Password-only session: can reach /bff/mfa/* to enrol, nothing else (fallback policy needs amr=mfa).
            return Results.Ok(new LoginResponse(result.RequiresTwoFactor ? "mfa_required" : "mfa_enrollment_required"));
        }

        // The first password of an invited person. They are signed in with it at once, and set up MFA next.
        private static async Task<IResult> AcceptInvitationAsync(
            InvitationRequest body, HttpContext http, BL.Interfaces.IUserService service, SignInManager<AppUser> signIn)
        {
            if (http.User.Identity?.IsAuthenticated == true)
                return Results.Problem(title: "Someone is signed in in this browser. Sign out first.", statusCode: StatusCodes.Status409Conflict);

            if (string.IsNullOrEmpty(body.Password) || body.Password.Length > MaxPasswordLength)
                return Results.Problem(title: "Choose a password of 12 to 512 characters.", statusCode: StatusCodes.Status400BadRequest);
            var user = string.IsNullOrEmpty(body.Token) || body.Token.Length > 2048
                ? null : await service.AcceptInvitationAsync(body.UserId, body.Token, body.Password);
            if (user is null)
                return Results.Problem(title: "This invitation does not work any more. Ask your firm's admin for a new one.", statusCode: StatusCodes.Status400BadRequest);

            var result = await signIn.PasswordSignInAsync(user, body.Password, isPersistent: false, lockoutOnFailure: true);
            return result.Succeeded ? Results.Ok(new LoginResponse("mfa_enrollment_required")) : SignInFailed();
        }

        private static async Task<IResult> LoginMfaAsync(CodeRequest body, SignInManager<AppUser> signIn, GuessLimit guesses)
        {
            if (await signIn.GetTwoFactorAuthenticationUserAsync() is not { } user || !guesses.TryCode(user.Id)) return SignInFailed();
            var result = await signIn.TwoFactorAuthenticatorSignInAsync(Clean(body.Code), isPersistent: false, rememberClient: false);
            if (!result.Succeeded) return SignInFailed();
            guesses.CodeWasRight(user.Id);
            return Results.Ok(new LoginResponse("signed_in"));
        }

        private static async Task<IResult> LoginRecoveryAsync(CodeRequest body, SignInManager<AppUser> signIn)
        {
            var result = await signIn.TwoFactorRecoveryCodeSignInAsync(CleanRecoveryCode(body.Code));
            return result.Succeeded ? Results.Ok(new LoginResponse("signed_in")) : SignInFailed();
        }

        private static async Task<IResult> GetUserAsync(HttpContext http, UserManager<AppUser> users, BL.Access.IAccessService access, IConfiguration config)
        {
            if (http.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();

            var user = await users.GetUserAsync(http.User);
            // Null for a deactivated user or firm: the session counts as signed out.
            if (user is null || await access.GetAsync() is not { } current) return Results.Unauthorized();

            return Results.Ok(new SessionUser(
                user.Id,
                user.DisplayName,
                user.Email ?? string.Empty,
                current.Roles.Select(r => r.ToString()).ToArray(),
                current.Permissions.Order().Select(p => p.ToString()).ToArray(), // what the web app shows; the API checks again
                http.User.GetTenantId(),
                Mfa: http.User.HasMfa(),
                MfaEnrolled: user.TwoFactorEnabled,
                HasPasskey: (await users.GetPasskeysAsync(user)).Count > 0,
                Features: Maentl.Features.WrongSuggestions.IsOn(config) ? [Maentl.Features.WrongSuggestions.Feature] : []));
        }

        // Closes the session itself, not only this browser's cookie: a copy of it stops working too.
        private static async Task<IResult> LogoutAsync(HttpContext http, SignInManager<AppUser> signIn, SessionGuard guard, LiveSessions live)
        {
            if (http.User.GetSessionId() is { } session)
            {
                await guard.CloseAsync(session);
                live.EndSession(session);
            }
            await signIn.SignOutAsync();
            return Results.NoContent();
        }

        private static async Task<IResult> MfaSetupAsync(
            HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn, UrlEncoder urlEncoder)
        {
            var user = await users.GetUserAsync(http.User);
            if (user is null) return Results.Unauthorized();
            if (user.TwoFactorEnabled)
                return Results.Problem(title: "MFA is already set up.", statusCode: StatusCodes.Status409Conflict);

            var key = await users.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(key))
            {
                // A new key ends all sessions of this person; this one goes on.
                await users.ResetAuthenticatorKeyAsync(user);
                await signIn.RefreshSignInAsync(user);
                key = await users.GetAuthenticatorKeyAsync(user);
            }

            const string issuer = "Midiora";
            var uri = $"otpauth://totp/{urlEncoder.Encode(issuer)}:{urlEncoder.Encode(user.Email!)}" +
                      $"?secret={key}&issuer={urlEncoder.Encode(issuer)}&digits=6";
            return Results.Ok(new MfaSetupResponse(key!, uri));
        }

        private static async Task<IResult> MfaEnableAsync(
            CodeRequest body, HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn, MaentlDbContext db)
        {
            var user = await users.GetUserAsync(http.User);
            if (user is null) return Results.Unauthorized();
            if (user.TwoFactorEnabled)
                return Results.Problem(title: "MFA is already set up.", statusCode: StatusCodes.Status409Conflict);

            var valid = await users.VerifyTwoFactorTokenAsync(
                user, users.Options.Tokens.AuthenticatorTokenProvider, Clean(body.Code));
            if (!valid)
                return Results.Problem(title: "The code is not valid or was used before. Wait for the next one, and check the time on your phone.",
                    statusCode: StatusCodes.Status400BadRequest);

            db.AuditEvents.Add(Audit(http, user, "Updated", "User", "{\"TwoFactorEnabled\":false}", "{\"TwoFactorEnabled\":true}"));
            await users.SetTwoFactorEnabledAsync(user, true);
            var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);

            // New session that counts as MFA (also rotates the cookie after the privilege change).
            await signIn.SignInWithClaimsAsync(user, isPersistent: false, [MfaClaim()]);
            return Results.Ok(new MfaEnabledResponse(codes?.ToArray() ?? []));
        }

        /// <summary>Longer than any password a person or manager would use; the hasher never sees more.</summary>
        private const int MaxPasswordLength = 512;

        /// <summary>Codes are short; anything longer is not a code and fails without being looked at.</summary>
        private const int MaxCodeLength = 32;

        // Authenticator codes: digits only, spaces and dashes the user typed are dropped.
        internal static string Clean(string? code) =>
            code is null || code.Length > MaxCodeLength ? string.Empty : code.Replace(" ", string.Empty).Replace("-", string.Empty);

        // Recovery codes are stored as "XXXXX-XXXXX": keep the dash, accept lowercase, spaces or a missing dash.
        internal static string CleanRecoveryCode(string? code)
        {
            if (code is null || code.Length > MaxCodeLength) return string.Empty;
            var compact = new string(code.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray())
                .ToUpperInvariant();
            return compact.Length == 10 ? $"{compact[..5]}-{compact[5..]}" : compact;
        }
    }

    /// <summary>
    /// CSRF defence on top of SameSite=Strict: every state-changing request must carry
    /// <c>X-CSRF: 1</c>. A cross-site form cannot set custom headers, and a cross-site
    /// script cannot either without a CORS preflight that our policy refuses.
    /// The OpenID Connect endpoints are exempt (native clients post standard forms there).
    /// </summary>
    public sealed class CsrfHeaderMiddleware(RequestDelegate next)
    {
        public const string HeaderName = "X-CSRF";

        public Task InvokeAsync(HttpContext http)
        {
            var method = http.Request.Method;
            var safe = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)
                       || Infrastructure.UnambiguousRequestMiddleware.IsLiveUpdate(http); // a WebSocket cannot carry the header; LiveUpdateOriginMiddleware checks who opens it

            // Bearer-token requests (desktop app, extension) are exempt: CSRF abuses the cookie a
            // browser attaches by itself, and no page can attach an Authorization header cross-site.
            var bearer = http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

            if (!safe && !bearer && !http.Request.Path.StartsWithSegments("/connect")
                      && http.Request.Headers[HeaderName] != "1")
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return http.Response.WriteAsJsonAsync(new { title = "Missing X-CSRF header." });
            }

            return next(http);
        }
    }
}
