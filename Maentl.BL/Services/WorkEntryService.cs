using Maentl.BL.DTOAdapters;
using Maentl.BL.Interfaces;
using Maentl.BL.Observers;
using Maentl.DTO;
using Maentl.Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.WorkEntries;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.BL.Services
{
    public class WorkEntryService : IWorkEntryService
    {
        private readonly IWorkEntryRepository _repository;
        private readonly WorkObserverHubBridge _observer;
        private readonly MaentlDbContext _context;


        public WorkEntryService(IWorkEntryRepository repository, WorkObserverHubBridge observer, MaentlDbContext context)
        {
            _repository = repository;
            _observer = observer;
            _context = context;
        }

        public async Task<IEnumerable<WorkEntryDto>> GetAllByUserAsync(string userEmail)
        {
            var entries = await _repository.GetByUserAsync(userEmail);
            return entries.Select(WorkEntryMapper.ToDto);
        }

        public async Task<WorkEntryDto> GetByIdAsync(int id)
        {
            var entity = await _repository.GetByIdAsync(id);
            return entity == null ? null : WorkEntryMapper.ToDto(entity);
        }

        public async Task<WorkEntryDto> CreateAsync(WorkEntryDto dto)
        {
            var entity = WorkEntryMapper.ToEntity(dto);
            entity.CreatedAt = DateTime.UtcNow;

            await _repository.AddAsync(entity);
            await _observer.NotifyCreatedAsync(entity.Id);

            return WorkEntryMapper.ToDto(entity);
        }

        public async Task<WorkEntry> CreateOrUpdateWorkEntryAsync(
            string userEmail,
            WorkSource sourceType,
            string sourceReference,
            DateTime startTime,
            DateTime endTime,
            double effortHours,
            WorkTypeEnum workType,
            EffortMethod effortMethod = EffortMethod.Automatic,
            string description = null,
            int? projectId = null)
        {
            // Rule: identify unique work by user + source + reference
            var existing = await _context.WorkEntries
                .FirstOrDefaultAsync(w =>
                    w.UserEmail == userEmail &&
                    w.SourceType == sourceType &&
                    w.SourceReference == sourceReference);

            if (existing != null)
            {
                // Update existing entry
                existing.EffortHours = effortHours;
                existing.WorkType = workType;
                existing.Description = description;
                existing.EndTime = endTime;
                existing.StartTime = startTime;
                existing.ProjectId = projectId;
                existing.EffortMethod = effortMethod;

                // Audit
                existing.ModifiedAt = DateTime.UtcNow;
                existing.ModifiedBy = userEmail;

                await _context.SaveChangesAsync();
                return existing;
            }

            // Create new entry
            var entry = new WorkEntry
            {
                UserEmail = userEmail,
                SourceType = sourceType,
                SourceReference = sourceReference,
                StartTime = startTime,
                EndTime = endTime,
                EffortHours = effortHours,
                EffortMethod = effortMethod,
                WorkType = workType,
                Description = description,
                ProjectId = projectId,
                Status = WorkState.Draft,
                IsBillable = true,
                IsApproved = false,

                // Audit
                CreatedAt = DateTime.UtcNow,
                CreatedBy = userEmail,
                ModifiedAt = DateTime.UtcNow,
                ModifiedBy = userEmail
            };

            _context.WorkEntries.Add(entry);
            await _context.SaveChangesAsync();

            return entry;
        }


        public async Task<bool> SaveAsync(WorkEntryDto dto)
        {
            var entity = await _repository.GetByIdAsync(dto.Id);
            if (entity == null) return false;

            WorkEntryMapper.UpdateEntity(dto, entity);

            // Set audit fields
            var userEmail = dto.UserEmail ?? "system";
            entity.ModifiedAt = DateTime.UtcNow;
            entity.ModifiedBy = userEmail;
            if (entity.CreatedAt == default)
            {
                entity.CreatedAt = DateTime.UtcNow;
                entity.CreatedBy = userEmail;
            }

            await _repository.UpdateAsync(entity);
            return true;
        }

        public async Task<bool> ApproveAsync(int id, string approverEmail)
        {
            var entity = await _repository.GetByIdAsync(id);
            if (entity == null) return false;

            entity.IsApproved = true;
            entity.ApprovedBy = approverEmail;
            entity.ApprovedAt = DateTime.UtcNow;

            await _repository.UpdateAsync(entity);
            await _observer.NotifyApprovedAsync(id);

            return true;
        }


        public async Task<bool> DeleteAsync(int id)
        {
            var entity = await _repository.GetByIdAsync(id);
            if (entity == null) return false;

            await _repository.DeleteAsync(entity);
            await _observer.NotifyDeletedAsync(id);

            return true;
        }

    }
}
