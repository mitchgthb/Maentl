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
    /// Engine for making decisions about document routing
    /// </summary>
    public class RoutingDecisionEngine
    {
        private readonly IOpenAIService _llmService;
        private readonly SharePointStructureIndex _folderIndex;
        private readonly IRoutingHistoryRepository _routingHistory;
        private readonly ILogger<RoutingDecisionEngine> _logger;
        
        /// <summary>
        /// Constructor
        /// </summary>
        public RoutingDecisionEngine(
            IOpenAIService llmService,
            SharePointStructureIndex folderIndex,
            IRoutingHistoryRepository routingHistory,
            ILogger<RoutingDecisionEngine> logger)
        {
            _llmService = llmService;
            _folderIndex = folderIndex;
            _routingHistory = routingHistory;
            _logger = logger;
        }
        
        /// <summary>
        /// Determine routing for a document based on analysis results
        /// </summary>
        public async Task<RoutingDecision> DetermineRoutingAsync(DocumentAnalysisResult analysis)
        {
            // Get potential folders based on content analysis
            var potentialFolders = await _folderIndex.FindRelevantFoldersAsync(analysis);
            
            // Get historical routing patterns if available
            var historicalRoutings = new List<RoutingRecord>();
            if (_routingHistory != null) // Handle case where routing history isn't available
            {
                historicalRoutings = await _routingHistory.GetRecentRoutingsAsync(
                    analysis.ClientCandidates.Select(c => Convert.ToInt32(c.Entity)).ToList(),
                    analysis.ProjectCandidates.Select(p => Convert.ToInt32(p.Entity)).ToList(),
                    analysis.DocumentType
                );
            }
            
            // Combine signals to make decision
            var decision = new RoutingDecision();
            
            if (potentialFolders.Count == 0)
            {
                // No folders found - route to unclassified
                decision.TargetFolder = new FolderMatch { 
                    Path = "Unclassified", 
                    Score = 0.0
                };
                decision.Confidence = 0.0;
                decision.RequiresUserConfirmation = true;
                decision.UnclassifiedReason = "No matching folders found";
                return decision;
            }
            
            // Check for high confidence matches first
            if (historicalRoutings.Any() && 
                analysis.Confidence > 0.8 &&
                potentialFolders.Any(f => f.Score > 0.8))
            {
                // High confidence case - use best match
                decision.TargetFolder = potentialFolders.OrderByDescending(f => f.Score).First();
                decision.Confidence = Math.Min(analysis.Confidence, decision.TargetFolder.Score);
                decision.RequiresUserConfirmation = false;
                
                _logger.LogInformation("High confidence routing decision: {Path} with score {Score}", 
                    decision.TargetFolder.Path, decision.Confidence);
            }
            else if (potentialFolders.Any(f => f.Score > 0.6))
            {
                // Medium confidence - suggest but ask for confirmation
                decision.TargetFolder = potentialFolders.OrderByDescending(f => f.Score).First();
                decision.AlternativeFolders = potentialFolders
                    .Skip(1)
                    .Take(2)
                    .ToList();
                decision.Confidence = Math.Min(analysis.Confidence, decision.TargetFolder.Score);
                decision.RequiresUserConfirmation = true;
                
                _logger.LogInformation("Medium confidence routing decision: {Path} with score {Score} (requires confirmation)", 
                    decision.TargetFolder.Path, decision.Confidence);
            }
            else
            {
                // Low confidence - route to unclassified
                decision.TargetFolder = new FolderMatch { 
                    Path = "Unclassified", 
                    Score = 0.0
                };
                decision.Confidence = 0.0;
                decision.RequiresUserConfirmation = true;
                decision.UnclassifiedReason = "Low confidence in matching folders";
                
                // Still include potential folders as alternatives
                decision.AlternativeFolders = potentialFolders
                    .OrderByDescending(f => f.Score)
                    .Take(3)
                    .ToList();
                    
                _logger.LogInformation("Low confidence routing decision: Unclassified with {Count} alternatives", 
                    decision.AlternativeFolders.Count);
            }
            
            return decision;
        }
        
        /// <summary>
        /// Use LLM to improve routing decision when automatic rules aren't confident
        /// </summary>
        public async Task<RoutingDecision> EnhanceDecisionWithLlmAsync(
            RoutingDecision initialDecision, 
            DocumentAnalysisResult analysis)
        {
            if (initialDecision.Confidence > 0.8 || _llmService == null)
            {
                // Already high confidence or LLM service not available
                return initialDecision;
            }
            
            try
            {
                // Build folder options for LLM
                var folderOptions = new List<string>();
                folderOptions.Add(initialDecision.TargetFolder.Path);
                folderOptions.AddRange(initialDecision.AlternativeFolders.Select(f => f.Path));
                
                // Build system prompt
                string systemPrompt = 
                    "You are an AI assistant that helps organize documents into appropriate folders. " +
                    "Given document information and a list of possible folder destinations, determine the best folder to store the document in. " +
                    "Think step-by-step about which folder would be most appropriate based on the document type, client, project, and content. " +
                    "Return your answer as JSON with fields: selectedFolderIndex (integer), confidence (float 0-1), reasoning (string).";
                
                // Build document info
                string documentInfo = $"Document type: {analysis.DocumentType}\n" +
                                     $"Document keywords: {string.Join(", ", analysis.Keywords)}\n";
                                     
                if (analysis.ClientCandidates.Any())
                {
                    documentInfo += $"Potential client: {analysis.ClientCandidates.First().Entity}\n";
                }
                
                if (analysis.ProjectCandidates.Any())
                {
                    documentInfo += $"Potential project: {analysis.ProjectCandidates.First().Entity}\n";
                }
                
                // Create input for LLM
                string prompt = 
                    $"Document information:\n{documentInfo}\n\n" +
                    $"Potential folder destinations:\n" +
                    string.Join("\n", folderOptions.Select((f, i) => $"{i}: {f}"));
                
                var llmResponse = await _llmService.ExtractInformationAsync(systemPrompt, prompt);
                
                // Parse response
                // Note: In a production system, use proper JSON parsing with error handling
                // For this example, we'll assume the response is valid and contains the expected fields
                
                // For now, we'll return the initial decision since this is a proof of concept
                // In a real implementation, we would parse the LLM response and update the decision
                
                return initialDecision;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error enhancing routing decision with LLM: {Message}", ex.Message);
                return initialDecision; // Return initial decision if enhancement fails
            }
        }
    }
}
