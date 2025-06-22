using BL.Interfaces;
using BL.Services;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Maentl.WebApi.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class EmailController : ControllerBase
    {
        private readonly IEmailService _emailService;
        private readonly IWorkEntryService _workEntryService;
        private readonly IEffortService _effortService;
        private readonly IWorkTypeClassifier _workTypeClassifier;
        private readonly IComplexityScorer _complexityScorer;

        public EmailController(
            IEmailService emailService,
            IWorkEntryService workEntryService,
            IEffortService effortService,
            IWorkTypeClassifier workTypeClassifier,
            IComplexityScorer complexityScorer)
        {
            _emailService = emailService;
            _workEntryService = workEntryService;
            _effortService = effortService;
            _workTypeClassifier = workTypeClassifier;
            _complexityScorer = complexityScorer;
        }

        [HttpPost("send")]
        public async Task<IActionResult> SendEmail([FromBody] EmailSendDto dto)
        {
            var email = new Email
            {
                Subject = dto.Subject,
                Body = dto.Body,
                Recipient = dto.To,
                Sender = "me@local.test", // hardcoded or from context
                SentTime = DateTime.UtcNow,
                WorkId = null
            };

            // Save the email
            var savedEmail = await _emailService.SaveEmailAsync(email);

            // Estimate effort, work type, complexity
            var effortMinutes = _effortService.EstimateEffort(email);
            var complexity = _complexityScorer.Score(email);
            var workTypeString = _workTypeClassifier.Classify(email);

            // Map string to WorkTypeEnum (fix CS1503)
            if (!Enum.TryParse<WorkTypeEnum>(workTypeString, out var workTypeEnum))
            {
                workTypeEnum = WorkTypeEnum.Other;
            }

            // Create work entry
            var workEntry = await _workEntryService.CreateOrUpdateWorkEntryAsync(
                userEmail: "me@local.test",
                sourceType: WorkSource.Email,
                sourceReference: savedEmail.Id.ToString(), // link to email
                startTime: DateTime.UtcNow,
                endTime: DateTime.UtcNow.AddMinutes(effortMinutes),
                effortHours: effortMinutes / 60.0,
                workType: workTypeEnum,
                complexityScore: complexity,
                effortMethod: EffortMethod.Automatic,
                notes: $"Auto-logged from email: {dto.Subject}",
                projectId: dto.ProjectId
            );

            // Link email to work
            savedEmail.WorkId = workEntry.Id;
            await _emailService.SaveEmailAsync(savedEmail);

            return Ok(new
            {
                Message = "Email saved and work entry created.",
                EmailId = savedEmail.Id,
                WorkEntryId = workEntry.Id,
                EffortHours = effortMinutes / 60.0,
                WorkType = workTypeEnum.ToString(),
                ComplexityScore = complexity
            });
        }
    }

}
