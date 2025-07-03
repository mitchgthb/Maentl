using Maentl.DTO;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Maentl.BL.Interfaces
{
    public interface IContactService
    {
        Task<IEnumerable<ContactDto>> GetAllAsync();
        Task<ContactDto> GetByIdAsync(Guid id);
        Task<ContactDto> CreateAsync(ContactDto dto);
        Task<bool> UpdateAsync(ContactDto dto);
        Task<bool> DeleteAsync(Guid id);
    }
}
