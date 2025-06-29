using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Maentl.DTO;
using Maentl.Enums;
using Maentl.SQL.Model;

namespace Maentl.BL.Interfaces
{
    public interface IWorkEntryService
    {
        Task<IEnumerable<WorkEntryDto>> GetAllByUserAsync(string userEmail);
        Task<WorkEntryDto> GetByIdAsync(int id);
        Task<WorkEntryDto> CreateAsync(WorkEntryDto dto);
        Task<WorkEntry> CreateOrUpdateWorkEntryAsync(
            string userEmail,
            WorkSource sourceType,
            string sourceReference,
            DateTime startTime,
            DateTime endTime,
            double effortHours,
            WorkTypeEnum workType,
            EffortMethod effortMethod = EffortMethod.Automatic,
            string description = null,
            int? projectId = null);

        Task<bool> SaveAsync(WorkEntryDto dto);
        Task<bool> ApproveAsync(int id, string approverEmail);
        Task<bool> DeleteAsync(int id);
    }
}
