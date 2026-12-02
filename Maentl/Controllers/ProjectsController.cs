using BL.Interfaces;
using DTO;
using Maentl.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    [Route("api/[controller]")]
    // Projects are shared by the firm: everyone reads, managers change.
    [ApiController]
    public class ProjectsController : ControllerBase
    {
        private readonly IProjectService _projectService;

        public ProjectsController(IProjectService projectService)
        {
            _projectService = projectService;
        }

        // GET: api/projects
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var projects = await _projectService.GetAllAsync();
            return Ok(projects);
        }

        // GET: api/projects/5
        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id)
        {
            var project = await _projectService.GetByIdAsync(id);
            if (project == null)
                return NotFound();

            return Ok(project);
        }

        // POST: api/projects
        [HttpPost]
        [Authorize(Policy = Policies.Manager)]
        public async Task<IActionResult> Create([FromBody] ProjectDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var created = await _projectService.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }

        // PUT: api/projects/archive/5
        [HttpPut("archive/{id}")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<IActionResult> Archive(int id)
        {
            var success = await _projectService.ArchiveAsync(id);
            if (!success)
                return NotFound();

            return NoContent();
        }

        // DELETE: api/projects/5
        [HttpDelete("{id}")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<IActionResult> Delete(int id)
        {
            var success = await _projectService.DeleteAsync(id);
            if (!success)
                return NotFound();

            return NoContent();
        }
    }
}
