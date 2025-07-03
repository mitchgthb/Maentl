namespace Maentl.AI.Models
{
    /// <summary>
    /// Represents the result of an email routing decision
    /// </summary>
    public class EmailRoutingResult
    {
        /// <summary>
        /// ID of the identified client
        /// </summary>
        public int? ClientId { get; set; }
        
        /// <summary>
        /// Name of the identified client
        /// </summary>
        public string ClientName { get; set; }
        
        /// <summary>
        /// ID of the identified project
        /// </summary>
        public int? ProjectId { get; set; }
        
        /// <summary>
        /// Name of the identified project
        /// </summary>
        public string ProjectName { get; set; }
        
        /// <summary>
        /// Target SharePoint path for the email
        /// </summary>
        public string TargetPath { get; set; }
        
        /// <summary>
        /// Confidence score of the routing decision (0-1)
        /// </summary>
        public double ConfidenceScore { get; set; }
        
        /// <summary>
        /// Whether a new folder was created as part of this routing
        /// </summary>
        public bool FolderCreated { get; set; }
        
        /// <summary>
        /// Optional explanation for the routing decision
        /// </summary>
        public string Explanation { get; set; }
    }
}
