using Enums;

namespace BL.Access
{
    /// <summary>
    /// What each role may do: the only place where roles get a meaning. Roles do not inherit from
    /// each other; someone with several roles has the permissions of all of them. Kept in code, so
    /// every change is reviewed and tested (PermissionMatrixTests lists the expected result per endpoint).
    /// </summary>
    public static class RolePermissions
    {
        private static readonly Dictionary<UserRole, Permission[]> Bundles = new()
        {
            [UserRole.Consultant] = [Permission.DirectoryRead, Permission.OwnWork],
            [UserRole.Assistant] = [Permission.DirectoryRead, Permission.OwnWork, Permission.ClientsEdit],
            [UserRole.Manager] =
            [
                Permission.DirectoryRead, Permission.OwnWork, Permission.ClientsEdit,
                Permission.TimeView, Permission.TimeApprove,
            ],
            [UserRole.Partner] =
            [
                Permission.DirectoryRead, Permission.OwnWork, Permission.ClientsEdit, Permission.ServicesEdit,
                Permission.TimeView, Permission.TimeApprove, Permission.FirmTime, Permission.TimeExport,
            ],
            // Configuration only: no own work and nobody's time, unless the person also holds a work role.
            [UserRole.Admin] =
            [
                Permission.DirectoryRead, Permission.UsersManage, Permission.SettingsManage,
                Permission.DevicesManage, Permission.AuditView,
            ],
        };

        /// <summary>The permissions of all given roles together. An unknown role gives nothing.</summary>
        public static IReadOnlySet<Permission> For(IEnumerable<UserRole> roles) =>
            roles.SelectMany(r => Bundles.GetValueOrDefault(r, [])).ToHashSet();
    }
}
