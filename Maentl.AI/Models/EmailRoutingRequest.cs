using System.Collections.Generic;

namespace Maentl.AI.Models
{
    /// <summary>
    /// Represents a request to route an email to the appropriate SharePoint location
    /// </summary>
    public class EmailRoutingRequest
    {
        /// <summary>
        /// The email subject
        /// </summary>
        public string Subject { get; set; }
        
        /// <summary>
        /// The email body
        /// </summary>
        public string Body { get; set; }
        
        /// <summary>
        /// The sender's email address
        /// </summary>
        public string From { get; set; }
        
        /// <summary>
        /// List of recipient email addresses
        /// </summary>
        public List<string> To { get; set; }
        
        /// <summary>
        /// Email sent date
        /// </summary>
        public string SentDate { get; set; }
        
        /// <summary>
        /// True if this is an outgoing email, false if incoming
        /// </summary>
        public bool IsOutgoing { get; set; }
        
        /// <summary>
        /// Optional list of attachment filenames
        /// </summary>
        public List<string> AttachmentNames { get; set; }
    }
}
