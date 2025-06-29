using System;
using System.Text.Json.Serialization;

namespace Maentl.DTO
{
    public class EmailDto
    {
        public Guid Id { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }
        public string HtmlBody { get; set; }
        public string Recipient { get; set; }
        public string Sender { get; set; }
        public string CC { get; set; }
        public DateTime SentTime { get; set; }
        public string ItemId { get; set; }
        public int? WorkEntryId { get; set; }
        
        // Audit properties
        public DateTime CreatedAt { get; set; }
        public string CreatedBy { get; set; }
        public DateTime? ModifiedAt { get; set; }
        public string ModifiedBy { get; set; }
        public bool IsDeleted { get; set; }
    }
}
