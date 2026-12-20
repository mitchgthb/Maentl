namespace Enums
{
    /// <summary>
    /// A person can hold several roles. What each role may do is in BL.Access.RolePermissions.
    /// The numbers are stored in the database: never renumber.
    /// </summary>
    public enum UserRole
    {
        /// <summary>Does client work.</summary>
        Consultant = 0,

        /// <summary>Leads people: sees and approves their confirmed time.</summary>
        Manager = 1,

        /// <summary>Owns the firm's business side: rates, and all confirmed time.</summary>
        Partner = 2,

        /// <summary>Keeps clients and dossiers up to date.</summary>
        Assistant = 3,

        /// <summary>Configures Midiora: users, devices, settings, audit log. Sees nobody's time.</summary>
        Admin = 4
    }
}
