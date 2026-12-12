using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Identity;

namespace Maentl.Auth
{
    /// <summary>
    /// For actions that change who may do what, or that cannot be taken back: the second factor must have
    /// been given in the last few minutes, in this session. A stolen or unattended session is not enough.
    /// Comes on top of [RequirePermission], never instead of it.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class RequireStepUpAttribute : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
    {
        public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
    }

    public sealed class StepUpHandler(TimeProvider time) : AuthorizationHandler<RequireStepUpAttribute>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, RequireStepUpAttribute requirement)
        {
            if (StepUp.IsFresh(context.User, time.GetUtcNow())) context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    public static class StepUp
    {
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

        /// <summary>In the problem response, so the web app knows to ask for the second factor and try again.</summary>
        public const string ProblemCode = "step_up_required";

        /// <summary>The moment the second factor was given. Only in the session cookie: user tokens never carry it.</summary>
        public static Claim Now(TimeProvider time) =>
            new(AppClaims.SecondFactorAt, time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

        public static bool IsFresh(ClaimsPrincipal user, DateTimeOffset now)
        {
            if (!user.HasMfa() || !long.TryParse(user.FindFirstValue(AppClaims.SecondFactorAt), CultureInfo.InvariantCulture, out var seconds)) return false;
            var age = now.ToUnixTimeSeconds() - seconds;
            return age >= 0 && age <= Window.TotalSeconds;
        }

        /// <summary>
        /// Gives this browser a new cookie for the same session, with the time of now in it. A copy of the
        /// cookie taken earlier does not get it. The end of the session stays where it was.
        /// </summary>
        public static async Task RenewAsync(HttpContext http, TimeProvider time)
        {
            var session = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if (!session.Succeeded) throw new InvalidOperationException("No session to renew.");

            var identity = (ClaimsIdentity)session.Principal.Identity!;
            foreach (var old in identity.FindAll(AppClaims.SecondFactorAt).ToList()) identity.RemoveClaim(old);
            identity.AddClaim(Now(time));
            session.Properties.IssuedUtc = null;
            session.Properties.ExpiresUtc = null; // idle time starts again
            await http.SignInAsync(IdentityConstants.ApplicationScheme, session.Principal, session.Properties);
        }
    }

    /// <summary>Says so when the fresh second factor is the only thing missing. Every other refusal stays a plain 403.</summary>
    public sealed class StepUpResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
        {
            var missing = result.AuthorizationFailure?.FailedRequirements.ToList();
            if (result.Forbidden && missing is { Count: > 0 } && missing.All(r => r is RequireStepUpAttribute))
                return Results.Problem(
                    title: "Confirm it is you with a fresh code or passkey.",
                    statusCode: StatusCodes.Status403Forbidden,
                    extensions: new Dictionary<string, object?> { ["code"] = StepUp.ProblemCode }).ExecuteAsync(context);
            return _default.HandleAsync(next, context, policy, result);
        }
    }
}
