using System.Threading.Tasks;

namespace Maentl.AI.Interfaces
{
    /// <summary>
    /// Service for generating text embeddings for semantic search
    /// </summary>
    public interface ITextEmbeddingService
    {
        /// <summary>
        /// Generate embeddings for a text string
        /// </summary>
        /// <param name="text">The text to generate embeddings for</param>
        /// <returns>A vector of float values representing the embedding</returns>
        Task<float[]> GenerateEmbeddingsAsync(string text);
        
        /// <summary>
        /// Generate embeddings for multiple text strings in batch
        /// </summary>
        /// <param name="texts">Collection of text strings to generate embeddings for</param>
        /// <returns>A list of embedding vectors, one for each input text</returns>
        Task<List<float[]>> GenerateBatchEmbeddingsAsync(List<string> texts);
    }
}
