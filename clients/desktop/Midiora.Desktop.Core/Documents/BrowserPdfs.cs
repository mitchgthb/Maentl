using Midiora.Desktop.Core.Capture;

namespace Midiora.Desktop.Core.Documents
{
    /// <summary>
    /// The one thing a browser's window title is used for: a PDF opened from the computer or the
    /// firm's network, which Windows often opens in a browser. The title must contain the name of a
    /// PDF in the list of recently opened files; then that file is recorded, as in a PDF reader.
    /// Otherwise the answer is null and the title is dropped. Private windows never match, and neither
    /// do the download and temporary folders: browsers put downloads in the list by themselves, so a
    /// PDF from a private site would match its own page.
    /// </summary>
    public sealed class BrowserPdfs(IDocumentLocator documents, IEnumerable<string> excludedFolders, TimeProvider? clock = null)
    {
        private const string Extension = ".pdf";
        private const int MaxName = 200;
        private const int MaxLookups = 12;
        private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(15); // as often as the recent files are read again
        private static readonly string[] Separators = [" - ", " – ", " — ", " | "];

        private readonly TimeProvider _clock = clock ?? TimeProvider.System;
        private readonly List<string> _excluded = excludedFolders
            .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.TrimEnd('\\', '/') + @"\").ToList();
        private (string Title, string? Path, DateTimeOffset At)? _last;

        /// <summary>The path of the local PDF this browser window shows, or null. Called every second, so the last answer is kept.</summary>
        public string? Find(string? title)
        {
            if (title is null || !title.Contains(Extension, StringComparison.OrdinalIgnoreCase) || Redactor.IsPrivateWindow(title))
            {
                _last = null;
                return null;
            }

            var now = _clock.GetUtcNow();
            if (_last is { } last && last.Title == title && (last.Path is not null || now - last.At < Recheck)) return last.Path;

            string? path = null;
            try { path = Names(title).Take(MaxLookups).Select(Lookup).FirstOrDefault(p => p is not null); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* recent files not readable now */ }
            _last = (title, path, now);
            return path;
        }

        private string? Lookup(string name) =>
            documents.Find(name) is { } path
            && DTO.Browsers.IsLocalPdf(name, path)
            && !_excluded.Any(f => path.StartsWith(f, StringComparison.OrdinalIgnoreCase))
                ? path
                : null;

        /// <summary>
        /// The file names the title can hold, longest first: "Jansen - IB.pdf en nog 2 pagina's - Microsoft Edge"
        /// gives "Jansen - IB.pdf" and "IB.pdf"; Firefox writes "Document title - IB.pdf — Mozilla Firefox".
        /// </summary>
        internal static IEnumerable<string> Names(string title)
        {
            var starts = Separators
                .SelectMany(s => Positions(title, s).Select(at => at + s.Length))
                .Append(0).Distinct().Order().ToList();
            foreach (var end in Positions(title, Extension).Select(at => at + Extension.Length))
            {
                if (end < title.Length && !char.IsWhiteSpace(title[end])) continue; // ".pdfx"
                foreach (var start in starts.Where(s => s < end - Extension.Length))
                    if (title[start..end].Trim() is { Length: <= MaxName } name) yield return name;
            }
        }

        private static IEnumerable<int> Positions(string text, string part)
        {
            for (var at = text.IndexOf(part, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.OrdinalIgnoreCase))
                yield return at;
        }
    }
}
