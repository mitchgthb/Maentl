using System.Threading.Tasks;

namespace Maentl.BL.Interfaces
{
    /// <summary>
    /// Service for synchronizing customer and project folders with SharePoint
    /// </summary>
    public interface ISharePointSyncService
    {
        /// <summary>
        /// Synchronize all customer folders with SharePoint
        /// </summary>
        /// <param name="createMissing">If true, create missing folders. If false, just report them.</param>
        /// <returns>Result of the synchronization operation</returns>
        Task<Services.SyncResult> SyncCustomerFoldersAsync(bool createMissing = true);
        
        /// <summary>
        /// Synchronize all project folders with SharePoint
        /// </summary>
        /// <param name="createMissing">If true, create missing folders. If false, just report them.</param>
        /// <returns>Result of the synchronization operation</returns>
        Task<Services.SyncResult> SyncProjectFoldersAsync(bool createMissing = true);
        
        /// <summary>
        /// Validate and fix a specific customer's folder
        /// </summary>
        /// <param name="customerId">ID of the customer</param>
        /// <returns>True if successful, false otherwise</returns>
        Task<bool> ValidateAndFixCustomerFolderAsync(int customerId);
        
        /// <summary>
        /// Validate and fix a specific project's folder
        /// </summary>
        /// <param name="projectId">ID of the project</param>
        /// <returns>True if successful, false otherwise</returns>
        Task<bool> ValidateAndFixProjectFolderAsync(int projectId);
    }
}
