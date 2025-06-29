using Maentl.DTO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Interfaces
{
    public interface IEmailAttachmentService
    {
        Task SaveAttachmentsAsync(IEnumerable<EmailAttachmentDto> attachments, int? projectId);
    }

}
