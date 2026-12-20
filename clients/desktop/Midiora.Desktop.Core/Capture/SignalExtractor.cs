using System.Text.RegularExpressions;
using DTO;

namespace Midiora.Desktop.Core.Capture
{
    /// <summary>
    /// Finds client identifiers in titles, paths and document text, as "kind:value" signals.
    /// Only these signals leave the device, never the text they were found in.
    /// Kinds match the server's: client, kvk, vat, domain, email, name.
    /// </summary>
    public static partial class SignalExtractor
    {
        public const int MaxSignals = 20;
        private const int MaxValueLength = 120;

        // Free-mail domains say nothing about the client; the address itself still does.
        private static readonly HashSet<string> FreeMail = new(StringComparer.OrdinalIgnoreCase)
        {
            "gmail.com", "googlemail.com", "hotmail.com", "hotmail.nl", "outlook.com", "outlook.nl", "live.com", "live.nl",
            "msn.com", "yahoo.com", "yahoo.nl", "icloud.com", "me.com", "ziggo.nl", "kpnmail.nl", "planet.nl", "home.nl",
            "xs4all.nl", "casema.nl", "chello.nl", "hetnet.nl", "upcmail.nl", "telfort.nl", "tele2.nl", "online.nl", "proton.me", "protonmail.com",
        };

        // "KvK 12345678", "KvK-nummer: 12345678", "kvk nr. 12345678": only labelled numbers, never bare 8 digits.
        [GeneratedRegex(@"\bkvk(?:[\s\-]*(?:nummer|nr\.?|no\.?))?[\s:.\-]*([0-9]{8})(?![0-9])", RegexOptions.IgnoreCase, RegexTimeout.Milliseconds)]
        private static partial Regex Kvk();

        // Dutch VAT number, optionally written with spaces or dots: NL123456789B01.
        [GeneratedRegex(@"\bNL[\s.]?([0-9]{9})[\s.]?B[\s.]?([0-9]{2})\b", RegexOptions.IgnoreCase, RegexTimeout.Milliseconds)]
        private static partial Regex Vat();

        [GeneratedRegex(@"\b[A-Z0-9._%+\-]+@([A-Z0-9\-]+(?:\.[A-Z0-9\-]+)*\.[A-Z]{2,24})\b", RegexOptions.IgnoreCase, RegexTimeout.Milliseconds)]
        private static partial Regex Email();

        // A folder or file name that starts with a client number: "1043 Jansen BV", "B-200_Bakker Holding".
        [GeneratedRegex(@"^\s*([A-Za-z]{0,3}-?[0-9]{3,7})(?:\s*[-_.]\s*|\s+)([^\\/]{2,80}?)\s*$", RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex NumberedName();

        // Years and dates are not client numbers.
        [GeneratedRegex(@"^(19|20)[0-9]{2}$", RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex Year();

        /// <summary>Signals from free text (document pages, window titles).</summary>
        public static IEnumerable<string> FromText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) yield break;
            text = Redactor.RedactBsns(text);

            foreach (Match m in Kvk().Matches(text)) yield return $"kvk:{m.Groups[1].Value}";
            foreach (Match m in Vat().Matches(text)) yield return $"vat:NL{m.Groups[1].Value}B{m.Groups[2].Value}";
            foreach (Match m in Email().Matches(text))
            {
                var address = m.Value.ToLowerInvariant();
                var domain = m.Groups[1].Value.ToLowerInvariant();
                yield return $"email:{address}";
                if (!FreeMail.Contains(domain)) yield return $"domain:{domain}";
            }
        }

        /// <summary>Signals from a file path or folder name: client numbers and names in its segments.</summary>
        public static IEnumerable<string> FromPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) yield break;
            var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var raw in segments)
            {
                var segment = Path.GetFileNameWithoutExtension(raw) is { Length: > 0 } stem && raw.Contains('.') && raw == segments[^1] ? stem : raw;
                var match = NumberedName().Match(segment);
                if (!match.Success || Year().IsMatch(match.Groups[1].Value)) continue;
                yield return $"client:{match.Groups[1].Value.ToUpperInvariant()}";
                yield return $"name:{match.Groups[2].Value.Trim()}";
            }
            foreach (var signal in FromText(path)) yield return signal;
        }

        /// <summary>Distinct, valid, never a BSN, strongest kinds first, at most 20.</summary>
        public static List<string> Normalize(IEnumerable<string> signals)
        {
            static int Rank(string s) => s.Split(':', 2)[0] switch
            {
                "client" => 0, "kvk" => 1, "vat" => 2, "domain" => 3, "email" => 4, _ => 5,
            };

            return signals
                .Select(s => s.Trim())
                .Where(s => s.Length is > 3 and <= MaxValueLength + 10 && s.Contains(':'))
                .Where(s => Redactor.RedactBsns(s) == s)
                .Select(s => s.Length > MaxValueLength ? s[..MaxValueLength] : s)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(Rank)
                .Take(MaxSignals)
                .ToList();
        }
    }
}
