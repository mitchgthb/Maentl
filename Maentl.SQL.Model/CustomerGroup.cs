using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    public class CustomerGroup : AuditableEntityBase<Guid>
    {
        [StringLength(128)]
        public string Name { get; set; }
        public virtual List<Customer> Customers { get; set; } = new List<Customer>();
    }
}
