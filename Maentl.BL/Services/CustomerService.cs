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
    public class CustomerService : ICustomerService
    {
        private readonly IRepository<Customer, Guid> _customerRepo;
        private readonly IRepository<Contact, Guid> _contactRepo;
        private readonly ISharePointFolderService _sharePointFolderService;
        private readonly ILogger<CustomerService> _logger;

        public CustomerService(
            IRepository<Customer, Guid> customerRepo,
            IRepository<Contact, Guid> contactRepo,
            ISharePointFolderService sharePointFolderService,
            ILogger<CustomerService> logger)
        {
            _customerRepo = customerRepo;
            _contactRepo = contactRepo;
            _sharePointFolderService = sharePointFolderService;
            _logger = logger;
        }

        public async Task<IEnumerable<CustomerDto>> GetAllAsync()
        {
            var customers = await _customerRepo.Query()
                .Include(c => c.Group)
                .Include(c => c.Contacts)
                .ToListAsync();

            return customers.Select(CustomerMapper.ToDto);
        }

        public async Task<CustomerDto> GetByIdAsync(Guid id)
        {
            var customer = await _customerRepo.Query()
                .Include(c => c.Group)
                .Include(c => c.Contacts)
                .Include(c => c.Projects)
                .FirstOrDefaultAsync(c => c.Id == id);

            return CustomerMapper.ToDto(customer);
        }

        public async Task<CustomerDto> CreateAsync(CustomerDto dto)
        {
            try
            {
                _logger.LogInformation("Creating customer: {Company}", dto.Company);

                var entity = CustomerMapper.ToEntity(dto);
                entity.CreatedAt = DateTime.UtcNow;

                await _customerRepo.AddAsync(entity);

                // Create SharePoint folder for the customer
                _logger.LogInformation("Creating SharePoint folder for customer: {Company}", entity.Company);
                bool folderCreated = await _sharePointFolderService.EnsureCustomerFolderExistsAsync(entity);

                if (folderCreated)
                {
                    _logger.LogInformation("SharePoint folder created successfully for customer: {Company}", entity.Company);
                }
                else
                {
                    _logger.LogWarning("Failed to create SharePoint folder for customer: {Company}", entity.Company);
                }

                return CustomerMapper.ToDto(entity);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating customer: {Company}", dto.Company);
                throw;
            }
        }

        public async Task<bool> UpdateAsync(CustomerDto dto)
        {
            var entity = await _customerRepo.GetByIdAsync(dto.Id);
            if (entity == null)
                return false;

            CustomerMapper.UpdateEntity(entity, dto);
            entity.ModifiedAt = DateTime.UtcNow;

            await _customerRepo.UpdateAsync(entity);
            return true;
        }

        public async Task<bool> DeleteAsync(Guid id)
        {
            var entity = await _customerRepo.GetByIdAsync(id);
            if (entity == null)
                return false;

            // Check if customer has active projects
            var hasActiveProjects = await _customerRepo.Query()
                .Include(c => c.Projects)
                .AnyAsync(c => c.Id == id && c.Projects.Any(p => p.Status == Enums.ProjectStatus.Active));

            if (hasActiveProjects)
            {
                _logger.LogWarning("Cannot delete customer {Company} with ID {CustomerId} because it has active projects", entity.Company, id);
                throw new InvalidOperationException("This customer has active projects and cannot be deleted");
            }

            await _customerRepo.DeleteAsync(entity);
            return true;
        }

        public async Task<IEnumerable<ContactDto>> GetContactsAsync(Guid customerId)
        {
            var contacts = await _contactRepo.Query()
                .Include(c => c.Customer)
                .Where(c => c.CustomerId == customerId)
                .ToListAsync();

            return contacts.Select(ContactMapper.ToDto);
        }

        public async Task<ContactDto> AddContactAsync(Guid customerId, ContactDto contact)
        {
            var customer = await _customerRepo.GetByIdAsync(customerId);
            if (customer == null)
                throw new KeyNotFoundException($"Customer with ID {customerId} not found");

            var entity = ContactMapper.ToEntity(contact);
            entity.CustomerId = customerId;
            entity.CreatedAt = DateTime.UtcNow;

            await _contactRepo.AddAsync(entity);

            return ContactMapper.ToDto(entity);
        }
    }
}
