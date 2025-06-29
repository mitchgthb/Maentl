using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Maentl.SQL.Model
{
    public class Email : AuditableEntityBase<Guid>
    {
        [StringLength(255)]
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public string? HtmlBody { get; set; }
        [StringLength(255)]
        public string Recipent { get; set; }
        [StringLength(255)]
        public string Sender { get; set; }
        [StringLength(255)]
        public string? CC { get; set; }
        [Column(TypeName = "datetime2")]
        public DateTime SentTime { get; set; }
        public string ItemId { get; set; }
        [ForeignKey("WorkEntry")]
        public int? WorkEntryId { get; set; }
        public WorkEntry? WorkEntry { get; set; }
    }
}
