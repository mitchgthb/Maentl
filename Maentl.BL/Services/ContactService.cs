using Maentl.BL.DTOAdapters;
using Maentl.BL.Interfaces;
using Maentl.DTO;
using Maentl.SQL.Model;
using Maentl.SQL.Repository.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Maentl.BL.Services
{
    public class ContactService : IContactService
    {
        private readonly IRepository<Contact, Guid> _contactRepo;
        private readonly ILogger<ContactService> _logger;

        public ContactService(
            IRepository<Contact, Guid> contactRepo,
            ILogger<ContactService> logger)
        {
            _contactRepo = contactRepo;
            _logger = logger;
        }

        public async Task<IEnumerable<ContactDto>> GetAllAsync()
        {
            var contacts = await _contactRepo.Query()
                .Include(c => c.Customer)
                .ToListAsync();

            return contacts.Select(ContactMapper.ToDto);
        }

        public async Task<ContactDto> GetByIdAsync(Guid id)
        {
            var contact = await _contactRepo.Query()
                .Include(c => c.Customer)
                .FirstOrDefaultAsync(c => c.Id == id);

            return ContactMapper.ToDto(contact);
        }

        public async Task<ContactDto> CreateAsync(ContactDto dto)
        {
            try
            {
                _logger.LogInformation("Creating contact with email: {Email}", dto.Email);

                var entity = ContactMapper.ToEntity(dto);
                entity.CreatedAt = DateTime.UtcNow;

                await _contactRepo.AddAsync(entity);

                return ContactMapper.ToDto(entity);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating contact with email: {Email}", dto.Email);
                throw;
            }
        }

        public async Task<bool> UpdateAsync(ContactDto dto)
        {
            var entity = await _contactRepo.GetByIdAsync(dto.Id);
            if (entity == null)
                return false;

            ContactMapper.UpdateEntity(entity, dto);
            entity.ModifiedAt = DateTime.UtcNow;

            await _contactRepo.UpdateAsync(entity);
            return true;
        }

        public async Task<bool> DeleteAsync(Guid id)
        {
            var entity = await _contactRepo.GetByIdAsync(id);
            if (entity == null)
                return false;

            await _contactRepo.DeleteAsync(entity);
            return true;
        }
    }
}
