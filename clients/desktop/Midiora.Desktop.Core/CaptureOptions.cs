namespace Midiora.Desktop.Core
{
    /// <summary>Capture settings (appsettings.json, section "Capture"). The firm's own list of programs comes from the server.</summary>
    public sealed class CaptureOptions
    {
        public const string Section = "Capture";

        /// <summary>How often the foreground window is sampled.</summary>
        public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>No keyboard or mouse input for this long ends the current block (time away from the screen).</summary>
        public TimeSpan IdleThreshold { get; set; } = TimeSpan.FromMinutes(2);

        /// <summary>Blocks shorter than this are dropped (alt-tab flicker).</summary>
        public TimeSpan MinimumBlock { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>Long blocks are split, so a crash or sleep never loses more than this.</summary>
        public TimeSpan MaximumBlock { get; set; } = TimeSpan.FromMinutes(30);

        /// <summary>Pages read at the start of an open document to find client identifiers (1–3). 0: none are read on this computer, whatever the firm set.</summary>
        public int DocumentPages { get; set; } = 2;

        /// <summary>Documents larger than this are not read (only their name and path are used).</summary>
        public long MaxDocumentBytes { get; set; } = 25 * 1024 * 1024;

        /// <summary>Process names (without .exe) never recorded on this computer, on top of the firm's list.</summary>
        public List<string> ExcludedApps { get; set; } = [];

        /// <summary>
        /// Browsers (process names) on top of the built-in list. The tray app adds the ones registered with
        /// Windows; a firm can add more. Only the program and the time are recorded for a browser.
        /// </summary>
        public List<string> BrowserApps { get; set; } = [];

        public bool IsBrowser(string? app) => DTO.Browsers.IsBrowser(app) || BrowserApps.Contains(app, StringComparer.OrdinalIgnoreCase);

        /// <summary>How often queued activity is sent.</summary>
        public TimeSpan SyncInterval { get; set; } = TimeSpan.FromSeconds(60);
    }
}
