using BL.Interfaces;
using DTO;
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

        public UserService(MaentlDbContext db, UserManager<AppUser> userManager, ITenantProvider tenant)
        {
            _db = db;
            _userManager = userManager;
            _tenant = tenant;
        }

        private Guid TenantId => _tenant.TenantId ?? throw new InvalidOperationException("No tenant for this request.");

        private IQueryable<AppUser> TenantUsers => _db.Users.Where(u => u.TenantId == TenantId);

        public async Task<IEnumerable<UserDto>> GetAllAsync() =>
            (await TenantUsers.OrderBy(u => u.DisplayName).ToListAsync()).Select(ToDto);

        public async Task<UserDto?> GetByEmailAsync(string email)
        {
            var user = await FindInTenantAsync(email);
            return user is null ? null : ToDto(user);
        }

        public async Task<UserDto> CreateOrUpdateAsync(UserDto dto)
        {
            var existing = await FindInTenantAsync(dto.Email);
            if (existing is not null)
            {
                existing.DisplayName = dto.DisplayName;
                existing.Role = dto.Role;
                ThrowOnError(await _userManager.UpdateAsync(existing));
                return ToDto(existing);
            }

            // A user with this email in another tenant must not be touched or revealed.
            if (await _userManager.FindByEmailAsync(dto.Email) is not null)
                throw new InvalidOperationException("This email address cannot be used.");

            // No password: the user sets one through the invite flow (next step on the roadmap).
            var user = new AppUser
            {
                TenantId = TenantId,
                UserName = dto.Email,
                Email = dto.Email,
                DisplayName = dto.DisplayName,
                Role = dto.Role,
            };
            ThrowOnError(await _userManager.CreateAsync(user));
            return ToDto(user);
        }

        public async Task<bool> DeactivateAsync(string email)
        {
            var user = await FindInTenantAsync(email);
            if (user is null) return false;

            user.IsActive = false;
            ThrowOnError(await _userManager.UpdateAsync(user));
            // Invalidates existing sessions at the next security stamp check.
            ThrowOnError(await _userManager.UpdateSecurityStampAsync(user));
            return true;
        }

        private Task<AppUser?> FindInTenantAsync(string email)
        {
            var normalized = _userManager.NormalizeEmail(email);
            return TenantUsers.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
        }

        private static void ThrowOnError(IdentityResult result)
        {
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        private static UserDto ToDto(AppUser u) => new()
        {
            Id = u.Id,
            Email = u.Email ?? string.Empty,
            DisplayName = u.DisplayName,
            Role = u.Role,
            IsActive = u.IsActive,
        };
    }
}
