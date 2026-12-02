using BL.Interfaces;
using DTO;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    // Documents belong to the user who registered them; managers may read the firm's documents.
    [Route("api/[controller]")]
    [ApiController]
    public class DocumentsController : ControllerBase
    {
        private readonly IDocumentService _documentService;

        public DocumentsController(IDocumentService documentService)
        {
            _documentService = documentService;
        }

        [HttpGet]
        public async Task<IActionResult> GetMine() =>
            Ok(await _documentService.GetAllForUserAsync(User.GetEmail()));

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(Guid id)
        {
            var doc = await _documentService.GetByIdAsync(id);
            return doc is null || !(IsOwner(doc) || User.IsManagerOrAbove()) ? NotFound() : Ok(doc);
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] DocumentDto dto)
        {
            dto.Id = Guid.Empty;
            var created = await _documentService.UploadAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> Update(Guid id, [FromBody] DocumentDto dto)
        {
            var existing = await _documentService.GetByIdAsync(id);
            if (existing is null || !IsOwner(existing)) return NotFound();

            dto.Id = id;
            var success = await _documentService.SaveAsync(dto);
            return success ? NoContent() : NotFound();
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var existing = await _documentService.GetByIdAsync(id);
            if (existing is null || !IsOwner(existing)) return NotFound();

            var success = await _documentService.DeleteAsync(id);
            return success ? NoContent() : NotFound();
        }

        // CreatedBy is stamped by the server on insert, so it is trustworthy.
        private bool IsOwner(DocumentDto d) =>
            string.Equals(d.CreatedBy, User.GetEmail(), StringComparison.OrdinalIgnoreCase);
    }
}
