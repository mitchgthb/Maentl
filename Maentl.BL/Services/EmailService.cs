using Maentl.BL.Interfaces;
using Maentl.DTO;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Maentl.BL.Services
{
    public class EmailService : IEmailService
    {
        private readonly MaentlDbContext _dbContext;
        private readonly ILogger<EmailService> _logger;

        public EmailService(MaentlDbContext dbContext, ILogger<EmailService> logger)
        {
            _dbContext = dbContext;
            _logger = logger;
        }

        public async Task<IEnumerable<EmailDto>> GetAllAsync()
        {
            try
            {
                var emails = await _dbContext.Emails
                    .Where(e => !e.IsDeleted)
                    .ToListAsync();

                return emails.Select(MapToDto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting all emails");
                return Enumerable.Empty<EmailDto>();
            }
        }

        public async Task<EmailDto> GetByIdAsync(Guid id)
        {
            try
            {
                var email = await _dbContext.Emails
                    .FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);

                return email != null ? MapToDto(email) : null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting email by ID {EmailId}", id);
                return null;
            }
        }

        public async Task<bool> SaveAsync(EmailDto emailDto)
        {
            try
            {
                if (emailDto.Id == Guid.Empty)
                {
                    // New email
                    var email = MapToEntity(emailDto);
                    email.Id = Guid.NewGuid();
                    email.CreatedAt = DateTime.UtcNow;
                    
                    _dbContext.Emails.Add(email);
                }
                else
                {
                    // Update existing
                    var existingEmail = await _dbContext.Emails.FindAsync(emailDto.Id);
                    if (existingEmail == null || existingEmail.IsDeleted)
                        return false;

                    UpdateEntityFromDto(emailDto, existingEmail);
                    existingEmail.ModifiedAt = DateTime.UtcNow;
                }

                await _dbContext.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving email {EmailId}", emailDto.Id);
                return false;
            }
        }

        public async Task<bool> DeleteAsync(Guid id)
        {
            try
            {
                var email = await _dbContext.Emails.FindAsync(id);
                if (email == null)
                    return false;

                email.IsDeleted = true;
                email.ModifiedAt = DateTime.UtcNow;
                
                await _dbContext.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting email {EmailId}", id);
                return false;
            }
        }

        public async Task<IEnumerable<EmailDto>> GetByWorkEntryIdAsync(int workEntryId)
        {
            try
            {
                var emails = await _dbContext.Emails
                    .Where(e => e.WorkEntryId.HasValue && e.WorkEntryId.Value == workEntryId && !e.IsDeleted)
                    .ToListAsync();

                return emails.Select(MapToDto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting emails by WorkEntry ID {WorkEntryId}", workEntryId);
                return Enumerable.Empty<EmailDto>();
            }
        }
          
        // Manual mapping methods
        private EmailDto MapToDto(Email entity)
        {
            if (entity == null) return null;
            
            return new EmailDto
            {
                Id = entity.Id,
                Subject = entity.Subject,
                Body = entity.Body,
                HtmlBody = entity.HtmlBody,
                Recipient = entity.Recipent,  // Note: Fixing the typo in the property name
                Sender = entity.Sender,
                CC = entity.CC,
                SentTime = entity.SentTime,
                ItemId = entity.ItemId,
                WorkEntryId = entity.WorkEntryId,
                
                // Audit properties
                CreatedAt = entity.CreatedAt,
                CreatedBy = entity.CreatedBy,
                ModifiedAt = entity.ModifiedAt,
                ModifiedBy = entity.ModifiedBy,
                IsDeleted = entity.IsDeleted
            };
        }
        
        private Email MapToEntity(EmailDto dto)
        {
            if (dto == null) return null;
            
            return new Email
            {
                Id = dto.Id,
                Subject = dto.Subject,
                Body = dto.Body,
                HtmlBody = dto.HtmlBody,
                Recipent = dto.Recipient,  // Note: Using the property with typo in the entity
                Sender = dto.Sender,
                CC = dto.CC,
                SentTime = dto.SentTime,
                ItemId = dto.ItemId,
                WorkEntryId = dto.WorkEntryId,
                
                // Audit properties
                CreatedAt = dto.CreatedAt,
                CreatedBy = dto.CreatedBy,
                ModifiedAt = dto.ModifiedAt,
                ModifiedBy = dto.ModifiedBy,
                IsDeleted = dto.IsDeleted
            };
        }
        
        private void UpdateEntityFromDto(EmailDto dto, Email entity)
        {
            if (dto == null || entity == null) return;
            
            entity.Subject = dto.Subject;
            entity.Body = dto.Body;
            entity.HtmlBody = dto.HtmlBody;
            entity.Recipent = dto.Recipient;  // Note: Using the property with typo in the entity
            entity.Sender = dto.Sender;
            entity.CC = dto.CC;
            entity.SentTime = dto.SentTime;
            entity.ItemId = dto.ItemId;
            entity.WorkEntryId = dto.WorkEntryId;
            
            // Don't update CreatedAt/CreatedBy
            entity.ModifiedAt = DateTime.UtcNow;
            entity.ModifiedBy = dto.ModifiedBy;
            // Don't update IsDeleted directly through updates
        }
    }
}
