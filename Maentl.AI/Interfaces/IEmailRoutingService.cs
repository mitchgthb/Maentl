using System.Threading.Tasks;
using Maentl.AI.Models;

namespace Maentl.AI.Interfaces
{
    /// <summary>
    /// Service for analyzing emails and determining the appropriate routing location
    /// </summary>
    public interface IEmailRoutingService
    {
        /// <summary>
        /// Analyze an email and determine the appropriate client, project, and routing path
        /// </summary>
        /// <param name="request">Email routing request containing email details</param>
        /// <returns>Email routing result with client, project, and target path information</returns>
        Task<EmailRoutingResult> AnalyzeEmailAsync(EmailRoutingRequest request);
        
        /// <summary>
        /// Save an email as .eml file in the appropriate SharePoint location
        /// </summary>
        /// <param name="emailId">ID of the email to save</param>
        /// <param name="emailContent">Raw email content</param>
        /// <param name="targetPath">Target SharePoint path</param>
        /// <returns>True if successful, false otherwise</returns>
        Task<bool> SaveEmailToSharePointAsync(int emailId, byte[] emailContent, string targetPath);
        
        /// <summary>
        /// Ensure the folder structure exists for the specified path, creating folders as needed
        /// </summary>
        /// <param name="path">Full SharePoint path</param>
        /// <returns>True if successful, false otherwise</returns>
        Task<bool> EnsureFolderStructureExistsAsync(string path);
        /// <summary>
        /// Save an attachment file in the appropriate SharePoint location
        /// </summary>
        /// <param name="attachmentId">ID of the attachment</param>
        /// <param name="attachmentContent">Raw attachment content</param>
        /// <param name="fileName">Original filename of the attachment</param>
        /// <param name="targetPath">Target SharePoint path</param>
        /// <returns>True if successful, false otherwise</returns>
        Task<bool> SaveAttachmentToSharePointAsync(int attachmentId, byte[] attachmentContent, string fileName, string targetPath);
    }
}
