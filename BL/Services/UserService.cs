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
        private readonly ITenantOverride _actAs;

        public UserService(MaentlDbContext db, UserManager<AppUser> userManager, ITenantProvider tenant, ILiveSessions live, ITenantOverride actAs)
        {
            _db = db;
            _userManager = userManager;
            _tenant = tenant;
            _live = live;
            _actAs = actAs;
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

        /// <summary>
        /// Changes to the people of a firm happen one after another, and whether the caller may make them is
        /// looked up again once it is their turn. Otherwise two admins who remove each other at the same
        /// moment both succeed, and the firm has no admin left.
        /// </summary>
        /// <param name="work">Gives the result and whose open connections end with it, which happens once it is saved.</param>
        private async Task<T> AsAdminAsync<T>(Func<Task<(T Result, Guid? EndsSessions)>> work)
        {
            var (result, ended) = await _db.InLockAsync("firm-people:" + TenantId, async () =>
            {
                var caller = await TenantUsers.AsNoTracking().Where(u => u.Id == _tenant.UserId && u.IsActive).Select(u => u.Roles).FirstOrDefaultAsync();
                if (caller is null || !RolePermissions.For(caller).Contains(Permission.UsersManage))
                    throw DomainException.Forbidden("You can no longer manage people.");
                return await work();
            });
            if (ended is { } id) _live.End(id);
            return result;
        }

        public Task<UserResponse> CreateOrUpdateAsync(UserRequest request) => AsAdminAsync<UserResponse>(async () =>
        {
            var roles = request.Roles.Distinct().Order().ToList();
            var name = OneSpaced(request.DisplayName);
            var existing = await FindInTenantAsync(request.Email);
            if (existing is not null)
            {
                var changesRoles = !existing.Roles.Order().SequenceEqual(roles);
                // Nobody gives themselves a role. It also means the admin doing this stays an admin,
                // so a firm cannot lose its last one here.
                if (changesRoles && existing.Id == _tenant.UserId)
                    throw DomainException.Forbidden("You cannot change your own roles.");

                var before = AuditState(existing);
                if (existing.DisplayName != name) await RequireOwnNameAsync(name, existing.Id);
                existing.DisplayName = name;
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
                if (changesRoles) await SaveWithNewStampAsync(existing);
                else ThrowOnError(await _userManager.UpdateAsync(existing));
                return (ToResponse(existing), changesRoles ? existing.Id : null);
            }

            // A user with this email in another tenant must not be touched or revealed.
            if (await _userManager.FindByEmailAsync(request.Email) is not null)
                throw DomainException.Invalid("This email address cannot be used.");
            await RequireOwnNameAsync(name, null);

            // No password: the person sets one with their invitation (InviteAsync).
            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                TenantId = TenantId,
                UserName = request.Email,
                Email = request.Email,
                DisplayName = name,
                Roles = roles,
            };
            AddAudit("Created", user, null, AuditState(user));
            ThrowOnError(await _userManager.CreateAsync(user));
            return (ToResponse(user), null);
        });

        /// <summary>
        /// Lists, teams and the export show only the name. With two the same, an admin could put the wrong one in a
        /// team, and its lead would see the wrong person's time. Deactivated people count: their time is still shown.
        /// Names that were already the same stay, until one of them is changed.
        /// </summary>
        private async Task RequireOwnNameAsync(string name, Guid? self)
        {
            var taken = await TenantUsers.AsNoTracking().Where(u => u.Id != self).Select(u => new { u.DisplayName, u.IsActive }).ToListAsync();
            var same = taken.Where(u => OneSpaced(u.DisplayName).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count == 0) return;
            throw DomainException.Conflict(same.Any(u => u.IsActive)
                ? $"There is already someone called \"{name}\". Add something to tell them apart, such as \"{name} (Tax)\"."
                : $"There is already someone called \"{name}\", who is deactivated. If it is the same person, reactivate them. If not, add something to tell them apart, such as \"{name} (Tax)\".");
        }

        /// <summary>"Jan  de Vries " → "Jan de Vries": extra spaces cannot be seen on a page.</summary>
        private static string OneSpaced(string name) =>
            string.Join(' ', name.Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        public Task DeactivateAsync(Guid id) => AsAdminAsync<bool>(async () =>
        {
            // The admin doing this stays, so a firm cannot lose its last one here.
            if (id == _tenant.UserId) throw DomainException.Forbidden("You cannot deactivate yourself.");
            var user = await LoadAsync(id);

            var before = AuditState(user);
            user.IsActive = false;
            AddAudit("Updated", user, before, AuditState(user));

            // Their desktop apps and extensions stop at their next request, and an open pairing code is void.
            // The code comes first: used just before, its device is found below; used from now on, one of the
            // two finds the code already gone and is refused.
            _db.DeviceEnrolmentCodes.RemoveRange(await _db.DeviceEnrolmentCodes.Where(c => c.UserId == user.Id).ToListAsync());
            var now = DateTime.UtcNow;
            foreach (var device in await _db.Devices.Where(d => d.UserId == user.Id && d.RevokedAt == null).ToListAsync())
            {
                device.RevokedAt = now;
                device.RevokedBy = _tenant.UserEmail;
            }
            await SaveWithNewStampAsync(user);
            return (true, user.Id);
        });

        public Task ReactivateAsync(Guid id) => AsAdminAsync<bool>(async () =>
        {
            var user = await LoadAsync(id);
            if (user.IsActive) return (false, null);
            var before = AuditState(user);
            user.IsActive = true;
            AddAudit("Updated", user, before, AuditState(user));
            await SaveWithNewStampAsync(user);
            return (true, user.Id);
        });

        public Task ResetMfaAsync(Guid id) => AsAdminAsync<bool>(async () =>
        {
            // Otherwise a stolen session could put the thief's own phone in its place.
            if (id == _tenant.UserId) throw DomainException.Forbidden("You cannot reset your own sign-in. Ask another admin.");
            var user = await LoadAsync(id);

            var passkeys = await _db.Set<IdentityUserPasskey<Guid>>().Where(p => p.UserId == id).ToListAsync();
            var secrets = await _db.UserTokens.Where(t => t.UserId == id).ToListAsync(); // authenticator key and recovery codes
            AddAudit("Updated", user,
                JsonSerializer.Serialize(new { user.TwoFactorEnabled, Passkeys = passkeys.Count }),
                JsonSerializer.Serialize(new { TwoFactorEnabled = false, Passkeys = 0 }));
            user.TwoFactorEnabled = false;
            _db.RemoveRange(passkeys);
            _db.UserTokens.RemoveRange(secrets);
            await SaveWithNewStampAsync(user);
            return (true, user.Id);
        });

        // ---------- Invitations ----------

        // Identity's own signed token: it names the person, the purpose and their security stamp, and
        // expires. Setting the password changes the stamp, so it works once.
        internal const string Invitation = "Invitation";

        /// <summary>How long an invitation works.</summary>
        public static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(3);

        public Task<InvitationResponse> InviteAsync(Guid id) => AsAdminAsync<InvitationResponse>(async () =>
        {
            var user = await LoadAsync(id);
            if (!user.IsActive) throw DomainException.Conflict("This person is deactivated.");
            // Never for an account in use: with a new password and an MFA reset an admin could sign in as someone else.
            if (user.PasswordHash is not null) throw DomainException.Conflict("This person has already set a password.");

            AddAudit("Created", user, null, JsonSerializer.Serialize(new { user.Email, user.DisplayName }), Invitation);
            var expires = DateTime.UtcNow + InvitationLifetime;
            await SaveWithNewStampAsync(user); // earlier invitations stop working
            return (new InvitationResponse(user.Id, await _userManager.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, Invitation), expires), user.Id);
        });

        public async Task<AppUser?> AcceptInvitationAsync(Guid id, string token, string password)
        {
            var user = await _db.Users.Include(u => u.Tenant).FirstOrDefaultAsync(u => u.Id == id);
            if (user is not { IsActive: true, PasswordHash: null, Tenant.IsActive: true }
                || !await _userManager.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, Invitation, token)) return null;

            _actAs.ActAs(user.TenantId, user.Id, user.Email);
            AddAudit("Updated", user, "{\"HasPassword\":false}", "{\"HasPassword\":true}");
            ThrowOnError(await _userManager.AddPasswordAsync(user, password));
            return user;
        }

        /// <summary>
        /// Saves everything changed so far together with a new security stamp, in one transaction: the
        /// change never counts while the old sessions still do. Every request checks the stamp.
        /// </summary>
        private async Task SaveWithNewStampAsync(AppUser user) => ThrowOnError(await _userManager.UpdateSecurityStampAsync(user));

        private static string AuditState(AppUser u) =>
            JsonSerializer.Serialize(new { u.Email, u.DisplayName, Roles = u.Roles.Select(r => r.ToString()), u.IsActive });

        // Users are not tenant-owned rows, so the automatic audit log does not see them. Saved
        // together with the change itself.
        private void AddAudit(string action, AppUser user, string? before, string after, string entityType = "User")
        {
            if (before == after) return;
            _db.AuditEvents.Add(new AuditEvent
            {
                TenantId = TenantId,
                ActorUserId = _tenant.UserId,
                ActorEmail = _tenant.UserEmail,
                IpAddress = _tenant.IpAddress,
                Action = action,
                EntityType = entityType,
                EntityId = user.Id.ToString(),
                Before = before,
                After = after,
            });
        }

        private async Task<AppUser> LoadAsync(Guid id) =>
            await TenantUsers.FirstOrDefaultAsync(u => u.Id == id) ?? throw DomainException.NotFound("Person");

        private Task<AppUser?> FindInTenantAsync(string email)
        {
            var normalized = _userManager.NormalizeEmail(email);
            return TenantUsers.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
        }

        internal static void ThrowOnError(IdentityResult result)
        {
            if (!result.Succeeded)
                throw DomainException.Invalid(string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        private static UserResponse ToResponse(AppUser u) =>
            new(u.Id, u.Email ?? string.Empty, u.DisplayName, u.Roles, u.IsActive, u.TwoFactorEnabled, u.PasswordHash is not null, u.LastSignInOn);
    }
}
