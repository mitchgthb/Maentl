using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Maentl.SQL.Model
{
    public class Email : AuditableEntityBase<Guid>
    {
        [Required]
        [StringLength(255)]
        public string Subject { get; set; }

        [Required]
        public string Body { get; set; }

        public string HtmlBody { get; set; }

        [Required]
        [EmailAddress]
        [StringLength(255)]
        public string Recipient { get; set; }

        [Required]
        [EmailAddress]
        [StringLength(255)]
        public string Sender { get; set; }

        // Compatibility: UserEmail property (maps to Sender)
        [NotMapped]
        public string UserEmail { get => Sender; set => Sender = value; }

        // Compatibility: Attachments property (placeholder, not persisted)
        [NotMapped]
        public ICollection<string> Attachments { get; set; } = new List<string>();

        [StringLength(512)]
        public string CC { get; set; }

        [Column(TypeName = "datetime2")]
        public DateTime SentTime { get; set; }

        [StringLength(255)]
        public string ItemId { get; set; }

        [ForeignKey("Work")]
        public Guid? WorkId { get; set; }

        public virtual WorkEntry Work { get; set; }
    }
}
