using System;
using System.Collections.Generic;

namespace Maentl.AI.Models
{
    /// <summary>
    /// Represents a folder match from a semantic search
    /// </summary>
    public class FolderMatch
    {
        /// <summary>
        /// Full path to the folder
        /// </summary>
        public string Path { get; set; }
        
        /// <summary>
        /// Metadata about the folder
        /// </summary>
        public FolderMetadata Metadata { get; set; }
        
        /// <summary>
        /// Similarity score between query and folder (0-1)
        /// </summary>
        public double Score { get; set; }
    }
    
    /// <summary>
    /// Result of a decision about where to route a document
    /// </summary>
    public class RoutingDecision
    {
        /// <summary>
        /// Primary target folder for the document
        /// </summary>
        public FolderMatch TargetFolder { get; set; }
        
        /// <summary>
        /// Alternative folder suggestions if available
        /// </summary>
        public List<FolderMatch> AlternativeFolders { get; set; } = new List<FolderMatch>();
        
        /// <summary>
        /// Confidence in the routing decision (0-1)
        /// </summary>
        public double Confidence { get; set; }
        
        /// <summary>
        /// Whether user confirmation is required before filing
        /// </summary>
        public bool RequiresUserConfirmation { get; set; }
        
        /// <summary>
        /// Reason for routing to unclassified if applicable
        /// </summary>
        public string UnclassifiedReason { get; set; }
    }
    
    /// <summary>
    /// Result of a file upload to SharePoint
    /// </summary>
    public class SharePointUploadResult
    {
        /// <summary>
        /// Whether the upload was successful
        /// </summary>
        public bool Success { get; set; }
        
        /// <summary>
        /// URL to the uploaded file
        /// </summary>
        public string FileUrl { get; set; }
        
        /// <summary>
        /// SharePoint item ID of the uploaded file
        /// </summary>
        public string ItemId { get; set; }
        
        /// <summary>
        /// Error message if upload failed
        /// </summary>
        public string ErrorMessage { get; set; }
    }
    
    /// <summary>
    /// Result of filing a document
    /// </summary>
    public class FilingResult
    {
        /// <summary>
        /// Whether the filing was successful
        /// </summary>
        public bool Success { get; set; }
        
        /// <summary>
        /// URL to the filed document
        /// </summary>
        public string FileUrl { get; set; }
        
        /// <summary>
        /// Error message if filing failed
        /// </summary>
        public string ErrorMessage { get; set; }
    }
    
    /// <summary>
    /// Record of a routing decision for learning
    /// </summary>
    public class RoutingRecord
    {
        /// <summary>
        /// ID of the routing record
        /// </summary>
        public int Id { get; set; }
        
        /// <summary>
        /// Name of the filed document
        /// </summary>
        public string FileName { get; set; }
        
        /// <summary>
        /// Path where document was filed
        /// </summary>
        public string DestinationPath { get; set; }
        
        /// <summary>
        /// Associated client ID if any
        /// </summary>
        public int? ClientId { get; set; }
        
        /// <summary>
        /// Associated project ID if any
        /// </summary>
        public int? ProjectId { get; set; }
        
        /// <summary>
        /// Type of document that was filed
        /// </summary>
        public string DocumentType { get; set; }
        
        /// <summary>
        /// Confidence in the routing decision
        /// </summary>
        public double Confidence { get; set; }
        
        /// <summary>
        /// When the routing occurred
        /// </summary>
        public DateTime Timestamp { get; set; }
        
        /// <summary>
        /// Whether the user overrode the suggestion
        /// </summary>
        public bool WasUserOverridden { get; set; }
    }
}
