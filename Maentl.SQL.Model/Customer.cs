using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Maentl.SQL.Model
{
    public class Customer : AuditableEntityBase<Guid>
    {
        public Customer()
        {
            Projects = new List<Project>();
            Attachments = new List<Document>();
            Tags = new List<Tag>();
            Contacts = new List<Contact>();
        }
        [Required]
        [StringLength(128)]
        public string Company { get; set; }
        public string WebPageUrl { get; set; }
        public string Note { get; set; }
        public string TaxId { get; set; }
        public virtual List<Contact> Contacts { get; set; }
        public virtual List<Project> Projects { get; set; }
        public virtual List<Document> Attachments { get; set; }
        public virtual List<Tag> Tags { get; set; }
        public virtual ICollection<WorkEntry> WorkEntries { get; set; } = new List<WorkEntry>();
        public Guid? GroupId { get; set; }
        public CustomerGroup? Group { get; set; }
    }
}
