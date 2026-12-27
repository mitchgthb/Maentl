namespace DTO
{
    /// <summary>
    /// Web browsers by process name, shared by the tray app and the server. A browser's window title
    /// is the page title, of any site. The tray app cannot see the address, so it cannot tell a
    /// business site from a private one: for a browser it records only the program and the time, and
    /// the server drops anything more. Page titles come from the browser extension, which follows the
    /// firm's list of business sites. The one exception is a PDF from the computer or the firm's
    /// network that is open in a browser: the file is recorded, never the window title.
    /// </summary>
    public static class Browsers
    {
        private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "iexplore", "arc", "zen",
            "librewolf", "waterfox", "floorp", "palemoon", "seamonkey", "tor", "mullvadbrowser", "duckduckgo",
            "whale", "yandex", "browser", "maxthon", "thorium", "helium", "comet", "dia",
        };

        /// <summary>By process name, with or without ".exe".</summary>
        public static bool IsBrowser(string? app)
        {
            if (string.IsNullOrWhiteSpace(app)) return false;
            var name = app.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            return Known.Contains(name);
        }

        /// <summary>
        /// True when the title is exactly the name of the PDF file the reference points at, on a drive or
        /// network share. A page title ("Uitslag - Microsoft Edge") or a web address never passes.
        /// </summary>
        public static bool IsLocalPdf(string? title, string? reference)
        {
            if (string.IsNullOrWhiteSpace(title) || reference is null) return false;
            if (!title.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || title.IndexOfAny(['\\', '/', ':']) >= 0) return false;
            var drive = reference.Length > 3 && char.IsAsciiLetter(reference[0]) && reference[1] == ':' && reference[2] == '\\';
            var share = reference.StartsWith(@"\\", StringComparison.Ordinal);
            return (drive || share) && !reference.Contains('/') && reference.EndsWith('\\' + title, StringComparison.OrdinalIgnoreCase);
        }
    }
}
