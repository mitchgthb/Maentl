using Maentl.DTO;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Maentl.BL.Interfaces
{
    public interface ICustomerService
    {
        Task<IEnumerable<CustomerDto>> GetAllAsync();
        Task<CustomerDto> GetByIdAsync(Guid id);
        Task<CustomerDto> CreateAsync(CustomerDto dto);
        Task<bool> UpdateAsync(CustomerDto dto);
        Task<bool> DeleteAsync(Guid id);
        Task<IEnumerable<ContactDto>> GetContactsAsync(Guid customerId);
        Task<ContactDto> AddContactAsync(Guid customerId, ContactDto contact);
    }
}
