using Enums;
using Maentl.SQL.Model;

namespace BL.Microsoft365
{
    /// <summary>One appointment as Microsoft describes it. The words are Microsoft's own (lower case).</summary>
    /// <param name="Others">The addresses of everyone else in it, rooms left out.</param>
    public sealed record Appointment(
        string Id, string? Subject, DateTime Start, DateTime End, bool AllDay, bool Cancelled, bool Organizer,
        string Response, string Sensitivity, string ShowAs, IReadOnlyList<string> Others);

    /// <summary>Reads appointments, and nothing else, with one person's access token.</summary>
    public interface ICalendarSource
    {
        /// <summary>All appointments that touch the period, or a MicrosoftUnavailableException: never a part of them.</summary>
        Task<IReadOnlyList<Appointment>> ReadAsync(string accessToken, DateTime from, DateTime to, CancellationToken ct = default);
    }

    /// <summary>Which appointments count as time spent. The rest is never stored.</summary>
    public static class Meetings
    {
        /// <summary>With others: a stretch of its own, before what the screen shows.</summary>
        public const string Meeting = "Meeting";

        /// <summary>Only yourself: a plan. It never replaces measured work.</summary>
        public const string Own = "Appointment";

        public static bool Counts(Appointment a, DateTime now) =>
            a.Sensitivity == "normal" // anything the person marked (private, personal, confidential) is theirs
            && !a.Cancelled && !a.AllDay
            && a.ShowAs is not ("free" or "oof")
            && (a.Organizer || a.Response == "accepted") // invited is not attended
            && a.End > a.Start && a.End - a.Start <= TimeSpan.FromHours(24)
            && a.End <= now; // over: planned time is not spent yet

        public static string Kind(Appointment a) => !a.Organizer || a.Others.Count > 0 ? Meeting : Own;

        public static bool IsOwn(ActivityEvent a) => a.Source == ActivitySource.Calendar && a.App == Own;
    }
}
