using Maentl.DTO;
using Maentl.BL.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Maentl.BL.Processors;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using Microsoft.Extensions.Logging;

namespace Maentl.WebApi.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class EmailActivityController : ControllerBase
    {
        private readonly IEmailActivityService _emailActivityService;
        private readonly IActivityProcessor<EmailActivityDto> _processor;
        private readonly ILogger<EmailActivityController> _logger;

        public EmailActivityController(
            IEmailActivityService emailActivityService,
            IActivityProcessor<EmailActivityDto> processor,
            ILogger<EmailActivityController> logger)
        {
            _emailActivityService = emailActivityService;
            _processor = processor;
            _logger = logger;
        }

        [HttpGet("user/{userEmail}")]
        public async Task<IActionResult> GetForUser(string userEmail)
        {
            var emails = await _emailActivityService.GetForUserAsync(userEmail);
            return Ok(emails);
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(Guid id)
        {
            var activity = await _emailActivityService.GetByIdAsync(id);
            return activity == null ? NotFound() : Ok(activity);
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] EmailActivityDto dto)
        {
            var success = await _emailActivityService.SaveAsync(dto);
            return success ? Ok() : BadRequest("Failed to save email activity.");
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var success = await _emailActivityService.DeleteAsync(id);
            return success ? Ok() : NotFound();
        }

        [Authorize]
        [HttpPost("process")]
        public async Task<IActionResult> ProcessEmail([FromBody] EmailActivityDto email)
        {
            await _processor.ProcessAsync(email);
            return Ok("Processed.");
        }

        [Authorize]
        [HttpPost("fetch")]
        public async Task<IActionResult> FetchEmailsForUser()
        {
            try
            {
                // Debug logging
                Console.WriteLine(">>> FetchEmailsForUser started");
                
                var userEmail = User.FindFirst(ClaimTypes.Upn)?.Value
                             ?? User.FindFirst("preferred_username")?.Value;

                Console.WriteLine($">>> UserEmail: {userEmail ?? "NULL"}");

                if (string.IsNullOrEmpty(userEmail))
                    return BadRequest("Cannot determine logged-in user.");

                Console.WriteLine($">>> Fetching emails from Graph API for {userEmail}");
                var emails = await _emailActivityService.FetchSentEmailsFromGraph(User);
                Console.WriteLine($">>> Fetched {emails.Count} emails from Graph API");
                
                var results = new List<object>();

                if (emails.Count == 0)
                {
                    Console.WriteLine(">>> No emails fetched from Graph API");
                    return Ok(new { TotalEmails = 0, ProcessedItems = results });
                }

                // Check if processor is null
                if (_processor == null)
                {
                    Console.WriteLine(">>> ERROR: _processor is NULL! Check your DI setup.");
                    return BadRequest("Email processor is not configured correctly.");
                }

                // Process each email
                foreach (var email in emails)
                {
                    Console.WriteLine($">>> Processing email: {email.Subject}, MessageId: {email.MessageId}");
                    
                    try
                    {
                        // First save the email activity
                        Console.WriteLine(">>> Saving email activity");
                        var saveResult = await _emailActivityService.SaveAsync(email);
                        Console.WriteLine($">>> Save result: {saveResult} - {(saveResult ? "New email saved" : "Email already exists")}. Will process anyway.");
                        
                        // Always process the email, regardless of whether it was newly saved or already exists
                        try
                        {
                            // Process the email to create work entry with AI enrichment
                            Console.WriteLine($">>> Starting processor for email {email.MessageId}");
                            await _processor.ProcessAsync(email);
                            Console.WriteLine($">>> Processing completed for email {email.MessageId}");
                            
                            results.Add(new {
                                Email = email.Subject,
                                Status = saveResult ? "New + Processed" : "Existing + Processed",
                                MessageId = email.MessageId
                            });
                        }
                        catch (Exception ex)
                        {
                            // Log the error but continue with other emails
                            Console.WriteLine($">>> ERROR processing email: {ex.Message}");
                            Console.WriteLine($">>> Stack trace: {ex.StackTrace}");
                            
                            if (ex.InnerException != null)
                            {
                                Console.WriteLine($">>> Inner exception: {ex.InnerException.Message}");
                                Console.WriteLine($">>> Inner stack trace: {ex.InnerException.StackTrace}");
                            }
                            
                            results.Add(new {
                                Email = email.Subject,
                                Status = "Error",
                                Error = ex.Message,
                                MessageId = email.MessageId
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error saving email activity for MessageId {MessageId}, Subject {Subject}: {ErrorMessage}", 
                            email.MessageId, email.Subject, ex.Message);
                            
                        // Log inner exception details for more insight
                        if (ex.InnerException != null)
                        {
                            _logger.LogError("Inner exception: {Type}: {Message}", 
                                ex.InnerException.GetType().Name, ex.InnerException.Message);
                        }
                        
                        results.Add(new {
                            Email = email.Subject,
                            Status = "Save Error",
                            Error = ex.Message,
                            MessageId = email.MessageId,
                            ErrorDetail = ex.InnerException?.Message ?? "None"
                        });
                    }
                }

            return Ok(new { 
                TotalEmails = emails.Count,
                ProcessedItems = results
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "FATAL ERROR in FetchEmailsForUser: {ErrorMessage}", ex.Message);
            
            if (ex.InnerException != null)
            {
                _logger.LogError("Inner exception: {Type}: {Message}", 
                    ex.InnerException.GetType().Name, ex.InnerException.Message);
            }
            
            return StatusCode(500, new { 
                Error = "An error occurred while fetching emails", 
                Message = ex.Message,
                Detail = ex.InnerException?.Message ?? "No additional details"
            });
        }
    }

    }
}
