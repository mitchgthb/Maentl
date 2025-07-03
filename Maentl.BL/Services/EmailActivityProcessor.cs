using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Maentl.AI.Services;
using Maentl.BL.Interfaces;
using Maentl.SQL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Maentl.BL.Services
{
    /// <summary>
    /// Processor for email activities, including client/project identification and document routing
    /// </summary>
    public class EmailActivityProcessor : IEmailActivityProcessor
    {
        private readonly MaentlDbContext _dbContext;
        private readonly IEmailRoutingService _emailRoutingService;
        private readonly IEmailService _emailService;
        private readonly ILogger<EmailActivityProcessor> _logger;
        private readonly IEmailRoutingService _emailRoutingService;

        
        public EmailActivityProcessor(
            MaentlDbContext dbContext,
            IEmailRoutingService emailRoutingService,
            IEmailService emailService,
            ILogger<EmailActivityProcessor> logger)
        {
            _dbContext = dbContext;
            _emailRoutingService = emailRoutingService;
            _emailService = emailService;
            _logger = logger;
        }
        
        /// <summary>
        /// Process an incoming email, identify client/project, and route to appropriate location
        /// </summary>
        public async Task ProcessIncomingEmailAsync(EmailActivity email)
        {
            try
            {
                _logger.LogInformation("Processing incoming email: {Subject}", email.Subject);
                
                // Create routing request from email activity
                var routingRequest = new EmailRoutingRequest
                {
                    Subject = email.Subject,
                    Body = email.Body,
                    From = email.From,
                    To = email.To?.Split(';').ToList() ?? new List<string>(),
                    SentDate = email.ReceivedDateTime?.ToString("yyyy-MM-dd HH:mm:ss"),
                    IsOutgoing = false,
                    AttachmentNames = email.Attachments?.Select(a => a.FileName).ToList() ?? new List<string>()
                };
                
                // Get routing decision
                var routingResult = await _emailRoutingService.AnalyzeEmailAsync(routingRequest);
                
                // Update email with client/project info if identified
                if (routingResult.ClientId.HasValue)
                {
                    email.CustomerId = routingResult.ClientId.Value;
                }
                
                if (routingResult.ProjectId.HasValue)
                {
                    email.ProjectId = routingResult.ProjectId.Value;
                }
                
                // Save email to database
                _dbContext.EmailActivities.Update(email);
                await _dbContext.SaveChangesAsync();
                
                // Save email to SharePoint if we have a target path
                if (!string.IsNullOrEmpty(routingResult.TargetPath) && routingResult.ConfidenceScore > 0.6)
                {
                    // Get email content as .eml
                    byte[] emailContent = await _emailService.GetEmailContentAsync(email.MessageId);
                    
                    if (emailContent != null && emailContent.Length > 0)
                    {
                        await _emailRoutingService.SaveEmailToSharePointAsync(
                            email.Id, 
                            emailContent, 
                            routingResult.TargetPath);
                    }
                }
                
                // Process attachments if present
                if (email.Attachments?.Any() == true && !string.IsNullOrEmpty(routingResult.TargetPath))
                {
                    await ProcessAttachmentsAsync(email.Attachments, routingResult.TargetPath);
                }
                
                _logger.LogInformation("Email processing completed: {Subject}", email.Subject);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing email: {Subject}", email.Subject);
                throw;
            }
        }
        
        /// <summary>
        /// Process an outgoing email, identify client/project, and route to appropriate location
        /// </summary>
        public async Task ProcessOutgoingEmailAsync(EmailActivity email)
        {
            try
            {
                _logger.LogInformation("Processing outgoing email: {Subject}", email.Subject);
                
                // Skip internal emails
                if (IsInternalEmail(email.To))
                {
                    _logger.LogInformation("Skipping internal email: {Subject}", email.Subject);
                    return;
                }
                
                // Create routing request from email activity
                var routingRequest = new EmailRoutingRequest
                {
                    Subject = email.Subject,
                    Body = email.Body,
                    From = email.From,
                    To = email.To?.Split(';').ToList() ?? new List<string>(),
                    SentDate = email.SentDateTime?.ToString("yyyy-MM-dd HH:mm:ss"),
                    IsOutgoing = true,
                    AttachmentNames = email.Attachments?.Select(a => a.FileName).ToList() ?? new List<string>()
                };
                
                // Get routing decision
                var routingResult = await _emailRoutingService.AnalyzeEmailAsync(routingRequest);
                
                // Update email with client/project info if identified
                if (routingResult.ClientId.HasValue)
                {
                    email.CustomerId = routingResult.ClientId.Value;
                }
                
                if (routingResult.ProjectId.HasValue)
                {
                    email.ProjectId = routingResult.ProjectId.Value;
                }
                
                // Save email to database
                _dbContext.EmailActivities.Update(email);
                await _dbContext.SaveChangesAsync();
                
                // Save email to SharePoint if we have a target path
                if (!string.IsNullOrEmpty(routingResult.TargetPath) && routingResult.ConfidenceScore > 0.6)
                {
                    // Get email content as .eml
                    byte[] emailContent = await _emailService.GetEmailContentAsync(email.MessageId);
                    
                    if (emailContent != null && emailContent.Length > 0)
                    {
                        await _emailRoutingService.SaveEmailToSharePointAsync(
                            email.Id, 
                            emailContent, 
                            routingResult.TargetPath);
                    }
                }
                
                // Process attachments if present
                if (email.Attachments?.Any() == true && !string.IsNullOrEmpty(routingResult.TargetPath))
                {
                    await ProcessAttachmentsAsync(email.Attachments, routingResult.TargetPath);
                }
                
                _logger.LogInformation("Outgoing email processing completed: {Subject}", email.Subject);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing outgoing email: {Subject}", email.Subject);
                throw;
            }
        }
        
        #region Private Helper Methods
        
        private async Task ProcessAttachmentsAsync(ICollection<EmailAttachment> attachments, string targetPath)
        {
            foreach (var attachment in attachments)
            {
                try
                {
                    _logger.LogInformation("Processing attachment: {FileName}", attachment.FileName);
                    
                    // Get attachment content
                    byte[] attachmentContent = await _emailService.GetAttachmentContentAsync(attachment.Id);
                    
                    if (attachmentContent != null && attachmentContent.Length > 0)
                    {
                        // Save attachment to SharePoint
                        var result = await _emailRoutingService.SaveAttachmentToSharePointAsync(
                            attachment.Id,
                            attachmentContent,
                            attachment.FileName,
                            targetPath);
                            
                        _logger.LogInformation(
                            "Attachment {FileName} saved to SharePoint: {Success}", 
                            attachment.FileName, 
                            result);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing attachment: {FileName}", attachment.FileName);
                }
            }
        }

        
        
        private bool IsInternalEmail(string to)
        {
            if (string.IsNullOrEmpty(to))
                return false;
                
            // Check if recipients are all internal
            // This is a simplified check - customize based on your domain
            var recipients = to.Split(';');
            return recipients.All(r => r.Contains("@yourcompany.com"));
        }
        
        #endregion
    }
}
