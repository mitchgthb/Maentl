using Maentl.Enums;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Maentl.SQL.Model
{
    public class Project : AuditableEntityBase<int>
    {
        [Required]
        [MaxLength(200)]
        public string Name { get; set; }

        [MaxLength(1000)]
        public string Description { get; set; }

        [Required]
        [EmailAddress]
        public string OwnerEmail { get; set; }

        [Required]
        public ProjectStatus Status { get; set; } = ProjectStatus.NotStarted;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? Deadline { get; set; }

        public bool IsArchived { get; set; } = false;
        
        // Reference to the customer (User with Customer role)
        public int? CustomerId { get; set; }
        public User Customer { get; set; }

        // Reverse Navigation
        [JsonIgnore]
        public ICollection<WorkEntry> WorkEntries { get; set; } = new List<WorkEntry>();
        [JsonIgnore]
        public ICollection<Document> Documents { get; set; } = new List<Document>();
    }
}
