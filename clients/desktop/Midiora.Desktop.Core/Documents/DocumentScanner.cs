using System.Collections.Concurrent;
using Midiora.Desktop.Core.Capture;

namespace Midiora.Desktop.Core.Documents
{
    /// <summary>What the scan found for a window: the document path (if any) and the signals.</summary>
    public sealed record DocumentScan(string? Path, IReadOnlyList<string> Signals);

    /// <summary>
    /// For a window title: find the document, then collect signals from its path and its first
    /// pages. Results are cached per file version, so a document is read once, not every time the
    /// user switches back to it. The text itself is dropped as soon as the signals are found.
    /// One document is read at a time, and a file version is read at most once: a document that
    /// makes the reader slow or stuck (a crafted PDF) cannot start a pile of readers. Reading happens in a
    /// process of its own, which is stopped when it takes too long.
    /// </summary>
    /// <param name="mayRead">Whether the firm lets documents be read, asked every time. False: they are not opened, and their name and path still count.</param>
    public sealed class DocumentScanner(IDocumentLocator documents, CaptureOptions options, Func<bool> mayRead)
    {
        private readonly ConcurrentDictionary<(string Path, DateTime Written), IReadOnlyList<string>> _cache = new();
        private readonly SemaphoreSlim _reading = new(1, 1);

        public DocumentScan Scan(string? title, CancellationToken ct)
        {
            var signals = new List<string>();
            signals.AddRange(SignalExtractor.FromText(title));
            // Explorer windows are titled with the folder name, e.g. "1043 Jansen BV".
            signals.AddRange(SignalExtractor.FromPath(title?.Split(" - ")[0]));

            var name = TitleParser.DocumentName(title);
            var path = name is null ? null : documents.Find(name);
            if (path is null) return new DocumentScan(null, signals);
            return new DocumentScan(path, [.. signals, .. ScanFile(path, ct).Signals]);
        }

        /// <summary>The same for a document whose path is already known.</summary>
        public DocumentScan ScanFile(string path, CancellationToken ct)
        {
            var signals = new List<string>();
            signals.AddRange(SignalExtractor.FromPath(path));
            signals.AddRange(ContentSignals(path, ct));
            return new DocumentScan(path, signals);
        }

        private IReadOnlyList<string> ContentSignals(string path, CancellationToken ct)
        {
            if (options.DocumentPages < 1 || !mayRead()) return []; // also what an earlier read found
            DateTime written;
            try { written = File.GetLastWriteTimeUtc(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }

            if (_cache.TryGetValue((path, written), out var cached)) return cached;

            // Waits for a read in progress until this scan's own time is up (then: name and path only).
            _reading.Wait(ct);
            try
            {
                if (_cache.Count > 500) _cache.Clear(); // a working day's worth of documents
                if (!mayRead()) return []; // switched off while this one waited its turn
                // Claimed before reading: if this read fails, hangs or is given up, the file is not tried again.
                if (!_cache.TryAdd((path, written), [])) return _cache.GetValueOrDefault((path, written)) ?? [];

                var text = DocumentProcess.ReadStart(path, options.DocumentPages, options.MaxDocumentBytes, ct);
                IReadOnlyList<string> found = SignalExtractor.FromText(text).ToList();
                _cache[(path, written)] = found;
                return mayRead() ? found : [];
            }
            finally
            {
                _reading.Release();
            }
        }
    }
}
