using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Maentl.SQL.Model;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Service for analyzing emails and determining the appropriate routing location
    /// </summary>
    public class EmailRoutingService : IEmailRoutingService
    {
        private readonly IOpenAIService _openAIService;
        private readonly ISharePointClient _sharePointClient;
        private readonly MaentlDbContext _dbContext;
        private readonly ILogger<EmailRoutingService> _logger;
        
        public EmailRoutingService(
            IOpenAIService openAIService,
            ISharePointClient sharePointClient,
            MaentlDbContext dbContext,
            ILogger<EmailRoutingService> logger)
        {
            _openAIService = openAIService;
            _sharePointClient = sharePointClient;
            _dbContext = dbContext;
            _logger = logger;
        }
        
        /// <inheritdoc/>
        public async Task<EmailRoutingResult> AnalyzeEmailAsync(EmailRoutingRequest request)
        {
            try
            {
                _logger.LogInformation("Analyzing email: {Subject}", request.Subject);
                
                // Step 1: Extract client and project information using AI
                var extractionResult = await ExtractClientAndProjectFromEmailAsync(request);
                
                if (extractionResult.ClientName == null)
                {
                    _logger.LogWarning("No client identified in email: {Subject}", request.Subject);
                    return new EmailRoutingResult
                    {
                        ConfidenceScore = 0.1,
                        Explanation = "No client could be identified in this email"
                    };
                }
                
                // Step 2: Find matching client in database
                var client = await FindClientAsync(extractionResult.ClientName);
                
                if (client == null)
                {
                    _logger.LogWarning("Client not found in database: {ClientName}", extractionResult.ClientName);
                    return new EmailRoutingResult
                    {
                        ClientName = extractionResult.ClientName,
                        ProjectName = extractionResult.ProjectName,
                        ConfidenceScore = 0.3,
                        Explanation = $"Client '{extractionResult.ClientName}' not found in database"
                    };
                }
                
                // Step 3: Find matching project (if available)
                Project project = null;
                if (!string.IsNullOrEmpty(extractionResult.ProjectName))
                {
                    project = await FindProjectAsync(client.Id, extractionResult.ProjectName);
                }
                
                // Step 4: Determine SharePoint path
                string targetPath = await DetermineSharePointPathAsync(
                    client.Name,
                    project?.Name,
                    extractionResult.SubClientName);
                
                return new EmailRoutingResult
                {
                    ClientId = client.Id,
                    ClientName = client.Name,
                    ProjectId = project?.Id,
                    ProjectName = project?.Name,
                    TargetPath = targetPath,
                    ConfidenceScore = extractionResult.ConfidenceScore,
                    Explanation = extractionResult.Explanation
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error analyzing email: {Subject}", request.Subject);
                throw;
            }
        }
        
        /// <inheritdoc/>
        public async Task<bool> SaveEmailToSharePointAsync(int emailId, byte[] emailContent, string targetPath)
        {
            try
            {
                _logger.LogInformation("Saving email {EmailId} to SharePoint path: {TargetPath}", emailId, targetPath);
                
                // Ensure folder structure exists
                bool folderExists = await EnsureFolderStructureExistsAsync(targetPath);
                if (!folderExists)
                {
                    _logger.LogError("Failed to create folder structure: {TargetPath}", targetPath);
                    return false;
                }
                
                // Save the email content as .eml file
                string fileName = $"Email_{emailId}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.eml";
                string fullPath = Path.Combine(targetPath, fileName);
                
                var result = await _sharePointClient.UploadFileAsync(fullPath, emailContent);
                
                _logger.LogInformation("Email saved to SharePoint: {FullPath}", fullPath);
                return result.Success;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving email {EmailId} to SharePoint", emailId);
                return false;
            }
        }
        
        /// <inheritdoc/>
        public async Task<bool> EnsureFolderStructureExistsAsync(string path)
        {
            try
            {
                _logger.LogInformation("Ensuring folder structure exists: {Path}", path);
                
                // Split the path into components
                string[] folders = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                
                if (folders.Length == 0)
                {
                    _logger.LogWarning("Invalid path: {Path}", path);
                    return false;
                }
                
                string currentPath = string.Empty;
                
                // Create each folder level if it doesn't exist
                foreach (string folder in folders)
                {
                    currentPath = string.IsNullOrEmpty(currentPath) ? folder : $"{currentPath}/{folder}";
                    bool exists = await _sharePointClient.FolderExistsAsync(currentPath);
                    
                    if (!exists)
                    {
                        _logger.LogInformation("Creating folder: {CurrentPath}", currentPath);
                        bool created = await _sharePointClient.CreateFolderAsync(currentPath);
                        
                        if (!created)
                        {
                            _logger.LogError("Failed to create folder: {CurrentPath}", currentPath);
                            return false;
                        }
                    }
                }
                
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error ensuring folder structure exists: {Path}", path);
                return false;
            }
        }
        
        #region Private Helper Methods
        
        private async Task<ClientProjectExtraction> ExtractClientAndProjectFromEmailAsync(EmailRoutingRequest request)
        {
            // Prepare the content for analysis
            string emailContent = $"Subject: {request.Subject}\n\nBody:\n{request.Body}";
            
            // Use OpenAI to extract client, project, and sub-client information
            string prompt = $"""
                Analyze the following email and extract client, project, and sub-client information.
                
                Email:
                {emailContent}
                
                From: {request.From}
                To: {string.Join(", ", request.To ?? new List<string>())}
                
                Instructions:
                1. Identify the primary client name
                2. Identify any sub-client name or division (optional)
                3. Identify the project name or number (optional)
                4. Provide a confidence score (0.0-1.0)
                5. Provide a brief explanation
                
                Respond in the following JSON format only:
                {{"clientName": "...", "subClientName": "...", "projectName": "...", "confidenceScore": X.X, "explanation": "..."}}                
                """;
            
            var response = await _openAIService.GetChatCompletionAsync(prompt);
            
            try
            {
                // Parse the JSON response
                // In a real implementation, use a proper JSON parser
                string cleanedResponse = response.Replace("\n", " ").Replace("\r", " ");
                
                // Simple regex extraction (use proper JSON parsing in production)
                var clientMatch = Regex.Match(cleanedResponse, @"""clientName"":\s*""([^""]+)""");
                var subClientMatch = Regex.Match(cleanedResponse, @"""subClientName"":\s*""([^""]*)""");
                var projectMatch = Regex.Match(cleanedResponse, @"""projectName"":\s*""([^""]*)""");
                var confidenceMatch = Regex.Match(cleanedResponse, @"""confidenceScore"":\s*([0-9.]+)");
                var explanationMatch = Regex.Match(cleanedResponse, @"""explanation"":\s*""([^""]+)""");
                
                return new ClientProjectExtraction
                {
                    ClientName = clientMatch.Success ? clientMatch.Groups[1].Value : null,
                    SubClientName = subClientMatch.Success ? subClientMatch.Groups[1].Value : null,
                    ProjectName = projectMatch.Success ? projectMatch.Groups[1].Value : null,
                    ConfidenceScore = confidenceMatch.Success ? 
                        double.TryParse(confidenceMatch.Groups[1].Value, out double score) ? score : 0.5 : 0.5,
                    Explanation = explanationMatch.Success ? explanationMatch.Groups[1].Value : "Analysis completed"
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error parsing OpenAI response for client/project extraction");
                
                return new ClientProjectExtraction
                {
                    ConfidenceScore = 0.1,
                    Explanation = "Error extracting client/project information"
                };
            }
        }
        /// <inheritdoc/>
        public async Task<bool> SaveAttachmentToSharePointAsync(int attachmentId, byte[] attachmentContent, string fileName, string targetPath)
        {
            try
            {
                _logger.LogInformation("Saving attachment {AttachmentId} to SharePoint path: {TargetPath}", attachmentId, targetPath);
                
                // Ensure folder structure exists
                bool folderExists = await EnsureFolderStructureExistsAsync(targetPath);
                if (!folderExists)
                {
                    _logger.LogError("Failed to create folder structure: {TargetPath}", targetPath);
                    return false;
                }
                
                // Save the attachment to SharePoint
                string fullPath = Path.Combine(targetPath, fileName);
                
                var result = await _sharePointClient.UploadFileAsync(fullPath, attachmentContent);
                
                _logger.LogInformation("Attachment saved to SharePoint: {FullPath}", fullPath);
                return result.Success;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving attachment {AttachmentId} to SharePoint", attachmentId);
                return false;
            }
        }
        
        private async Task<Customer> FindClientAsync(string clientName)
        {
            if (string.IsNullOrEmpty(clientName))
                return null;
                
            // Normalize client name for searching
            clientName = clientName.ToLower().Trim();
            
            // Try exact match first
            var exactMatch = await _dbContext.Customers
                .FirstOrDefaultAsync(c => c.Name.ToLower() == clientName);
                
            if (exactMatch != null)
                return exactMatch;
            
            // Try contains match
            var containsMatches = await _dbContext.Customers
                .Where(c => c.Name.ToLower().Contains(clientName) || clientName.Contains(c.Name.ToLower()))
                .ToListAsync();
                
            if (containsMatches.Any())
            {
                // If multiple matches, take the closest one by length
                return containsMatches
                    .OrderBy(c => Math.Abs(c.Name.Length - clientName.Length))
                    .First();
            }
            
            return null;
        }
        
        private async Task<Project> FindProjectAsync(int clientId, string projectName)
        {
            if (string.IsNullOrEmpty(projectName))
                return null;
                
            // Normalize project name
            projectName = projectName.ToLower().Trim();
            
            // Try exact match first
            var exactMatch = await _dbContext.Projects
                .Where(p => p.CustomerId == clientId && p.Name.ToLower() == projectName)
                .FirstOrDefaultAsync();
                
            if (exactMatch != null)
                return exactMatch;
            
            // Try contains match
            var containsMatches = await _dbContext.Projects
                .Where(p => p.CustomerId == clientId && 
                       (p.Name.ToLower().Contains(projectName) || 
                        projectName.Contains(p.Name.ToLower())))
                .ToListAsync();
                
            if (containsMatches.Any())
            {
                // If multiple matches, take the closest one by length
                return containsMatches
                    .OrderBy(p => Math.Abs(p.Name.Length - projectName.Length))
                    .First();
            }
            
            return null;
        }
        
        private async Task<string> DetermineSharePointPathAsync(string clientName, string projectName, string subClientName)
        {
            // Base path in SharePoint
            string basePath = "clients";
            
            // Build the path: clients/[ClientName]/[SubClientName?]/[ProjectName?]
            string clientPath = $"{basePath}/{clientName}";
            
            // Add sub-client if present
            if (!string.IsNullOrEmpty(subClientName))
            {
                clientPath = $"{clientPath}/{subClientName}";
            }
            
            // Add project if present
            if (!string.IsNullOrEmpty(projectName))
            {
                clientPath = $"{clientPath}/{projectName}";
            }
            
            return clientPath;
        }
        
        private class ClientProjectExtraction
        {
            public string ClientName { get; set; }
            public string SubClientName { get; set; }
            public string ProjectName { get; set; }
            public double ConfidenceScore { get; set; }
            public string Explanation { get; set; }
        }
        
        #endregion
    }
}
