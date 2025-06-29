using Maentl.DTO;
using Maentl.SQL.Model;

namespace Maentl.BL.Interfaces
{
    public interface IEmailService
    {
        Task<IEnumerable<EmailDto>> GetAllAsync();
        Task<EmailDto> GetByIdAsync(Guid id);
        Task<bool> SaveAsync(EmailDto emailDto);
        Task<bool> DeleteAsync(Guid id);
        Task<IEnumerable<EmailDto>> GetByWorkEntryIdAsync(int workEntryId);
    }
}
