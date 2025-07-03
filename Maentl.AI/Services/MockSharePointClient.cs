using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.Extensions.Logging;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Mock implementation of SharePoint client for development and testing
    /// </summary>
    public class MockSharePointClient : ISharePointClient
    {
        private readonly ILogger<MockSharePointClient> _logger;
        private readonly Dictionary<string, MockFolder> _folders;
        private readonly Dictionary<string, MockFile> _files;
        
        /// <summary>
        /// Constructor
        /// </summary>
        public MockSharePointClient(ILogger<MockSharePointClient> logger)
        {
            _logger = logger;
            _folders = new Dictionary<string, MockFolder>();
            _files = new Dictionary<string, MockFile>();
            
            // Initialize with some sample folders
            InitializeSampleStructure();
        }

        /// <inheritdoc/>
        public async Task<List<FolderInfo>> GetFoldersAsync()
        {
            await Task.Delay(100); // Simulate network delay
            
            return _folders.Values
                .Where(f => f.ParentPath == "")
                .Select(f => f.ToFolderInfo())
                .ToList();
        }

        /// <inheritdoc/>
        public async Task<List<FolderInfo>> GetSubfoldersAsync(string folderPath)
        {
            await Task.Delay(100); // Simulate network delay
            
            return _folders.Values
                .Where(f => f.ParentPath == folderPath)
                .Select(f => f.ToFolderInfo())
                .ToList();
        }

        /// <inheritdoc/>
        public async Task<SharePointUploadResult> UploadFileAsync(Stream content, string fileName, string folderPath)
        {
            try
            {
                await Task.Delay(200); // Simulate network delay
                
                // Ensure folder exists
                if (!_folders.ContainsKey(folderPath))
                {
                    return new SharePointUploadResult
                    {
                        Success = false,
                        ErrorMessage = $"Folder {folderPath} does not exist"
                    };
                }
                
                // Read stream to byte array
                using (var memoryStream = new MemoryStream())
                {
                    await content.CopyToAsync(memoryStream);
                    
                    string filePath = $"{folderPath}/{fileName}";
                    
                    _files[filePath] = new MockFile
                    {
                        Name = fileName,
                        Path = filePath,
                        Content = memoryStream.ToArray(),
                        Created = DateTime.UtcNow,
                        LastModified = DateTime.UtcNow,
                        ItemId = Guid.NewGuid().ToString()
                    };
                    
                    _logger.LogInformation("Uploaded file {FileName} to {FolderPath}", fileName, folderPath);
                    
                    return new SharePointUploadResult
                    {
                        Success = true,
                        FileUrl = $"https://sharepoint.example.com/sites/mock/{filePath}",
                        ItemId = _files[filePath].ItemId
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in mock upload: {Message}", ex.Message);
                
                return new SharePointUploadResult
                {
                    Success = false,
                    ErrorMessage = ex.Message
                };
            }
        }

        /// <inheritdoc/>
        public async Task<bool> EnsureFolderExistsAsync(string folderPath)
        {
            await Task.Delay(100); // Simulate network delay
            
            if (_folders.ContainsKey(folderPath))
            {
                return true;
            }
            
            // Parse path segments
            var segments = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            
            if (segments.Length == 0)
            {
                return false;
            }
            
            // Create each segment of the path
            string currentPath = "";
            string parentPath = "";
            
            foreach (var segment in segments)
            {
                // Update paths
                if (string.IsNullOrEmpty(currentPath))
                {
                    currentPath = segment;
                }
                else
                {
                    parentPath = currentPath;
                    currentPath = $"{currentPath}/{segment}";
                }
                
                // Create if doesn't exist
                if (!_folders.ContainsKey(currentPath))
                {
                    _folders[currentPath] = new MockFolder
                    {
                        Name = segment,
                        Path = currentPath,
                        ParentPath = parentPath,
                        Created = DateTime.UtcNow,
                        LastModified = DateTime.UtcNow,
                        ItemId = Guid.NewGuid().ToString()
                    };
                    
                    _logger.LogInformation("Created folder {FolderPath}", currentPath);
                }
            }
            
            return true;
        }

        /// <inheritdoc/>
        public async Task<bool> FileExistsAsync(string filePath)
        {
            await Task.Delay(50); // Simulate network delay
            return _files.ContainsKey(filePath);
        }
        
        /// <summary>
        /// Initialize sample folder structure for testing
        /// </summary>
        private void InitializeSampleStructure()
        {
            // Create root folders
            var rootFolders = new[] 
            { 
                "Clients", 
                "Projects", 
                "Tax Returns", 
                "Invoices", 
                "Unclassified" 
            };
            
            foreach (var folder in rootFolders)
            {
                _folders[folder] = new MockFolder
                {
                    Name = folder,
                    Path = folder,
                    ParentPath = "",
                    Created = DateTime.UtcNow.AddDays(-30),
                    LastModified = DateTime.UtcNow.AddDays(-5),
                    ItemId = Guid.NewGuid().ToString()
                };
            }
            
            // Add some client folders
            var clients = new[] 
            { 
                "Acme Corp", 
                "Globex Industries", 
                "Wayne Enterprises" 
            };
            
            foreach (var client in clients)
            {
                string path = $"Clients/{client}";
                _folders[path] = new MockFolder
                {
                    Name = client,
                    Path = path,
                    ParentPath = "Clients",
                    Created = DateTime.UtcNow.AddDays(-25),
                    LastModified = DateTime.UtcNow.AddDays(-3),
                    ItemId = Guid.NewGuid().ToString()
                };
                
                // Add subfolders for each client
                foreach (var subfolder in new[] { "Tax", "Invoices", "Correspondence" })
                {
                    string subfolderPath = $"{path}/{subfolder}";
                    _folders[subfolderPath] = new MockFolder
                    {
                        Name = subfolder,
                        Path = subfolderPath,
                        ParentPath = path,
                        Created = DateTime.UtcNow.AddDays(-24),
                        LastModified = DateTime.UtcNow.AddDays(-2),
                        ItemId = Guid.NewGuid().ToString()
                    };
                }
            }
            
            // Add some project folders
            var projects = new[] 
            { 
                "2023 Tax Preparation", 
                "Financial Audit 2024", 
                "Merger Analysis" 
            };
            
            foreach (var project in projects)
            {
                string path = $"Projects/{project}";
                _folders[path] = new MockFolder
                {
                    Name = project,
                    Path = path,
                    ParentPath = "Projects",
                    Created = DateTime.UtcNow.AddDays(-20),
                    LastModified = DateTime.UtcNow.AddDays(-1),
                    ItemId = Guid.NewGuid().ToString()
                };
            }
            
            // Add tax year folders
            foreach (var year in new[] { "2022", "2023", "2024" })
            {
                string path = $"Tax Returns/{year}";
                _folders[path] = new MockFolder
                {
                    Name = year,
                    Path = path,
                    ParentPath = "Tax Returns",
                    Created = DateTime.UtcNow.AddDays(-15),
                    LastModified = DateTime.UtcNow,
                    ItemId = Guid.NewGuid().ToString()
                };
            }
            
            _logger.LogInformation("Initialized mock SharePoint structure with {Count} folders", _folders.Count);
        }
    }
    
    /// <summary>
    /// Helper class for mock folder
    /// </summary>
    internal class MockFolder
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string ParentPath { get; set; }
        public DateTime Created { get; set; }
        public DateTime LastModified { get; set; }
        public string ItemId { get; set; }
        
        public FolderInfo ToFolderInfo()
        {
            return new FolderInfo
            {
                Name = Name,
                Path = Path,
                Created = Created,
                LastModified = LastModified,
                ItemCount = 0, // Mock value
                ItemId = ItemId,
                WebUrl = $"https://sharepoint.example.com/sites/mock/{Path}"
            };
        }
    }
    
    /// <summary>
    /// Helper class for mock file
    /// </summary>
    internal class MockFile
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public byte[] Content { get; set; }
        public DateTime Created { get; set; }
        public DateTime LastModified { get; set; }
        public string ItemId { get; set; }
    }
}
