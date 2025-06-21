using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DTO;

namespace BL.Interfaces
{
    public interface IWorkEntryService
    {
        Task<IEnumerable<WorkEntryDto>> GetAllByUserAsync(string userEmail);
        Task<IEnumerable<WorkEntryDto>> GetFilteredAsync(string userEmail, int? projectId, Enums.WorkTypeEnum? workType, Enums.WorkState? status);
        Task<WorkEntryDto> GetByIdAsync(int id);
        Task<WorkEntryDto> CreateAsync(WorkEntryDto dto);
        Task<bool> SaveAsync(WorkEntryDto dto);
        Task<bool> ApproveAsync(int id, string approverEmail);
        Task<bool> DeleteAsync(int id);
    }
}
