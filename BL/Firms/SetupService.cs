using BL.Access;
using DTO;
using Enums;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Firms
{
    public interface ISetupService
    {
        /// <summary>How far the firm is with setting up.</summary>
        Task<FirmSetupResponse> GetFirmAsync();

        /// <summary>How far the signed-in person is with their first day.</summary>
        Task<MySetupResponse> GetMineAsync();
    }

    /// <summary>
    /// What there is already, for the set-up page and the first-day list. Worked out from the data itself:
    /// nothing is stored about it, so a step cannot be ticked while it is not done. Totals and yes or no
    /// only, never who.
    /// </summary>
    public sealed class SetupService(MaentlDbContext db, ITenantProvider tenant, IAccessService access) : ISetupService
    {
        private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No tenant.");

        public async Task<FirmSetupResponse> GetFirmAsync()
        {
            var managesPeople = await access.CanAsync(Permission.UsersManage);
            if (!managesPeople) await access.RequireAsync(Permission.ServicesEdit);

            // The users table has no tenant filter of its own.
            var people = db.Users.AsNoTracking().Where(u => u.TenantId == TenantId && u.IsActive);
            return new FirmSetupResponse(
                People: await people.CountAsync(),
                UnusedInvitations: managesPeople ? await people.CountAsync(u => u.PasswordHash == null) : null,
                HasPartner: await people.AnyAsync(u => u.Roles.Contains(UserRole.Partner)),
                Teams: await db.Teams.CountAsync(),
                Services: await db.ServiceTypes.CountAsync(s => s.IsActive && !s.IsInternal),
                Clients: await db.Clients.CountAsync(),
                Dossiers: await db.Dossiers.CountAsync(),
                HasDevice: await db.Devices.AnyAsync(), // also a revoked one: this step is not undone by a new laptop
                Microsoft365: await db.MicrosoftDirectories.AnyAsync());
        }

        public async Task<MySetupResponse> GetMineAsync()
        {
            await access.RequireAsync(Permission.OwnWork);
            var me = tenant.UserId;
            var devices = await db.Devices.AsNoTracking().Where(d => d.UserId == me && d.RevokedAt == null).Select(d => d.Kind).Distinct().ToListAsync();
            return new MySetupResponse(
                Desktop: devices.Contains(DeviceKind.Desktop),
                Browser: devices.Contains(DeviceKind.BrowserExtension),
                Captured: await db.ActivityEvents.AnyAsync(a => a.UserId == me),
                Booked: await db.TimeEntries.AnyAsync(t => t.UserId == me && t.Status != TimeEntryStatus.Draft));
        }
    }
}
