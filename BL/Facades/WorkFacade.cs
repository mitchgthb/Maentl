using DTO;
using Enums;
using BL.DTOAdapters;
using BL.Effort;
using BL.Interfaces;
using Maentl.SQL.Model;

namespace BL.Facade
{
    public class WorkFacade
    {
        private readonly IWorkEntryService _workService;
        private readonly IUserService _userService;
        private readonly IEffortService _effortService;

        public WorkFacade(
            IWorkEntryService workService,
            IUserService userService,
            IEffortService effortService)
        {
            _workService = workService;
            _userService = userService;
            _effortService = effortService;
        }

        public async Task<WorkEntryDto> ParseAndCreateWorkFromEmailAsync(EmailActivity email)
        {
            var effort = _effortService.EstimateMinutes(EmailActivityMapper.ToDto(email));

            var dto = new WorkEntryDto
            {
                UserEmail = email.UserEmail,
                StartTime = email.SentAt,
                EndTime = email.SentAt.AddMinutes(effort),
                EffortHours = effort / 60.0,
                EffortMethod = _effortService.MethodFor(WorkSource.Email),
                SourceType = WorkSource.Email,
                SourceReference = email.MessageId,
                Notes = email.Subject,
                WorkType = WorkTypeEnum.Billable,
                Status = WorkState.Draft
            };

            return await _workService.CreateAsync(dto);
        }
    }
}
