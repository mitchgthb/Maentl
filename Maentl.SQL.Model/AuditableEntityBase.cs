using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    /// <summary>Audit columns; MaentlDbContext fills them on save.</summary>
    public interface IAuditable
    {
        DateTime CreatedAt { get; set; }
        string CreatedBy { get; set; }
        DateTime? ModifiedAt { get; set; }
        string ModifiedBy { get; set; }
    }

    public abstract class AuditableEntityBase<TKey> : EntityBase<TKey>, IAuditable
    {
        [Required]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Required]
        [MaxLength(256)]
        public string CreatedBy { get; set; }

        public DateTime? ModifiedAt { get; set; }

        [MaxLength(256)]
        public string? ModifiedBy { get; set; }
    }
}
