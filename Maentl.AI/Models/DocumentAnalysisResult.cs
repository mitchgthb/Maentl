using System.Collections.Generic;

namespace Maentl.AI.Models
{
    /// <summary>
    /// Result of analyzing a document or email for content and metadata
    /// </summary>
    public class DocumentAnalysisResult
    {
        /// <summary>
        /// Potential client matches from the database
        /// </summary>
        public List<EntityMatch> ClientCandidates { get; set; } = new List<EntityMatch>();
        
        /// <summary>
        /// Potential project matches from the database
        /// </summary>
        public List<EntityMatch> ProjectCandidates { get; set; } = new List<EntityMatch>();
        
        /// <summary>
        /// Type of document identified
        /// </summary>
        public string DocumentType { get; set; }
        
        /// <summary>
        /// Overall confidence in the analysis (0-1)
        /// </summary>
        public double Confidence { get; set; }
        
        /// <summary>
        /// Keywords extracted from the document
        /// </summary>
        public List<string> Keywords { get; set; } = new List<string>();
        
        /// <summary>
        /// Vector embedding of the document content for similarity search
        /// </summary>
        public float[] Embeddings { get; set; }
        
        /// <summary>
        /// Raw extracted metadata from the document
        /// </summary>
        public DocumentMetadata ExtractedMetadata { get; set; }
    }
}
