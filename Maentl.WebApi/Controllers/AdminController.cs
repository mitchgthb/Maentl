using Maentl.BL.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;

namespace Maentl.WebApi.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class AdminController : ControllerBase
    {
        private readonly ISharePointSyncService _sharePointSyncService;

        public AdminController(ISharePointSyncService sharePointSyncService)
        {
            _sharePointSyncService = sharePointSyncService;
        }

        /// <summary>
        /// Synchronizes all customer and project folders with SharePoint
        /// </summary>
        /// <param name="createMissing">If true, creates missing folders. If false, just reports them.</param>
        /// <returns>Results of the synchronization operation</returns>
        [HttpPost("sync-folders")]
        public async Task<IActionResult> SyncFolders([FromQuery] bool createMissing = true)
        {
            var customerResult = await _sharePointSyncService.SyncCustomerFoldersAsync(createMissing);
            var projectResult = await _sharePointSyncService.SyncProjectFoldersAsync(createMissing);
            
            return Ok(new { CustomerSync = customerResult, ProjectSync = projectResult });
        }
        
        /// <summary>
        /// Synchronizes folders for a specific customer
        /// </summary>
        /// <param name="customerId">ID of the customer</param>
        /// <returns>Result of the operation</returns>
        [HttpPost("sync-customer-folder/{customerId}")]
        public async Task<IActionResult> SyncCustomerFolder(int customerId)
        {
            var result = await _sharePointSyncService.ValidateAndFixCustomerFolderAsync(customerId);
            return Ok(new { Success = result });
        }
        
        /// <summary>
        /// Synchronizes folders for a specific project
        /// </summary>
        /// <param name="projectId">ID of the project</param>
        /// <returns>Result of the operation</returns>
        [HttpPost("sync-project-folder/{projectId}")]
        public async Task<IActionResult> SyncProjectFolder(int projectId)
        {
            var result = await _sharePointSyncService.ValidateAndFixProjectFolderAsync(projectId);
            return Ok(new { Success = result });
        }
    }
}
