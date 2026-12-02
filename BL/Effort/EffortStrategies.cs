using DTO;
using Enums;

namespace BL.Effort
{
    // Placeholder heuristics. They are replaced in Phase 2 by the timeline builder,
    // which measures real time from the desktop agent and browser extension.
    // Rule kept from the roadmap: estimates are suggestions, actual time is never inflated.

    /// <summary>An email costs a fixed amount of handling time; reports and partner mail more.</summary>
    public sealed class EmailEffortStrategy : EffortStrategy<EmailActivityDto>
    {
        public const double DefaultMinutes = 30;
        public const double HeavyMinutes = 45;

        public override WorkSource Source => WorkSource.Email;

        protected override double Estimate(EmailActivityDto email) =>
            ContainsAny(email.Subject, "report", "rapport", "aangifte") || ContainsAny(email.Sender, "partner")
                ? HeavyMinutes
                : DefaultMinutes;
    }

    /// <summary>A meeting takes exactly its scheduled length; no multipliers.</summary>
    public sealed class CalendarEffortStrategy : EffortStrategy<CalendarEventDto>
    {
        public override WorkSource Source => WorkSource.Calendar;

        protected override double Estimate(CalendarEventDto meeting) =>
            meeting.EndTime > meeting.StartTime ? (meeting.EndTime - meeting.StartTime).TotalMinutes : 0;
    }

    /// <summary>Document work by document kind, taken from the title.</summary>
    public sealed class DocumentEffortStrategy : EffortStrategy<DocumentDto>
    {
        public const double DefaultMinutes = 30;

        public override WorkSource Source => WorkSource.Document;

        protected override double Estimate(DocumentDto doc)
        {
            if (ContainsAny(doc.Title, "report", "rapport", "proposal", "offerte")) return 60;
            if (ContainsAny(doc.Title, "contract", "overeenkomst")) return 45;
            if (ContainsAny(doc.Title, "invoice", "factuur")) return 20;
            return DefaultMinutes;
        }
    }
}
