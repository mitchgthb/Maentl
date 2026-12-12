using Enums;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Access
{
    /// <summary>Roles and permissions of the signed-in user, as they are in the database right now.</summary>
    public sealed record CurrentAccess(IReadOnlyList<UserRole> Roles, IReadOnlySet<Permission> Permissions);

    public interface IAccessService
    {
        /// <summary>Null when nobody is signed in, or the user or the firm is deactivated.</summary>
        Task<CurrentAccess?> GetAsync();

        Task<bool> CanAsync(Permission permission);

        /// <summary>Throws Forbidden when the user lacks the permission. For rules in the services, underneath the endpoint's own check.</summary>
        Task RequireAsync(Permission permission);
    }

    /// <summary>
    /// Read from the database once per request, never from the cookie or token: a role change or
    /// deactivation counts from the next request.
    /// </summary>
    public sealed class AccessService(MaentlDbContext db, ITenantProvider tenant) : IAccessService
    {
        private Guid? _loadedFor;
        private CurrentAccess? _access;

        public async Task<CurrentAccess?> GetAsync()
        {
            if (tenant.UserId is not { } userId || tenant.TenantId is not { } tenantId) return null;
            if (_loadedFor == userId) return _access;

            var user = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId && u.TenantId == tenantId && u.IsActive && u.Tenant!.IsActive)
                .Select(u => new { u.Roles })
                .FirstOrDefaultAsync();
            _access = user is null ? null : new CurrentAccess(user.Roles, RolePermissions.For(user.Roles));
            _loadedFor = userId;
            return _access;
        }

        public async Task<bool> CanAsync(Permission permission) =>
            await GetAsync() is { } access && access.Permissions.Contains(permission);

        public async Task RequireAsync(Permission permission)
        {
            if (!await CanAsync(permission)) throw DomainException.Forbidden("You do not have access to this.");
        }
    }
}
