using System.Threading.Tasks;
using Maentl.SQL.Model;

namespace Maentl.BL.Interfaces
{
    /// <summary>
    /// Interface for managing SharePoint folders for customers and projects
    /// </summary>
    public interface ISharePointFolderService
    {
        /// <summary>
        /// Gets the folder path for a customer in SharePoint
        /// </summary>
        /// <param name="customer">Customer entity</param>
        /// <returns>SharePoint folder path</returns>
        Task<string> GetCustomerFolderPathAsync(Customer customer);
        
        /// <summary>
        /// Ensures the customer folder exists in SharePoint, creating it if needed
        /// </summary>
        /// <param name="customer">Customer entity</param>
        /// <returns>True if folder exists or was created successfully</returns>
        Task<bool> EnsureCustomerFolderExistsAsync(Customer customer);
        
        /// <summary>
        /// Gets the folder path for a project in SharePoint
        /// </summary>
        /// <param name="project">Project entity</param>
        /// <returns>SharePoint folder path</returns>
        Task<string> GetProjectFolderPathAsync(Project project);
        
        /// <summary>
        /// Ensures the project folder exists in SharePoint, creating it if needed
        /// This will also ensure the customer folder exists
        /// </summary>
        /// <param name="project">Project entity</param>
        /// <returns>True if folder exists or was created successfully</returns>
        Task<bool> EnsureProjectFolderExistsAsync(Project project);
    }
}
