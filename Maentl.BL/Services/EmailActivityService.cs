using Maentl.BL.DTOAdapters;
using Maentl.BL.Helpers;
using Maentl.BL.Interfaces;
using Microsoft.Extensions.Logging;
using Maentl.DTO;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Graph;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Services
{
    public class EmailActivityService : IEmailActivityService
    {
        private readonly MaentlDbContext _db;
        private readonly IGraphServiceFactory _graphServiceFactory;
        private readonly ILogger<EmailActivityService> _logger;

        public EmailActivityService(MaentlDbContext db, IGraphServiceFactory graphServiceFactory, ILogger<EmailActivityService> logger)
        {
            _db = db;
            _graphServiceFactory = graphServiceFactory;
            _logger = logger;
        }

        public async Task<List<EmailActivityDto>> GetForUserAsync(string userEmail)
        {
            var results = await _db.EmailActivities
                .Where(x => x.UserEmail.ToLower() == userEmail.ToLower())
                .ToListAsync();

            return results.Select(EmailActivityMapper.ToDto).ToList();
        }

        public async Task<EmailActivityDto?> GetByIdAsync(Guid id)
        {
            var entity = await _db.EmailActivities.FindAsync(id);
            return entity == null ? null : EmailActivityMapper.ToDto(entity);
        }

        public async Task<bool> SaveAsync(EmailActivityDto dto)
        {
            try
            {
                _logger.LogInformation("Starting SaveAsync for email with message ID: {MessageId}", dto.MessageId);
                
                if (dto == null)
                {
                    _logger.LogError("SaveAsync called with null dto");
                    return false;
                }
                
                if (string.IsNullOrEmpty(dto.MessageId))
                {
                    _logger.LogError("Email DTO has null or empty MessageId");
                    return false;
                }
                
                if (string.IsNullOrEmpty(dto.Body))
                {
                    _logger.LogWarning("Email DTO has null or empty Body, setting to empty string");
                    dto.Body = "";
                }

                _logger.LogInformation("Converting DTO to entity for message: {MessageId}", dto.MessageId);
                var entity = EmailActivityMapper.ToEntity(dto);
                
                var exists = await _db.EmailActivities.AnyAsync(x => x.MessageId == entity.MessageId);
                _logger.LogInformation("Email already exists in database: {Exists}", exists);
                
                var userEmail = dto.UserEmail ?? "system";

                if (exists)
                {
                    _logger.LogInformation("Updating existing email activity for {MessageId}", entity.MessageId);
                    entity.ModifiedAt = DateTime.UtcNow;
                    entity.ModifiedBy = userEmail;
                    
                    // Update audit fields for attachments
                    if (entity.Attachments != null)
                    {
                        foreach (var attachment in entity.Attachments)
                        {
                            _logger.LogInformation("Updating audit fields for attachment {FileName}", attachment.FileName);
                            attachment.ModifiedAt = DateTime.UtcNow;
                            attachment.ModifiedBy = userEmail;
                            
                            // Ensure CreatedBy/CreatedAt are set if they're null
                            if (string.IsNullOrEmpty(attachment.CreatedBy))
                            {
                                attachment.CreatedAt = DateTime.UtcNow;
                                attachment.CreatedBy = userEmail;
                            }
                        }
                    }
                    
                    _db.EmailActivities.Update(entity);
                }
                else
                {
                    _logger.LogInformation("Adding new email activity for {MessageId}", entity.MessageId);
                    entity.CreatedAt = DateTime.UtcNow;
                    entity.CreatedBy = userEmail;
                    entity.ModifiedAt = DateTime.UtcNow;
                    entity.ModifiedBy = userEmail;
                    
                    // Set audit fields for all attachments
                    if (entity.Attachments != null)
                    {
                        _logger.LogInformation("Setting audit fields for {Count} attachments", entity.Attachments.Count);
                        foreach (var attachment in entity.Attachments)
                        {
                            _logger.LogInformation("Setting audit fields for attachment {FileName}", attachment.FileName);
                            attachment.CreatedAt = DateTime.UtcNow;
                            attachment.CreatedBy = userEmail;
                            attachment.ModifiedAt = DateTime.UtcNow;
                            attachment.ModifiedBy = userEmail;
                        }
                    }
                    
                    _db.EmailActivities.Add(entity);
                }

                _logger.LogInformation("About to save changes to database");
                var result = await _db.SaveChangesAsync();
                _logger.LogInformation("SaveChanges completed with {Count} entities affected", result);
                
                return result > 0;
            }
            catch (DbUpdateException dbEx)
            {
                _logger.LogError(dbEx, "Database error saving email {MessageId}: {Message}", 
                    dto?.MessageId, dbEx.Message);
                
                // Log inner exception details for more context
                if (dbEx.InnerException != null)
                {
                    _logger.LogError("Inner exception: {Type}: {Message}", 
                        dbEx.InnerException.GetType().Name, dbEx.InnerException.Message);
                }
                
                throw; // Rethrow to let the controller handle it
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in SaveAsync for email {MessageId}: {Message}", 
                    dto?.MessageId, ex.Message);
                throw; // Rethrow to let the controller handle it
            }
        }

        public async Task<bool> DeleteAsync(Guid id)
        {
            var entity = await _db.EmailActivities.FindAsync(id);
            if (entity == null) return false;

            _db.EmailActivities.Remove(entity);
            return (await _db.SaveChangesAsync()) > 0;
        }

        public async Task<List<EmailAttachmentDto>> ParseAttachments(Message message, GraphServiceClient graphClient)
        {
            var attachmentDtos = new List<EmailAttachmentDto>();

            var attachments = await graphClient.Me.Messages[message.Id].Attachments
                .Request()
                .GetAsync();

            foreach (var attachment in attachments.CurrentPage.OfType<FileAttachment>())
            {
                attachmentDtos.Add(new EmailAttachmentDto
                {
                    FileName = attachment.Name,
                    ContentType = string.IsNullOrEmpty(attachment.ContentType) ? "application/octet-stream" : attachment.ContentType,
                    ContentBytes = attachment.ContentBytes,
                    FileSize = attachment.Size ?? 0
                });
            }

            return attachmentDtos;
        }


        public async Task<List<EmailActivityDto>> FetchSentEmailsFromGraph(ClaimsPrincipal userEmail)
        {
            var graphClient = _graphServiceFactory.CreateClient(userEmail);

            var email = userEmail.FindFirst(System.Security.Claims.ClaimTypes.Upn)?.Value
                ?? userEmail.FindFirst("preferred_username")?.Value
                ?? userEmail.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;
            
            // First try to find the custom folder "testvak"
            string folderId = null;
            try
            {
                // Try to find the custom folder by name
                folderId = await GraphMailFolderHelper.FindFolderIdByNameAsync(graphClient, "testvak");
            }
            catch (Exception ex)
            {
                // Log the error but continue with default folder
                Console.WriteLine($"Error finding custom folder: {ex.Message}");
            }

            // Use the custom folder if found, otherwise fallback to "sentitems"
            var folderIdToUse = !string.IsNullOrEmpty(folderId) ? folderId : "sentitems";
            Console.WriteLine($"Using folder ID: {folderIdToUse}");

            var mailFolder = await graphClient.Me
                .MailFolders[folderIdToUse]
                .Messages
                .Request()
                .Select("id,subject,toRecipients,bodyPreview,body,attachments,sentDateTime")
                .Top(50)
                .OrderBy("sentDateTime DESC")
                .GetAsync();

            var emailDtos = new List<EmailActivityDto>();

            foreach (var message in mailFolder)
            {
                var dto = new EmailActivityDto
                {
                    MessageId = message.Id,
                    Subject = message.Subject,
                    Body = message.Body?.Content ?? string.Empty,
                    SentAt = message.SentDateTime?.DateTime ?? DateTime.UtcNow,
                    Sender = email,
                    Recipient = string.Join(",", message.ToRecipients.Select(r => r.EmailAddress.Address)),
                    UserEmail = email,
                    Attachments = await ParseAttachments(message, graphClient)
                };

                emailDtos.Add(dto);
            }

            return emailDtos;
        }

    }
}
