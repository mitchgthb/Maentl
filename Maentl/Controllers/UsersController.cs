using BL.Interfaces;
using DTO;
using Maentl.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    // Users of the caller's own firm only (UserService filters on the tenant).
    [Route("api/[controller]")]
    [ApiController]
    public class UsersController : ControllerBase
    {
        private readonly IUserService _userService;

        public UsersController(IUserService userService)
        {
            _userService = userService;
        }

        [HttpGet]
        [Authorize(Policy = Policies.Manager)]
        public async Task<IActionResult> GetAll() => Ok(await _userService.GetAllAsync());

        [HttpPost]
        [Authorize(Policy = Policies.FirmAdmin)]
        public async Task<IActionResult> CreateOrUpdate(UserDto user)
        {
            try
            {
                return Ok(await _userService.CreateOrUpdateAsync(user));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("{email}/deactivate")]
        [Authorize(Policy = Policies.FirmAdmin)]
        public async Task<IActionResult> Deactivate(string email)
        {
            if (string.Equals(email, User.GetEmail(), StringComparison.OrdinalIgnoreCase))
                return BadRequest("You cannot deactivate yourself.");
            return await _userService.DeactivateAsync(email) ? NoContent() : NotFound();
        }
    }
}
