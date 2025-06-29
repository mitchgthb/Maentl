using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;
using Maentl.Enums;

namespace Maentl.SQL.Model
{
    public class WorkEntry : AuditableEntityBase<int>
    {
        [Required]
        [EmailAddress]
        public string UserEmail { get; set; }

        [Required]
        public WorkSource SourceType { get; set; }

        [MaxLength(256)]
        public string? SourceReference { get; set; }

        [Required]
        public DateTime StartTime { get; set; }

        [Required]
        public DateTime EndTime { get; set; }

        public double EffortHours { get; set; } = 0.0;

        // Number of words in the email body (if applicable)
        public int? WordCount { get; set; }

        [Required]
        public EffortMethod EffortMethod { get; set; } = EffortMethod.Manual;

        [Required]
        public WorkTypeEnum WorkType { get; set; }

        [Required]
        public WorkState Status { get; set; } = WorkState.Draft;

        [StringLength(512)]
        public string? Description { get; set; }

        [StringLength(512)]
        public string? InternalComment { get; set; }

        public bool IsBillable { get; set; } = true;

        public bool IsApproved { get; set; } = false;

        public string? ApprovedBy { get; set; }

        public DateTime? ApprovedAt { get; set; }

        public int? ProjectId { get; set; }

        [ForeignKey("ProjectId")]
        public Project? RelatedProject { get; set; }

        public Guid? CustomerId { get; set; }

        [ForeignKey("CustomerId")]
        public Customer? Customer { get; set; }

        public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
        public virtual ICollection<EmailActivity> EmailActivities { get; set; } = new List<EmailActivity>();
        public virtual ICollection<Tag> Tags { get; set; } = new List<Tag>();
        public virtual ICollection<Expense> Expenses { get; set; } = new List<Expense>();
    }
}
