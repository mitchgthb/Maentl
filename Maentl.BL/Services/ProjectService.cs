using Maentl.BL.DTOAdapters;
using Maentl.BL.Interfaces;
using Maentl.DTO;
using Maentl.Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Services
{
    public class ProjectService : IProjectService
    {
        private readonly IRepository<Project, int> _projectRepo;
        private readonly IRepository<User, int> _userRepo;
        private readonly ISharePointFolderService _sharePointFolderService;
        private readonly ILogger<ProjectService> _logger;

        public ProjectService(
            IRepository<Project, int> projectRepo,
            IRepository<User, int> userRepo,
            ISharePointFolderService sharePointFolderService,
            ILogger<ProjectService> logger)
        {
            _projectRepo = projectRepo;
            _userRepo = userRepo;
            _sharePointFolderService = sharePointFolderService;
            _logger = logger;
        }

        public async Task<IEnumerable<ProjectDto>> GetAllAsync()
        {
            var projects = await _projectRepo.Query()
                .Where(p => !p.IsArchived)
                .ToListAsync();

            return projects.Select(ProjectMapper.ToDto);
        }

        public async Task<ProjectDto> GetByIdAsync(int id)
        {
            var project = await _projectRepo.GetByIdAsync(id);
            return project == null ? null : ProjectMapper.ToDto(project);
        }

        public async Task<ProjectDto> CreateAsync(ProjectDto dto)
        {
            try
            {
                _logger.LogInformation("Creating project: {ProjectName}", dto.Name);
                
                var entity = ProjectMapper.ToEntity(dto);
                entity.CreatedAt = DateTime.UtcNow;
                
                // Associate with customer if specified
                if (dto.CustomerId.HasValue)
                {
                    _logger.LogInformation("Project has customer ID: {CustomerId}", dto.CustomerId.Value);
                    
                    // Load the customer to ensure it exists and has the Customer role
                    var customer = await _userRepo.Query()
                        .FirstOrDefaultAsync(u => u.Id == dto.CustomerId.Value);
                        
                    if (customer == null)
                    {
                        _logger.LogWarning("Customer with ID {CustomerId} not found", dto.CustomerId.Value);
                        throw new ArgumentException($"Customer with ID {dto.CustomerId.Value} not found");
                    }
                    
                    if (customer.Role != UserRole.Customer)
                    {
                        _logger.LogWarning("User with ID {UserId} is not a customer (Role: {Role})", customer.Id, customer.Role);
                        throw new ArgumentException($"User with ID {customer.Id} is not a customer");
                    }
                    
                    entity.CustomerId = customer.Id;
                    entity.Customer = customer;
                }
                
                // Save the project to the database
                await _projectRepo.AddAsync(entity);
                
                // Create SharePoint folder for the project if it has a customer
                if (entity.CustomerId.HasValue && entity.Customer != null)
                {
                    _logger.LogInformation("Creating SharePoint folder for project: {ProjectName}", entity.Name);
                    
                    bool folderCreated = await _sharePointFolderService.EnsureProjectFolderExistsAsync(entity);
                    
                    if (folderCreated)
                    {
                        _logger.LogInformation("SharePoint folder created successfully for project: {ProjectName}", entity.Name);
                    }
                    else
                    {
                        _logger.LogWarning("Failed to create SharePoint folder for project: {ProjectName}", entity.Name);
                        // We don't throw here as the project was successfully created in the database
                    }
                }
                else
                {
                    _logger.LogInformation("Project does not have a customer, skipping SharePoint folder creation");
                }
                
                return ProjectMapper.ToDto(entity);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating project: {ProjectName}", dto.Name);
                throw;
            }
        }

        public async Task<bool> ArchiveAsync(int id)
        {
            var project = await _projectRepo.GetByIdAsync(id);
            if (project == null) return false;

            project.IsArchived = true;
            await _projectRepo.UpdateAsync(project);
            return true;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var project = await _projectRepo.GetByIdAsync(id);
            if (project == null) return false;

            await _projectRepo.DeleteAsync(project);
            return true;
        }
    }
}
