using System.Text.Json;
using BL.Services;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BL.Firms
{
    /// <summary>
    /// A new firm with its first admin, made by whoever runs the server (Maentl/Commands/FirmCommands.cs).
    /// Not registered for the web server and behind no endpoint: nobody can make a firm over the internet.
    /// It works as the new firm, under the same row-level security as everybody else, and can read
    /// nothing of any firm's work. What it does is in the firm's own audit log, where the firm sees it.
    /// </summary>
    public sealed class NewFirmService(MaentlDbContext db, UserManager<AppUser> users, ITenantOverride runAs)
    {
        /// <summary>Who the audit log says did it.</summary>
        public const string Actor = "system:operator";

        public async Task<InvitationResponse> CreateAsync(NewFirmRequest request)
        {
            var name = request.FirmName.Trim();
            var firm = new Tenant { Name = name };
            runAs.ActAs(firm.Id, null, Actor);

            // One at a time: the same command given twice makes one firm.
            return await db.InLockAsync("new-firm", async () =>
            {
                if (await db.Tenants.AnyAsync(t => t.Name.ToLower() == name.ToLower()))
                    throw DomainException.Conflict("There is already a firm with this name.");
                if (await users.FindByEmailAsync(request.AdminEmail) is not null)
                    throw DomainException.Conflict("This email address is already in use.");

                // No password: the person sets one with their invitation, and a second factor after that.
                var admin = new AppUser
                {
                    Id = Guid.NewGuid(),
                    TenantId = firm.Id,
                    UserName = request.AdminEmail,
                    Email = request.AdminEmail,
                    DisplayName = request.AdminName.Trim(),
                    Roles = request.AdminIsPartner ? [UserRole.Partner, UserRole.Admin] : [UserRole.Admin],
                };
                db.Tenants.Add(firm);
                AddAudit(firm.Id, "Created", nameof(Tenant), firm.Id, new { firm.Name });
                AddAudit(firm.Id, "Created", "User", admin.Id,
                    new { admin.Email, admin.DisplayName, Roles = admin.Roles.Select(r => r.ToString()), admin.IsActive });
                AddAudit(firm.Id, "Created", UserService.Invitation, admin.Id, new { admin.Email, admin.DisplayName });
                UserService.ThrowOnError(await users.CreateAsync(admin));
                return await InvitationAsync(admin);
            });
        }

        /// <summary>
        /// When the first invitation ran out or got lost. Only while nobody in the firm has a password yet:
        /// from then on the firm invites its own people, and whoever runs the server has no way in.
        /// </summary>
        public async Task<InvitationResponse> InviteAgainAsync(InviteAgainRequest request)
        {
            var refused = DomainException.Conflict(
                "This only works for the first admin of a firm where nobody has set a password yet. In any other firm, an admin sends the invitation.");
            var found = await users.FindByEmailAsync(request.AdminEmail) ?? throw refused;
            runAs.ActAs(found.TenantId, null, Actor);

            // The same lock as every other change to the people of a firm.
            return await db.InLockAsync("firm-people:" + found.TenantId, async () =>
            {
                var admin = await db.Users.Include(u => u.Tenant).FirstAsync(u => u.Id == found.Id);
                if (admin is not { IsActive: true, Tenant.IsActive: true } || !admin.Roles.Contains(UserRole.Admin)
                    || await db.Users.AnyAsync(u => u.TenantId == admin.TenantId && u.PasswordHash != null)) throw refused;

                AddAudit(admin.TenantId, "Created", UserService.Invitation, admin.Id, new { admin.Email, admin.DisplayName });
                UserService.ThrowOnError(await users.UpdateSecurityStampAsync(admin)); // earlier invitations stop working
                return await InvitationAsync(admin);
            });
        }

        private async Task<InvitationResponse> InvitationAsync(AppUser admin) => new(
            admin.Id,
            await users.GenerateUserTokenAsync(admin, TokenOptions.DefaultProvider, UserService.Invitation),
            DateTime.UtcNow + UserService.InvitationLifetime);

        // Firms and users are not tenant-owned rows, so the automatic audit log does not see them.
        private void AddAudit(Guid firm, string action, string type, Guid id, object after) => db.AuditEvents.Add(new AuditEvent
        {
            TenantId = firm, ActorEmail = Actor, Action = action, EntityType = type, EntityId = id.ToString(), After = JsonSerializer.Serialize(after),
        });
    }
}
