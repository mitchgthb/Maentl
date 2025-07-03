using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.BL.Interfaces;
using Maentl.SQL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Maentl.BL.Services
{
    /// <summary>
    /// Service for synchronizing customer and project folders with SharePoint
    /// </summary>
    public class SharePointSyncService : ISharePointSyncService
    {
        private readonly ISharePointClient _sharePointClient;
        private readonly ISharePointFolderService _sharePointFolderService;
        private readonly MaentlDbContext _dbContext;
        private readonly ILogger<SharePointSyncService> _logger;
        
        /// <summary>
        /// Constructor
        /// </summary>
        public SharePointSyncService(
            ISharePointClient sharePointClient,
            ISharePointFolderService sharePointFolderService,
            MaentlDbContext dbContext,
            ILogger<SharePointSyncService> logger)
        {
            _sharePointClient = sharePointClient;
            _sharePointFolderService = sharePointFolderService;
            _dbContext = dbContext;
            _logger = logger;
        }
        
        /// <inheritdoc/>
        public async Task<SyncResult> SyncCustomerFoldersAsync(bool createMissing = true)
        {
            try
            {
                _logger.LogInformation("Starting customer folder synchronization");
                var result = new SyncResult();
                
                // Get all active customers
                var customers = await _dbContext.Customers
                    .Where(c => !c.IsDeleted)
                    .ToListAsync();
                
                foreach (var customer in customers)
                {
                    try
                    {
                        // Get folder path for this customer
                        string folderPath = await _sharePointFolderService.GetCustomerFolderPathAsync(customer);
                        
                        // Check if folder exists
                        bool exists = await _sharePointClient.EnsureFolderExistsAsync(folderPath);
                        
                        if (exists)
                        {
                            result.SuccessCount++;
                            _logger.LogInformation("Customer folder verified: {CustomerName}, Path: {FolderPath}", 
                                customer.Company, folderPath);
                        }
                        else if (createMissing)
                        {
                            // Folder didn't exist and couldn't be created
                            result.FailedItems.Add(new SyncResultItem
                            {
                                ItemId = customer.Id.ToString(),
                                ItemName = customer.Company,
                                ItemType = "Customer",
                                Error = "Failed to create folder"
                            });
                        }
                        else
                        {
                            // Just reporting missing folder
                            result.MissingItems.Add(new SyncResultItem
                            {
                                ItemId = customer.Id.ToString(),
                                ItemName = customer.Company,
                                ItemType = "Customer",
                                Error = "Folder missing"
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        result.FailedItems.Add(new SyncResultItem
                        {
                            ItemId = customer.Id.ToString(),
                            ItemName = customer.Company,
                            ItemType = "Customer",
                            Error = ex.Message
                        });
                        
                        _logger.LogError(ex, "Error synchronizing folder for customer {CustomerName}", customer.Company);
                    }
                }
                
                _logger.LogInformation("Customer folder sync complete. Success: {SuccessCount}, Failed: {FailedCount}, Missing: {MissingCount}",
                    result.SuccessCount, result.FailedItems.Count, result.MissingItems.Count);
                    
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in customer folder synchronization");
                throw;
            }
        }
        
        /// <inheritdoc/>
        public async Task<SyncResult> SyncProjectFoldersAsync(bool createMissing = true)
        {
            try
            {
                _logger.LogInformation("Starting project folder synchronization");
                var result = new SyncResult();
                
                // Get all active projects with their customers
                var projects = await _dbContext.Projects
                    .Where(p => !p.IsDeleted)
                    .Include(p => p.Customer)
                    .ToListAsync();
                
                foreach (var project in projects)
                {
                    try
                    {
                        // Skip projects without a customer
                        if (project.Customer == null)
                        {
                            result.FailedItems.Add(new SyncResultItem
                            {
                                ItemId = project.Id.ToString(),
                                ItemName = project.Name,
                                ItemType = "Project",
                                Error = "No customer associated with project"
                            });
                            continue;
                        }
                        
                        // Get folder path for this project
                        string folderPath = await _sharePointFolderService.GetProjectFolderPathAsync(project);
                        
                        // Check if folder exists and create if needed
                        bool exists = await _sharePointClient.EnsureFolderExistsAsync(folderPath);
                        
                        if (exists)
                        {
                            result.SuccessCount++;
                            _logger.LogInformation("Project folder verified: {ProjectName}, Path: {FolderPath}", 
                                project.Name, folderPath);
                        }
                        else if (createMissing)
                        {
                            // Folder didn't exist and couldn't be created
                            result.FailedItems.Add(new SyncResultItem
                            {
                                ItemId = project.Id.ToString(),
                                ItemName = project.Name,
                                ItemType = "Project",
                                Error = "Failed to create folder"
                            });
                        }
                        else
                        {
                            // Just reporting missing folder
                            result.MissingItems.Add(new SyncResultItem
                            {
                                ItemId = project.Id.ToString(),
                                ItemName = project.Name,
                                ItemType = "Project",
                                Error = "Folder missing"
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        result.FailedItems.Add(new SyncResultItem
                        {
                            ItemId = project.Id.ToString(),
                            ItemName = project.Name,
                            ItemType = "Project",
                            Error = ex.Message
                        });
                        
                        _logger.LogError(ex, "Error synchronizing folder for project {ProjectName}", project.Name);
                    }
                }
                
                _logger.LogInformation("Project folder sync complete. Success: {SuccessCount}, Failed: {FailedCount}, Missing: {MissingCount}",
                    result.SuccessCount, result.FailedItems.Count, result.MissingItems.Count);
                    
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in project folder synchronization");
                throw;
            }
        }
        
        /// <inheritdoc/>
        public async Task<bool> ValidateAndFixCustomerFolderAsync(int customerId)
        {
            try
            {
                var customer = await _dbContext.Customers
                    .FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted);
                    
                if (customer == null)
                {
                    _logger.LogWarning("Customer not found or deleted: {CustomerId}", customerId);
                    return false;
                }
                
                // Get folder path and ensure it exists
                string folderPath = await _sharePointFolderService.GetCustomerFolderPathAsync(customer);
                bool success = await _sharePointClient.EnsureFolderExistsAsync(folderPath);
                
                if (success)
                {
                    _logger.LogInformation("Customer folder validated and fixed if needed: {CustomerName}, {FolderPath}", 
                        customer.Company, folderPath);
                }
                else
                {
                    _logger.LogError("Failed to validate/fix customer folder: {CustomerName}, {FolderPath}", 
                        customer.Company, folderPath);
                }
                
                return success;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating customer folder: {CustomerId}", customerId);
                return false;
            }
        }
        
        /// <inheritdoc/>
        public async Task<bool> ValidateAndFixProjectFolderAsync(int projectId)
        {
            try
            {
                var project = await _dbContext.Projects
                    .Include(p => p.Customer)
                    .FirstOrDefaultAsync(p => p.Id == projectId && !p.IsDeleted);
                    
                if (project == null)
                {
                    _logger.LogWarning("Project not found or deleted: {ProjectId}", projectId);
                    return false;
                }
                
                if (project.Customer == null)
                {
                    _logger.LogWarning("Project has no associated customer: {ProjectId}, {ProjectName}", 
                        projectId, project.Name);
                    return false;
                }
                
                // Ensure customer folder exists first
                bool customerFolderSuccess = await ValidateAndFixCustomerFolderAsync(project.Customer.Id);
                if (!customerFolderSuccess)
                {
                    return false;
                }
                
                // Get folder path and ensure it exists
                string folderPath = await _sharePointFolderService.GetProjectFolderPathAsync(project);
                bool success = await _sharePointClient.EnsureFolderExistsAsync(folderPath);
                
                if (success)
                {
                    _logger.LogInformation("Project folder validated and fixed if needed: {ProjectName}, {FolderPath}", 
                        project.Name, folderPath);
                }
                else
                {
                    _logger.LogError("Failed to validate/fix project folder: {ProjectName}, {FolderPath}", 
                        project.Name, folderPath);
                }
                
                return success;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating project folder: {ProjectId}", projectId);
                return false;
            }
        }
    }
    
    /// <summary>
    /// Result of a synchronization operation
    /// </summary>
    public class SyncResult
    {
        /// <summary>
        /// Number of successfully synchronized items
        /// </summary>
        public int SuccessCount { get; set; }
        
        /// <summary>
        /// Items that failed to synchronize
        /// </summary>
        public List<SyncResultItem> FailedItems { get; set; } = new List<SyncResultItem>();
        
        /// <summary>
        /// Items that are missing but not created (if createMissing=false)
        /// </summary>
        public List<SyncResultItem> MissingItems { get; set; } = new List<SyncResultItem>();
    }
    
    /// <summary>
    /// Details about a specific item in the sync result
    /// </summary>
    public class SyncResultItem
    {
        /// <summary>
        /// ID of the item (customer or project)
        /// </summary>
        public string ItemId { get; set; }
        
        /// <summary>
        /// Name of the item
        /// </summary>
        public string ItemName { get; set; }
        
        /// <summary>
        /// Type of the item (Customer or Project)
        /// </summary>
        public string ItemType { get; set; }
        
        /// <summary>
        /// Error message if sync failed
        /// </summary>
        public string Error { get; set; }
    }
}
