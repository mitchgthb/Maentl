using System.ComponentModel.DataAnnotations;
using Enums;
using Microsoft.AspNetCore.Identity;

namespace Maentl.SQL.Model
{
    /// <summary>A customer firm. Every business row belongs to exactly one tenant.</summary>
    public class Tenant
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public bool IsActive { get; set; } = true;

        /// <summary>
        /// Days raw captured activity is kept before it is deleted (see BL.Retention). Confirmed
        /// time entries are business records and are not affected.
        /// </summary>
        public int ActivityRetentionDays { get; set; } = RetentionLimits.DefaultDays;

        /// <summary>
        /// For a firm with one partner: that partner approves their own time, because nobody else can.
        /// Counts only while there is no second active partner (see BL.Access.TimeScope).
        /// </summary>
        public bool PartnerSelfApproval { get; set; }

        /// <summary>The pilot report counts whole weeks from this day on; null: off, and nothing is counted.</summary>
        public DateOnly? PilotReportFrom { get; set; }

        /// <summary>
        /// Business sites the browser extension records with their page title and address (a site
        /// and its subdomains). Every other site is recorded only as "Other browsing", without address.
        /// </summary>
        public List<string> BrowserDomains { get; set; } = [.. BrowserDefaults.Domains];

        /// <summary>
        /// Programs that are never recorded for anyone in the firm, by process name in lower case. The tray app
        /// skips them; the server drops them when they arrive anyway.
        /// </summary>
        public List<string> ExcludedApps { get; set; } = [];

        /// <summary>
        /// The tray app may read the first pages of open documents, on the computer itself, for client identifiers.
        /// False: no document is opened anywhere in the firm; its name and path still count.
        /// </summary>
        public bool ReadDocuments { get; set; } = true;
    }

    /// <summary>The browser allow-list a firm starts with; the firm admin changes it on the Devices page.</summary>
    public static class BrowserDefaults
    {
        public const int MaxDomains = 100;

        public static readonly IReadOnlyList<string> Domains =
        [
            "afasonline.com", "belastingdienst.nl", "cloud.microsoft", "exactonline.nl", "kvk.nl",
            "nextens.nl", "office.com", "sharepoint.com", "simplicate.com", "twinfield.com",
        ];
    }

    /// <summary>Bounds of the firm's retention setting for raw activity.</summary>
    public static class RetentionLimits
    {
        public const int DefaultDays = 60;
        public const int MinDays = 7;
        public const int MaxDays = 365;
    }

    /// <summary>
    /// Marks an entity as tenant data. The DbContext adds a query filter on TenantId
    /// and stamps it on save; PostgreSQL row-level security enforces the same rule
    /// underneath, so a missed filter still returns nothing.
    /// </summary>
    public interface ITenantOwned
    {
        Guid TenantId { get; set; }
    }

    public abstract class TenantEntityBase<TKey> : AuditableEntityBase<TKey>, ITenantOwned
    {
        public Guid TenantId { get; set; }
    }

    /// <summary>
    /// A person who signs in. Users are looked up by email before the tenant is known
    /// (at login), so this table has no tenant filter; code that lists users filters
    /// by TenantId explicitly.
    /// </summary>
    public class AppUser : IdentityUser<Guid>
    {
        public Guid TenantId { get; set; }

        public Tenant? Tenant { get; set; }

        [MaxLength(100)]
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>At least one. What each role may do is in BL.Access.RolePermissions.</summary>
        public List<UserRole> Roles { get; set; } = [UserRole.Consultant];

        public bool IsActive { get; set; } = true;

        /// <summary>The half minute (Unix time / 30) of the last authenticator code used. Only a later one is accepted.</summary>
        public long? LastCodeStep { get; private set; }

        /// <summary>The day of the last sign-in, so a firm admin can spot unused accounts. No time: nobody needs to know more.</summary>
        public DateOnly? LastSignInOn { get; private set; }
    }

    /// <summary>
    /// A group of colleagues and who leads them. Leads see and approve the confirmed time of the
    /// members (BL.Access.TimeScope). Someone can be in several teams.
    /// </summary>
    public class Team : TenantEntityBase<Guid>, IAuditLogged
    {
        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        public List<TeamMember> Members { get; set; } = [];
    }

    /// <summary>One person in one team, as a lead or as a member.</summary>
    public class TeamMember : TenantEntityBase<Guid>, IAuditLogged
    {
        public Guid TeamId { get; set; }

        public Guid UserId { get; set; }

        /// <summary>Counts only while the person has a role that approves time.</summary>
        public bool IsLead { get; set; }
    }
}
