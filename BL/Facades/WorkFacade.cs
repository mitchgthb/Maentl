using DTO;
using Enums;
using BL.Interfaces;
using BL.Services;
using BL.Strategy;
using Maentl.SQL.Model;

namespace BL.Facade
{
    public class WorkFacade
    {
        private readonly IWorkEntryService _workService;
        private readonly IUserService _userService;
        private readonly IEffortStrategy _effortStrategy; // Injected dynamically per context (e.g., Email)

        public WorkFacade(
            IWorkEntryService workService,
            IUserService userService,
            IEffortStrategy effortStrategy)
        {
            _workService = workService;
            _userService = userService;
            _effortStrategy = effortStrategy;
        }

        public async Task<WorkEntryDto> ParseAndCreateWorkFromEmailAsync(Email email)
        {
            var effort = _effortStrategy.CalculateEffortMinutes(email);

            var dto = new WorkEntryDto
            {
                UserEmail = email.Sender,
                StartTime = email.SentTime,
                EndTime = email.SentTime.AddMinutes(effort),
                EffortHours = effort / 60.0,
                SourceType = WorkSource.Email,
                SourceReference = email.ItemId,
                Notes = email.Subject,
                WorkType = WorkTypeEnum.Billable,
                Status = WorkState.Draft
            };

            return await _workService.CreateAsync(dto);
        }
    }
}
