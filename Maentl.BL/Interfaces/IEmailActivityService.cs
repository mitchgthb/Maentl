using Maentl.DTO;
using Microsoft.Graph;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Interfaces
{
    public interface IEmailActivityService
    {
        Task<List<EmailActivityDto>> GetForUserAsync(string userEmail);
        Task<EmailActivityDto?> GetByIdAsync(Guid id);
        Task<bool> SaveAsync(EmailActivityDto dto);
        Task<bool> DeleteAsync(Guid id);
        Task<List<EmailAttachmentDto>> ParseAttachments(Message message, GraphServiceClient graphClient);
        Task<List<EmailActivityDto>> FetchSentEmailsFromGraph(ClaimsPrincipal userEmail);
    }
}
