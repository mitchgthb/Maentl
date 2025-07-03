using System;
using System.Collections.Generic;

namespace Maentl.AI.Models
{
    /// <summary>
    /// Metadata extracted from a document or email by the AI
    /// </summary>
    public class DocumentMetadata
    {
        /// <summary>
        /// Extracted client name or identifier
        /// </summary>
        public string ClientName { get; set; }
        
        /// <summary>
        /// Extracted project name or identifier
        /// </summary>
        public string ProjectName { get; set; }
        
        /// <summary>
        /// Type of document (invoice, statement, tax form, etc.)
        /// </summary>
        public string DocumentType { get; set; }
        
        /// <summary>
        /// Subject or title of the document
        /// </summary>
        public string Subject { get; set; }
        
        /// <summary>
        /// Date referenced in the document (if any)
        /// </summary>
        public DateTime? DocumentDate { get; set; }
        
        /// <summary>
        /// Tax year referenced in the document (if any)
        /// </summary>
        public int? TaxYear { get; set; }
        
        /// <summary>
        /// Relevant keywords extracted from the document
        /// </summary>
        public List<string> Keywords { get; set; }
        
        /// <summary>
        /// Confidence score of the extraction (0-1)
        /// </summary>
        public double Confidence { get; set; }
        
        /// <summary>
        /// Summary of the document's content
        /// </summary>
        public string Summary { get; set; }
        
        /// <summary>
        /// Additional structured data extracted from the document
        /// </summary>
        public Dictionary<string, string> AdditionalData { get; set; }
    }
}
