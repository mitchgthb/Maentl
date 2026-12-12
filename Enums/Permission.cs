namespace Enums
{
    /// <summary>
    /// One thing a person may do. Code asks for a permission, never for a role; roles are bundles
    /// of permissions (BL.Access.RolePermissions).
    /// </summary>
    public enum Permission
    {
        /// <summary>The lists everyone needs to pick from: clients, dossiers, services, colleagues' names, the firm's settings.</summary>
        DirectoryRead = 0,

        /// <summary>Doing work: own captured activity, inbox, time entries and devices.</summary>
        OwnWork = 1,

        /// <summary>Create, change and import clients and dossiers.</summary>
        ClientsEdit = 2,

        /// <summary>Change the service catalogue and its rates.</summary>
        ServicesEdit = 3,

        /// <summary>See other people's confirmed time (never drafts, never captured activity).</summary>
        TimeView = 4,

        /// <summary>Approve other people's confirmed time (never one's own).</summary>
        TimeApprove = 5,

        /// <summary>Users and their roles.</summary>
        UsersManage = 6,

        /// <summary>Firm settings: retention and business sites.</summary>
        SettingsManage = 7,

        /// <summary>See and revoke every device in the firm.</summary>
        DevicesManage = 8,

        /// <summary>Read the audit log.</summary>
        AuditView = 9,
    }
}
