using Maentl.AI.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Maentl.AI.Clients
{
    public class QdrantVectorStore : IVectorKnowledgeBase
    {
        private readonly HttpClient _httpClient;

        public QdrantVectorStore(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public Task AddDocumentAsync(string id, string content, Dictionary<string, string> metadata)
        {
            throw new NotImplementedException();
        }

        // Fix for CS1998, CS0161, CS8635, CS1002  
        public async Task<List<string>> QueryRelevantChunksAsync(string query, int topK = 5)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                throw new ArgumentException("Query cannot be null or empty.", nameof(query));
            }

            var requestPayload = new
            {
                query,
                topK
            };

            var response = await _httpClient.PostAsync(
                "https://your-qdrant-endpoint/query",
                new StringContent(JsonSerializer.Serialize(requestPayload), System.Text.Encoding.UTF8, "application/json")
            );

            response.EnsureSuccessStatusCode();

            var responseContent = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<List<string>>(responseContent);

            return result ?? new List<string>();
        }
    }

}
