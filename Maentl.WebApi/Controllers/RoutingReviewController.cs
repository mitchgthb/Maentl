// Create this file as RoutingReviewController.cs in your Controllers folder

using System.Collections.Generic;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Services;
using Maentl.SQL.Model;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Maentl.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class RoutingReviewController : ControllerBase
    {
        private readonly DocumentRouter _documentRouter;
        private readonly IRoutingHistoryRepository _routingHistory;
        private readonly ILogger<RoutingReviewController> _logger;

        public RoutingReviewController(
            DocumentRouter documentRouter,
            IRoutingHistoryRepository routingHistory,
            ILogger<RoutingReviewController> logger)
        {
            _documentRouter = documentRouter;
            _routingHistory = routingHistory;
            _logger = logger;
        }

        [HttpGet("pending")]
        public async Task<ActionResult<List<DocumentRoutingAudit>>> GetPendingDecisionsAsync(
            [FromQuery] double confidenceThreshold = 0.8)
        {
            var pendingDecisions = await _routingHistory.GetPendingRoutingDecisionsAsync(confidenceThreshold);
            return Ok(pendingDecisions);
        }

        [HttpPost("{routingId}/approve")]
        public async Task<ActionResult> ApproveRoutingAsync(int routingId)
        {
            // Retrieve the routing record
            var routingRecords = await _routingHistory.GetRoutingHistoryForDocumentAsync(routingId);
            var routingRecord = routingRecords.Find(r => r.Id == routingId);

            if (routingRecord == null)
            {
                return NotFound($"Routing decision with ID {routingId} not found");
            }

            // Execute the routing decision
            var success = await _documentRouter.FileDocumentAsync(
                routingRecord.DocumentId,
                routingRecord.TargetPath);

            // Update the routing record
            routingRecord.UserApproved = true;
            routingRecord.RoutingSuccessful = success;
            if (!success)
            {
                routingRecord.ErrorMessage = "Failed to route document to target location";
            }

            await _routingHistory.SaveRoutingAuditAsync(routingRecord);

            return Ok(new { success });
        }

        [HttpPost("{routingId}/correct")]
        public async Task<ActionResult> CorrectRoutingAsync(
            int routingId,
            [FromBody] CorrectionRequest request)
        {
            if (request == null || string.IsNullOrEmpty(request.CorrectPath))
            {
                return BadRequest("Correction path is required");
            }

            // Retrieve the routing record
            var routingRecords = await _routingHistory.GetRoutingHistoryForDocumentAsync(routingId);
            var routingRecord = routingRecords.Find(r => r.Id == routingId);

            if (routingRecord == null)
            {
                return NotFound($"Routing decision with ID {routingId} not found");
            }

            // Learn from the correction
            await _documentRouter.LearnFromCorrectionAsync(
                routingId,
                request.CorrectPath,
                request.ClientId,
                request.ProjectId);

            // Execute the corrected routing
            var success = await _documentRouter.FileDocumentAsync(
                routingRecord.DocumentId,
                request.CorrectPath);

            // Update the routing record
            routingRecord.UserApproved = true;
            routingRecord.TargetPath = request.CorrectPath;
            routingRecord.ClientId = request.ClientId;
            routingRecord.ProjectId = request.ProjectId;
            routingRecord.RoutingSuccessful = success;

            await _routingHistory.SaveRoutingAuditAsync(routingRecord);

            return Ok(new { success });
        }
    }

    public class CorrectionRequest
    {
        public string CorrectPath { get; set; }
        public int? ClientId { get; set; }
        public int? ProjectId { get; set; }
    }
}