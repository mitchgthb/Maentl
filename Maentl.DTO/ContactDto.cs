using System;

namespace Maentl.DTO
{
    public class ContactDto
    {
        public Guid Id { get; set; }
        
        public string Email { get; set; }
        
        public Guid? CustomerId { get; set; }
        
        public string CustomerCompany { get; set; }
        
        public DateTime CreatedAt { get; set; }
        
        public DateTime? ModifiedAt { get; set; }
    }
}
