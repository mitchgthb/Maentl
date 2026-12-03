namespace TaxFlow.Desktop.Core.Documents
{
    /// <summary>
    /// Finds the full path of an open document from its name, through the shortcuts Windows keeps
    /// for recently opened files (%APPDATA%\Microsoft\Windows\Recent\"name.ext.lnk"). Office and
    /// Explorer add files there; no hooks or COM automation are needed.
    /// </summary>
    public sealed class RecentDocuments(string recentFolder, TimeProvider? clock = null)
    {
        private static readonly string[] DocumentExtensions =
            [".docx", ".docm", ".doc", ".xlsx", ".xlsm", ".xls", ".pptx", ".pdf", ".txt", ".csv", ".eml", ".msg", ".rtf", ".odt", ".ods"];

        private readonly TimeProvider _clock = clock ?? TimeProvider.System;
        private readonly Lock _gate = new();
        private Dictionary<string, FileInfo>? _index;
        private DateTimeOffset _indexedAt;

        /// <summary>The full path of the most recently opened file with this name, or null.</summary>
        public string? Find(string documentName)
        {
            if (string.IsNullOrWhiteSpace(documentName) || !Directory.Exists(recentFolder)) return null;
            var index = Index();

            // "Jansen IB 2025.xlsx" exactly, or "Jansen IB 2025" when the title hides the extension.
            var candidates = Path.HasExtension(documentName) && DocumentExtensions.Contains(Path.GetExtension(documentName), StringComparer.OrdinalIgnoreCase)
                ? [documentName]
                : DocumentExtensions.Select(ext => documentName + ext);

            var shortcut = candidates
                .Select(name => index.GetValueOrDefault(name))
                .Where(f => f is not null)
                .OrderByDescending(f => f!.LastWriteTimeUtc)
                .FirstOrDefault();
            if (shortcut is null) return null;

            try
            {
                if (shortcut.Length > 64 * 1024) return null;
                return LnkParser.TryGetTarget(File.ReadAllBytes(shortcut.FullName));
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        // The folder listing is cached briefly: a new window every few seconds should not rescan it.
        private Dictionary<string, FileInfo> Index()
        {
            lock (_gate)
            {
                var now = _clock.GetUtcNow();
                if (_index is null || now - _indexedAt > TimeSpan.FromSeconds(15))
                {
                    _index = new DirectoryInfo(recentFolder)
                        .EnumerateFiles("*.lnk")
                        .GroupBy(f => Path.GetFileNameWithoutExtension(f.Name), StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.OrderByDescending(f => f.LastWriteTimeUtc).First(), StringComparer.OrdinalIgnoreCase);
                    _indexedAt = now;
                }
                return _index;
            }
        }
    }
}
