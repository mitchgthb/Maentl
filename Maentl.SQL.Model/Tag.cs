using System;
using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    public class Tag : AuditableEntityBase<Guid>
    {
        [StringLength(128)]
        public string Title { get; set; }

        public virtual ICollection<WorkEntry> WorkEntries { get; set; } = new List<WorkEntry>();
    }
}
