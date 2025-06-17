using BL.DTOAdapters;
using BL.Interfaces;
using DTO;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Graph;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace BL.Services
{
    public class EmailActivityService : IEmailActivityService
    {
        private readonly MaentlDbContext _db;
        private readonly IGraphServiceFactory _graphServiceFactory;

        public EmailActivityService(MaentlDbContext db, IGraphServiceFactory graphServiceFactory)
        {
            _db = db;
            _graphServiceFactory = graphServiceFactory;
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
            var entity = EmailActivityMapper.ToEntity(dto);
            var exists = await _db.EmailActivities.AnyAsync(x => x.Id == entity.Id);

            if (exists)
            {
                entity.ModifiedAt = DateTime.UtcNow;
                _db.EmailActivities.Update(entity);
            }
            else
            {
                entity.CreatedAt = DateTime.UtcNow;
                _db.EmailActivities.Add(entity);
            }

            return (await _db.SaveChangesAsync()) > 0;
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
                    ContentType = attachment.ContentType,
                    ContentBytes = attachment.ContentBytes,
                    FileSize = attachment.Size ?? 0
                });
            }

            return attachmentDtos;
        }


        public async Task<List<EmailActivityDto>> FetchSentEmailsFromGraph(ClaimsPrincipal userEmail)
        {
            var graphClient = _graphServiceFactory.CreateClient(userEmail);

            var email = userEmail.ToString();
            var sentItems = await graphClient.Me
                .MailFolders["sentitems"]
                .Messages
                .Request()
                .Select("id,subject,toRecipients,bodyPreview,body,attachments,sentDateTime")
                .Top(50)
                .OrderBy("sentDateTime DESC")
                .GetAsync();

            var emailDtos = new List<EmailActivityDto>();

            foreach (var message in sentItems)
            {
                var dto = new EmailActivityDto
                {
                    MessageId = message.Id,
                    Subject = message.Subject,
                    Body = message.Body?.Content,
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
