using Maentl.DTO;
using Maentl.SQL.Model;
using System.Linq;

namespace Maentl.BL.DTOAdapters
{
    public static class CustomerMapper
    {
        public static CustomerDto ToDto(Customer entity)
        {
            if (entity == null) return null;

            return new CustomerDto
            {
                Id = entity.Id,
                Company = entity.Company,
                WebPageUrl = entity.WebPageUrl,
                Note = entity.Note,
                TaxId = entity.TaxId,
                GroupId = entity.GroupId,
                GroupName = entity.Group?.Name,
                CreatedAt = entity.CreatedAt,
                ModifiedAt = entity.ModifiedAt,
                Contacts = entity.Contacts?.Select(c => ContactMapper.ToDto(c))?.ToList() ?? new List<ContactDto>(),
                Projects = entity.Projects?.Select(p => ProjectMapper.ToDto(p))?.ToList() ?? new List<ProjectDto>()
            };
        }

        public static Customer ToEntity(CustomerDto dto)
        {
            if (dto == null) return null;

            return new Customer
            {
                Id = dto.Id,
                Company = dto.Company,
                WebPageUrl = dto.WebPageUrl,
                Note = dto.Note,
                TaxId = dto.TaxId,
                GroupId = dto.GroupId,
                // Note: Group, Contacts, and Projects navigation properties are loaded separately
            };
        }

        public static void UpdateEntity(Customer entity, CustomerDto dto)
        {
            if (entity == null || dto == null) return;

            entity.Company = dto.Company;
            entity.WebPageUrl = dto.WebPageUrl;
            entity.Note = dto.Note;
            entity.TaxId = dto.TaxId;
            entity.GroupId = dto.GroupId;
        }
    }
}
