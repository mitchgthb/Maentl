using Maentl.Enums;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Maentl.SQL.Model
{
    public class Expense : AuditableEntityBase<Guid>
    {
        public Expense()
        {
            Payments = new List<Payment>();
        }

        [StringLength(512)]
        public string Description { get; set; }

        public decimal Amount { get; set; }

        public CurrencyEnum Currency { get; set; }

        [StringLength(128)]
        public string Code { get; set; }

        [Column(TypeName = "datetime2")]
        public DateTime ExpenseDate { get; set; }

        public Guid? ProjectId { get; set; }

        public virtual Project Project { get; set; }

        public int? WorkEntryId { get; set; }

        [ForeignKey("WorkEntryId")]
        public virtual WorkEntry WorkEntry { get; set; }
        
        public virtual List<Payment> Payments { get; set; }
    }
}
