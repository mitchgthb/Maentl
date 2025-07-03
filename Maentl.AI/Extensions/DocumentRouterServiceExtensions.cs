using System;
using Maentl.AI.Interfaces;
using Maentl.AI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Maentl.AI.Extensions
{
    /// <summary>
    /// Extension methods for registering DocumentRouter services with dependency injection
    /// </summary>
    public static class DocumentRouterServiceExtensions
    {
        /// <summary>
        /// Add DocumentRouter services to the service collection
        /// </summary>
        public static IServiceCollection AddDocumentRouter(this IServiceCollection services, Action<DocumentRouterOptions> configureOptions)
        {
            // Configure options
            var options = new DocumentRouterOptions();
            configureOptions(options);
            
            // Validate required options
            if (string.IsNullOrEmpty(options.OpenAIApiKey))
            {
                throw new ArgumentException("OpenAIApiKey is required for DocumentRouter");
            }
            
            if (string.IsNullOrEmpty(options.PostgreSqlConnectionString) && !options.UseInMemoryVectorStore)
            {
                throw new ArgumentException("PostgreSqlConnectionString is required unless UseInMemoryVectorStore is true");
            }
            
            // Register services
            services.AddSingleton<IOpenAIService>(sp => 
                new OpenAIService(
                    options.OpenAIApiKey, 
                    sp.GetRequiredService<ILogger<OpenAIService>>()
                )
            );
            
            services.AddSingleton<ITextEmbeddingService>(sp => 
                new OpenAIEmbeddingService(
                    options.OpenAIApiKey, 
                    sp.GetRequiredService<ILogger<OpenAIEmbeddingService>>()
                )
            );
            
            // Register vector store (either PostgreSQL or in-memory)
            if (options.UseInMemoryVectorStore)
            {
                services.AddSingleton<IVectorStore, InMemoryVectorStore>();
            }
            else
            {
                services.AddSingleton<IVectorStore>(sp => 
                    new PostgreSqlVectorStore(
                        options.PostgreSqlConnectionString, 
                        sp.GetRequiredService<ILogger<PostgreSqlVectorStore>>()
                    )
                );
            }
            
            // Register SharePoint client if provided
            if (options.SharePointClientFactory != null)
            {
                services.AddSingleton(sp => options.SharePointClientFactory(sp));
            }
            else if (options.MockSharePointClient)
            {
                services.AddSingleton<ISharePointClient, MockSharePointClient>();
            }
            
            // Register routing history repository if provided
            if (options.RoutingHistoryRepositoryFactory != null)
            {
                services.AddSingleton(sp => options.RoutingHistoryRepositoryFactory(sp));
            }
            
            // Register core services
            services.AddSingleton<SharePointStructureIndex>();
            services.AddSingleton<RoutingDecisionEngine>();
            services.AddSingleton<DocumentFilingService>();
            services.AddSingleton<DocumentRouter>();
            
            return services;
        }
    }
    
    /// <summary>
    /// Options for configuring the DocumentRouter
    /// </summary>
    public class DocumentRouterOptions
    {
        /// <summary>
        /// OpenAI API Key
        /// </summary>
        public string OpenAIApiKey { get; set; }
        
        /// <summary>
        /// PostgreSQL connection string for vector storage
        /// </summary>
        public string PostgreSqlConnectionString { get; set; }
        
        /// <summary>
        /// Use in-memory vector store instead of PostgreSQL
        /// </summary>
        public bool UseInMemoryVectorStore { get; set; }
        
        /// <summary>
        /// Factory for creating a SharePoint client implementation
        /// </summary>
        public Func<IServiceProvider, ISharePointClient> SharePointClientFactory { get; set; }
        
        /// <summary>
        /// Use a mock SharePoint client for testing
        /// </summary>
        public bool MockSharePointClient { get; set; }
        
        /// <summary>
        /// Factory for creating a routing history repository implementation
        /// </summary>
        public Func<IServiceProvider, IRoutingHistoryRepository> RoutingHistoryRepositoryFactory { get; set; }
    }
}
