using BL.Interfaces;
using DTO;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    /// <summary>The caller's own firm. Everyone sees the settings (employees should know how long their activity is kept); firm admins change them.</summary>
    [Route("api/firm/settings")]
    [ApiController]
    [RequirePermission(Permission.DirectoryRead)]
    public sealed class FirmSettingsController(BL.Retention.IFirmSettingsService settings) : ControllerBase
    {
        [HttpGet(Name = "getFirmSettings")]
        public async Task<ActionResult<FirmSettingsResponse>> Get() => Ok(await settings.GetAsync());

        [HttpPut(Name = "updateFirmSettings")]
        [RequirePermission(Permission.SettingsManage)]
        public async Task<ActionResult<FirmSettingsResponse>> Update(FirmSettingsRequest request) => Ok(await settings.UpdateAsync(request));
    }

    /// <summary>Users of the caller's own firm only (UserService filters on the tenant).</summary>
    [Route("api/users")]
    [ApiController]
    public sealed class UsersController(IUserService users) : ControllerBase
    {
        /// <summary>Names only, for pickers and lists. Everyone in the firm may see these.</summary>
        [HttpGet("colleagues", Name = "listColleagues")]
        [RequirePermission(Permission.DirectoryRead)]
        public async Task<ActionResult<IReadOnlyList<ColleagueResponse>>> Colleagues() => Ok(await users.GetColleaguesAsync());

        [HttpGet(Name = "listUsers")]
        [RequirePermission(Permission.UsersManage)]
        public async Task<ActionResult<IReadOnlyList<UserResponse>>> List() => Ok(await users.GetAllAsync());

        [HttpPost(Name = "saveUser")]
        [RequirePermission(Permission.UsersManage)]
        public async Task<ActionResult<UserResponse>> CreateOrUpdate(UserRequest request) =>
            Ok(await users.CreateOrUpdateAsync(request));

        [HttpPost("{email}/deactivate", Name = "deactivateUser")]
        [RequirePermission(Permission.UsersManage)]
        public async Task<IActionResult> Deactivate(string email)
        {
            if (string.Equals(email, User.GetEmail(), StringComparison.OrdinalIgnoreCase))
                return Problem(title: "You cannot deactivate yourself.", statusCode: StatusCodes.Status400BadRequest);
            return await users.DeactivateAsync(email) ? NoContent() : NotFound();
        }
    }
}
