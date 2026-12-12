using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Maentl.Auth
{
    /// <summary>
    /// Whether a session or user token still counts, checked in the database on every request. It must
    /// carry the user's current security stamp, and the user and the firm must be active. A password or
    /// MFA change, a role change and a deactivation all give a new stamp, which ends every session and
    /// token of that person at their next request.
    /// </summary>
    public sealed class SessionGuard(MaentlDbContext db, IOptions<IdentityOptions> options)
    {
        public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal)
        {
            if (!Guid.TryParse(principal.FindFirstValue(options.Value.ClaimsIdentity.UserIdClaimType), out var userId)) return false;

            var stamp = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId && u.IsActive && u.Tenant!.IsActive)
                .Select(u => u.SecurityStamp)
                .FirstOrDefaultAsync();
            if (string.IsNullOrEmpty(stamp)) return false;

            // The cookie holds the stamp itself; access tokens hold only a hash of it.
            if (principal.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType) is { } held) return Same(held, stamp);
            return principal.FindFirstValue(AppClaims.SessionHash) is { } hash && Same(hash, Hash(stamp));
        }

        public static string Hash(string stamp) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)));

        private static bool Same(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }

    /// <summary>
    /// Bearer tokens of a user: refused once the session they came from has ended, not only when they
    /// expire. The cookie has the same check in its own handler. Device tokens have another life: the
    /// ingest policy checks the device and its owner on every request.
    /// </summary>
    public sealed class UserTokenMiddleware(RequestDelegate next)
    {
        public async Task InvokeAsync(HttpContext http, SessionGuard guard)
        {
            var user = http.User;
            if (user.Identity?.IsAuthenticated == true && user.GetDeviceId() is null
                && user.Identity.AuthenticationType != IdentityConstants.ApplicationScheme
                && !await guard.IsCurrentAsync(user))
            {
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            await next(http);
        }
    }
}
