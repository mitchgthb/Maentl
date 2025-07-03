using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.Extensions.Logging;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Maintains a searchable index of the SharePoint folder structure
    /// </summary>
    public class SharePointStructureIndex
    {
        private readonly ISharePointClient _sharePointClient;
        private readonly IVectorStore _vectorStore;
        private readonly ITextEmbeddingService _embeddingService;
        private readonly ILogger<SharePointStructureIndex> _logger;
        
        // In-memory cache of folder structure
        private Dictionary<string, FolderMetadata> _folderCache;
        private bool _isInitialized = false;
        
        /// <summary>
        /// Constructor
        /// </summary>
        public SharePointStructureIndex(
            ISharePointClient sharePointClient,
            IVectorStore vectorStore,
            ITextEmbeddingService embeddingService,
            ILogger<SharePointStructureIndex> logger)
        {
            _sharePointClient = sharePointClient;
            _vectorStore = vectorStore;
            _embeddingService = embeddingService;
            _logger = logger;
            _folderCache = new Dictionary<string, FolderMetadata>();
        }
        
        /// <summary>
        /// Initialize the index by crawling the SharePoint folder structure
        /// </summary>
        public async Task InitializeIndexAsync(bool rebuildIndex = false)
        {
            if (_isInitialized && !rebuildIndex)
            {
                _logger.LogInformation("SharePoint structure index is already initialized. Skipping initialization.");
                return;
            }
            
            _logger.LogInformation("Initializing SharePoint structure index...");
            
            try
            {
                // Clear existing index if rebuilding
                if (rebuildIndex)
                {
                    await _vectorStore.ClearAllVectorsAsync();
                    _folderCache.Clear();
                }
                
                // Fetch complete folder structure recursively
                var rootFolders = await _sharePointClient.GetFoldersAsync();
                _logger.LogInformation("Found {Count} root folders in SharePoint", rootFolders.Count);
                
                foreach (var folder in rootFolders)
                {
                    await IndexFolderRecursivelyAsync(folder, "");
                }
                
                // Generate embeddings for all folder paths
                await GenerateAndStoreEmbeddingsAsync();
                
                _isInitialized = true;
                _logger.LogInformation("SharePoint structure index initialized successfully with {Count} folders", _folderCache.Count);
            }
            catch (Exception ex)
            {
                _isInitialized = false;
                _logger.LogError(ex, "Error initializing SharePoint structure index: {Message}", ex.Message);
                throw;
            }
        }
        
        /// <summary>
        /// Find relevant folders based on document analysis
        /// </summary>
        public async Task<List<FolderMatch>> FindRelevantFoldersAsync(
            DocumentAnalysisResult analysis, 
            int maxResults = 5)
        {
            if (!_isInitialized)
            {
                _logger.LogWarning("SharePoint structure index is not initialized. Initializing now.");
                await InitializeIndexAsync();
            }
            
            // Search vector store using document embeddings
            var semanticSearchResults = await _vectorStore.SearchAsync(
                analysis.Embeddings,
                maxResults
            );
            
            // Map results to folder matches
            var results = new List<FolderMatch>();
            foreach (var result in semanticSearchResults)
            {
                // Ensure folder is in cache
                if (_folderCache.TryGetValue(result.Id, out var metadata))
                {
                    results.Add(new FolderMatch
                    {
                        Path = result.Id,
                        Metadata = metadata,
                        Score = result.Score
                    });
                }
            }
            
            // Boost score for folders matching client/project names if available
            if (analysis.ClientCandidates.Any() || analysis.ProjectCandidates.Any())
            {
                BoostScoresByEntityMatches(results, analysis);
            }
            
            return results;
        }
        
        /// <summary>
        /// Recursively index a folder and its subfolders
        /// </summary>
        private async Task IndexFolderRecursivelyAsync(FolderInfo folder, string parentPath)
        {
            // Build the current path
            string currentPath = string.IsNullOrEmpty(parentPath) ? 
                folder.Name : 
                $"{parentPath}/{folder.Name}";
            
            // Create metadata
            var metadata = new FolderMetadata
            {
                FolderInfo = folder,
                PathSegments = currentPath.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList(),
                Keywords = new List<string>() // Will be populated later
            };
            
            // Extract potential client and project info from path
            ExtractPotentialEntityInfo(metadata);
            
            // Store in cache
            _folderCache[currentPath] = metadata;
            
            // Get subfolders
            var subfolders = await _sharePointClient.GetSubfoldersAsync(folder.Path);
            
            // Recurse
            foreach (var subfolder in subfolders)
            {
                await IndexFolderRecursivelyAsync(subfolder, currentPath);
            }
        }
        
        /// <summary>
        /// Extract potential client and project information from folder path
        /// </summary>
        private void ExtractPotentialEntityInfo(FolderMetadata metadata)
        {
            // This is a simplified approach - in a real implementation, you'd want to match
            // against actual client/project data from your database
            
            // Example: If path contains "Client - [Name]" or similar patterns
            var pathString = string.Join("/", metadata.PathSegments);
            var keywords = new List<string>();
            
            // Add folder name segments as keywords
            foreach (var segment in metadata.PathSegments)
            {
                keywords.AddRange(segment.Split(' ', '-', '_', '.'));
            }
            
            // Add full path
            keywords.Add(pathString);
            
            // Remove duplicates and empty strings
            metadata.Keywords = keywords
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct()
                .ToList();
        }
        
        /// <summary>
        /// Generate embeddings for all folders and store in vector database
        /// </summary>
        private async Task GenerateAndStoreEmbeddingsAsync()
        {
            // Prepare texts for embedding generation
            var folderPaths = _folderCache.Keys.ToList();
            var textsToEmbed = new List<string>();
            
            foreach (var path in folderPaths)
            {
                var metadata = _folderCache[path];
                // Create rich text representation for embedding
                var embedText = $"Folder: {path}\n" +
                               $"Path segments: {string.Join(" ", metadata.PathSegments)}\n" + 
                               $"Keywords: {string.Join(" ", metadata.Keywords)}";
                               
                textsToEmbed.Add(embedText);
            }
            
            // Generate embeddings in batch
            _logger.LogInformation("Generating embeddings for {Count} folders", textsToEmbed.Count);
            var embeddings = await _embeddingService.GenerateBatchEmbeddingsAsync(textsToEmbed);
            
            // Store in vector database
            for (int i = 0; i < folderPaths.Count; i++)
            {
                var path = folderPaths[i];
                var metadata = _folderCache[path];
                var embedding = embeddings[i];
                
                await _vectorStore.StoreVectorAsync(
                    path, // Use path as ID
                    embedding,
                    new Dictionary<string, object> { { "folderMetadata", metadata } }
                );
            }
            
            _logger.LogInformation("Stored {Count} folder embeddings in vector database", folderPaths.Count);
        }
        
        /// <summary>
        /// Boost scores for folders that match client/project names
        /// </summary>
        private void BoostScoresByEntityMatches(List<FolderMatch> folders, DocumentAnalysisResult analysis)
        {
            foreach (var folder in folders)
            {
                // Check for client name matches in path
                foreach (var client in analysis.ClientCandidates)
                {
                    var clientName = client.Entity.ToString();
                    if (folder.Path.Contains(clientName, StringComparison.OrdinalIgnoreCase))
                    {
                        // Boost score based on client match confidence
                        folder.Score += client.Score * 0.2; // 20% boost
                    }
                }
                
                // Check for project name matches in path
                foreach (var project in analysis.ProjectCandidates)
                {
                    var projectName = project.Entity.ToString();
                    if (folder.Path.Contains(projectName, StringComparison.OrdinalIgnoreCase))
                    {
                        // Boost score based on project match confidence
                        folder.Score += project.Score * 0.15; // 15% boost
                    }
                }
                
                // Cap score at 1.0
                folder.Score = Math.Min(1.0, folder.Score);
            }
        }
    }
}
