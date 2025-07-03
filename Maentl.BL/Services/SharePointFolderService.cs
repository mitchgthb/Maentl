using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Maentl.BL.Interfaces;
using Maentl.Enums;
using Maentl.SQL.Model;
using Microsoft.Extensions.Logging;

namespace Maentl.BL.Services
{
    /// <summary>
    /// Service for creating and managing SharePoint folders for customers and projects
    /// </summary>
    public class SharePointFolderService : ISharePointFolderService
    {
        private readonly ISharePointClient _sharePointClient;
        private readonly ILogger<SharePointFolderService> _logger;
        
        /// <summary>
        /// Base path for customer folders in SharePoint
        /// </summary>
        private const string CUSTOMERS_BASE_PATH = "Customers";
        
        public SharePointFolderService(ISharePointClient sharePointClient, ILogger<SharePointFolderService> logger)
        {
            _sharePointClient = sharePointClient;
            _logger = logger;
        }
        
        /// <inheritdoc/>
        public async Task<string> GetCustomerFolderPathAsync(Customer customer)
        {
            if (customer == null)
            {
                throw new ArgumentException("Invalid customer", nameof(customer));
            }
            
            // Sanitize company name for folder
            string folderName = SanitizeFolderName(customer.Company);
            string folderPath = $"{CUSTOMERS_BASE_PATH}/{folderName}";
            
            return folderPath;
        }
        
        /// <inheritdoc/>
        public async Task<bool> EnsureCustomerFolderExistsAsync(Customer customer)
        {
            try
            {
                _logger.LogInformation("Ensuring customer folder exists for customer: {CustomerName}", customer.Company);
                
                // Get customer folder path
                string folderPath = await GetCustomerFolderPathAsync(customer);
                
                // Check if folder exists
                bool exists = await _sharePointClient.FolderExistsAsync(folderPath);
                if (exists)
                {
                    _logger.LogInformation("Customer folder already exists: {FolderPath}", folderPath);
                    return true;
                }
                
                // Create folder
                bool created = await _sharePointClient.CreateFolderAsync(folderPath);
                
                _logger.LogInformation("Customer folder created: {FolderPath}, Success: {Success}", folderPath, created);
                return created;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error ensuring customer folder exists for customer: {CustomerName}", customer.Company);
                return false;
            }
        }
        
        /// <inheritdoc/>
        public async Task<string> GetProjectFolderPathAsync(Project project)
        {
            if (project == null || project.CustomerId == null || project.Customer == null)
            {
                throw new ArgumentException("Invalid project or project customer", nameof(project));
            }
            
            // Get customer folder path
            string customerFolderPath = await GetCustomerFolderPathAsync(project.Customer);
            
            // Sanitize project name for folder
            string projectFolderName = SanitizeFolderName(project.Name);
            string projectFolderPath = $"{customerFolderPath}/{projectFolderName}";
            
            return projectFolderPath;
        }
        
        /// <inheritdoc/>
        public async Task<bool> EnsureProjectFolderExistsAsync(Project project)
        {
            try
            {
                _logger.LogInformation("Ensuring project folder exists for project: {ProjectName}", project.Name);
                
                // Ensure customer folder exists first
                if (project.Customer == null && project.CustomerId.HasValue)
                {
                    _logger.LogError("Project customer navigation property not loaded. Cannot ensure project folder exists.");
                    return false;
                }
                
                bool customerFolderExists = await EnsureCustomerFolderExistsAsync(project.Customer);
                if (!customerFolderExists)
                {
                    _logger.LogError("Failed to create customer folder for project: {ProjectName}", project.Name);
                    return false;
                }
                
                // Get project folder path
                string projectFolderPath = await GetProjectFolderPathAsync(project);
                
                // Check if project folder exists
                bool exists = await _sharePointClient.FolderExistsAsync(projectFolderPath);
                if (exists)
                {
                    _logger.LogInformation("Project folder already exists: {FolderPath}", projectFolderPath);
                    return true;
                }
                
                // Create project folder
                bool created = await _sharePointClient.CreateFolderAsync(projectFolderPath);
                
                _logger.LogInformation("Project folder created: {FolderPath}, Success: {Success}", projectFolderPath, created);
                return created;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error ensuring project folder exists for project: {ProjectName}", project.Name);
                return false;
            }
        }
        
        #region Helper Methods
        
        private string SanitizeFolderName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "Unnamed";
                
            // Replace invalid characters with underscores
            var invalidChars = System.IO.Path.GetInvalidFileNameChars();
            var sanitized = new string(name.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
            
            // Trim spaces and trim to reasonable length
            sanitized = sanitized.Trim();
            if (sanitized.Length > 50)
                sanitized = sanitized.Substring(0, 50);
                
            return sanitized;
        }
        
        #endregion
    }
}
