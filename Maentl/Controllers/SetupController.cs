using BL.Firms;
using DTO;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    /// <summary>What is already there, for the set-up page and the first-day list. Reads only.</summary>
    [Route("api/setup")]
    [ApiController]
    public sealed class SetupController(ISetupService setup) : ControllerBase
    {
        /// <summary>For who sets up the firm: firm admins and partners.</summary>
        [HttpGet("firm", Name = "getFirmSetup")]
        [RequirePermission(Permission.UsersManage, Permission.ServicesEdit)]
        public async Task<ActionResult<FirmSetupResponse>> Firm() => Ok(await setup.GetFirmAsync());

        /// <summary>One's own first day.</summary>
        [HttpGet("me", Name = "getMySetup")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<MySetupResponse>> Mine() => Ok(await setup.GetMineAsync());
    }
}
