using Maentl.DTO;
using Maentl.SQL.Model;

namespace Maentl.BL.DTOAdapters
{
    public static class ContactMapper
    {
        public static ContactDto ToDto(Contact entity)
        {
            if (entity == null) return null;

            return new ContactDto
            {
                Id = entity.Id,
                Email = entity.Email,
                CustomerId = entity.CustomerId,
                CustomerCompany = entity.Customer?.Company,
                CreatedAt = entity.CreatedAt,
                ModifiedAt = entity.ModifiedAt
            };
        }

        public static Contact ToEntity(ContactDto dto)
        {
            if (dto == null) return null;

            return new Contact
            {
                Id = dto.Id,
                Email = dto.Email,
                CustomerId = dto.CustomerId,
                // Note: Customer navigation property is loaded separately
            };
        }

        public static void UpdateEntity(Contact entity, ContactDto dto)
        {
            if (entity == null || dto == null) return;

            entity.Email = dto.Email;
            entity.CustomerId = dto.CustomerId;
        }
    }
}
