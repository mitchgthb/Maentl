using System.ComponentModel.DataAnnotations;
using System.Text;
using BL.Clients;
using BL.Import;
using DTO;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    /// <summary>The firm's clients: everyone reads; assistants, managers and partners change and import.</summary>
    [Route("api/clients")]
    [ApiController]
    [RequirePermission(Permission.DirectoryRead)]
    public sealed class ClientsController(IClientService clients, IClientImportService import) : ControllerBase
    {
        private const long MaxImportBytes = 5 * 1024 * 1024;

        [HttpGet(Name = "listClients")]
        public async Task<ActionResult<IReadOnlyList<ClientResponse>>> List([FromQuery, StringLength(100), RegularExpression(DTO.TextPatterns.Line), DTO.NoHiddenCharacters] string? search, [FromQuery] bool includeInactive = false) =>
            Ok(await clients.ListAsync(search, includeInactive));

        [HttpGet("{id:guid}", Name = "getClient")]
        public async Task<ActionResult<ClientResponse>> Get(Guid id) => Ok(await clients.GetAsync(id));

        [HttpPost(Name = "createClient")]
        [RequirePermission(Permission.ClientsEdit)]
        public async Task<ActionResult<ClientResponse>> Create(ClientRequest request)
        {
            var created = await clients.CreateAsync(request);
            return CreatedAtRoute("getClient", new { id = created.Id }, created);
        }

        [HttpPut("{id:guid}", Name = "updateClient")]
        [RequirePermission(Permission.ClientsEdit)]
        public async Task<ActionResult<ClientResponse>> Update(Guid id, ClientRequest request) =>
            Ok(await clients.UpdateAsync(id, request));

        /// <summary>
        /// Imports clients from a .csv or .xlsx file. With dryRun=true (the default) nothing is
        /// saved and the result shows what would happen, row by row.
        /// </summary>
        [HttpPost("import", Name = "importClients")]
        [RequirePermission(Permission.ClientsEdit)]
        [RequestSizeLimit(MaxImportBytes + 64 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxImportBytes + 64 * 1024)]
        public async Task<ActionResult<ClientImportResult>> Import(IFormFile file, [FromQuery] bool dryRun = true)
        {
            if (file.Length == 0) return Problem(title: "The file is empty.", statusCode: StatusCodes.Status400BadRequest);
            if (file.Length > MaxImportBytes) return Problem(title: "The file is larger than 5 MB.", statusCode: StatusCodes.Status400BadRequest);

            await using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            stream.Position = 0;
            return Ok(await import.ImportAsync(stream, file.FileName, dryRun));
        }

        /// <summary>An empty CSV with the recognised column names.</summary>
        [HttpGet("import/template", Name = "clientImportTemplate")]
        [RequirePermission(Permission.ClientsEdit)]
        [Produces("text/csv")]
        public FileContentResult Template() =>
            File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(
                    "klantnummer;naam;kvk;btw;domeinen;contactpersoon;email;telefoon\r\n" +
                    "1001;Jansen BV;12345678;NL123456789B01;jansen.nl;Piet Jansen;piet@jansen.nl;0201234567\r\n")).ToArray(),
                "text/csv", "midiora-clients-template.csv");
    }
}
