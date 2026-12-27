using BL.Microsoft365;
using DTO;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Maentl.WebApi.Controllers
{
    /// <summary>Whether the firm uses its Microsoft 365 with Midiora. Who connected is not shown here: that is up to each person.</summary>
    [Route("api/firm/microsoft365")]
    [ApiController]
    [RequirePermission(Permission.SettingsManage)]
    public sealed class FirmMicrosoft365Controller(IMicrosoft365Service microsoft) : ControllerBase
    {
        [HttpGet(Name = "getFirmMicrosoft365")]
        public async Task<ActionResult<FirmMicrosoft365Response>> Get() => Ok(await microsoft.GetFirmAsync());

        [HttpPut(Name = "switchOnFirmMicrosoft365")]
        [RequireStepUp]
        public async Task<ActionResult<FirmMicrosoft365Response>> SwitchOn(FirmMicrosoft365Request request) => Ok(await microsoft.SwitchOnAsync(request));

        /// <summary>Withdraws it: deletes every connection of the firm at once.</summary>
        [HttpDelete(Name = "switchOffFirmMicrosoft365")]
        [RequireStepUp]
        public async Task<IActionResult> SwitchOff()
        {
            await microsoft.SwitchOffAsync();
            return NoContent();
        }
    }

    /// <summary>The signed-in person's own connection.</summary>
    [Route("api/microsoft365")]
    [ApiController]
    [RequirePermission(Permission.OwnWork)]
    public sealed class Microsoft365Controller(IMicrosoft365Service microsoft) : ControllerBase
    {
        private const string PendingCookie = "__Host-midiora-m365";

        // Like the session cookie: this browser, this site, no script. The content is encrypted for one person.
        private static CookieOptions Cookie(TimeSpan? age = null) =>
            new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true, MaxAge = age };

        [HttpGet(Name = "getMyMicrosoft365")]
        public async Task<ActionResult<MyMicrosoft365Response>> Get() => Ok(await microsoft.GetMineAsync());

        /// <summary>Starts connecting: returns the address at Microsoft to go to.</summary>
        [HttpPost("start", Name = "startMyMicrosoft365")]
        [EnableRateLimiting(RateLimits.Auth)]
        public async Task<ActionResult<Microsoft365StartResponse>> Start(CancellationToken ct)
        {
            var (url, pending) = await microsoft.StartAsync(ct);
            Response.Cookies.Append(PendingCookie, pending, Cookie(Microsoft365Service.SignInTime));
            return Ok(new Microsoft365StartResponse(url));
        }

        /// <summary>Finishes it with what Microsoft sent back to the browser. Works once per start.</summary>
        [HttpPost("complete", Name = "completeMyMicrosoft365")]
        [EnableRateLimiting(RateLimits.Auth)]
        public async Task<ActionResult<MyMicrosoft365Response>> Complete(Microsoft365CompleteRequest request, CancellationToken ct)
        {
            // As the response starts: an error clears the headers that were set before it.
            Response.OnStarting(() =>
            {
                Response.Cookies.Delete(PendingCookie, Cookie());
                return Task.CompletedTask;
            });
            return Ok(await microsoft.CompleteAsync(request.Code, request.State, Request.Cookies[PendingCookie], ct));
        }

        [HttpPost("check", Name = "checkMyMicrosoft365")]
        [EnableRateLimiting(RateLimits.Auth)]
        public async Task<ActionResult<MyMicrosoft365Response>> Check(CancellationToken ct) => Ok(await microsoft.CheckAsync(ct));

        /// <summary>Opts out. Needs no fresh code: stopping is always easy.</summary>
        [HttpDelete(Name = "disconnectMyMicrosoft365")]
        public async Task<IActionResult> Disconnect()
        {
            await microsoft.DisconnectAsync();
            return NoContent();
        }
    }
}
