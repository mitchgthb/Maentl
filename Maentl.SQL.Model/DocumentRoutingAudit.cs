using System;
using Maentl.SQL.Model.Base;

namespace Maentl.SQL.Model
{
    /// <summary>
    /// Represents an audit record of a document routing action
    /// </summary>
    public class DocumentRoutingAudit : BaseEntity
    {
        /// <summary>
        /// ID of the document that was routed
        /// </summary>
        public int DocumentId { get; set; }
        
        /// <summary>
        /// Reference to the document
        /// </summary>
        public Document Document { get; set; }
        
        /// <summary>
        /// Original path/location of the document
        /// </summary>
        public string OriginalPath { get; set; }
        
        /// <summary>
        /// Target path where document was routed
        /// </summary>
        public string TargetPath { get; set; }
        
        /// <summary>
        /// Confidence score of the routing decision (0-1)
        /// </summary>
        public double ConfidenceScore { get; set; }
        
        /// <summary>
        /// Whether the routing was approved by a user
        /// </summary>
        public bool UserApproved { get; set; }
        
        /// <summary>
        /// ID of the user who approved the routing (if applicable)
        /// </summary>
        public string UserId { get; set; }
        
        /// <summary>
        /// Timestamp when the routing occurred
        /// </summary>
        public DateTime RoutingTimestamp { get; set; }
        
        /// <summary>
        /// ID of the client associated with the document (if identified)
        /// </summary>
        public int? ClientId { get; set; }
        
        /// <summary>
        /// ID of the project associated with the document (if identified)
        /// </summary>
        public int? ProjectId { get; set; }
        
        /// <summary>
        /// Document type identified during analysis
        /// </summary>
        public string DocumentType { get; set; }
        
        /// <summary>
        /// Whether the routing was successful
        /// </summary>
        public bool RoutingSuccessful { get; set; }
        
        /// <summary>
        /// Error message if routing failed
        /// </summary>
        public string ErrorMessage { get; set; }
    }
}
