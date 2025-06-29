using Maentl.DTO;
using Maentl.BL.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace Maentl.WebApi.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class EmailController : ControllerBase
    {
        private readonly IEmailService _emailService;
        private readonly ILogger<EmailController> _logger;

        public EmailController(IEmailService emailService, ILogger<EmailController> logger)
        {
            _emailService = emailService;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var emails = await _emailService.GetAllAsync();
            return Ok(emails);
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(Guid id)
        {
            var email = await _emailService.GetByIdAsync(id);
            return email == null ? NotFound() : Ok(email);
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] EmailDto dto)
        {
            var success = await _emailService.SaveAsync(dto);
            return success ? Ok() : BadRequest("Failed to save email.");
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var success = await _emailService.DeleteAsync(id);
            return success ? Ok() : NotFound();
        }

        [HttpGet("work/{workId}")]
        public async Task<IActionResult> GetByWorkId(int workId)
        {
            var emails = await _emailService.GetByWorkEntryIdAsync(workId);
            return Ok(emails);
        }
    }
}
