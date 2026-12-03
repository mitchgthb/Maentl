using BL.Interfaces;
using DTO;
using Maentl.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    /// <summary>The caller's own firm. Everyone sees the settings (employees should know how long their activity is kept); firm admins change them.</summary>
    [Route("api/firm/settings")]
    [ApiController]
    public sealed class FirmSettingsController(BL.Retention.IFirmSettingsService settings) : ControllerBase
    {
        [HttpGet(Name = "getFirmSettings")]
        public async Task<ActionResult<FirmSettingsResponse>> Get() => Ok(await settings.GetAsync());

        [HttpPut(Name = "updateFirmSettings")]
        [Authorize(Policy = Policies.FirmAdmin)]
        public async Task<ActionResult<FirmSettingsResponse>> Update(FirmSettingsRequest request) => Ok(await settings.UpdateAsync(request));
    }

    /// <summary>Users of the caller's own firm only (UserService filters on the tenant).</summary>
    [Route("api/users")]
    [ApiController]
    public sealed class UsersController(IUserService users) : ControllerBase
    {
        [HttpGet(Name = "listUsers")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<ActionResult<IReadOnlyList<UserResponse>>> List() => Ok(await users.GetAllAsync());

        [HttpPost(Name = "saveUser")]
        [Authorize(Policy = Policies.FirmAdmin)]
        public async Task<ActionResult<UserResponse>> CreateOrUpdate(UserRequest request) =>
            Ok(await users.CreateOrUpdateAsync(request));

        [HttpPost("{email}/deactivate", Name = "deactivateUser")]
        [Authorize(Policy = Policies.FirmAdmin)]
        public async Task<IActionResult> Deactivate(string email)
        {
            if (string.Equals(email, User.GetEmail(), StringComparison.OrdinalIgnoreCase))
                return Problem(title: "You cannot deactivate yourself.", statusCode: StatusCodes.Status400BadRequest);
            return await users.DeactivateAsync(email) ? NoContent() : NotFound();
        }
    }
}
