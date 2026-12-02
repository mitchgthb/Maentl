using BL.Interfaces;
using DTO;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    // Mail activity is personal: only the owner reads or changes it.
    [Route("api/[controller]")]
    [ApiController]
    public class EmailActivityController : ControllerBase
    {
        private readonly IEmailActivityService _emailActivityService;

        public EmailActivityController(IEmailActivityService emailActivityService)
        {
            _emailActivityService = emailActivityService;
        }

        [HttpGet]
        public async Task<IActionResult> GetMine() =>
            Ok(await _emailActivityService.GetForUserAsync(User.GetEmail()));

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(Guid id)
        {
            var activity = await _emailActivityService.GetByIdAsync(id);
            return activity is null || !IsOwner(activity) ? NotFound() : Ok(activity);
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] EmailActivityDto dto)
        {
            if (dto.Id != Guid.Empty)
            {
                var existing = await _emailActivityService.GetByIdAsync(dto.Id);
                if (existing is not null && !IsOwner(existing)) return NotFound();
            }

            dto.UserEmail = User.GetEmail();
            var success = await _emailActivityService.SaveAsync(dto);
            return success ? Ok() : BadRequest("Failed to save email activity.");
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var existing = await _emailActivityService.GetByIdAsync(id);
            if (existing is null || !IsOwner(existing)) return NotFound();

            var success = await _emailActivityService.DeleteAsync(id);
            return success ? NoContent() : NotFound();
        }

        private bool IsOwner(EmailActivityDto e) =>
            string.Equals(e.UserEmail, User.GetEmail(), StringComparison.OrdinalIgnoreCase);
    }
}
