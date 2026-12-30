using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using BL.Work;
using DTO;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Devices
{
    /// <summary>A device that proved its secret, and the user it belongs to.</summary>
    public sealed record AuthenticatedDevice(Device Device, AppUser User);

    public interface IDeviceService
    {
        Task<EnrolmentCodeResponse> CreateEnrolmentCodeAsync();
        Task<DeviceEnrolResponse> EnrolAsync(DeviceEnrolRequest request);
        Task<IReadOnlyList<DeviceResponse>> ListMineAsync();
        Task<IReadOnlyList<DeviceResponse>> ListFirmAsync();
        /// <summary>The caller's own device, or any device of the firm for who manages devices.</summary>
        Task RevokeMineAsync(Guid id);
        Task RevokeInFirmAsync(Guid id);
        Task<AuthenticatedDevice?> AuthenticateAsync(Guid tenantId, Guid deviceId, string secret);
        Task<bool> IsActiveAsync(Guid deviceId);
        Task<DeviceSessionResponse> GetSessionAsync(Guid deviceId);
    }

    /// <summary>
    /// Pairing and credentials of capture clients. The user creates a short one-time code in the
    /// web app (signed in with MFA); the device redeems it once for its own long secret. Only hashes
    /// of codes and secrets are stored. A revoked device stops at its next request.
    /// </summary>
    public sealed class DeviceService(MaentlDbContext db, ITenantProvider tenant, ITenantOverride tenantOverride, BL.Access.IAccessService access, BL.Privacy.ICapturePauseService pauses) : IDeviceService
    {
        // No 0/O or 1/I: people read these codes off one screen and type them into another.
        private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private const int CodeLength = 8; // 32^8 ≈ 10^12, valid 10 minutes, sign-in rate limit applies
        public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan SeenResolution = TimeSpan.FromMinutes(1);

        public async Task<EnrolmentCodeResponse> CreateEnrolmentCodeAsync()
        {
            var userId = CurrentUser.Id(tenant);
            var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No tenant.");
            var now = DateTime.UtcNow;

            // One open code per user, also when several are asked for at the same moment.
            return await db.InLockAsync("pairing-code:" + userId, async () =>
            {
                // Expired codes of anyone are cleaned up on the way.
                await db.DeviceEnrolmentCodes.Where(c => c.ExpiresAt < now || (c.TenantId == tenantId && c.UserId == userId)).ExecuteDeleteAsync();

                var code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
                var expires = now.Add(CodeLifetime);
                db.DeviceEnrolmentCodes.Add(new DeviceEnrolmentCode { CodeHash = Hash(code), TenantId = tenantId, UserId = userId, ExpiresAt = expires });
                await db.SaveChangesAsync();
                return new EnrolmentCodeResponse($"{code[..4]}-{code[4..]}", expires);
            });
        }

        public async Task<DeviceEnrolResponse> EnrolAsync(DeviceEnrolRequest request)
        {
            var now = DateTime.UtcNow;
            var hash = Hash(NormalizeCode(request.Code));
            var code = await db.DeviceEnrolmentCodes.FirstOrDefaultAsync(c => c.CodeHash == hash && c.ExpiresAt > now);
            // Same answer for unknown, used and expired codes.
            if (code is null) throw DomainException.Invalid("The pairing code is not valid or has expired. Create a new one in Midiora.");

            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == code.UserId && u.TenantId == code.TenantId);
            var firmActive = await db.Tenants.AnyAsync(t => t.Id == code.TenantId && t.IsActive);
            if (user is not { IsActive: true } || !firmActive)
                throw DomainException.Invalid("The pairing code is not valid or has expired. Create a new one in Midiora.");

            // From here on the request works inside the code owner's firm (row-level security applies).
            tenantOverride.ActAs(code.TenantId, user.Id, user.Email);

            var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            var device = new Device
            {
                TenantId = code.TenantId,
                UserId = user.Id,
                Name = request.Name.Trim(),
                Kind = request.Kind,
                Platform = string.IsNullOrWhiteSpace(request.Platform) ? null : request.Platform.Trim(),
                SecretHash = Hash(secret),
            };
            db.Devices.Add(device);
            db.DeviceEnrolmentCodes.Remove(code); // single use: a second redeem of the same code fails the delete
            await db.SaveChangesAsync();

            return new DeviceEnrolResponse(code.TenantId, device.Id, secret, user.Email ?? string.Empty);
        }

        public async Task<IReadOnlyList<DeviceResponse>> ListMineAsync()
        {
            var userId = CurrentUser.Id(tenant);
            return await ToResponsesAsync(db.Devices.Where(d => d.UserId == userId));
        }

        public Task<IReadOnlyList<DeviceResponse>> ListFirmAsync() => ToResponsesAsync(db.Devices);

        public async Task RevokeMineAsync(Guid id)
        {
            var me = CurrentUser.Id(tenant);
            await RevokeAsync(await db.Devices.FirstOrDefaultAsync(d => d.Id == id && d.UserId == me));
        }

        public async Task RevokeInFirmAsync(Guid id)
        {
            await access.RequireAsync(Enums.Permission.DevicesManage);
            await RevokeAsync(await db.Devices.FirstOrDefaultAsync(d => d.Id == id));
        }

        private async Task RevokeAsync(Device? device)
        {
            if (device is null) throw DomainException.NotFound("Device");
            if (device.RevokedAt is not null) return;
            device.RevokedAt = DateTime.UtcNow;
            device.RevokedBy = tenant.UserEmail;
            await db.SaveChangesAsync();
        }

        public async Task<AuthenticatedDevice?> AuthenticateAsync(Guid tenantId, Guid deviceId, string secret)
        {
            tenantOverride.ActAs(tenantId, null, null);
            var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId);
            if (device is null || device.RevokedAt is not null) return null;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(secret)), Encoding.ASCII.GetBytes(device.SecretHash)))
                return null;

            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == device.UserId && u.TenantId == tenantId);
            if (user is null) return null;

            await TouchAsync(device.Id, DateTime.UtcNow);
            return new AuthenticatedDevice(device, user);
        }

        /// <summary>Checked on every ingest request, so a revoked device stops at once, not when its token expires.</summary>
        public async Task<bool> IsActiveAsync(Guid deviceId)
        {
            var userId = CurrentUser.Id(tenant);
            var lastSeen = await db.Devices.AsNoTracking()
                .Where(d => d.Id == deviceId && d.UserId == userId && d.RevokedAt == null)
                .Select(d => new { d.LastSeenAt })
                .FirstOrDefaultAsync();
            if (lastSeen is null) return false;

            var now = DateTime.UtcNow;
            if (lastSeen.LastSeenAt is null || now - lastSeen.LastSeenAt > SeenResolution) await TouchAsync(deviceId, now);
            return true;
        }

        public async Task<DeviceSessionResponse> GetSessionAsync(Guid deviceId)
        {
            var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId) ?? throw DomainException.NotFound("Device");
            var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == device.UserId);
            var firm = await db.Tenants.AsNoTracking().Where(t => t.Id == device.TenantId).Select(t => new { t.BrowserDomains, t.ExcludedApps, t.ReadDocuments }).FirstAsync();
            var pause = await pauses.GetAsync();
            return new DeviceSessionResponse(device.Id, device.Name, device.Kind, user.Email ?? string.Empty, user.DisplayName, firm.BrowserDomains, pause.Paused, pause.Until, firm.ExcludedApps, firm.ReadDocuments);
        }

        // A heartbeat, written straight to the row: no audit event, no ModifiedAt change.
        private Task TouchAsync(Guid deviceId, DateTime now) =>
            db.Devices.Where(d => d.Id == deviceId).ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenAt, now));

        private async Task<IReadOnlyList<DeviceResponse>> ToResponsesAsync(IQueryable<Device> query)
        {
            var tenantId = tenant.TenantId;
            var devices = await query.AsNoTracking().OrderBy(d => d.RevokedAt != null).ThenByDescending(d => d.CreatedAt).Take(500).ToListAsync();
            var userIds = devices.Select(d => d.UserId).Distinct().ToList();
            var names = await db.Users.AsNoTracking()
                .Where(u => u.TenantId == tenantId && userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            return devices.Select(d => new DeviceResponse(
                d.Id, d.UserId, names.GetValueOrDefault(d.UserId), d.Name, d.Kind, d.Platform,
                d.CreatedAt, d.LastSeenAt, d.RevokedAt, d.RevokedBy)).ToList();
        }

        internal static string NormalizeCode(string code) =>
            new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

        private static string Hash(string value) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
