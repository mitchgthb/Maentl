using System.Threading.Tasks;

namespace Maentl.AI.DocumentRouter.Interfaces
{
    /// <summary>
    /// Service for interacting with OpenAI's language models
    /// </summary>
    public interface IOpenAIService
    {
        /// <summary>
        /// Completes a prompt using the configured language model
        /// </summary>
        /// <param name="prompt">The prompt to send to the language model</param>
        /// <returns>The completion response from the language model</returns>
        Task<string> CompletePromptAsync(string prompt);
        
        /// <summary>
        /// Extracts structured information from text content using the language model
        /// </summary>
        /// <param name="systemPrompt">The system prompt defining the extraction task</param>
        /// <param name="textContent">The text content to extract information from</param>
        /// <returns>JSON string containing extracted information</returns>
        Task<string> ExtractInformationAsync(string systemPrompt, string textContent);
    }
}
