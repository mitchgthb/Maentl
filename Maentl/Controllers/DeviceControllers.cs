using BL;
using BL.Devices;
using BL.Work;
using DTO;
using Enums;
using Maentl.Auth;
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
        public async Task<ActionResult<EnrolmentCodeResponse>> CreateCode() => Ok(await devices.CreateEnrolmentCodeAsync());

        /// <summary>Called by the device itself with the code; returns its credential once.</summary>
        [HttpPost("enrol", Name = "enrolDevice")]
        [AllowAnonymous]
        [EnableRateLimiting(RateLimits.Auth)]
        public async Task<ActionResult<DeviceEnrolResponse>> Enrol(DeviceEnrolRequest request) => Ok(await devices.EnrolAsync(request));

        [HttpGet(Name = "listMyDevices")]
        public async Task<ActionResult<IReadOnlyList<DeviceResponse>>> ListMine() => Ok(await devices.ListMineAsync());

        [HttpGet("firm", Name = "listFirmDevices")]
        [Authorize(Policy = Policies.FirmAdmin)]
        public async Task<ActionResult<IReadOnlyList<DeviceResponse>>> ListFirm() => Ok(await devices.ListFirmAsync());

        [HttpPost("{id:guid}/revoke", Name = "revokeDevice")]
        public async Task<IActionResult> Revoke(Guid id)
        {
            await devices.RevokeAsync(id, asFirmAdmin: User.IsInRole(nameof(UserRole.Admin)));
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
    public sealed class IngestController(IActivityService activities, IDeviceService devices) : ControllerBase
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
            return Ok(await activities.IngestAsync(request, deviceId, allowed));
        }

        /// <summary>Who this device is signed in as, for the client's status display.</summary>
        [HttpGet("session", Name = "getDeviceSession")]
        public async Task<ActionResult<DeviceSessionResponse>> Session() =>
            User.GetDeviceId() is { } deviceId
                ? Ok(await devices.GetSessionAsync(deviceId))
                : throw DomainException.Invalid("This endpoint is for enrolled devices.");
    }
}
