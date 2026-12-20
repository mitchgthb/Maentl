using System.Text.RegularExpressions;
using DTO;

namespace Midiora.Desktop.Core.Documents
{
    /// <summary>
    /// Gets the document name out of a window title: "Jansen IB 2025.xlsx - Excel" → "Jansen IB 2025.xlsx".
    /// Works for Office, PDF readers, Notepad and most editors, which all put the file name first.
    /// </summary>
    public static partial class TitleParser
    {
        // " - Excel", " – Adobe Acrobat Reader (64-bit)": the application part after the last dash.
        [GeneratedRegex(@"\s+[-–—]\s+", RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex Separator();

        // "[Read-Only]", "[Compatibiliteitsmodus]", "(Protected View)", "- Opgeslagen": status markers, not the name.
        [GeneratedRegex(@"\s*(\[[^\]]{1,40}\]|\((?:Protected View|Beveiligde weergave|Read-Only|Alleen-lezen)\))\s*", RegexOptions.IgnoreCase, RegexTimeout.Milliseconds)]
        private static partial Regex StatusMarker();

        private static readonly string[] StatusWords =
            ["Saved", "Opgeslagen", "Saving…", "Opslaan…", "AutoSave", "Automatisch opslaan", "Last Modified", "Laatst gewijzigd"];

        /// <summary>The probable document name, or null when the title does not look like one.</summary>
        public static string? DocumentName(string? title)
        {
            if (string.IsNullOrWhiteSpace(title)) return null;
            var parts = Separator().Split(title.Trim());
            if (parts.Length < 2) return null; // no application suffix: not a document window

            // Office adds "- Saved" style parts: skip them, the name is the first real part.
            var name = parts.FirstOrDefault(p => !StatusWords.Any(w => p.StartsWith(w, StringComparison.OrdinalIgnoreCase)));
            if (name is null) return null;

            name = StatusMarker().Replace(name, " ").Trim().TrimStart('*').Trim(); // "*" = unsaved changes
            if (name.Length is < 2 or > 200 || name.IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != ':').ToArray()) >= 0)
                return null;
            return name;
        }
    }
}
