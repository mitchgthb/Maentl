using Microsoft.Graph;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Maentl.BL.Helpers
{
    public static class GraphMailFolderHelper
    {
        /// <summary>
        /// Lists all mail folders in the user's mailbox with their IDs and display names
        /// </summary>
        /// <param name="graphClient">The authenticated Microsoft Graph client</param>
        /// <returns>Dictionary with folder display name as key and folder ID as value</returns>
        public static async Task<Dictionary<string, string>> ListAllFoldersAsync(GraphServiceClient graphClient)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            
            try
            {
                // Get top-level folders
                var folders = await graphClient.Me.MailFolders
                    .Request()
                    .Select("id,displayName,childFolderCount")
                    .GetAsync();
                
                foreach (var folder in folders)
                {
                    result.Add(folder.DisplayName, folder.Id);
                    
                    // If folder has children, get them too
                    if (folder.ChildFolderCount > 0)
                    {
                        var childFolders = await graphClient.Me.MailFolders[folder.Id].ChildFolders
                            .Request()
                            .Select("id,displayName")
                            .GetAsync();
                        
                        foreach (var childFolder in childFolders)
                        {
                            // Add child folder with its parent name to avoid name collisions
                            result.Add($"{folder.DisplayName}/{childFolder.DisplayName}", childFolder.Id);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Log error or handle exception
                Console.WriteLine($"Error listing mail folders: {ex.Message}");
            }
            
            return result;
        }
        
        /// <summary>
        /// Finds the ID of a specific folder by its display name
        /// </summary>
        /// <param name="graphClient">The authenticated Microsoft Graph client</param>
        /// <param name="folderName">The display name of the folder to find</param>
        /// <returns>The folder ID if found, null otherwise</returns>
        public static async Task<string> FindFolderIdByNameAsync(GraphServiceClient graphClient, string folderName)
        {
            var folders = await ListAllFoldersAsync(graphClient);
            
            if (folders.TryGetValue(folderName, out string folderId))
            {
                return folderId;
            }
            
            // Try case-insensitive search
            var folder = folders.FirstOrDefault(f => 
                f.Key.Equals(folderName, StringComparison.OrdinalIgnoreCase));
            
            return folder.Value ?? null;
        }
    }
}
