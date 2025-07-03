using System;
using System.Collections.Generic;

namespace Maentl.AI.Models
{
    /// <summary>
    /// Represents information about a SharePoint folder
    /// </summary>
    public class FolderInfo
    {
        /// <summary>
        /// Name of the folder
        /// </summary>
        public string Name { get; set; }
        
        /// <summary>
        /// Full path to the folder
        /// </summary>
        public string Path { get; set; }
        
        /// <summary>
        /// Date the folder was created
        /// </summary>
        public DateTime Created { get; set; }
        
        /// <summary>
        /// Date the folder was last modified
        /// </summary>
        public DateTime LastModified { get; set; }
        
        /// <summary>
        /// Number of items in the folder
        /// </summary>
        public int ItemCount { get; set; }
        
        /// <summary>
        /// SharePoint item ID
        /// </summary>
        public string ItemId { get; set; }
        
        /// <summary>
        /// Web URL to access the folder
        /// </summary>
        public string WebUrl { get; set; }
    }
    
    /// <summary>
    /// Extended metadata about a folder for semantic indexing
    /// </summary>
    public class FolderMetadata
    {
        /// <summary>
        /// Basic folder information
        /// </summary>
        public FolderInfo FolderInfo { get; set; }
        
        /// <summary>
        /// List of parent folder names/segments
        /// </summary>
        public List<string> PathSegments { get; set; }
        
        /// <summary>
        /// Keywords associated with the folder path
        /// </summary>
        public List<string> Keywords { get; set; }
        
        /// <summary>
        /// Client ID associated with this folder if any
        /// </summary>
        public int? ClientId { get; set; }
        
        /// <summary>
        /// Project ID associated with this folder if any
        /// </summary>
        public int? ProjectId { get; set; }
    }
}
