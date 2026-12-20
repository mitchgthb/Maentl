using System.Text.RegularExpressions;
using DTO;

namespace BL.Clients
{
    /// <summary>Normalisation and checks for client data, shared by the API and the import.</summary>
    public static partial class ClientRules
    {
        /// <summary>
        /// Shared mailbox providers: a client's employee may use one, but the domain says
        /// nothing about which client it is, so it is never stored as an attribution domain.
        /// </summary>
        public static readonly HashSet<string> FreeMailDomains = new(StringComparer.OrdinalIgnoreCase)
        {
            "gmail.com", "googlemail.com", "hotmail.com", "hotmail.nl", "outlook.com", "outlook.nl",
            "live.com", "live.nl", "msn.com", "yahoo.com", "yahoo.nl", "icloud.com", "me.com",
            "ziggo.nl", "kpnmail.nl", "kpnplanet.nl", "planet.nl", "home.nl", "xs4all.nl",
            "hetnet.nl", "chello.nl", "zeelandnet.nl", "online.nl", "telfort.nl", "tele2.nl",
            "proton.me", "protonmail.com", "gmx.com", "gmx.net", "aol.com",
        };

        [GeneratedRegex(Patterns.Domain, RegexOptions.None, RegexTimeout.Milliseconds)]
        internal static partial Regex DomainRegex();

        [GeneratedRegex(Patterns.Kvk, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex KvkRegex();

        [GeneratedRegex(Patterns.Vat, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex VatRegex();

        /// <summary>"https://www.Jansen.nl/contact" → "jansen.nl"; "@jansen.nl" → "jansen.nl"; invalid → null.</summary>
        public static string? NormalizeDomain(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            var value = input.Trim().ToLowerInvariant();

            var at = value.LastIndexOf('@');
            if (at >= 0) value = value[(at + 1)..];

            var scheme = value.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) value = value[(scheme + 3)..];

            var cut = value.IndexOfAny(['/', '?', '#', ':']);
            if (cut >= 0) value = value[..cut];

            if (value.StartsWith("www.", StringComparison.Ordinal)) value = value[4..];
            value = value.TrimEnd('.');

            return DomainRegex().IsMatch(value) ? value : null;
        }

        public static bool IsFreeMail(string domain) => FreeMailDomains.Contains(domain);

        /// <summary>KvK numbers are 8 digits; Excel drops leading zeros, so 7 digits are padded.</summary>
        public static string? NormalizeKvk(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            var digits = new string(input.Where(char.IsDigit).ToArray());
            if (digits.Length is >= 6 and < 8) digits = digits.PadLeft(8, '0');
            return KvkRegex().IsMatch(digits) ? digits : null;
        }

        /// <summary>"nl 1234.56.789.b01" → "NL123456789B01".</summary>
        public static string? NormalizeVat(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            var value = new string(input.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            return VatRegex().IsMatch(value) ? value : null;
        }

        /// <summary>
        /// Dutch citizen service number (BSN) check: 9 digits passing the "elfproef".
        /// Used only to refuse storing one by accident; BSNs are never kept.
        /// </summary>
        public static bool LooksLikeBsn(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return false;
            var digits = new string(input.Where(char.IsDigit).ToArray());
            if (digits.Length != 9 || digits.Length != input.Count(c => !char.IsWhiteSpace(c) && c != '.' && c != '-')) return false;
            var sum = 0;
            for (var i = 0; i < 8; i++) sum += (digits[i] - '0') * (9 - i);
            sum -= digits[8] - '0';
            return sum % 11 == 0;
        }

        /// <summary>Replaces anything that looks like a BSN (9 digits passing the elfproef) with "[bsn]".</summary>
        public static string? RedactBsns(string? input) =>
            input is null ? null : BsnCandidate().Replace(input, m => LooksLikeBsn(m.Value) ? "[bsn]" : m.Value);

        [System.Text.RegularExpressions.GeneratedRegex(@"(?<![0-9])[0-9]{4}[ .-]?[0-9]{2}[ .-]?[0-9]{3}(?![0-9])", RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial System.Text.RegularExpressions.Regex BsnCandidate();

        /// <summary>Validates and cleans the domain list; returns problems for the caller to report.</summary>
        public static (List<string> Domains, List<string> Problems) CleanDomains(IEnumerable<string> raw)
        {
            var domains = new List<string>();
            var problems = new List<string>();
            foreach (var item in raw)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                var domain = NormalizeDomain(item);
                if (domain is null) problems.Add($"\"{item}\" is not a valid domain.");
                else if (IsFreeMail(domain)) problems.Add($"{domain} is a public mail provider and is not used to recognise clients.");
                else if (!domains.Contains(domain)) domains.Add(domain);
            }
            return (domains, problems);
        }
    }
}
