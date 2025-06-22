using BL.Interfaces;
using Enums;
using Maentl.SQL.Model;

namespace BL.Services
{
    // Implementation of IWorkTypeClassifier for the new Email model
    public class WorkTypeClassifierService : IWorkTypeClassifier
    {
        public WorkTypeEnum Classify(Email email)
        {
            // Simple heuristic: classify based on subject keywords
            if (email.Subject != null)
            {
                var subject = email.Subject.ToLower();
                if (subject.Contains("meeting") || subject.Contains("sync"))
                    return WorkTypeEnum.Meeting;
                if (subject.Contains("report") || subject.Contains("summary"))
                    return WorkTypeEnum.Reporting;
                if (subject.Contains("invoice") || subject.Contains("bill"))
                    return WorkTypeEnum.Billing;
                if (subject.Contains("review") || subject.Contains("feedback"))
                    return WorkTypeEnum.Review;
            }
            return WorkTypeEnum.General;
        }
    }
}
