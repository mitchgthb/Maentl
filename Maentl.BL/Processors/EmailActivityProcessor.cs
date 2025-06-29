using Maentl.BL.DTOAdapters;
using Maentl.BL.Interfaces;
using Maentl.DTO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Maentl.Enums;
using Maentl.AI.Interfaces;
using Microsoft.Extensions.Logging;

namespace Maentl.BL.Processors
{
    public class EmailActivityProcessor : ActivityProcessorBase<EmailActivityDto>, IActivityProcessor<EmailActivityDto>
    {
        private readonly IEmailClassifierService _classifierService;
        private readonly IEmailAttachmentService _attachmentService;
        private readonly IEmailWorkEntryEnricher _emailWorkEntryEnricher;
        private readonly ILogger<EmailActivityProcessor> _logger;

        public EmailActivityProcessor(
            IWorkEntryService workService,
            IEffortService effortService,
            IEmailClassifierService classifierService,
            IEmailAttachmentService attachmentService,
            IEmailWorkEntryEnricher emailWorkEntryEnricher,
            ILogger<EmailActivityProcessor> logger)
            : base(workService, effortService)
        {
            _classifierService = classifierService;
            _attachmentService = attachmentService;
            _emailWorkEntryEnricher = emailWorkEntryEnricher;
            _logger = logger;
        }

        public override async Task ProcessAsync(EmailActivityDto emailDto)
        {
            LogProcessing($"Processing email from {emailDto.Sender}");
            _logger.LogInformation("Starting processing of email {MessageId} from {Sender} with subject: {Subject}", 
                emailDto.MessageId, emailDto.Sender, emailDto.Subject);

            //Map to domain model before passing to BL services
            var emailEntity = EmailActivityMapper.ToEntity(emailDto);
            _logger.LogInformation("Mapped email to entity. User: {User}, Message ID: {MessageId}", 
                emailEntity.UserEmail, emailEntity.MessageId);

            try
            {
                // Use AI to enrich the work entry with advanced analysis
                _logger.LogInformation("About to call email enrichment through LLM for email {MessageId}", emailDto.MessageId);
                var enrichedWorkEntryDto = await _emailWorkEntryEnricher.EnrichAsync(emailEntity);
                _logger.LogInformation("Completed LLM enrichment. Result: WorkType={WorkType}, EffortHours={Hours}, WordCount={WordCount}, Description={Description}", 
                    enrichedWorkEntryDto.WorkType, enrichedWorkEntryDto.EffortHours, enrichedWorkEntryDto.WordCount,
                    enrichedWorkEntryDto.Description?.Substring(0, Math.Min(50, enrichedWorkEntryDto.Description?.Length ?? 0)));
                
                // Ensure we have a reasonable work type (from AI or fallback)
                if (enrichedWorkEntryDto.WorkType == default(WorkTypeEnum))
                {
                    _logger.LogWarning("No WorkType from LLM enrichment, falling back to classifier");
                    var workTypeString = _classifierService.ClassifyWorkType(emailDto);
                    _logger.LogInformation("Classifier returned WorkType string: {WorkTypeString}", workTypeString);
                    
                    if (!Enum.TryParse<WorkTypeEnum>(workTypeString, out var workType))
                    {
                        _logger.LogWarning("Failed to parse WorkType {WorkTypeString}, using fallback Internal", workTypeString);
                        workType = WorkTypeEnum.Internal; // fallback
                    }
                    enrichedWorkEntryDto.WorkType = workType;
                    _logger.LogInformation("Final WorkType set to: {WorkType}", workType);
                }
                
                // Ensure we have a reasonable effort estimate (from AI or fallback)
                if (enrichedWorkEntryDto.EffortHours <= 0)
                {
                    _logger.LogWarning("No EffortHours from LLM enrichment, using fallback estimation");
                    enrichedWorkEntryDto.EffortHours = _effortService.EstimateEffortFromEmail(emailEntity);
                    _logger.LogInformation("Estimated effort: {EffortHours} hours", enrichedWorkEntryDto.EffortHours);
                }
                
                // Create or update the work entry with enriched data from AI
                _logger.LogInformation("Creating/updating work entry for email {MessageId}. UserEmail={UserEmail}, WorkType={WorkType}", 
                    emailDto.MessageId, emailDto.UserEmail, enrichedWorkEntryDto.WorkType);
                var workEntry = await _workService.CreateOrUpdateWorkEntryAsync(
                    emailDto.UserEmail,
                    WorkSource.Email,
                    emailDto.MessageId,
                    emailDto.SentAt,
                    emailDto.SentAt.AddMinutes(enrichedWorkEntryDto.EffortHours * 60),
                    enrichedWorkEntryDto.EffortHours,
                    enrichedWorkEntryDto.WorkType,
                    EffortMethod.EmailEstimation,
                    enrichedWorkEntryDto.Description ?? emailDto.Subject, // Use AI-generated description or fallback to subject
                    emailDto.ProjectId
                );

                if (workEntry == null)
                {
                    _logger.LogError("Failed to create or update work entry for email {MessageId}", emailDto.MessageId);
                }
                else
                {
                    _logger.LogInformation("Work entry created/updated successfully: ID={Id}", workEntry.Id);
                    
                    // Update the work entry with the word count from the AI enrichment
                    if (enrichedWorkEntryDto.WordCount > 0)
                    {
                        _logger.LogInformation("Updating work entry with word count: {WordCount}", enrichedWorkEntryDto.WordCount);
                        // Store the word count in the work entry
                        workEntry.WordCount = enrichedWorkEntryDto.WordCount;
                        await _workService.SaveAsync(WorkEntryMapper.ToDto(workEntry));
                        _logger.LogInformation("Word count updated successfully");
                    }
                    else
                    {
                        _logger.LogWarning("WordCount is zero or negative, not updating work entry");
                    }

                    if (emailDto.Attachments?.Any() == true)
                    {
                        _logger.LogInformation("Processing {Count} attachments", emailDto.Attachments.Count);
                        var attachmentDtos = EmailAttachmentMapper.ToDtoList(emailEntity.Attachments);
                        await _attachmentService.SaveAttachmentsAsync(attachmentDtos, workEntry.ProjectId);
                        _logger.LogInformation("Attachments saved successfully");
                    }
                }

                _logger.LogInformation("Completed processing email {MessageId}", emailDto.MessageId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing email {MessageId}: {ErrorMessage}", 
                    emailDto.MessageId, ex.Message);
                throw; // Rethrow to ensure the error bubbles up
            }
        }
    }

}
