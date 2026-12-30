namespace DTO
{
    /// <summary>
    /// Programs by process name, written one way: "C:\Apps\Signal.exe", "Signal.exe" and "SIGNAL" are all
    /// "signal". Shared by the tray app and the server, so both leave out the same programs.
    /// </summary>
    public static class AppNames
    {
        /// <summary>At most this many programs on a firm's list.</summary>
        public const int Max = 100;

        public static string Normalize(string? app)
        {
            var name = (app ?? string.Empty).Trim().Trim('"');
            name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..].Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4].TrimEnd();
            return name.ToLowerInvariant();
        }

        /// <param name="list">Normalized names, as the server keeps them.</param>
        public static bool IsOn(IReadOnlyCollection<string> list, string? app) => list.Count > 0 && list.Contains(Normalize(app));
    }
}
