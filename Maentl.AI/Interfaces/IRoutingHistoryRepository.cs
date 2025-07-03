using System.Collections.Generic;
using System.Threading.Tasks;
using Maentl.AI.Models;
using Maentl.SQL.Model;

namespace Maentl.AI.Interfaces
{
    /// <summary>
    /// Repository for storing and retrieving document routing history
    /// </summary>
    public interface IRoutingHistoryRepository
    {
        /// <summary>
        /// Record a new routing decision
        /// </summary>
        /// <param name="record">The routing record to store</param>
        Task SaveRoutingRecordAsync(RoutingRecord record);
        
        /// <summary>
        /// Get routing records for specified clients or projects
        /// </summary>
        /// <param name="clientIds">List of client IDs to filter by</param>
        /// <param name="projectIds">List of project IDs to filter by</param>
        /// <param name="documentType">Optional document type to filter by</param>
        /// <returns>List of routing records matching the criteria</returns>
        Task<List<RoutingRecord>> GetRecentRoutingsAsync(
            List<int> clientIds,
            List<int> projectIds,
            string documentType = null);



        /// <summary>
        /// Save an audit record for a document routing action
        /// </summary>
        /// <param name="audit">The audit record to save</param>
        Task SaveRoutingAuditAsync(DocumentRoutingAudit audit);

        /// <summary>
        /// Get pending routing decisions that need review (low confidence)
        /// </summary>
        /// <param name="confidenceThreshold">Maximum confidence score to consider as needing review</param>
        /// <returns>List of routing audits pending review</returns>
        Task<List<DocumentRoutingAudit>> GetPendingRoutingDecisionsAsync(double confidenceThreshold = 0.8);

        /// <summary>
        /// Get routing audit records for a specific document
        /// </summary>
        /// <param name="documentId">Document ID</param>
        /// <returns>List of routing audit records for the document</returns>
        Task<List<DocumentRoutingAudit>> GetRoutingHistoryForDocumentAsync(int documentId);
    }
}
