using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    public class Activity : AuditableEntityBase<Guid>
    {
        [StringLength(128)]
        public string Title { get; set; }
    }
}
