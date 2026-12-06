using System.Collections.Concurrent;
using TaxFlow.Desktop.Core.Capture;

namespace TaxFlow.Desktop.Core.Documents
{
    /// <summary>What the scan found for a window: the document path (if any) and the signals.</summary>
    public sealed record DocumentScan(string? Path, IReadOnlyList<string> Signals);

    /// <summary>
    /// For a window title: find the document, then collect signals from its path and its first
    /// pages. Results are cached per file version, so a document is read once, not every time the
    /// user switches back to it. The text itself is dropped as soon as the signals are found.
    /// </summary>
    public sealed class DocumentScanner(IDocumentLocator documents, CaptureOptions options)
    {
        private readonly ConcurrentDictionary<(string Path, DateTime Written), IReadOnlyList<string>> _cache = new();

        public DocumentScan Scan(string? title, CancellationToken ct)
        {
            var signals = new List<string>();
            signals.AddRange(SignalExtractor.FromText(title));
            // Explorer windows are titled with the folder name, e.g. "1043 Jansen BV".
            signals.AddRange(SignalExtractor.FromPath(title?.Split(" - ")[0]));

            var name = TitleParser.DocumentName(title);
            var path = name is null ? null : documents.Find(name);
            if (path is null) return new DocumentScan(null, signals);

            signals.AddRange(SignalExtractor.FromPath(path));
            signals.AddRange(ContentSignals(path, ct));
            return new DocumentScan(path, signals);
        }

        private IReadOnlyList<string> ContentSignals(string path, CancellationToken ct)
        {
            DateTime written;
            try { written = File.GetLastWriteTimeUtc(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }

            if (_cache.TryGetValue((path, written), out var cached)) return cached;
            if (_cache.Count > 500) _cache.Clear(); // a working day's worth of documents

            var text = DocumentReader.ReadStart(path, options.DocumentPages, options.MaxDocumentBytes, ct);
            IReadOnlyList<string> found = SignalExtractor.FromText(text).ToList();
            _cache[(path, written)] = found;
            return found;
        }
    }
}
