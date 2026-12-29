using System.Buffers.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DTO;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.Auth
{
    /// <summary>
    /// Passkeys (WebAuthn, by ASP.NET Core Identity) and giving the second factor again (step-up). A
    /// passkey is bound to this site by the browser, so it cannot be given away on a fake one. The
    /// authenticator app stays: it is the way back in when a passkey is lost.
    /// The challenge travels in the short-lived __Host-maentl-2fa cookie and is used once.
    /// </summary>
    public static partial class PasskeyEndpoints
    {
        [GeneratedRegex(TextPatterns.Line, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex LineRegex();

        public sealed record PasskeyRequest(JsonElement Credential);
        public sealed record NewPasskeyRequest(string Name, JsonElement Credential);
        public sealed record PasskeyResponse(string Id, string Name, DateTimeOffset CreatedAt);

        public const int MaxPasskeys = 10;
        private const int MaxBody = 32 * 1024;

        public static void MapPasskeyEndpoints(this RouteGroupBuilder bff)
        {
            var limit = new RequestSizeLimitAttribute(MaxBody);

            var login = bff.MapGroup("/login/passkey").AllowAnonymous().RequireRateLimiting(RateLimits.Auth).WithMetadata(limit);
            login.MapPost("/options", LoginOptionsAsync).WithName("bffPasskeyLoginOptions");
            login.MapPost("/", LoginAsync).WithName("bffPasskeyLogin");

            var stepUp = bff.MapGroup("/step-up").RequireAuthorization().RequireRateLimiting(RateLimits.Auth).WithMetadata(limit);
            stepUp.MapPost("/", StepUpCodeAsync).WithName("bffStepUp");
            stepUp.MapPost("/passkey/options", StepUpOptionsAsync).WithName("bffStepUpPasskeyOptions");
            stepUp.MapPost("/passkey", StepUpPasskeyAsync).WithName("bffStepUpPasskey");

            var mine = bff.MapGroup("/passkeys").RequireAuthorization().WithMetadata(limit);
            mine.MapGet("/", ListAsync).WithName("bffPasskeys");
            mine.MapPost("/options", AddOptionsAsync).RequireAuthorization(new RequireStepUpAttribute()).WithName("bffPasskeyOptions");
            mine.MapPost("/", AddAsync).RequireAuthorization(new RequireStepUpAttribute()).WithName("bffPasskeyAdd");
            mine.MapDelete("/{id}", RemoveAsync).RequireAuthorization(new RequireStepUpAttribute()).WithName("bffPasskeyRemove");
        }

        private static IResult Json(string json) => Results.Text(json, "application/json");

        private static IResult NotConfirmed(string title) => Results.Problem(title: title, statusCode: StatusCodes.Status400BadRequest);

        // ---------- Signing in ----------

        // No e-mail address is asked, so nobody learns here who has an account or a passkey.
        private static async Task<IResult> LoginOptionsAsync(SignInManager<AppUser> signIn) =>
            Json(await signIn.MakePasskeyRequestOptionsAsync(null));

        private static async Task<IResult> LoginAsync(PasskeyRequest body, UserManager<AppUser> users, SignInManager<AppUser> signIn)
        {
            if (await VerifyAsync(body.Credential, users, signIn) is not { } user) return BffEndpoints.SignInFailed();
            // Not stopped by wrong passwords or codes: a passkey cannot be guessed, so this is the way in while someone else is trying.
            if (!await signIn.CanSignInAsync(user)) return BffEndpoints.SignInFailed();

            // Both factors in one: having the device, and its check of who holds it.
            await signIn.SignInWithClaimsAsync(user, isPersistent: false, [BffEndpoints.MfaClaim()]);
            return Results.Ok(new BffEndpoints.LoginResponse("signed_in"));
        }

        /// <summary>Whose passkey this is, when the answer to our challenge is right. Null otherwise.</summary>
        private static async Task<AppUser?> VerifyAsync(JsonElement credential, UserManager<AppUser> users, SignInManager<AppUser> signIn)
        {
            if (credential.ValueKind != JsonValueKind.Object) return null;
            PasskeyAssertionResult<AppUser> result;
            try
            {
                result = await signIn.PerformPasskeyAssertionAsync(credential.GetRawText());
            }
            catch (InvalidOperationException)
            {
                return null; // no challenge was asked for, or it expired
            }
            if (!result.Succeeded || !result.Passkey.IsUserVerified) return null;
            // Keeps the counter that gives a copied key away.
            return (await users.AddOrUpdatePasskeyAsync(result.User, result.Passkey)).Succeeded ? result.User : null;
        }

        // ---------- Step-up ----------

        // Not with a recovery code: those are for signing in without the phone.
        private static async Task<IResult> StepUpCodeAsync(
            BffEndpoints.CodeRequest body, HttpContext http, UserManager<AppUser> users, TimeProvider time, GuessLimit guesses)
        {
            const string wrong = "The code is not valid or was used before. Wait for the next one. After several wrong codes, wait 15 minutes.";
            var user = await users.GetUserAsync(http.User);
            if (user is null) return Results.Unauthorized();

            // Counted together with the codes at sign-in, so a stolen session cannot keep guessing.
            if (await users.IsLockedOutAsync(user) || !guesses.TryCode(user.Id)) return NotConfirmed(wrong);
            if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, BffEndpoints.Clean(body.Code)))
            {
                await users.AccessFailedAsync(user);
                return NotConfirmed(wrong);
            }
            guesses.CodeWasRight(user.Id);
            await users.ResetAccessFailedCountAsync(user);
            await StepUp.RenewAsync(http, time);
            return Results.NoContent();
        }

        private static async Task<IResult> StepUpOptionsAsync(HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn) =>
            await users.GetUserAsync(http.User) is { } user ? Json(await signIn.MakePasskeyRequestOptionsAsync(user)) : Results.Unauthorized();

        private static async Task<IResult> StepUpPasskeyAsync(
            PasskeyRequest body, HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn, TimeProvider time)
        {
            var user = await VerifyAsync(body.Credential, users, signIn);
            if (user is null || user.Id != http.User.GetUserId()) return NotConfirmed("The passkey was not accepted. Try again.");
            await StepUp.RenewAsync(http, time);
            return Results.NoContent();
        }

        // ---------- My passkeys ----------

        private static async Task<IResult> ListAsync(HttpContext http, UserManager<AppUser> users)
        {
            if (await users.GetUserAsync(http.User) is not { } user) return Results.Unauthorized();
            return Results.Ok((await users.GetPasskeysAsync(user)).OrderBy(p => p.CreatedAt).Select(ToResponse).ToArray());
        }

        private static async Task<IResult> AddOptionsAsync(HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn)
        {
            if (await users.GetUserAsync(http.User) is not { } user) return Results.Unauthorized();
            if ((await users.GetPasskeysAsync(user)).Count >= MaxPasskeys) return NotConfirmed($"You can have at most {MaxPasskeys} passkeys.");
            return Json(await signIn.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
            {
                Id = user.Id.ToString(), Name = user.Email!, DisplayName = user.DisplayName,
            }));
        }

        private static async Task<IResult> AddAsync(
            NewPasskeyRequest body, HttpContext http, UserManager<AppUser> users, SignInManager<AppUser> signIn, MaentlDbContext db)
        {
            var name = (body.Name ?? string.Empty).Trim();
            if (name.Length is 0 or > 100 || !LineRegex().IsMatch(name) || name.Any(NoHiddenCharactersAttribute.IsHidden))
                return NotConfirmed("Give the passkey a name of at most 100 characters.");
            if (await users.GetUserAsync(http.User) is not { } user) return Results.Unauthorized();

            const string refused = "The passkey could not be added. Try again.";
            if (body.Credential.ValueKind != JsonValueKind.Object) return NotConfirmed(refused);
            PasskeyAttestationResult result;
            try
            {
                result = await signIn.PerformPasskeyAttestationAsync(body.Credential.GetRawText());
            }
            catch (InvalidOperationException)
            {
                return NotConfirmed(refused); // no challenge was asked for, or it expired
            }
            if (!result.Succeeded || !result.Passkey.IsUserVerified || result.UserEntity.Id != user.Id.ToString()) return NotConfirmed(refused);
            if ((await users.GetPasskeysAsync(user)).Count >= MaxPasskeys) return NotConfirmed($"You can have at most {MaxPasskeys} passkeys.");

            result.Passkey.Name = name;
            db.AuditEvents.Add(Audit(http, user, "Created", result.Passkey, after: true));
            if (!(await users.AddOrUpdatePasskeyAsync(user, result.Passkey)).Succeeded) return NotConfirmed(refused);
            return Results.Ok(ToResponse(result.Passkey));
        }

        private static async Task<IResult> RemoveAsync(string id, HttpContext http, UserManager<AppUser> users, MaentlDbContext db)
        {
            if (await users.GetUserAsync(http.User) is not { } user) return Results.Unauthorized();
            if (id.Length > 2048 || !Base64Url.IsValid(id)) return Results.NotFound();
            if (await users.GetPasskeyAsync(user, Base64Url.DecodeFromChars(id)) is not { } passkey) return Results.NotFound();

            db.AuditEvents.Add(Audit(http, user, "Deleted", passkey, after: false));
            if (!(await users.RemovePasskeyAsync(user, passkey.CredentialId)).Succeeded) return NotConfirmed("The passkey could not be removed. Try again.");
            return Results.NoContent();
        }

        private static PasskeyResponse ToResponse(UserPasskeyInfo p) => new(Base64Url.EncodeToString(p.CredentialId), p.Name ?? "Passkey", p.CreatedAt);

        // Saved together with the change itself. The name only: the key is nobody's business.
        private static AuditEvent Audit(HttpContext http, AppUser user, string action, UserPasskeyInfo passkey, bool after)
        {
            var state = JsonSerializer.Serialize(new { passkey.Name });
            return BffEndpoints.Audit(http, user, action, "Passkey", after ? null : state, after ? state : null);
        }
    }
}
