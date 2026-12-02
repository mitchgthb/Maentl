using BL.Interfaces;
using DTO;
using Maentl.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    // Tenant isolation is enforced underneath (query filters + row-level security).
    // Here: users see and change their own entries; managers may also read and approve their firm's.
    [Route("api/[controller]")]
    [ApiController]
    public class WorkEntriesController : ControllerBase
    {
        private readonly IWorkEntryService _workEntryService;

        public WorkEntriesController(IWorkEntryService workEntryService)
        {
            _workEntryService = workEntryService;
        }

        [HttpGet]
        public async Task<IActionResult> GetMine()
        {
            var entries = await _workEntryService.GetAllByUserAsync(User.GetEmail());
            return Ok(entries);
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id)
        {
            var entry = await _workEntryService.GetByIdAsync(id);
            return entry is null || !CanRead(entry) ? NotFound() : Ok(entry);
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] WorkEntryDto dto)
        {
            dto.Id = 0;
            dto.UserEmail = User.GetEmail();
            var created = await _workEntryService.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] WorkEntryDto dto)
        {
            var existing = await _workEntryService.GetByIdAsync(id);
            if (existing is null || !IsOwner(existing)) return NotFound();
            if (existing.IsApproved) return Conflict("Approved entries cannot be changed.");

            dto.Id = id;
            var success = await _workEntryService.SaveAsync(dto);
            return success ? NoContent() : NotFound();
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var existing = await _workEntryService.GetByIdAsync(id);
            if (existing is null || !IsOwner(existing)) return NotFound();
            if (existing.IsApproved) return Conflict("Approved entries cannot be deleted.");

            var success = await _workEntryService.DeleteAsync(id);
            return success ? NoContent() : NotFound();
        }

        [HttpPost("{id}/approve")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<IActionResult> Approve(int id)
        {
            var existing = await _workEntryService.GetByIdAsync(id);
            if (existing is null) return NotFound();
            if (IsOwner(existing)) return Forbid(); // no approving your own time

            var success = await _workEntryService.ApproveAsync(id, User.GetEmail());
            return success ? NoContent() : NotFound();
        }

        private bool IsOwner(WorkEntryDto entry) =>
            string.Equals(entry.UserEmail, User.GetEmail(), StringComparison.OrdinalIgnoreCase);

        private bool CanRead(WorkEntryDto entry) => IsOwner(entry) || User.IsManagerOrAbove();
    }
}
