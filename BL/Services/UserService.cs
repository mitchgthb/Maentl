using System.Text.Json;
using BL.Access;
using BL.Interfaces;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BL.Services
{
    /// <summary>
    /// The users table has no tenant query filter (login must find a user before the
    /// tenant is known), so every query here filters on the current tenant explicitly.
    /// </summary>
    public class UserService : IUserService
    {
        private readonly MaentlDbContext _db;
        private readonly UserManager<AppUser> _userManager;
        private readonly ITenantProvider _tenant;
        private readonly ILiveSessions _live;

        public UserService(MaentlDbContext db, UserManager<AppUser> userManager, ITenantProvider tenant, ILiveSessions live)
        {
            _db = db;
            _userManager = userManager;
            _tenant = tenant;
            _live = live;
        }

        private Guid TenantId => _tenant.TenantId ?? throw new InvalidOperationException("No tenant for this request.");

        private IQueryable<AppUser> TenantUsers => _db.Users.Where(u => u.TenantId == TenantId);

        public async Task<IReadOnlyList<UserResponse>> GetAllAsync() =>
            (await TenantUsers.OrderBy(u => u.DisplayName).ToListAsync()).Select(ToResponse).ToList();

        public async Task<IReadOnlyList<ColleagueResponse>> GetColleaguesAsync() =>
            await TenantUsers.AsNoTracking().OrderBy(u => u.DisplayName)
                .Select(u => new ColleagueResponse(u.Id, u.DisplayName, u.IsActive)).ToListAsync();

        public async Task<UserResponse?> GetByEmailAsync(string email)
        {
            var user = await FindInTenantAsync(email);
            return user is null ? null : ToResponse(user);
        }

        public async Task<UserResponse> CreateOrUpdateAsync(UserRequest request)
        {
            var roles = request.Roles.Distinct().Order().ToList();
            var existing = await FindInTenantAsync(request.Email);
            if (existing is not null)
            {
                var changesRoles = !existing.Roles.Order().SequenceEqual(roles);
                // Nobody gives themselves a role. It also means the admin doing this stays an admin,
                // so a firm cannot lose its last one here.
                if (changesRoles && existing.Id == _tenant.UserId)
                    throw DomainException.Forbidden("You cannot change your own roles.");

                var before = AuditState(existing);
                existing.DisplayName = request.DisplayName.Trim();
                if (changesRoles)
                {
                    existing.Roles = roles;
                    // Without an approving role they stay in their teams as a member. They do not get
                    // the lead back by themselves when the role returns.
                    if (!RolePermissions.For(roles).Contains(Permission.TimeApprove))
                        foreach (var lead in await _db.TeamMembers.Where(m => m.UserId == existing.Id && m.IsLead).ToListAsync())
                            lead.IsLead = false;
                }
                AddAudit("Updated", existing, before, AuditState(existing));
                if (changesRoles) await SaveAndEndSessionsAsync(existing);
                else ThrowOnError(await _userManager.UpdateAsync(existing));
                return ToResponse(existing);
            }

            // A user with this email in another tenant must not be touched or revealed.
            if (await _userManager.FindByEmailAsync(request.Email) is not null)
                throw DomainException.Invalid("This email address cannot be used.");

            // No password: the user sets one through the invite flow (next step on the roadmap).
            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                TenantId = TenantId,
                UserName = request.Email,
                Email = request.Email,
                DisplayName = request.DisplayName.Trim(),
                Roles = roles,
            };
            AddAudit("Created", user, null, AuditState(user));
            ThrowOnError(await _userManager.CreateAsync(user));
            return ToResponse(user);
        }

        public async Task<bool> DeactivateAsync(string email)
        {
            var user = await FindInTenantAsync(email);
            if (user is null) return false;

            var before = AuditState(user);
            user.IsActive = false;
            AddAudit("Updated", user, before, AuditState(user));

            // Their desktop apps and extensions stop at their next request, and an open pairing code is void.
            var now = DateTime.UtcNow;
            foreach (var device in await _db.Devices.Where(d => d.UserId == user.Id && d.RevokedAt == null).ToListAsync())
            {
                device.RevokedAt = now;
                device.RevokedBy = _tenant.UserEmail;
            }
            _db.DeviceEnrolmentCodes.RemoveRange(await _db.DeviceEnrolmentCodes.Where(c => c.UserId == user.Id).ToListAsync());
            await SaveAndEndSessionsAsync(user);
            return true;
        }

        /// <summary>
        /// Saves everything changed so far together with a new security stamp, in one transaction: the
        /// change never counts while the old sessions still do. Every request checks the stamp.
        /// </summary>
        private async Task SaveAndEndSessionsAsync(AppUser user)
        {
            ThrowOnError(await _userManager.UpdateSecurityStampAsync(user));
            _live.End(user.Id);
        }

        private static string AuditState(AppUser u) =>
            JsonSerializer.Serialize(new { u.Email, u.DisplayName, Roles = u.Roles.Select(r => r.ToString()), u.IsActive });

        // Users are not tenant-owned rows, so the automatic audit log does not see them. Saved
        // together with the change itself.
        private void AddAudit(string action, AppUser user, string? before, string after)
        {
            if (before == after) return;
            _db.AuditEvents.Add(new AuditEvent
            {
                TenantId = TenantId,
                ActorUserId = _tenant.UserId,
                ActorEmail = _tenant.UserEmail,
                IpAddress = _tenant.IpAddress,
                Action = action,
                EntityType = "User",
                EntityId = user.Id.ToString(),
                Before = before,
                After = after,
            });
        }

        private Task<AppUser?> FindInTenantAsync(string email)
        {
            var normalized = _userManager.NormalizeEmail(email);
            return TenantUsers.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
        }

        private static void ThrowOnError(IdentityResult result)
        {
            if (!result.Succeeded)
                throw DomainException.Invalid(string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        private static UserResponse ToResponse(AppUser u) =>
            new(u.Id, u.Email ?? string.Empty, u.DisplayName, u.Roles, u.IsActive, u.TwoFactorEnabled);
    }
}
