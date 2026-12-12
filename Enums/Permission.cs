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

        /// <summary>See the confirmed time of the teams one leads (never drafts, never captured activity).</summary>
        TimeView = 4,

        /// <summary>Approve confirmed time of the teams one leads (never one's own). See BL.Access.TimeScope.</summary>
        TimeApprove = 5,

        /// <summary>Users, their roles and the teams.</summary>
        UsersManage = 6,

        /// <summary>Firm settings: retention and business sites.</summary>
        SettingsManage = 7,

        /// <summary>See and revoke every device in the firm.</summary>
        DevicesManage = 8,

        /// <summary>Read the audit log.</summary>
        AuditView = 9,

        /// <summary>Widens TimeView and TimeApprove from one's own teams to the whole firm.</summary>
        FirmTime = 10,

        /// <summary>Take the firm's approved time out as a file.</summary>
        TimeExport = 11,
    }
}
