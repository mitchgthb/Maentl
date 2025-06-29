using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.AI.Interfaces
{
    public interface IVectorKnowledgeBase
    {
        Task AddDocumentAsync(string id, string content, Dictionary<string, string> metadata);
        Task<List<string>> QueryRelevantChunksAsync(string query, int topK = 5);
    }

}
