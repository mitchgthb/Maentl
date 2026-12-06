using System.ComponentModel.DataAnnotations;
using BL.Suggestions;
using BL.Work;
using DTO;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    /// <summary>The service catalogue: everyone reads, managers change.</summary>
    [Route("api/service-types")]
    [ApiController]
    public sealed class ServiceTypesController(IServiceTypeService serviceTypes) : ControllerBase
    {
        [HttpGet(Name = "listServiceTypes")]
        public async Task<ActionResult<IReadOnlyList<ServiceTypeResponse>>> List([FromQuery] bool includeInactive = false) =>
            Ok(await serviceTypes.ListAsync(includeInactive));

        [HttpPost(Name = "createServiceType")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<ActionResult<ServiceTypeResponse>> Create(ServiceTypeRequest request) =>
            StatusCode(StatusCodes.Status201Created, await serviceTypes.CreateAsync(request));

        [HttpPut("{id:guid}", Name = "updateServiceType")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<ActionResult<ServiceTypeResponse>> Update(Guid id, ServiceTypeRequest request) =>
            Ok(await serviceTypes.UpdateAsync(id, request));
    }

    /// <summary>Dossiers: everyone reads and moves the status along; managers create and change them.</summary>
    [Route("api/dossiers")]
    [ApiController]
    public sealed class DossiersController(IDossierService dossiers) : ControllerBase
    {
        [HttpGet(Name = "listDossiers")]
        public async Task<ActionResult<IReadOnlyList<DossierResponse>>> List(
            [FromQuery] Guid? clientId, [FromQuery, Range(2000, 2100)] int? taxYear, [FromQuery] DossierStatus? status,
            [FromQuery, StringLength(100), RegularExpression(DTO.TextPatterns.Line), DTO.NoHiddenCharacters] string? search) =>
            Ok(await dossiers.ListAsync(clientId, taxYear, status, search));

        [HttpGet("{id:guid}", Name = "getDossier")]
        public async Task<ActionResult<DossierResponse>> Get(Guid id) => Ok(await dossiers.GetAsync(id));

        [HttpPost(Name = "createDossier")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<ActionResult<DossierResponse>> Create(DossierRequest request)
        {
            var created = await dossiers.CreateAsync(request);
            return CreatedAtRoute("getDossier", new { id = created.Id }, created);
        }

        [HttpPut("{id:guid}", Name = "updateDossier")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<ActionResult<DossierResponse>> Update(Guid id, DossierRequest request) =>
            Ok(await dossiers.UpdateAsync(id, request));

        [HttpPatch("{id:guid}/status", Name = "setDossierStatus")]
        public async Task<ActionResult<DossierResponse>> SetStatus(Guid id, DossierStatusRequest request) =>
            Ok(await dossiers.SetStatusAsync(id, request.Status));
    }

    /// <summary>
    /// Captured activity. Personal: only the employee it belongs to can send, read or delete it.
    /// Capture clients send it through /api/ingest (IngestController).
    /// </summary>
    [Route("api/activities")]
    [ApiController]
    public sealed class ActivitiesController(IActivityService activities) : ControllerBase
    {
        [HttpGet(Name = "listMyActivities")]
        public async Task<ActionResult<IReadOnlyList<ActivityResponse>>> ListMine([FromQuery] DateTime from, [FromQuery] DateTime to)
        {
            BL.DateRange.Check(from, to);
            return Ok(await activities.ListMineAsync(from.ToUniversalTime(), to.ToUniversalTime()));
        }

        [HttpDelete("{id:guid}", Name = "deleteMyActivity")]
        public async Task<IActionResult> DeleteMine(Guid id)
        {
            await activities.DeleteMineAsync(id);
            return NoContent();
        }
    }

    /// <summary>
    /// The timesheet inbox: the signed-in user's own suggestions. Building a day turns its captured
    /// activity into suggestions; the user accepts (makes a time entry), splits or rejects each one.
    /// </summary>
    [Route("api/suggestions")]
    [ApiController]
    public sealed class SuggestionsController(ISuggestionService suggestions) : ControllerBase
    {
        /// <param name="day">A day in the firm's time (Europe/Amsterdam); all days when left out.</param>
        [HttpGet(Name = "listMySuggestions")]
        public async Task<ActionResult<IReadOnlyList<SuggestionResponse>>> ListMine([FromQuery] DateOnly? day, [FromQuery] SuggestionStatus? status) =>
            Ok(await suggestions.ListMineAsync(day, status));

        [HttpPost("build", Name = "buildMySuggestions")]
        public async Task<ActionResult<SuggestionBuildResult>> Build([FromQuery] DateOnly day) =>
            Ok(await suggestions.BuildMineAsync(day));

        [HttpPost("{id:guid}/accept", Name = "acceptSuggestion")]
        public async Task<ActionResult<TimeEntryResponse>> Accept(Guid id, AcceptSuggestionRequest request) =>
            Ok(await suggestions.AcceptAsync(id, request));

        [HttpPost("{id:guid}/split", Name = "splitSuggestion")]
        public async Task<ActionResult<IReadOnlyList<SuggestionResponse>>> Split(Guid id, SplitSuggestionRequest request) =>
            Ok(await suggestions.SplitAsync(id, request.Minutes));

        [HttpPost("{id:guid}/reject", Name = "rejectSuggestion")]
        public async Task<IActionResult> Reject(Guid id)
        {
            await suggestions.RejectAsync(id);
            return NoContent();
        }
    }

    /// <summary>
    /// Time entries: employees manage their own drafts and confirm them; managers read the
    /// firm's entries and approve other people's confirmed time (never their own).
    /// </summary>
    [Route("api/time-entries")]
    [ApiController]
    public sealed class TimeEntriesController(ITimeEntryService entries) : ControllerBase
    {
        [HttpGet(Name = "listMyTimeEntries")]
        public async Task<ActionResult<IReadOnlyList<TimeEntryResponse>>> ListMine([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            BL.DateRange.Check(from, to);
            return Ok(await entries.ListMineAsync(from, to));
        }

        [HttpGet("firm", Name = "listFirmTimeEntries")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<ActionResult<IReadOnlyList<TimeEntryResponse>>> ListFirm(
            [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? userId)
        {
            BL.DateRange.Check(from, to);
            return Ok(await entries.ListFirmAsync(from, to, userId));
        }

        [HttpGet("{id:guid}", Name = "getTimeEntry")]
        public async Task<ActionResult<TimeEntryResponse>> Get(Guid id) =>
            Ok(await entries.GetAsync(id, canSeeFirm: User.IsManagerOrAbove()));

        [HttpPost(Name = "createTimeEntry")]
        public async Task<ActionResult<TimeEntryResponse>> Create(TimeEntryRequest request)
        {
            var created = await entries.CreateAsync(request);
            return CreatedAtRoute("getTimeEntry", new { id = created.Id }, created);
        }

        [HttpPut("{id:guid}", Name = "updateTimeEntry")]
        public async Task<ActionResult<TimeEntryResponse>> Update(Guid id, TimeEntryRequest request) =>
            Ok(await entries.UpdateAsync(id, request));

        [HttpPost("{id:guid}/confirm", Name = "confirmTimeEntry")]
        public async Task<ActionResult<TimeEntryResponse>> Confirm(Guid id) => Ok(await entries.ConfirmAsync(id));

        [HttpPost("{id:guid}/approve", Name = "approveTimeEntry")]
        [Authorize(Policy = Policies.Manager)]
        public async Task<ActionResult<TimeEntryResponse>> Approve(Guid id) => Ok(await entries.ApproveAsync(id));

        [HttpDelete("{id:guid}", Name = "deleteTimeEntry")]
        public async Task<IActionResult> Delete(Guid id)
        {
            await entries.DeleteAsync(id);
            return NoContent();
        }
    }

    /// <summary>The append-only change log, for firm admins.</summary>
    [Route("api/audit")]
    [ApiController]
    [Authorize(Policy = Policies.FirmAdmin)]
    public sealed class AuditController(IAuditService audit) : ControllerBase
    {
        [HttpGet(Name = "listAuditEvents")]
        public async Task<ActionResult<IReadOnlyList<AuditEventResponse>>> List(
            [FromQuery, StringLength(100), RegularExpression("^[A-Za-z]+$")] string? entityType,
            [FromQuery, StringLength(100), RegularExpression(DTO.TextPatterns.Line), DTO.NoHiddenCharacters] string? entityId,
            [FromQuery, Range(1, 500)] int take = 100) =>
            Ok(await audit.ListAsync(entityType, entityId, take));
    }
}
