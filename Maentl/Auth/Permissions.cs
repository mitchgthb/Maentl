using BL.Access;
using Enums;
using Microsoft.AspNetCore.Authorization;

namespace Maentl.Auth
{
    /// <summary>
    /// The signed-in user (with MFA, see the default policy) must hold this permission; with several,
    /// one of them is enough. Every endpoint needs this or another explicit rule: without one it is closed.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public sealed class RequirePermissionAttribute(params Permission[] anyOf)
        : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
    {
        public IReadOnlyList<Permission> AnyOf { get; } = anyOf;

        public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
    }

    /// <summary>Checks the permission against the database, on every request.</summary>
    public sealed class PermissionHandler(IAccessService access) : AuthorizationHandler<RequirePermissionAttribute>
    {
        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, RequirePermissionAttribute requirement)
        {
            if (await access.GetAsync() is { } current && requirement.AnyOf.Any(current.Permissions.Contains))
                context.Succeed(requirement);
        }
    }
}
