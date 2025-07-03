using System;
using System.IO;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.Extensions.Logging;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Service for filing documents in SharePoint based on routing decisions
    /// </summary>
    public class DocumentFilingService
    {
        private readonly ISharePointClient _sharePointClient;
        private readonly IRoutingHistoryRepository _routingHistory;
        private readonly ILogger<DocumentFilingService> _logger;
        
        /// <summary>
        /// Constructor
        /// </summary>
        public DocumentFilingService(
            ISharePointClient sharePointClient,
            IRoutingHistoryRepository routingHistory,
            ILogger<DocumentFilingService> logger)
        {
            _sharePointClient = sharePointClient;
            _routingHistory = routingHistory;
            _logger = logger;
        }
        
        /// <summary>
        /// File a document in SharePoint based on a routing decision
        /// </summary>
        /// <param name="documentStream">The document content</param>
        /// <param name="fileName">Name of the file</param>
        /// <param name="decision">The routing decision</param>
        /// <param name="metadata">Document metadata from analysis</param>
        /// <returns>Result of the filing operation</returns>
        public async Task<FilingResult> FileDocumentAsync(
            Stream documentStream, 
            string fileName, 
            RoutingDecision decision, 
            DocumentMetadata metadata)
        {
            if (decision == null || decision.TargetFolder == null)
            {
                return new FilingResult
                {
                    Success = false,
                    ErrorMessage = "No routing decision provided"
                };
            }
            
            try
            {
                // Ensure target folder exists
                string targetPath = decision.TargetFolder.Path;
                bool folderExists = await _sharePointClient.EnsureFolderExistsAsync(targetPath);
                
                if (!folderExists)
                {
                    return new FilingResult
                    {
                        Success = false,
                        ErrorMessage = $"Failed to create folder: {targetPath}"
                    };
                }
                
                // Check if file exists and make name unique if needed
                string uniqueFileName = await EnsureUniqueFileNameAsync(fileName, targetPath);
                
                // Upload file
                var uploadResult = await _sharePointClient.UploadFileAsync(
                    documentStream,
                    uniqueFileName,
                    targetPath
                );
                
                if (!uploadResult.Success)
                {
                    return new FilingResult
                    {
                        Success = false,
                        ErrorMessage = $"Upload failed: {uploadResult.ErrorMessage}"
                    };
                }
                
                // Record the routing for future reference
                await RecordRoutingAsync(uniqueFileName, decision, metadata, false);
                
                return new FilingResult
                {
                    Success = true,
                    FileUrl = uploadResult.FileUrl
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error filing document {FileName}: {Message}", fileName, ex.Message);
                
                return new FilingResult
                {
                    Success = false,
                    ErrorMessage = $"Filing error: {ex.Message}"
                };
            }
        }
        
        /// <summary>
        /// Record a successful routing to the history repository
        /// </summary>
        public async Task RecordRoutingAsync(
            string fileName, 
            RoutingDecision decision, 
            DocumentMetadata metadata,
            bool wasUserOverridden)
        {
            if (_routingHistory == null)
            {
                return;
            }
            
            try
            {
                var record = new RoutingRecord
                {
                    FileName = fileName,
                    DestinationPath = decision.TargetFolder.Path,
                    ClientId = metadata?.ClientName != null ? ParseId(metadata.ClientName) : null,
                    ProjectId = metadata?.ProjectName != null ? ParseId(metadata.ProjectName) : null,
                    DocumentType = metadata?.DocumentType,
                    Confidence = decision.Confidence,
                    Timestamp = DateTime.UtcNow,
                    WasUserOverridden = wasUserOverridden
                };
                
                await _routingHistory.SaveRoutingRecordAsync(record);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error recording routing for {FileName}: {Message}", fileName, ex.Message);
                // Don't rethrow - this is non-critical
            }
        }
        
        /// <summary>
        /// Update the routing record when user overrides the suggested routing
        /// </summary>
        public async Task<FilingResult> HandleUserOverrideAsync(
            Stream documentStream, 
            string fileName,
            string overrideFolderPath, 
            RoutingDecision originalDecision, 
            DocumentMetadata metadata)
        {
            try
            {
                // Create a new decision based on the user's choice
                var userDecision = new RoutingDecision
                {
                    TargetFolder = new FolderMatch
                    {
                        Path = overrideFolderPath,
                        Score = 1.0 // User-selected path has max confidence
                    },
                    Confidence = 1.0,
                    RequiresUserConfirmation = false
                };
                
                // File the document using the new path
                var result = await FileDocumentAsync(documentStream, fileName, userDecision, metadata);
                
                if (result.Success)
                {
                    // Record the user override for learning
                    await RecordRoutingAsync(fileName, userDecision, metadata, true);
                }
                
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error handling user override for {FileName}: {Message}", fileName, ex.Message);
                
                return new FilingResult
                {
                    Success = false,
                    ErrorMessage = $"Override error: {ex.Message}"
                };
            }
        }
        
        /// <summary>
        /// Ensure filename is unique in the target folder
        /// </summary>
        private async Task<string> EnsureUniqueFileNameAsync(string fileName, string folderPath)
        {
            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            string fullPath = $"{folderPath}/{fileName}";
            
            int counter = 1;
            while (await _sharePointClient.FileExistsAsync(fullPath))
            {
                // Add counter to filename
                string newFileName = $"{baseName}_{counter}{extension}";
                fullPath = $"{folderPath}/{newFileName}";
                counter++;
            }
            
            return Path.GetFileName(fullPath);
        }
        
        /// <summary>
        /// Helper method to parse client/project ID from name
        /// </summary>
        private int? ParseId(string nameWithPossibleId)
        {
            if (string.IsNullOrEmpty(nameWithPossibleId))
            {
                return null;
            }
            
            // Try to extract ID from string like "Client Name (123)" or similar
            try
            {
                // Check if there's an ID in parentheses at the end
                int openParen = nameWithPossibleId.LastIndexOf('(');
                int closeParen = nameWithPossibleId.LastIndexOf(')');
                
                if (openParen >= 0 && closeParen > openParen)
                {
                    string idStr = nameWithPossibleId.Substring(openParen + 1, closeParen - openParen - 1);
                    if (int.TryParse(idStr, out int id))
                    {
                        return id;
                    }
                }
                
                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}
