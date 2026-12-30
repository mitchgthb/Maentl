using System.ComponentModel.DataAnnotations;
using System.Text;
using BL.Suggestions;
using BL.Work;
using DTO;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    /// <summary>The service catalogue: everyone reads, partners change.</summary>
    [Route("api/service-types")]
    [ApiController]
    [RequirePermission(Permission.DirectoryRead)]
    public sealed class ServiceTypesController(IServiceTypeService serviceTypes) : ControllerBase
    {
        [HttpGet(Name = "listServiceTypes")]
        public async Task<ActionResult<IReadOnlyList<ServiceTypeResponse>>> List([FromQuery] bool includeInactive = false) =>
            Ok(await serviceTypes.ListAsync(includeInactive));

        [HttpPost(Name = "createServiceType")]
        [RequirePermission(Permission.ServicesEdit)]
        public async Task<ActionResult<ServiceTypeResponse>> Create(ServiceTypeRequest request) =>
            StatusCode(StatusCodes.Status201Created, await serviceTypes.CreateAsync(request));

        [HttpPut("{id:guid}", Name = "updateServiceType")]
        [RequirePermission(Permission.ServicesEdit)]
        public async Task<ActionResult<ServiceTypeResponse>> Update(Guid id, ServiceTypeUpdateRequest request) =>
            Ok(await serviceTypes.UpdateAsync(id, request));

        /// <summary>The price from this date on. Amounts that were already confirmed stay as they are.</summary>
        [HttpPut("{id:guid}/prices/{validFrom}", Name = "setServicePrice")]
        [RequirePermission(Permission.ServicesEdit)]
        public async Task<ActionResult<ServiceTypeResponse>> SetPrice(Guid id, [DTO.YearBetween(2000, 2100)] DateOnly validFrom, ServicePriceRequest request) =>
            Ok(await serviceTypes.SetPriceAsync(id, validFrom, request));

        /// <summary>Takes back a planned price; one that has started stays.</summary>
        [HttpDelete("{id:guid}/prices/{validFrom}", Name = "cancelServicePrice")]
        [RequirePermission(Permission.ServicesEdit)]
        public async Task<ActionResult<ServiceTypeResponse>> CancelPrice(Guid id, [DTO.YearBetween(2000, 2100)] DateOnly validFrom) =>
            Ok(await serviceTypes.CancelPriceAsync(id, validFrom));
    }

    /// <summary>Dossiers: everyone reads and moves the status along; assistants, managers and partners create and change them.</summary>
    [Route("api/dossiers")]
    [ApiController]
    [RequirePermission(Permission.DirectoryRead)]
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
        [RequirePermission(Permission.ClientsEdit)]
        public async Task<ActionResult<DossierResponse>> Create(DossierRequest request)
        {
            var created = await dossiers.CreateAsync(request);
            return CreatedAtRoute("getDossier", new { id = created.Id }, created);
        }

        [HttpPut("{id:guid}", Name = "updateDossier")]
        [RequirePermission(Permission.ClientsEdit)]
        public async Task<ActionResult<DossierResponse>> Update(Guid id, DossierRequest request) =>
            Ok(await dossiers.UpdateAsync(id, request));

        [HttpPatch("{id:guid}/status", Name = "setDossierStatus")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<DossierResponse>> SetStatus(Guid id, DossierStatusRequest request) =>
            Ok(await dossiers.SetStatusAsync(id, request.Status));
    }

    /// <summary>
    /// Captured activity. Personal: only the employee it belongs to can send, read or delete it.
    /// Capture clients send it through /api/ingest (IngestController).
    /// </summary>
    [Route("api/activities")]
    [ApiController]
    [RequirePermission(Permission.OwnWork)]
    public sealed class ActivitiesController(IActivityService activities, ISuggestionService suggestions) : ControllerBase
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
            await suggestions.DeleteActivityAsync(id);
            return NoContent();
        }

        /// <summary>Deletes everything captured in a period, for good. Booked time stays.</summary>
        [HttpDelete(Name = "deleteMyActivities")]
        public async Task<IActionResult> DeleteAllMine([FromQuery] DateTime from, [FromQuery] DateTime to)
        {
            BL.DateRange.Check(from, to);
            await suggestions.DeleteActivitiesAsync(from.ToUniversalTime(), to.ToUniversalTime());
            return NoContent();
        }
    }

    /// <summary>What Midiora keeps about the signed-in user and who sees it. Always about the caller, never about someone else.</summary>
    [Route("api/my-data")]
    [ApiController]
    public sealed class MyDataController(BL.Privacy.IMyDataService myData, BL.Privacy.ICapturePauseService pauses, ISuggestionService suggestions) : ControllerBase
    {
        [HttpGet(Name = "getMyData")]
        [RequirePermission(Permission.DirectoryRead)]
        public async Task<ActionResult<MyDataResponse>> Get() => Ok(await myData.GetAsync());

        /// <summary>Who approved, returned or exported the caller's time, per day.</summary>
        [HttpGet("decisions", Name = "listMyTimeDecisions")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<IReadOnlyList<TimeDecisionResponse>>> Decisions([FromQuery] DateOnly from, [FromQuery] DateOnly to) =>
            Ok(await myData.ListDecisionsAsync(from, to));

        /// <summary>Stops recording on all of the caller's devices. Nobody else sees this.</summary>
        [HttpPost("pause", Name = "pauseMyCapture")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<CapturePauseResponse>> Pause(CapturePauseRequest request) => Ok(await pauses.PauseAsync(request.Minutes));

        [HttpPost("resume", Name = "resumeMyCapture")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<CapturePauseResponse>> Resume() => Ok(await pauses.ResumeAsync());

        /// <summary>Forgets what the caller's inbox learned from their bookings, for good. Booked time stays.</summary>
        [HttpDelete("learned", Name = "forgetWhatMyInboxLearned")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<IActionResult> ForgetLearned()
        {
            await suggestions.ForgetLearnedAsync();
            return NoContent();
        }
    }

    /// <summary>
    /// The timesheet inbox: the signed-in user's own suggestions. Building a day turns its captured
    /// activity into suggestions; the user accepts (makes a time entry), splits or rejects each one.
    /// </summary>
    [Route("api/suggestions")]
    [ApiController]
    [RequirePermission(Permission.OwnWork)]
    public sealed class SuggestionsController(ISuggestionService suggestions, BL.Microsoft365.IMicrosoftDayService microsoft) : ControllerBase
    {
        /// <param name="day">A day in the firm's time (Europe/Amsterdam); all days when left out.</param>
        [HttpGet(Name = "listMySuggestions")]
        public async Task<ActionResult<IReadOnlyList<SuggestionResponse>>> ListMine([FromQuery] DateOnly? day, [FromQuery] SuggestionStatus? status)
        {
            if (day is { } d) BL.DateRange.Check(d, d);
            return Ok(await suggestions.ListMineAsync(day, status));
        }

        /// <summary>Reads the user's own calendar and sent mail for that day first, when they connected Microsoft 365.</summary>
        [HttpPost("build", Name = "buildMySuggestions")]
        public async Task<ActionResult<SuggestionBuildResult>> Build([FromQuery] DateOnly day, CancellationToken ct)
        {
            BL.DateRange.Check(day, day); // also refuses a missing day
            var read = await microsoft.ReadDayAsync(day, ct);
            return Ok(await suggestions.BuildMineAsync(day) with { Calendar = read.Calendar, Mail = read.Mail });
        }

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

    /// <summary>How suggestions ended in the whole firm, per week. For partners, and only when the firm switched it on.</summary>
    [Route("api/pilot-report")]
    [ApiController]
    [RequirePermission(Permission.FirmTime)]
    public sealed class PilotReportController(IPilotReportService report) : ControllerBase
    {
        [HttpGet(Name = "getPilotReport")]
        public async Task<ActionResult<PilotReportResponse>> Get() => Ok(await report.GetAsync());
    }

    /// <summary>How accurate the suggestions were, for the signed-in user about their own work. Nobody else can ask for it.</summary>
    [Route("api/my-accuracy")]
    [ApiController]
    [RequirePermission(Permission.OwnWork)]
    public sealed class AccuracyController(IAccuracyService accuracy) : ControllerBase
    {
        private const int MaxNotesBytes = 1024 * 1024;

        [HttpGet(Name = "getMyAccuracy")]
        public async Task<ActionResult<AccuracyResponse>> Get([FromQuery] DateOnly from, [FromQuery] DateOnly to) =>
            Ok(await accuracy.MineAsync(from, to));

        /// <summary>
        /// Compares the user's own notes (.csv or .xlsx) with what was suggested. The file is only read:
        /// it stays in memory for this one request and nothing of it is stored.
        /// </summary>
        [HttpPost("notes", Name = "compareMyNotes")]
        [RequestSizeLimit(MaxNotesBytes + 64 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxNotesBytes + 64 * 1024, MemoryBufferThreshold = MaxNotesBytes + 64 * 1024)]
        public async Task<ActionResult<NotesResult>> Compare(IFormFile file)
        {
            if (file.Length == 0) return Problem(title: "The file is empty.", statusCode: StatusCodes.Status400BadRequest);
            if (file.Length > MaxNotesBytes) return Problem(title: "The file is larger than 1 MB.", statusCode: StatusCodes.Status400BadRequest);
            await using var stream = file.OpenReadStream();
            return Ok(await accuracy.CompareAsync(stream, file.FileName));
        }

        /// <summary>A CSV with the column names and an example line.</summary>
        [HttpGet("notes/template", Name = "myNotesTemplate")]
        [Produces("text/csv")]
        public FileContentResult Template() =>
            File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("datum;van;tot;klant;wat\r\n28-12-2026;9:00;9:45;Voorbeeld BV;Aangifte nagekeken\r\n")],
                "text/csv", "midiora-my-notes.csv");
    }

    /// <summary>
    /// Time entries: employees manage their own drafts and confirm them; managers and partners
    /// read confirmed entries and approve other people's confirmed time (never their own). Managers
    /// for the teams they lead, partners for the firm: BL.Access.TimeScope.
    /// </summary>
    [Route("api/time-entries")]
    [ApiController]
    public sealed class TimeEntriesController(ITimeEntryService entries, ITimeOverviewService overview, ITimeExportService exports) : ControllerBase
    {
        [HttpGet(Name = "listMyTimeEntries")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<IReadOnlyList<TimeEntryResponse>>> ListMine([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            BL.DateRange.Check(from, to);
            return Ok(await entries.ListMineAsync(from, to));
        }

        [HttpGet("firm", Name = "listFirmTimeEntries")]
        [RequirePermission(Permission.TimeView)]
        public async Task<ActionResult<IReadOnlyList<TimeEntryResponse>>> ListFirm(
            [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? userId)
        {
            BL.DateRange.Check(from, to);
            return Ok(await entries.ListFirmAsync(from, to, userId));
        }

        /// <summary>The people whose confirmed time the caller sees, for the filter on that list.</summary>
        [HttpGet("colleagues", Name = "listTimeColleagues")]
        [RequirePermission(Permission.TimeView)]
        public async Task<ActionResult<IReadOnlyList<ColleagueResponse>>> Colleagues() => Ok(await entries.ListColleaguesAsync());

        [HttpGet("{id:guid}", Name = "getTimeEntry")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<TimeEntryResponse>> Get(Guid id) =>
            Ok(await entries.GetAsync(id));

        [HttpPost(Name = "createTimeEntry")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<TimeEntryResponse>> Create(TimeEntryRequest request)
        {
            var created = await entries.CreateAsync(request);
            return CreatedAtRoute("getTimeEntry", new { id = created.Id }, created);
        }

        [HttpPut("{id:guid}", Name = "updateTimeEntry")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<TimeEntryResponse>> Update(Guid id, TimeEntryRequest request) =>
            Ok(await entries.UpdateAsync(id, request));

        [HttpPost("{id:guid}/confirm", Name = "confirmTimeEntry")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<TimeEntryResponse>> Confirm(Guid id) => Ok(await entries.ConfirmAsync(id));

        [HttpPost("{id:guid}/approve", Name = "approveTimeEntry")]
        [RequirePermission(Permission.TimeApprove)]
        public async Task<ActionResult<TimeEntryResponse>> Approve(Guid id) => Ok(await entries.ApproveAsync(id));

        /// <summary>Several at once, for example someone's week. When one cannot be approved, none is.</summary>
        [HttpPost("approve", Name = "approveTimeEntries")]
        [RequirePermission(Permission.TimeApprove)]
        public async Task<IActionResult> ApproveAll(ApproveTimeRequest request)
        {
            await entries.ApproveAsync(request.Ids);
            return NoContent();
        }

        /// <summary>Back to the owner with a note. Nobody corrects someone else's time.</summary>
        [HttpPost("return", Name = "returnTimeEntries")]
        [RequirePermission(Permission.TimeApprove)]
        public async Task<IActionResult> Return(ReturnTimeRequest request)
        {
            await entries.ReturnAsync(request.Ids, request.Note);
            return NoContent();
        }

        [HttpGet("returned", Name = "listReturnedTimeEntries")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<IReadOnlyList<TimeEntryResponse>>> ListReturned() => Ok(await entries.ListReturnedAsync());

        [HttpGet("todo", Name = "getTimeTodo")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<ActionResult<TimeTodoResponse>> Todo() => Ok(await overview.GetTodoAsync());

        /// <param name="day">Any day of the week to show.</param>
        [HttpGet("team-week", Name = "getTeamWeek")]
        [RequirePermission(Permission.TimeView)]
        public async Task<ActionResult<TeamWeekResponse>> TeamWeek([FromQuery] DateOnly day)
        {
            BL.DateRange.Check(day, day); // also refuses a missing day
            return Ok(await overview.GetWeekAsync(day));
        }

        [HttpGet("firm-overview", Name = "getFirmOverview")]
        [RequirePermission(Permission.FirmTime)]
        public async Task<ActionResult<FirmOverviewResponse>> FirmOverview([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            BL.DateRange.Check(from, to);
            return Ok(await overview.GetFirmAsync(from, to));
        }

        /// <summary>The approved time of a period as a CSV file. It is marked as exported, and every partner sees who did it.</summary>
        [HttpPost("export", Name = "exportTimeEntries")]
        [RequirePermission(Permission.TimeExport)]
        [RequireStepUp]
        [Produces("text/csv")]
        public async Task<FileContentResult> Export(TimeExportRequest request)
        {
            Response.Headers.CacheControl = "no-store";
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(await exports.ExportAsync(request))).ToArray(), "text/csv", "midiora-time.csv");
        }

        [HttpGet("exports", Name = "listTimeExports")]
        [RequirePermission(Permission.TimeExport)]
        public async Task<ActionResult<IReadOnlyList<TimeExportResponse>>> ListExports() => Ok(await exports.ListAsync());

        [HttpDelete("{id:guid}", Name = "deleteTimeEntry")]
        [RequirePermission(Permission.OwnWork)]
        public async Task<IActionResult> Delete(Guid id)
        {
            await entries.DeleteAsync(id);
            return NoContent();
        }
    }

    /// <summary>The append-only change log, for firm admins.</summary>
    [Route("api/audit")]
    [ApiController]
    [RequirePermission(Permission.AuditView)]
    public sealed class AuditController(BL.Audit.IAuditService audit, BL.Audit.IAuditChainService chain) : ControllerBase
    {
        /// <summary>Works out every hash of the log again and compares it with the last one kept outside the database.</summary>
        [HttpGet("verification", Name = "verifyAuditLog")]
        public async Task<ActionResult<AuditVerificationResponse>> Verify() => Ok(await chain.VerifyAsync());

        [HttpGet(Name = "listAuditEvents")]
        public async Task<ActionResult<IReadOnlyList<AuditEventResponse>>> List(
            [FromQuery] AuditFilter filter, [FromQuery, Range(1, long.MaxValue)] long? before, [FromQuery, Range(1, 500)] int take = 100) =>
            Ok(await audit.ListAsync(filter, before, take));

        /// <summary>A CSV file of a period. POST: the export itself is recorded.</summary>
        [HttpPost("export", Name = "exportAuditEvents")]
        [RequireStepUp]
        [Produces("text/csv")]
        public async Task<FileContentResult> Export(AuditFilter filter)
        {
            Response.Headers.CacheControl = "no-store";
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(await audit.ExportAsync(filter))).ToArray(), "text/csv", "midiora-audit-log.csv");
        }
    }
}
