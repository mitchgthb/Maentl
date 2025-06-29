using Maentl.DTO;
using Maentl.SQL.Model;

namespace Maentl.AI.Interfaces
{
    public interface IEmailWorkEntryEnricher
    {
        Task<WorkEntryDto> EnrichAsync(EmailActivity email);
    }
}
