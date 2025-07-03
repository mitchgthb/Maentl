using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Maentl.AI.Models;

namespace Maentl.AI.Interfaces
{
    /// <summary>
    /// Client for interacting with SharePoint
    /// </summary>
    public interface ISharePointClient
    {
        /// <summary>
        /// Get all folders from the root directory
        /// </summary>
        /// <returns>List of folder information</returns>
        Task<List<FolderInfo>> GetFoldersAsync();
        
        /// <summary>
        /// Get subfolders from a specific folder path
        /// </summary>
        /// <param name="folderPath">Path to the folder</param>
        /// <returns>List of subfolder information</returns>
        Task<List<FolderInfo>> GetSubfoldersAsync(string folderPath);
        
        /// <summary>
        /// Upload a file to SharePoint
        /// </summary>
        /// <param name="content">File content stream</param>
        /// <param name="fileName">Name of the file to create</param>
        /// <param name="folderPath">Path where file should be stored</param>
        /// <returns>Result of the upload operation</returns>
        Task<SharePointUploadResult> UploadFileAsync(Stream content, string fileName, string folderPath);
        
        /// <summary>
        /// Create a folder if it doesn't exist
        /// </summary>
        /// <param name="folderPath">Path of the folder to create</param>
        /// <returns>True if folder was created or already exists</returns>
        Task<bool> EnsureFolderExistsAsync(string folderPath);
        
        /// <summary>
        /// Check if a file exists at the specified path
        /// </summary>
        /// <param name="filePath">Full path to the file</param>
        /// <returns>True if the file exists</returns>
        Task<bool> FileExistsAsync(string filePath);
    }
}
