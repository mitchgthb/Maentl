using Maentl.DTO;
using Maentl.SQL.Model;
using System;
using System.Collections.Generic;
using System.Linq;
using Maentl.BL.Utilities;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.DTOAdapters
{
    public static class EmailActivityMapper
    {
        public static EmailActivityDto ToDto(EmailActivity entity)
        {
            if (entity == null) return null;

            return new EmailActivityDto
            {
                Id = entity.Id,
                MessageId = entity.MessageId,
                Sender = entity.Sender,
                Recipient = entity.Recipient,
                Subject = entity.Subject,
                SentAt = entity.SentAt,
                EstimatedEffortMinutes = entity.EstimatedEffortMinutes,
                ParsingStrategy = entity.ParsingStrategy,
                Tags = entity.Tags,
                UserEmail = entity.UserEmail,
                Body = entity.Body,
                Attachments = entity.Attachments?.Select(a => new EmailAttachmentDto {
                FileName = a.FileName,
                ContentType = a.ContentType,
                FileSize = a.FileSize
                // ContentBytes is not available on EmailAttachment, so skip
                }).ToList(),
                WorkEntryId = entity.WorkEntryId
            };
        }

        public static EmailActivity ToEntity(EmailActivityDto dto)
        {
            if (dto == null) return null;

            // Convert HTML body to plain text if it contains HTML
            string plainTextBody = dto.Body;
            if (!string.IsNullOrEmpty(dto.Body) && HtmlUtilities.IsLikelyHtml(dto.Body))
            {
                plainTextBody = HtmlUtilities.ConvertHtmlToPlainText(dto.Body);
            }
            
            return new EmailActivity
            {
                Id = dto.Id,
                UserEmail = dto.UserEmail,
                MessageId = dto.MessageId,
                Sender = dto.Sender,
                Recipient = dto.Recipient,
                Subject = dto.Subject,
                Body = plainTextBody, // Store the plain text version
                SentAt = dto.SentAt,
                EstimatedEffortMinutes = dto.EstimatedEffortMinutes,
                ParsingStrategy = dto.ParsingStrategy,
                Tags = dto.Tags,
                Attachments = dto.Attachments?.Select(a => new EmailAttachment {
                FileName = a.FileName,
                ContentType = a.ContentType,
                FileSize = a.FileSize
                // You may need to set EmailActivityId and Id elsewhere if needed
                }).ToList(),
                WorkEntryId = dto.WorkEntryId
            };
        }
    }
}
