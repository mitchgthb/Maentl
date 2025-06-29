using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Maentl.SQL.Model
{
    public class CalendarEntry : AuditableEntityBase<Guid>
    {
        public CalendarEntry()
        {
            Attendees = new List<string>();
        }
        [StringLength(128)]
        public string Subject { get; set; }
        public string Body { get; set; }
        [Column(TypeName = "datetime2")]
        public DateTime StartDate { get; set; }
        [Column(TypeName = "datetime2")]
        public DateTime EndDate { get; set; }
        [StringLength(128)]
        public string Location { get; set; }
        public List<string> Attendees { get; set; }
        public string ItemId { get; set; }
    }
}
