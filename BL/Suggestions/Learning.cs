using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Maentl.SQL.Model;
using DTO;

namespace BL.Suggestions
{
    /// <summary>What a user booked before: for each hashed title or address, how often to which client.</summary>
    public sealed class LearnedMatches(IReadOnlyDictionary<string, IReadOnlyList<(Guid ClientId, int Count)>> byKey)
    {
        public static readonly LearnedMatches None = new(new Dictionary<string, IReadOnlyList<(Guid, int)>>());

        /// <summary>How the reason of a suggestion says that it comes from an earlier booking.</summary>
        public const string Reason = "You booked this to ";

        /// <summary>One booking: "likely". Twice: more so. Three times or more, consistently: "sure".</summary>
        public const double Once = 0.65, Twice = 0.75, Often = 0.8;

        /// <summary>Below this share for one client the key is ambiguous (generic pages booked to many clients) and says nothing.</summary>
        public const double MinShare = 0.75;

        public IEnumerable<(Guid ClientId, double Confidence, int Count)> For(ActivityEvent activity)
        {
            foreach (var key in LearningKeys.For(activity))
            {
                if (!byKey.TryGetValue(key, out var clients)) continue;
                var total = clients.Sum(c => c.Count);
                var (clientId, count) = clients.MaxBy(c => c.Count);
                if ((double)count / total < MinShare) continue;
                yield return (clientId, count >= 3 ? Often : count == 2 ? Twice : Once, count);
            }
        }
    }

    /// <summary>
    /// The keys work is remembered by: the window or page title without the app name, and the file
    /// or page address (without query string). Both are normalised and hashed, so only the hash is
    /// stored. A key that was booked to several clients (a generic portal page) cancels itself out.
    /// </summary>
    public static partial class LearningKeys
    {
        /// <summary>The extension's title for sites outside the business list: never a key.</summary>
        public const string OtherBrowsing = "Other browsing";

        public static IReadOnlyList<string> For(ActivityEvent activity)
        {
            // Outlook on the web has one title for every message, and the address of whatever was open behind it.
            if (Microsoft365.Mails.IsWebMail(activity)) return [];

            var keys = new List<string>(2);
            var app = (activity.App ?? activity.Source.ToString()).Trim().ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(activity.Title) && activity.Title.Trim() != OtherBrowsing)
            {
                var title = Spaces().Replace(AppSuffix().Replace(activity.Title.Trim(), ""), " ").ToLowerInvariant();
                if (title.Length >= 4) keys.Add(Hash($"title|{app}|{title}"));
            }
            if (!string.IsNullOrWhiteSpace(activity.Reference))
            {
                var reference = activity.Reference.Trim();
                var cut = reference.IndexOfAny(['?', '#']);
                if (cut >= 0) reference = reference[..cut];
                keys.Add(Hash($"ref|{reference.TrimEnd('/', '\\').ToLowerInvariant()}"));
            }
            return keys;
        }

        private static string Hash(string key) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

        /// <summary>" - Word", " — Mozilla Firefox", " | Microsoft Teams"... at the end of a title.</summary>
        [GeneratedRegex(@"\s*[-–—|]\s*(Word|Excel|PowerPoint|Outlook|Microsoft Teams|Teams|Mozilla Firefox|Google Chrome|Microsoft\u200B? Edge|Adobe Acrobat[^-–—|]*|File Explorer|Verkenner)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout.Milliseconds)]
        private static partial Regex AppSuffix();

        [GeneratedRegex(@"\s+", RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex Spaces();
    }
}
