using Enums;
using Maentl.SQL.Model;

namespace BL.Microsoft365
{
    /// <summary>One sent message as Microsoft describes it.</summary>
    /// <param name="Created">When its draft first existed.</param>
    /// <param name="Message">False for invitations and answers to them: those go out by themselves.</param>
    /// <param name="To">Everyone it went to, copies included.</param>
    public sealed record SentMail(string Id, string? Subject, DateTime Created, DateTime Sent, bool Message, IReadOnlyList<string> To);

    /// <summary>Reads what someone sent, and nothing else of their mail, with their access token.</summary>
    public interface ISentMailSource
    {
        /// <summary>Everything sent in the period, or a MicrosoftUnavailableException: never a part of it.</summary>
        Task<IReadOnlyList<SentMail>> ReadSentAsync(string accessToken, DateTime from, DateTime to, CancellationToken ct = default);
    }

    /// <summary>From when until when a message can have been worked on, and what counts as working on mail.</summary>
    public static class Mails
    {
        public const string App = "Sent mail";

        /// <summary>Reading before the draft existed, or a program that saves its first draft late.</summary>
        public static readonly TimeSpan Before = TimeSpan.FromMinutes(5);

        private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase) { "outlook", "olk" };
        private static readonly HashSet<string> Sites = new(StringComparer.OrdinalIgnoreCase) { "outlook.office.com", "outlook.office365.com", "outlook.cloud.microsoft" };

        /// <summary>
        /// The earliest moment that can count for this message: shortly before its draft, and never before the
        /// message sent before it, so no minute counts for two. How much of it was mail is measured on the computer.
        /// </summary>
        public static DateTime Start(SentMail mail, IEnumerable<DateTime> sent, DateTime from)
        {
            var start = Max((mail.Created < mail.Sent ? mail.Created : mail.Sent) - Before, from);
            foreach (var earlier in sent)
                if (earlier < mail.Sent) start = Max(start, earlier);
            return Max(start, mail.Sent.AddHours(-24));
        }

        /// <summary>Outlook in front, or its mail in the browser.</summary>
        public static bool IsMailTime(ActivityEvent a) => a.Source switch
        {
            ActivitySource.Desktop => a.App is { } app && Programs.Contains(app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app),
            ActivitySource.Browser => IsWebMail(a),
            _ => false,
        };

        public static bool IsWebMail(ActivityEvent a) =>
            a.Source == ActivitySource.Browser && Uri.TryCreate(a.Reference, UriKind.Absolute, out var uri)
            && Sites.Contains(uri.Host) && (uri.AbsolutePath + "/").StartsWith("/mail/", StringComparison.OrdinalIgnoreCase);

        private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    }
}
