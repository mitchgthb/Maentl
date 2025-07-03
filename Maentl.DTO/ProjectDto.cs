using Maentl.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.DTO
{
    public class ProjectDto
    {
        public int Id { get; set; }

        public string Name { get; set; }

        public string Description { get; set; }

        public string OwnerEmail { get; set; }

        public ProjectStatus Status { get; set; }

        public DateTime? Deadline { get; set; }
        
        /// <summary>
        /// ID of the customer (user with Customer role) associated with this project
        /// </summary>
        public int? CustomerId { get; set; }
        
        /// <summary>
        /// Display name of the customer for UI display purposes (not stored, just for transfer)
        /// </summary>
        public string CustomerName { get; set; }
    }
}
