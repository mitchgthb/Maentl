using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Graph;
using Microsoft.Identity.Web;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Microsoft Graph implementation of SharePoint client
    /// </summary>
    public class GraphSharePointClient : ISharePointClient
    {
        private readonly GraphServiceClient _graphClient;
        private readonly ILogger<GraphSharePointClient> _logger;
        private readonly string _siteId;
        private readonly string _driveId;

        /// <summary>
        /// Constructor
        /// </summary>
        public GraphSharePointClient(
            ITokenAcquisition tokenAcquisition,
            GraphServiceClient graphServiceClient,
            ILogger<GraphSharePointClient> logger)
        {
            _graphClient = graphServiceClient;
            _logger = logger;
            
            // These would normally be loaded from configuration
            _siteId = "mySiteId";
            _driveId = "myDriveId";
        }

        /// <inheritdoc/>
        public async Task<List<FolderInfo>> GetFoldersAsync()
        {
            try
            {
                var items = await _graphClient.Sites[_siteId].Drives[_driveId].Root.Children
                    .Request()
                    .GetAsync();

                return items
                    .Where(i => i.Folder != null)
                    .Select(ConvertToFolderInfo)
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting folders from SharePoint");
                return new List<FolderInfo>();
            }
        }

        /// <inheritdoc/>
        public async Task<List<FolderInfo>> GetSubfoldersAsync(string folderPath)
        {
            try
            {
                var pathItems = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var driveItem = await GetDriveItemByPathAsync(pathItems);

                if (driveItem == null)
                {
                    return new List<FolderInfo>();
                }

                var childItems = await _graphClient.Sites[_siteId].Drives[_driveId].Items[driveItem.Id].Children
                    .Request()
                    .GetAsync();

                return childItems
                    .Where(i => i.Folder != null)
                    .Select(ConvertToFolderInfo)
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting subfolders from SharePoint path: {Path}", folderPath);
                return new List<FolderInfo>();
            }
        }

        /// <inheritdoc/>
        public async Task<SharePointUploadResult> UploadFileAsync(Stream content, string fileName, string folderPath)
        {
            try
            {
                var pathItems = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var parentFolder = await GetDriveItemByPathAsync(pathItems);

                if (parentFolder == null)
                {
                    return new SharePointUploadResult
                    {
                        Success = false,
                        ErrorMessage = $"Folder not found: {folderPath}"
                    };
                }

                // Reset stream position
                if (content.CanSeek)
                {
                    content.Position = 0;
                }

                // Upload file to SharePoint
                var uploadedItem = await _graphClient.Sites[_siteId].Drives[_driveId].Items[parentFolder.Id].ItemWithPath(fileName)
                    .Content
                    .Request()
                    .PutAsync<DriveItem>(content);

                _logger.LogInformation("Uploaded file {FileName} to {FolderPath}", fileName, folderPath);

                return new SharePointUploadResult
                {
                    Success = true,
                    FileUrl = uploadedItem.WebUrl,
                    ItemId = uploadedItem.Id
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error uploading file {FileName} to SharePoint path: {Path}", fileName, folderPath);
                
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
            try
            {
                _logger.LogInformation("Ensuring folder exists: {Path}", folderPath);

                // Split the path into segments
                var pathItems = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                
                // Start from the root
                DriveItem parentFolder = await _graphClient.Sites[_siteId].Drives[_driveId].Root
                    .Request()
                    .GetAsync();

                // Create each folder level as needed
                for (int i = 0; i < pathItems.Length; i++)
                {
                    string folderName = pathItems[i];
                    var childFolders = await _graphClient.Sites[_siteId].Drives[_driveId].Items[parentFolder.Id].Children
                        .Request()
                        .GetAsync();

                    // Look for the folder at this level
                    var existingFolder = childFolders.FirstOrDefault(f => 
                        f.Folder != null && 
                        string.Equals(f.Name, folderName, StringComparison.OrdinalIgnoreCase));

                    if (existingFolder == null)
                    {
                        // Folder doesn't exist, create it
                        _logger.LogInformation("Creating folder {FolderName} in path: {Path}", folderName, folderPath);

                        var folderToCreate = new DriveItem
                        {
                            Name = folderName,
                            Folder = new Folder()
                        };

                        parentFolder = await _graphClient.Sites[_siteId].Drives[_driveId].Items[parentFolder.Id].Children
                            .Request()
                            .AddAsync(folderToCreate);
                    }
                    else
                    {
                        // Folder exists, use it as parent for next iteration
                        parentFolder = existingFolder;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error ensuring folder exists: {Path}", folderPath);
                return false;
            }
        }

        /// <inheritdoc/>
        public async Task<bool> FileExistsAsync(string filePath)
        {
            try
            {
                var segments = filePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length == 0)
                {
                    return false;
                }

                string fileName = segments[segments.Length - 1];
                string folderPath = string.Join('/', segments.Take(segments.Length - 1));

                var pathItems = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var parentFolder = await GetDriveItemByPathAsync(pathItems);

                if (parentFolder == null)
                {
                    return false;
                }

                // Check if file exists in folder
                var children = await _graphClient.Sites[_siteId].Drives[_driveId].Items[parentFolder.Id].Children
                    .Request()
                    .GetAsync();

                return children.Any(item => item.File != null && string.Equals(item.Name, fileName, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking if file exists: {Path}", filePath);
                return false;
            }
        }

        #region Helper Methods

        private async Task<DriveItem> GetDriveItemByPathAsync(string[] pathItems)
        {
            if (pathItems.Length == 0)
            {
                return await _graphClient.Sites[_siteId].Drives[_driveId].Root
                    .Request()
                    .GetAsync();
            }

            // Build the path string for the API
            string path = string.Join('/', pathItems);

            try
            {
                return await _graphClient.Sites[_siteId].Drives[_driveId].Root.ItemWithPath(path)
                    .Request()
                    .GetAsync();
            }
            catch (ServiceException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                _logger.LogWarning("Path not found in SharePoint: {Path}", path);
                return null;
            }
        }

        private FolderInfo ConvertToFolderInfo(DriveItem item)
        {
            return new FolderInfo
            {
                Name = item.Name,
                Path = item.ParentReference?.Path != null 
                    ? $"{item.ParentReference.Path.Replace("/drive/root:/", "")}/{item.Name}" 
                    : item.Name,
                Created = item.CreatedDateTime?.DateTime ?? DateTime.MinValue,
                LastModified = item.LastModifiedDateTime?.DateTime ?? DateTime.MinValue,
                ItemCount = item.Folder?.ChildCount ?? 0,
                ItemId = item.Id,
                WebUrl = item.WebUrl
            };
        }

        #endregion
    }
}
