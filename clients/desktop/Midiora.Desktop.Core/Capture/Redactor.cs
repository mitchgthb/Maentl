using System.Text.RegularExpressions;
using DTO;

namespace Midiora.Desktop.Core.Capture
{
    /// <summary>
    /// Cleans text before it is stored or sent: BSNs are replaced, URL query strings and fragments
    /// (which can hold tokens or personal numbers) are cut off. Runs on the device; the server
    /// repeats the BSN check as a second line of defence.
    /// </summary>
    public static partial class Redactor
    {
        public const string BsnMarker = "[bsn]";

        [GeneratedRegex(@"(?<![0-9])[0-9]{4}[ .-]?[0-9]{2}[ .-]?[0-9]{3}(?![0-9])", RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex BsnCandidate();

        [GeneratedRegex(@"\b(https?://[^\s?#]+)[?#][^\s]*", RegexOptions.IgnoreCase, RegexTimeout.Milliseconds)]
        private static partial Regex UrlWithQuery();

        // Private/incognito browser windows: the title is never recorded.
        [GeneratedRegex(@"InPrivate|Incognito|Private Browsing|Privénavigatie|Privé-venster|Incognitovenster", RegexOptions.IgnoreCase, RegexTimeout.Milliseconds)]
        private static partial Regex PrivateWindow();

        /// <summary>9 digits passing the Dutch "elfproef" (same rule as the server).</summary>
        public static bool LooksLikeBsn(string candidate)
        {
            var digits = new string(candidate.Where(char.IsDigit).ToArray());
            if (digits.Length != 9) return false;
            var sum = 0;
            for (var i = 0; i < 8; i++) sum += (digits[i] - '0') * (9 - i);
            sum -= digits[8] - '0';
            return sum % 11 == 0;
        }

        public static string RedactBsns(string text) =>
            BsnCandidate().Replace(text, m => LooksLikeBsn(m.Value) ? BsnMarker : m.Value);

        public static string StripUrlQueries(string text) => UrlWithQuery().Replace(text, m => m.Groups[1].Value);

        public static bool IsPrivateWindow(string? title) => title is not null && PrivateWindow().IsMatch(title);

        /// <summary>Everything that leaves the capture loop as title or reference goes through here.</summary>
        public static string? Clean(string? text, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var cleaned = StripUrlQueries(RedactBsns(text.Trim()));
            return cleaned.Length <= maxLength ? cleaned : cleaned[..maxLength];
        }
    }
}
