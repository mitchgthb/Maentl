using BL.Interfaces;
using DTO;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    // Calendar events are personal: only the owner reads or changes them.
    [Route("api/[controller]")]
    [ApiController]
    public class CalendarController : ControllerBase
    {
        private readonly ICalendarService _calendarService;

        public CalendarController(ICalendarService calendarService)
        {
            _calendarService = calendarService;
        }

        [HttpGet]
        public async Task<IActionResult> GetMine() =>
            Ok(await _calendarService.GetEventsForUserAsync(User.GetEmail()));

        [HttpGet("range")]
        public async Task<IActionResult> GetMineInRange([FromQuery] DateTime start, [FromQuery] DateTime end) =>
            Ok(await _calendarService.GetEventsForUserInRangeAsync(User.GetEmail(), start, end));

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(Guid id)
        {
            var calendarEvent = await _calendarService.GetEventByIdAsync(id);
            return calendarEvent is null || !IsOwner(calendarEvent) ? NotFound() : Ok(calendarEvent);
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] CalendarEventDto dto)
        {
            if (dto.Id != Guid.Empty)
            {
                var existing = await _calendarService.GetEventByIdAsync(dto.Id);
                if (existing is not null && !IsOwner(existing)) return NotFound();
            }

            dto.UserEmail = User.GetEmail();
            var success = await _calendarService.SaveEventAsync(dto);
            return success ? Ok() : BadRequest("Failed to save calendar event.");
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var existing = await _calendarService.GetEventByIdAsync(id);
            if (existing is null || !IsOwner(existing)) return NotFound();

            var success = await _calendarService.DeleteEventAsync(id);
            return success ? NoContent() : NotFound();
        }

        private bool IsOwner(CalendarEventDto e) =>
            string.Equals(e.UserEmail, User.GetEmail(), StringComparison.OrdinalIgnoreCase);
    }
}
