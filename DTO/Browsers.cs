namespace DTO
{
    /// <summary>
    /// Web browsers by process name, shared by the tray app and the server. A browser's window title
    /// is the page title, of any site. The tray app cannot see the address, so it cannot tell a
    /// business site from a private one: for a browser it records only the program and the time, and
    /// the server drops anything more. Page titles come from the browser extension, which follows the
    /// firm's list of business sites.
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
    }
}
