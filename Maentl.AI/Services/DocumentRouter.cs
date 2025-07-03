using System;
using System.IO;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.Extensions.Logging;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Main service that coordinates the document routing process
    /// </summary>
    public class DocumentRouter
    {
        private readonly ITextEmbeddingService _embeddingService;
        private readonly IOpenAIService _openAIService;
        private readonly SharePointStructureIndex _folderIndex;
        private readonly RoutingDecisionEngine _decisionEngine;
        private readonly DocumentFilingService _filingService;
        private readonly ILogger<DocumentRouter> _logger;
        
        private bool _isInitialized = false;
        
        /// <summary>
        /// Constructor
        /// </summary>
        public DocumentRouter(
            ITextEmbeddingService embeddingService,
            IOpenAIService openAIService,
            SharePointStructureIndex folderIndex,
            RoutingDecisionEngine decisionEngine,
            DocumentFilingService filingService,
            ILogger<DocumentRouter> logger)
        {
            _embeddingService = embeddingService;
            _openAIService = openAIService;
            _folderIndex = folderIndex;
            _decisionEngine = decisionEngine;
            _filingService = filingService;
            _logger = logger;
        }
        
        /// <summary>
        /// Initialize the document router
        /// </summary>
        public async Task InitializeAsync()
        {
            if (_isInitialized)
            {
                return;
            }
            
            try
            {
                // Initialize folder index
                await _folderIndex.InitializeIndexAsync();
                _isInitialized = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize DocumentRouter: {Message}", ex.Message);
                throw;
            }
        }
        
        /// <summary>
        /// Process a document and determine where it should be filed
        /// </summary>
        public async Task<DocumentAnalysisResult> AnalyzeDocumentAsync(string documentText, string fileName)
        {
            if (!_isInitialized)
            {
                await InitializeAsync();
            }
            
            try
            {
                // Extract metadata using LLM
                var metadata = await ExtractMetadataWithLLMAsync(documentText, fileName);
                
                // Generate embeddings for document content
                var embeddings = await _embeddingService.GenerateEmbeddingsAsync(documentText);
                
                // Create analysis result
                var result = new DocumentAnalysisResult
                {
                    DocumentType = metadata.DocumentType,
                    Keywords = metadata.Keywords,
                    ExtractedMetadata = metadata,
                    Embeddings = embeddings,
                    Confidence = metadata.Confidence
                };
                
                // Add client/project candidates as entity matches
                // In a real implementation, these would be matched against a database
                if (!string.IsNullOrEmpty(metadata.ClientName))
                {
                    result.ClientCandidates.Add(new EntityMatch
                    {
                        Entity = metadata.ClientName,
                        Score = 0.85
                    });
                }
                
                if (!string.IsNullOrEmpty(metadata.ProjectName))
                {
                    result.ProjectCandidates.Add(new EntityMatch
                    {
                        Entity = metadata.ProjectName,
                        Score = 0.80
                    });
                }
                
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error analyzing document: {Message}", ex.Message);
                throw;
            }
        }
        
        /// <summary>
        /// Suggest where a document should be filed based on analysis
        /// </summary>
        public async Task<RoutingDecision> SuggestFilingLocationAsync(DocumentAnalysisResult analysis)
        {
            if (!_isInitialized)
            {
                await InitializeAsync();
            }
            
            try
            {
                // Get initial routing decision
                var decision = await _decisionEngine.DetermineRoutingAsync(analysis);
                
                // Enhance with LLM if confidence is low
                if (decision.Confidence < 0.8)
                {
                    decision = await _decisionEngine.EnhanceDecisionWithLlmAsync(decision, analysis);
                }
                
                return decision;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error suggesting filing location: {Message}", ex.Message);
                throw;
            }
        }
        
        /// <summary>
        /// File a document in the suggested location
        /// </summary>
        public async Task<FilingResult> FileDocumentAsync(
            Stream documentStream, 
            string fileName, 
            RoutingDecision decision, 
            DocumentMetadata metadata)
        {
            if (!_isInitialized)
            {
                await InitializeAsync();
            }
            
            try
            {
                return await _filingService.FileDocumentAsync(documentStream, fileName, decision, metadata);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error filing document: {Message}", ex.Message);
                throw;
            }
        }
        
        /// <summary>
        /// Handle when user overrides the suggested filing location
        /// </summary>
        public async Task<FilingResult> HandleUserOverrideAsync(
            Stream documentStream,
            string fileName,
            string overrideFolderPath,
            RoutingDecision originalDecision,
            DocumentMetadata metadata)
        {
            if (!_isInitialized)
            {
                await InitializeAsync();
            }
            
            try
            {
                return await _filingService.HandleUserOverrideAsync(
                    documentStream,
                    fileName,
                    overrideFolderPath,
                    originalDecision,
                    metadata);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error handling user override: {Message}", ex.Message);
                throw;
            }
        }
        
        /// <summary>
        /// Extract metadata from document text using LLM
        /// </summary>
        private async Task<DocumentMetadata> ExtractMetadataWithLLMAsync(string documentText, string fileName)
        {
            // Build system prompt for metadata extraction
            string systemPrompt = @"You are an AI assistant that extracts structured information from documents. 

Extract the following information from the document:
1. Client name
2. Project name
3. Document type (e.g., invoice, contract, tax form, statement)
4. Subject/title
5. Document date (if present)
6. Tax year (if applicable)
7. Keywords (5-10 relevant words/phrases)
8. A brief summary (2-3 sentences)

Return ONLY a JSON object with these fields: 
{""clientName"": string, ""projectName"": string, ""documentType"": string, ""subject"": string, ""documentDate"": string (YYYY-MM-DD format or null), ""taxYear"": number or null, ""keywords"": string[], ""confidence"": number (0.0-1.0), ""summary"": string}

If you cannot confidently extract a field, use null for that field. Maintain a high level of accuracy.";
            
            try
            {
                // Truncate document if too long
                string truncatedText = documentText;
                if (documentText.Length > 8000)
                {
                    truncatedText = documentText.Substring(0, 4000) + "\n\n[...Document truncated...]\n\n" + 
                                  documentText.Substring(documentText.Length - 4000);
                }
                
                // Include filename in the content for additional context
                string contentWithFilename = $"Filename: {fileName}\n\n{truncatedText}";
                
                // Call LLM for extraction
                string jsonResult = await _openAIService.ExtractInformationAsync(systemPrompt, contentWithFilename);
                
                // Parse result (in a production system, use proper error handling)
                // This is simplified for demonstration
                var result = System.Text.Json.JsonSerializer.Deserialize<DocumentMetadata>(
                    jsonResult,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                
                if (result == null)
                {
                    // Fallback if parsing failed
                    result = new DocumentMetadata
                    {
                        DocumentType = "Unknown",
                        Subject = fileName,
                        Confidence = 0.1,
                        Keywords = new System.Collections.Generic.List<string>()
                    };
                }
                
                // Initialize any null properties
                result.AdditionalData = result.AdditionalData ?? new System.Collections.Generic.Dictionary<string, string>();
                result.Keywords = result.Keywords ?? new System.Collections.Generic.List<string>();
                
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error extracting metadata with LLM: {Message}", ex.Message);
                
                // Return minimal metadata in case of failure
                return new DocumentMetadata
                {
                    DocumentType = "Unknown",
                    Subject = fileName,
                    Confidence = 0.1,
                    Keywords = new System.Collections.Generic.List<string>(),
                    AdditionalData = new System.Collections.Generic.Dictionary<string, string>()
                };
            }
        }
    }
}
