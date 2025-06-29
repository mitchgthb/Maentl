using Maentl.Enums;
using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace Maentl.SQL.Model
{
    public class Payment : AuditableEntityBase<Guid>
    {
        [Column(TypeName = "datetime2")]
        public DateTime PaymentDate { get; set; }
        public PaymentMethodType Method { get; set; }
        public float Amount { get; set; }
        public CurrencyEnum Currency { get; set; }
        public Guid? WorkId { get; set; }
        public virtual WorkEntry? Work { get; set; }
        public Guid? ExpenseId { get; set; }
        public virtual Expense? Expense { get; set; }
    }
}
