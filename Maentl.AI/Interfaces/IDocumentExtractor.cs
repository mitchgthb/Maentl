using System.IO;
using System.Threading.Tasks;

namespace Maentl.AI.Interfaces
{
    /// <summary>
    /// Service for extracting text content from various document types
    /// </summary>
    public interface IDocumentExtractor
    {
        /// <summary>
        /// Extract text from a document stream
        /// </summary>
        /// <param name="content">Document content stream</param>
        /// <param name="fileName">Original filename with extension</param>
        /// <returns>Extracted text content</returns>
        Task<string> ExtractTextAsync(Stream content, string fileName);
        
        /// <summary>
        /// Determine if a file type is supported for text extraction
        /// </summary>
        /// <param name="fileName">Filename with extension</param>
        /// <returns>True if the file type is supported</returns>
        bool IsFileTypeSupported(string fileName);
    }
}
