using System;
using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    public abstract class Person : AuditableEntityBase<Guid>
    {
        [Required]
        [StringLength(128)]
        public string FirstName { get; set; }
        [StringLength(128)]
        public string LastName { get; set; }
        [StringLength(128)]
        public string Jobtitle { get; set; }
        [StringLength(128)]
        public string BusinessPhone { get; set; }
        [StringLength(128)]
        public string HomePhone { get; set; }
        [StringLength(128)]
        public string MobilePhone { get; set; }
        [StringLength(128)]
        public string FaxNumber { get; set; }
        [StringLength(256)]
        public string Address { get; set; }
        [StringLength(128)]
        public string City { get; set; }
        [StringLength(128)]
        public string State { get; set; }
        [StringLength(128)]
        public string ZipCode { get; set; }
        public string GetFullName() => FirstName + " " + LastName;
    }
}
