using BL;
using BL.Devices;
using BL.Suggestions;
using BL.Work;
using DTO;
using Enums;
using Maentl.Auth;
using Maentl.Hubs;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Maentl.WebApi.Controllers
{
    /// <summary>
    /// Pairing and managing capture clients. Users pair and revoke their own devices; firm admins
    /// see and revoke every device in the firm.
    /// </summary>
    [Route("api/devices")]
    [ApiController]
    public sealed class DevicesController(IDeviceService devices) : ControllerBase
    {
        /// <summary>A one-time code (valid 10 minutes) to type into the desktop app or extension.</summary>
        [HttpPost("enrolment-codes", Name = "createEnrolmentCode")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<EnrolmentCodeResponse>> CreateCode() => Ok(await devices.CreateEnrolmentCodeAsync());

        /// <summary>Called by the device itself with the code; returns its credential once.</summary>
        [HttpPost("enrol", Name = "enrolDevice")]
        [AllowAnonymous]
        [EnableRateLimiting(RateLimits.Auth)]
        public async Task<ActionResult<DeviceEnrolResponse>> Enrol(DeviceEnrolRequest request)
        {
            // A device pairs without a session: the code says whose it is, and a session would say it too.
            if (User.Identity?.IsAuthenticated == true) throw DomainException.Conflict("A device pairs itself, without anyone signed in. Type the code in the Midiora app or extension.");
            return Ok(await devices.EnrolAsync(request));
        }

        [HttpGet(Name = "listMyDevices")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<IReadOnlyList<DeviceResponse>>> ListMine() => Ok(await devices.ListMineAsync());

        [HttpGet("firm", Name = "listFirmDevices")]
        [RequirePermission(Permission.DevicesManage)]
        public async Task<ActionResult<IReadOnlyList<DeviceResponse>>> ListFirm() => Ok(await devices.ListFirmAsync());

        /// <summary>One of your own. Needs no fresh code: a lost laptop should be off at once.</summary>
        [HttpPost("{id:guid}/revoke", Name = "revokeDevice")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<IActionResult> Revoke(Guid id)
        {
            await devices.RevokeMineAsync(id);
            return NoContent();
        }

        /// <summary>Any device of the firm.</summary>
        [HttpPost("firm/{id:guid}/revoke", Name = "revokeFirmDevice")]
        [RequirePermission(Permission.DevicesManage)]
        [RequireStepUp]
        public async Task<IActionResult> RevokeInFirm(Guid id)
        {
            await devices.RevokeInFirmAsync(id);
            return NoContent();
        }
    }

    /// <summary>
    /// Where capture clients send activity. Reachable with a device token (ingest scope, device not
    /// revoked) or an MFA session; nothing else accepts device tokens.
    /// </summary>
    [Route("api/ingest")]
    [ApiController]
    [Authorize(Policy = Policies.Ingest)]
    public sealed class IngestController(IActivityService activities, IDeviceService devices, ITenantProvider tenant, WorkNotifier notifier) : ControllerBase
    {
        // A device may only send what it can actually see.
        private static readonly IReadOnlySet<ActivitySource> DesktopSources =
            new HashSet<ActivitySource> { ActivitySource.Desktop, ActivitySource.Call, ActivitySource.Manual };
        private static readonly IReadOnlySet<ActivitySource> ExtensionSources =
            new HashSet<ActivitySource> { ActivitySource.Browser };

        [HttpPost("activities", Name = "ingestActivities")]
        [RequestSizeLimit(1024 * 1024)]
        public async Task<ActionResult<ActivityBatchResult>> Activities(ActivityBatchRequest request)
        {
            var deviceId = User.GetDeviceId();
            var allowed = deviceId is null
                ? null
                : User.FindFirst(AppClaims.DeviceKind)?.Value == nameof(DeviceKind.BrowserExtension) ? ExtensionSources : DesktopSources;
            var result = await activities.IngestAsync(request, deviceId, allowed);

            // The user's open inbox refreshes the days that got new activity (only the days are sent).
            if (result.Accepted > 0 && tenant.TenantId is { } tenantId && tenant.UserId is { } userId)
                await notifier.ActivityChangedAsync(tenantId, userId, request.Activities.Select(a => FirmClock.LocalDate(a.StartedAt)));
            return Ok(result);
        }

        /// <summary>Who this device is signed in as, for the client's status display.</summary>
        [HttpGet("session", Name = "getDeviceSession")]
        public async Task<ActionResult<DeviceSessionResponse>> Session() =>
            User.GetDeviceId() is { } deviceId
                ? Ok(await devices.GetSessionAsync(deviceId))
                : throw DomainException.Invalid("This endpoint is for enrolled devices.");
    }
}
