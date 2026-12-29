using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Maentl.Auth
{
    /// <summary>
    /// Whether a session still counts, checked in the database on every request. The
    /// session it belongs to must still be open: signing out closes it, also for a copy of the cookie.
    /// It must carry the user's current security stamp, and the user and
    /// the firm must be active. A password or MFA change, a role change and a deactivation all give a new
    /// stamp, which ends every session of that person at their next request.
    /// </summary>
    public sealed class SessionGuard(MaentlDbContext db, IOptions<IdentityOptions> options, TimeProvider time)
    {
        /// <summary>The end of every session, however active it is.</summary>
        public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(12);

        /// <summary>Opens a session for someone who just signed in. Ended ones are cleaned up on the way.</summary>
        public async Task<UserSession> OpenAsync(Guid tenantId, Guid userId)
        {
            var now = time.GetUtcNow().UtcDateTime;
            await db.UserSessions.Where(s => s.ExpiresAt < now).ExecuteDeleteAsync();
            var session = new UserSession { Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId, CreatedAt = now, ExpiresAt = now + MaxLifetime };
            db.UserSessions.Add(session);
            await db.SaveChangesAsync();
            var today = BL.Suggestions.FirmClock.LocalDate(now);
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSignInOn, today));
            return session;
        }

        /// <summary>Signing out: this session only.</summary>
        public Task CloseAsync(Guid sessionId) => db.UserSessions.Where(s => s.Id == sessionId).ExecuteDeleteAsync();

        public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal)
        {
            if (!Guid.TryParse(principal.FindFirstValue(options.Value.ClaimsIdentity.UserIdClaimType), out var userId)) return false;
            if (principal.GetSessionId() is not { } sessionId) return false;

            var now = time.GetUtcNow().UtcDateTime;
            var stamp = await db.Users.AsNoTracking()
                .Where(u => db.UserSessions.Any(s => s.Id == sessionId && s.UserId == u.Id && s.ExpiresAt > now))
                .Where(u => u.Id == userId && u.IsActive && u.Tenant!.IsActive)
                .Select(u => u.SecurityStamp)
                .FirstOrDefaultAsync();
            if (string.IsNullOrEmpty(stamp)) return false;

            return principal.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType) is { } held && Same(held, stamp);
        }

        private static bool Same(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }
}
