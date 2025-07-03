using System.Collections.Generic;
using System.Threading.Tasks;

namespace Maentl.AI.Interfaces
{
    /// <summary>
    /// Interface for vector database operations to support semantic search
    /// </summary>
    public interface IVectorStore
    {
        /// <summary>
        /// Store a vector embedding with associated metadata
        /// </summary>
        /// <param name="id">Unique identifier for the vector</param>
        /// <param name="vector">The vector embedding to store</param>
        /// <param name="metadata">Optional metadata associated with the vector</param>
        Task StoreVectorAsync(string id, float[] vector, Dictionary<string, object> metadata);
        
        /// <summary>
        /// Perform a similarity search using a query vector
        /// </summary>
        /// <param name="queryVector">The query vector to search with</param>
        /// <param name="maxResults">Maximum number of results to return</param>
        /// <returns>List of vector search results sorted by similarity</returns>
        Task<List<VectorSearchResult>> SearchAsync(float[] queryVector, int maxResults = 5);
        
        /// <summary>
        /// Delete a vector from storage by its ID
        /// </summary>
        /// <param name="id">The ID of the vector to delete</param>
        Task DeleteVectorAsync(string id);
        
        /// <summary>
        /// Clear all vectors from storage
        /// </summary>
        Task ClearAllVectorsAsync();
    }
    
    /// <summary>
    /// Result from a vector similarity search
    /// </summary>
    public class VectorSearchResult
    {
        /// <summary>
        /// ID of the matching vector
        /// </summary>
        public string Id { get; set; }
        
        /// <summary>
        /// Metadata associated with the matching vector
        /// </summary>
        public Dictionary<string, object> Metadata { get; set; }
        
        /// <summary>
        /// Similarity score between query and result (higher is more similar)
        /// </summary>
        public double Score { get; set; }
    }
}
