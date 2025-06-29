namespace Maentl.AI.Interfaces
{
    public interface IOpenAIClient
    {
        Task<string> GetCompletionAsync(string prompt);
    }
}
