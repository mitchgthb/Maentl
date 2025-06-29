using System.Text.RegularExpressions;
using Maentl.AI.Interfaces;

namespace Maentl.AI.Sanitizers
{
    public class EmailSanitizer : IEmailSanitizer
    {
        public string Sanitize(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return input;

            return input
                .ReplaceRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,6}\b", "[email]")
                .ReplaceRegex(@"\b(Client X|Acme|Taxco)\b", "[Client]")
                .ReplaceRegex(@"\b€?\d{1,3}(?:[.,]\d{3})*(?:[.,]\d{2})?\b", "[amount]");
        }
    }

    public static class StringExtensions
    {
        public static string ReplaceRegex(this string input, string pattern, string replacement)
            => Regex.Replace(input, pattern, replacement, RegexOptions.IgnoreCase);
    }
}
