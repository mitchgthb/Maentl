using Maentl.SQL.Model;
using Microsoft.AspNetCore.Identity;

namespace Maentl.Auth
{
    /// <summary>
    /// Refuses the passwords people try first (NIST SP 800-63B: compare with common and expected ones).
    /// Everything predictable counts as one character: well-known words, also with 0 for o or @ for a,
    /// the person's and the firm's own names, rows of keys, repeats and years. What is left has to be long
    /// enough. Nothing leaves the server for this.
    /// </summary>
    public sealed class EasyPasswords : IPasswordValidator<AppUser>
    {
        private const int Enough = 8;

        private static readonly string[] Words =
        [
            // Dutch
            "welkom", "wachtwoord", "geheim", "inloggen", "toegang", "computer", "kantoor", "belasting", "belastingdienst", "aangifte", "administratie",
            "accountant", "boekhouding", "fiscaal", "adviseur", "bedrijf", "nederland", "holland", "amsterdam", "rotterdam", "utrecht", "denhaag",
            "eindhoven", "groningen", "lente", "voorjaar", "zomer", "herfst", "najaar", "winter", "januari", "februari", "maart", "april", "juni", "juli",
            "augustus", "september", "oktober", "november", "december", "maandag", "dinsdag", "woensdag", "donderdag", "vrijdag", "zaterdag", "zondag",
            "vakantie", "voetbal", "feyenoord", "schatje", "liefde", "mijn", "nieuw", "test", "hallo",
            // English
            "password", "passwd", "welcome", "secret", "letmein", "login", "admin", "administrator", "master", "access", "default", "changeme", "office",
            "company", "account", "summer", "autumn", "spring", "january", "february", "march", "june", "july", "august", "october",
            "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday", "iloveyou", "sunshine", "princess", "dragon", "monkey", "football",
            "baseball", "superman", "batman", "starwars", "shadow", "michael", "trustno", "whatever", "hello", "love", "user", "guest", "root", "qwerty", "azerty",
            // Us
            "midiora", "maentl",
        ];

        private static readonly string[] Rows = ["qwertyuiop", "azertyuiop", "asdfghjkl", "zxcvbnm", "wxcvbn", "abcdefghijklmnopqrstuvwxyz", "1qaz2wsx3edc4rfv5tgb6yhn7ujm"];

        public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password)
        {
            string?[] own = [user.DisplayName, user.Email, user.Tenant?.Name];
            return Task.FromResult(IsEasy(password ?? string.Empty, own) ? IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordEasyToGuess",
                Description = "This password is easy to guess. Use a few words that have nothing to do with each other, or let a password manager make one. " +
                              "Names, seasons, years and rows of keys hardly count.",
            }) : IdentityResult.Success);
        }

        public static bool IsEasy(string password, params IEnumerable<string?> own)
        {
            var words = own.SelectMany(o => (o ?? string.Empty).ToLowerInvariant().Split([' ', '.', '-', '_', '@', '+', ','], StringSplitOptions.RemoveEmptyEntries))
                .Where(w => w.Length >= 3).Concat(Words).OrderByDescending(w => w.Length).ToList();
            var text = password.ToLowerInvariant();
            var left = 0;
            for (var i = 0; i < text.Length && left < Enough;)
            {
                var (length, counts) = Next(text, i, words);
                i += length;
                left += counts;
            }
            return left < Enough;
        }

        /// <summary>The next piece: how long it is, and for how many characters it counts.</summary>
        private static (int Length, int Counts) Next(string text, int at, List<string> words)
        {
            var rest = text.AsSpan(at);
            foreach (var word in words)
                if (StartsWith(rest, word)) return (word.Length, 1);

            var row = 0;
            foreach (var keys in Rows) row = Math.Max(row, Math.Max(Run(rest, keys, 1), Run(rest, keys, -1)));
            if (row >= 4) return (row, 1);

            var digits = 0;
            while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
            if (digits > 0) return (digits, Math.Min(digits, 2));

            // Something that was there before, however long.
            for (var length = rest.Length; length >= 4; length--)
                if (text.IndexOf(text.Substring(at, length), StringComparison.Ordinal) < at) return (length, 1);
            return (1, at > 0 && text[at - 1] == text[at] ? 0 : 1);
        }

        private static bool StartsWith(ReadOnlySpan<char> text, string word)
        {
            if (text.Length < word.Length) return false;
            for (var i = 0; i < word.Length; i++)
                if (text[i] != word[i] && !LooksLike(text[i], word[i])) return false;
            return true;
        }

        private static bool LooksLike(char typed, char letter) => letter switch
        {
            'a' => typed is '@' or '4',
            'e' => typed is '3',
            'i' => typed is '1' or '!',
            'l' => typed is '1',
            'o' => typed is '0',
            's' => typed is '5' or '$',
            't' => typed is '7',
            _ => false,
        };

        private static int Run(ReadOnlySpan<char> text, string row, int step)
        {
            var at = row.IndexOf(text[0]);
            if (at < 0) return 0;
            var length = 1;
            while (length < text.Length && at + step * length is >= 0 and var next && next < row.Length && row[next] == text[length]) length++;
            return length;
        }
    }
}
