using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.Extensions.Logging;

namespace Maentl.AI.Services
{
    /// <summary>
    /// In-memory implementation of vector store for development/testing
    /// </summary>
    public class InMemoryVectorStore : IVectorStore
    {
        private readonly ILogger<InMemoryVectorStore> _logger;
        private readonly Dictionary<string, (float[] Vector, Dictionary<string, object> Metadata)> _vectors;
        private readonly SemaphoreSlim _lock;
        
        /// <summary>
        /// Constructor
        /// </summary>
        public InMemoryVectorStore(ILogger<InMemoryVectorStore> logger)
        {
            _logger = logger;
            _vectors = new Dictionary<string, (float[] Vector, Dictionary<string, object> Metadata)>();
            _lock = new SemaphoreSlim(1, 1);
        }

        /// <inheritdoc/>
        public async Task StoreVectorAsync(string id, float[] vector, Dictionary<string, object> metadata)
        {
            try
            {
                await _lock.WaitAsync();
                
                _vectors[id] = (vector, metadata);
                _logger.LogDebug("Stored vector with ID {Id}", id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error storing vector: {Message}", ex.Message);
                throw;
            }
            finally
            {
                _lock.Release();
            }
        }

        /// <inheritdoc/>
        public async Task<List<VectorSearchResult>> SearchAsync(float[] queryVector, int maxResults = 5)
        {
            try
            {
                await _lock.WaitAsync();
                
                var results = new List<VectorSearchResult>();
                
                // If no vectors stored, return empty list
                if (_vectors.Count == 0)
                {
                    return results;
                }
                
                // Calculate cosine similarity for each vector
                foreach (var entry in _vectors)
                {
                    var id = entry.Key;
                    var storedVector = entry.Value.Vector;
                    var metadata = entry.Value.Metadata;
                    
                    double similarity = CalculateCosineSimilarity(queryVector, storedVector);
                    
                    results.Add(new VectorSearchResult
                    {
                        Id = id,
                        Metadata = metadata,
                        Score = similarity
                    });
                }
                
                // Sort by similarity (highest first) and take top N results
                return results
                    .OrderByDescending(r => r.Score)
                    .Take(maxResults)
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error searching vectors: {Message}", ex.Message);
                throw;
            }
            finally
            {
                _lock.Release();
            }
        }

        /// <inheritdoc/>
        public async Task DeleteVectorAsync(string id)
        {
            try
            {
                await _lock.WaitAsync();
                
                if (_vectors.ContainsKey(id))
                {
                    _vectors.Remove(id);
                    _logger.LogDebug("Deleted vector with ID {Id}", id);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting vector: {Message}", ex.Message);
                throw;
            }
            finally
            {
                _lock.Release();
            }
        }

        /// <inheritdoc/>
        public async Task ClearAllVectorsAsync()
        {
            try
            {
                await _lock.WaitAsync();
                
                _vectors.Clear();
                _logger.LogInformation("Cleared all vectors from in-memory store");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error clearing vectors: {Message}", ex.Message);
                throw;
            }
            finally
            {
                _lock.Release();
            }
        }
        
        /// <summary>
        /// Calculate cosine similarity between two vectors
        /// </summary>
        private double CalculateCosineSimilarity(float[] vectorA, float[] vectorB)
        {
            // Check if vector dimensions match
            if (vectorA.Length != vectorB.Length)
            {
                throw new ArgumentException($"Vector dimensions must match. A: {vectorA.Length}, B: {vectorB.Length}");
            }
            
            double dotProduct = 0;
            double normA = 0;
            double normB = 0;
            
            for (int i = 0; i < vectorA.Length; i++)
            {
                dotProduct += vectorA[i] * vectorB[i];
                normA += Math.Pow(vectorA[i], 2);
                normB += Math.Pow(vectorB[i], 2);
            }
            
            // Handle zero vectors
            if (normA == 0 || normB == 0)
            {
                return 0;
            }
            
            return dotProduct / (Math.Sqrt(normA) * Math.Sqrt(normB));
        }
    }
}
