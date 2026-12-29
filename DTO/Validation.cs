using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace DTO
{
    /// <summary>
    /// Shapes for free text. Written so the same pattern works in .NET and in JavaScript: the
    /// patterns are published in the OpenAPI document and checked by the web app as well.
    /// </summary>
    public static class TextPatterns
    {
        /// <summary>One line: no control characters and no line breaks. Invisible characters: see NoHiddenCharactersAttribute.</summary>
        public const string Line = @"^[^\x00-\x1F\x7F]*$";

        /// <summary>Several lines: line breaks and tabs allowed, other control characters not.</summary>
        public const string Lines = @"^[^\x00-\x08\x0B\x0C\x0E-\x1F\x7F]*$";

        /// <summary>An e-mail address as people have them: local part, @, a domain with a dot.</summary>
        public const string Email = @"^[A-Za-z0-9._%+'-]{1,64}@([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$";

        /// <summary>A folder name part ("1043 Jansen"): what a Windows folder name may hold, 3 to 100 characters.</summary>
        public const string FolderPattern = @"^[^\x00-\x1F\x7F\\/:*?""<>|]{3,100}$";

        /// <summary>The pairing code shown in the web app: letters, digits and a dash.</summary>
        public const string PairingCode = @"^[A-Za-z0-9-]{8,20}$";

        /// <summary>Microsoft's one-time code: only the characters an address can hold as they are.</summary>
        public const string MicrosoftCode = @"^[A-Za-z0-9._~!$*()+,;=:@/-]+$";

        /// <summary>Our own random value that comes back with it.</summary>
        public const string MicrosoftState = @"^[A-Za-z0-9_-]{43}$";
    }

    /// <summary>
    /// The longest any regular expression may run on one input. Every regex in the code is a
    /// [GeneratedRegex] with this limit (tests check it), so text crafted to make a pattern backtrack
    /// for minutes ends in a RegexMatchTimeoutException instead of holding a thread. Inputs are short
    /// and length-checked first; a real match takes microseconds.
    /// </summary>
    public static class RegexTimeout
    {
        public const int Milliseconds = 250;

        /// <summary>For libraries that build their own regexes: set once at startup, before any regex exists.</summary>
        public static void SetProcessDefault() =>
            AppContext.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// No invisible characters that can hide or reorder text: zero-width spaces and text-direction
    /// marks such as the right-to-left override, which make a name display differently from what it
    /// is. Checked on the server only, so the published patterns (and the generated web client)
    /// contain no such characters themselves.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class NoHiddenCharactersAttribute() : ValidationAttribute("Remove invisible characters (zero-width or text-direction marks).")
    {
        public static bool IsHidden(char c) =>
            c is (>= (char)0x200B and <= (char)0x200F) or (>= (char)0x202A and <= (char)0x202E)
                or (>= (char)0x2060 and <= (char)0x2069) or (char)0xFEFF;

        public override bool IsValid(object? value) => value is not string text || !text.Any(IsHidden);
    }

    /// <summary>
    /// No empty places in a list: JSON may hold null where the type says there is an item. Every list in
    /// a request has this (a test checks it), so no service meets one.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class NoNullItemsAttribute() : ValidationAttribute("The list has an empty item.")
    {
        public override bool IsValid(object? value) => value is not IEnumerable items || items.Cast<object?>().All(i => i is not null);
    }

    /// <summary>Every text in the list must match the pattern (blank entries are ignored: the service drops them).</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class EachMatchesAttribute(string pattern) : ValidationAttribute
    {
        private readonly Regex _regex = new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

        protected override ValidationResult? IsValid(object? value, ValidationContext context)
        {
            if (value is not IEnumerable<string> items) return ValidationResult.Success;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                if (!_regex.IsMatch(item.Trim()))
                    return new ValidationResult(ErrorMessage ?? $"\"{Shorten(item)}\" is not allowed in {context.DisplayName}.", [context.MemberName!]);
            }
            return ValidationResult.Success;
        }

        private static string Shorten(string text) => text.Length <= 40 ? text : text[..40] + "…";
    }

    /// <summary>Money: at most this many digits after the decimal point.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class MaxDecimalsAttribute(int decimals) : ValidationAttribute($"Use at most {decimals} decimals.")
    {
        public override bool IsValid(object? value) =>
            value is not decimal d || decimal.Round(d, decimals) == d;
    }

    /// <summary>A date between two years (inclusive), e.g. a deadline from 2000 to 2100.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class YearBetweenAttribute(int first, int last) : ValidationAttribute($"Use a date from {first} to {last}.")
    {
        public override bool IsValid(object? value) => value switch
        {
            DateOnly d => d.Year >= first && d.Year <= last,
            DateTime d => d.Year >= first && d.Year <= last,
            _ => true,
        };
    }

    /// <summary>For lists the [MaxLength] on the property does not cover: a limit on each text in it.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class EachMaxLengthAttribute(int length) : ValidationAttribute($"Each entry can be at most {length} characters.")
    {
        public override bool IsValid(object? value) =>
            value is not IEnumerable items || items.OfType<string>().All(s => s.Length <= length);
    }
}
