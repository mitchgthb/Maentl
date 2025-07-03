using System;
using System.Collections.Generic;

namespace Maentl.DTO
{
    public class CustomerDto
    {
        public Guid Id { get; set; }
        
        public string Company { get; set; }
        
        public string WebPageUrl { get; set; }
        
        public string Note { get; set; }
        
        public string TaxId { get; set; }
        
        public Guid? GroupId { get; set; }
        
        public string GroupName { get; set; }
        
        public DateTime CreatedAt { get; set; }
        
        public DateTime? ModifiedAt { get; set; }
        
        public List<ContactDto> Contacts { get; set; } = new List<ContactDto>();
        
        public List<ProjectDto> Projects { get; set; } = new List<ProjectDto>();
    }
}
