using Maentl.Enums;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    public class Employee : AuditableEntityBase<Guid>
    {
        public Employee()
        {
            Works = new List<WorkEntry>();
            Attachments = new List<Document>();
        }
        public decimal BillingRate { get; set; }
        public CurrencyEnum Currency { get; set; }
        public string[]? Notes { get; set; }
        public string ADUserID { get; set; }
        public virtual List<WorkEntry> Works { get; set; }
        public virtual List<Document> Attachments { get; set; }
    }
}