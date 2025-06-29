using System;
using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    public class Contact : AuditableEntityBase<Guid>
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; }
        public Guid? CustomerId { get; set; }
        public Customer? Customer { get; set; }
    }
}
