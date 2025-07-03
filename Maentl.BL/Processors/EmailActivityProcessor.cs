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
using Maentl.AI.Models;
using Microsoft.Extensions.Logging;

namespace Maentl.BL.Processors
{
    public class EmailActivityProcessor : ActivityProcessorBase<EmailActivityDto>, IActivityProcessor<EmailActivityDto>
    {
        private readonly IEmailClassifierService _classifierService;
        private readonly IEmailAttachmentService _attachmentService;
        private readonly IEmailWorkEntryEnricher _emailWorkEntryEnricher;
        private readonly IEmailRoutingService _emailRoutingService;
        private readonly IEmailService _emailService;
        private readonly ILogger<EmailActivityProcessor> _logger;

        public EmailActivityProcessor(
            IWorkEntryService workService,
            IEffortService effortService,
            IEmailClassifierService classifierService,
            IEmailAttachmentService attachmentService,
            IEmailWorkEntryEnricher emailWorkEntryEnricher,
            IEmailRoutingService emailRoutingService,
            IEmailService emailService,
            ILogger<EmailActivityProcessor> logger)
            : base(workService, effortService)
        {
            _classifierService = classifierService;
            _attachmentService = attachmentService;
            _emailWorkEntryEnricher = emailWorkEntryEnricher;
            _emailRoutingService = emailRoutingService;
            _emailService = emailService;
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
                    
                    // Handle document routing after work entry is created
                    if (_emailRoutingService != null)
                    {
                        _logger.LogInformation("Starting document routing for email {MessageId}", emailDto.MessageId);
                        
                        // Create routing request
                        var routingRequest = new EmailRoutingRequest
                        {
                            Subject = emailDto.Subject,
                            Body = emailDto.Body,
                            From = emailDto.Sender,
                            To = emailDto.Recipients?.Split(';').ToList() ?? new List<string>(),
                            SentDate = emailDto.SentAt.ToString("yyyy-MM-dd HH:mm:ss"),
                            IsOutgoing = false,
                            AttachmentNames = emailDto.Attachments?.Select(a => a.FileName).ToList() ?? new List<string>()
                        };
                        
                        try
                        {
                            // Get routing decision
                            var routingResult = await _emailRoutingService.AnalyzeEmailAsync(routingRequest);
                            
                            if (routingResult.ConfidenceScore > 0.6)
                            {
                                _logger.LogInformation("Document routing found target path with confidence {Confidence}: {Path}", 
                                    routingResult.ConfidenceScore, routingResult.TargetPath);
                                
                                // Update work entry with client/project if identified
                                if (routingResult.ClientId.HasValue && workEntry.CustomerId == null)
                                {
                                    workEntry.CustomerId = routingResult.ClientId.Value;
                                    await _workService.SaveAsync(WorkEntryMapper.ToDto(workEntry));
                                    _logger.LogInformation("Work entry updated with client ID: {ClientId}", routingResult.ClientId.Value);
                                }
                                
                                if (routingResult.ProjectId.HasValue && workEntry.ProjectId == null)
                                {
                                    workEntry.ProjectId = routingResult.ProjectId.Value;
                                    await _workService.SaveAsync(WorkEntryMapper.ToDto(workEntry));
                                    _logger.LogInformation("Work entry updated with project ID: {ProjectId}", routingResult.ProjectId.Value);
                                }
                                
                                // Get email content as .eml
                                byte[] emailContent = await _emailService.GetEmailContentAsync(emailDto.MessageId);
                                
                                if (emailContent != null && emailContent.Length > 0)
                                {
                                    var success = await _emailRoutingService.SaveEmailToSharePointAsync(
                                        emailEntity.Id,
                                        emailContent, 
                                        routingResult.TargetPath);
                                    
                                    _logger.LogInformation("Email saved to SharePoint: {Success}", success);
                                }
                                
                                // Process attachments for SharePoint if present
                                if (emailDto.Attachments?.Any() == true)
                                {
                                    foreach (var attachment in emailDto.Attachments)
                                    {
                                        byte[] attachmentContent = await _attachmentService.GetAttachmentContentAsync(attachment.Id);
                                        
                                        if (attachmentContent != null && attachmentContent.Length > 0)
                                        {
                                            var success = await _emailRoutingService.SaveAttachmentToSharePointAsync(
                                                attachment.Id,
                                                attachmentContent,
                                                attachment.FileName,
                                                routingResult.TargetPath);
                                                
                                            _logger.LogInformation("Attachment {FileName} saved to SharePoint: {Success}", 
                                                attachment.FileName, success);
                                        }
                                    }
                                }
                            }
                            else
                            {
                                _logger.LogInformation("Document routing skipped due to low confidence: {Confidence}", 
                                    routingResult.ConfidenceScore);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error during document routing for email {MessageId}", emailDto.MessageId);
                            // Don't rethrow - allow processing to continue even if routing fails
                        }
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
