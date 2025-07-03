using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Microsoft.Extensions.Logging;
using OpenAI_API;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Service for generating text embeddings using OpenAI's embedding models
    /// </summary>
    public class OpenAIEmbeddingService : ITextEmbeddingService
    {
        private readonly OpenAIAPI _openAIAPI;
        private readonly ILogger<OpenAIEmbeddingService> _logger;
        private readonly string _embeddingModel = "text-embedding-3-small"; // Using the latest embedding model
        
        /// <summary>
        /// Constructor
        /// </summary>
        public OpenAIEmbeddingService(string apiKey, ILogger<OpenAIEmbeddingService> logger)
        {
            _openAIAPI = new OpenAIAPI(apiKey);
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<float[]> GenerateEmbeddingsAsync(string text)
        {
            try
            {
                var response = await _openAIAPI.Embeddings.CreateEmbeddingAsync(
                    text, 
                    _embeddingModel);
                
                // Convert to float array
                return response.Data[0].Embedding.Select(d => (float)d).ToArray();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating embeddings with OpenAI: {Message}", ex.Message);
                throw;
            }
        }

        /// <inheritdoc/>
        public async Task<List<float[]>> GenerateBatchEmbeddingsAsync(List<string> texts)
        {
            try
            {
                if (texts == null || texts.Count == 0)
                {
                    return new List<float[]>();
                }
                
                // Process in batches of 20 to avoid rate limits
                const int batchSize = 20;
                var result = new List<float[]>();
                
                for (int i = 0; i < texts.Count; i += batchSize)
                {
                    var batch = texts.Skip(i).Take(batchSize).ToList();
                    var response = await _openAIAPI.Embeddings.CreateEmbeddingAsync(
                        batch, 
                        _embeddingModel);
                    
                    // Add embeddings to result
                    foreach (var embedding in response.Data)
                    {
                        result.Add(embedding.Embedding.Select(d => (float)d).ToArray());
                    }
                    
                    // Add small delay between batches to avoid rate limits
                    if (i + batchSize < texts.Count)
                    {
                        await Task.Delay(200);
                    }
                }
                
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating batch embeddings with OpenAI: {Message}", ex.Message);
                throw;
            }
        }
    }
}
