using Maentl.AI.Interfaces;

namespace Maentl.AI.Clients
{
    public class OpenAIClientWrapper : IOpenAIClient
    {
        public async Task<string> GetCompletionAsync(string prompt)
        {
            // TODO: Implement actual call to OpenAI or Azure OpenAI
            throw new NotImplementedException();
        }
    }
}
