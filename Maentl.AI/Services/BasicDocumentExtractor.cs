using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Microsoft.Extensions.Logging;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Basic implementation of document text extraction
    /// Handles common file types like TXT, HTML, XML, CSV
    /// Note: For PDF, DOCX, XLSX, etc. you would need additional libraries
    /// </summary>
    public class BasicDocumentExtractor : IDocumentExtractor
    {
        private readonly ILogger<BasicDocumentExtractor> _logger;
        
        public BasicDocumentExtractor(ILogger<BasicDocumentExtractor> logger)
        {
            _logger = logger;
        }
        
        /// <inheritdoc/>
        public async Task<string> ExtractTextAsync(Stream content, string fileName)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }
            
            if (string.IsNullOrEmpty(fileName))
            {
                throw new ArgumentNullException(nameof(fileName));
            }
            
            if (!IsFileTypeSupported(fileName))
            {
                _logger.LogWarning("File type not supported for text extraction: {FileName}", fileName);
                return string.Empty;
            }
            
            try
            {
                // Reset stream position to beginning
                if (content.CanSeek)
                {
                    content.Position = 0;
                }
                
                // For basic text files, simply read as text
                using (var reader = new StreamReader(content, Encoding.UTF8, true, 1024, true))
                {
                    return await reader.ReadToEndAsync();
                }
                
                // Note: For advanced document types (PDF, DOCX, etc.)
                // you would add specialized extraction logic or use libraries
                // such as iTextSharp for PDF, DocumentFormat.OpenXml for Office files
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error extracting text from file {FileName}", fileName);
                return string.Empty;
            }
        }
        
        /// <inheritdoc/>
        public bool IsFileTypeSupported(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }
            
            // Get file extension (convert to lowercase for case-insensitive comparison)
            string extension = Path.GetExtension(fileName).ToLowerInvariant();
            
            // Currently only supporting basic text file types
            // Add more as you implement support for them
            return extension switch
            {
                ".txt" => true,
                ".html" => true,
                ".htm" => true,
                ".xml" => true,
                ".csv" => true,
                ".json" => true,
                // Note: For PDF, DOCX, XLSX, etc. you would return true
                // after implementing the necessary extraction logic
                _ => false
            };
        }
    }
}
