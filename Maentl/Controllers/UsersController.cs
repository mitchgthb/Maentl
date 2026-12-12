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
        [RequireStepUp]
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
        [RequireStepUp]
        [RequirePermission(Permission.UsersManage)]
        public async Task<ActionResult<UserResponse>> CreateOrUpdate(UserRequest request) =>
            Ok(await users.CreateOrUpdateAsync(request));

        [HttpPost("{id:guid}/deactivate", Name = "deactivateUser")]
        [RequireStepUp]
        [RequirePermission(Permission.UsersManage)]
        public async Task<IActionResult> Deactivate(Guid id)
        {
            await users.DeactivateAsync(id);
            return NoContent();
        }

        [HttpPost("{id:guid}/reactivate", Name = "reactivateUser")]
        [RequireStepUp]
        [RequirePermission(Permission.UsersManage)]
        public async Task<IActionResult> Reactivate(Guid id)
        {
            await users.ReactivateAsync(id);
            return NoContent();
        }

        /// <summary>For someone who lost their phone: they set up a new authenticator app after their next password.</summary>
        [HttpPost("{id:guid}/reset-mfa", Name = "resetUserMfa")]
        [RequireStepUp]
        [RequirePermission(Permission.UsersManage)]
        public async Task<IActionResult> ResetMfa(Guid id)
        {
            await users.ResetMfaAsync(id);
            return NoContent();
        }

        /// <summary>A one-time invitation to pass on to someone who never signed in. Replaces an earlier one.</summary>
        [HttpPost("{id:guid}/invitation", Name = "inviteUser")]
        [RequireStepUp]
        [RequirePermission(Permission.UsersManage)]
        public async Task<ActionResult<InvitationResponse>> Invite(Guid id)
        {
            Response.Headers.CacheControl = "no-store";
            return Ok(await users.InviteAsync(id));
        }
    }

    /// <summary>Teams and who leads them. They decide whose time a lead sees, so firm admins only, and never their own team.</summary>
    [Route("api/teams")]
    [ApiController]
    [RequirePermission(Permission.UsersManage)]
    public sealed class TeamsController(BL.Services.ITeamService teams) : ControllerBase
    {
        [HttpGet(Name = "listTeams")]
        public async Task<ActionResult<IReadOnlyList<TeamResponse>>> List() => Ok(await teams.ListAsync());

        [HttpPost(Name = "createTeam")]
        [RequireStepUp]
        public async Task<ActionResult<TeamResponse>> Create(TeamRequest request) => Ok(await teams.CreateAsync(request));

        [HttpPut("{id:guid}", Name = "updateTeam")]
        [RequireStepUp]
        public async Task<ActionResult<TeamResponse>> Update(Guid id, TeamRequest request) => Ok(await teams.UpdateAsync(id, request));

        [HttpDelete("{id:guid}", Name = "deleteTeam")]
        [RequireStepUp]
        public async Task<IActionResult> Delete(Guid id)
        {
            await teams.DeleteAsync(id);
            return NoContent();
        }
    }
}
