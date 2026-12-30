using System.Security.Cryptography;
using System.Text;
using DTO;
using Enums;

namespace Midiora.Desktop.Core.Capture
{
    /// <summary>One sample of what is in front of the user.</summary>
    /// <param name="App">Process name without .exe, e.g. "EXCEL".</param>
    /// <param name="Title">Raw window title (cleaned later; dropped at once for browsers).</param>
    /// <param name="Idle">Time since the last keyboard or mouse input.</param>
    /// <param name="DocumentPath">The document, when it is known at once (a local PDF in a browser); else it is looked up later.</param>
    public sealed record ForegroundSample(DateTime At, string? App, string? Title, TimeSpan Idle, string? DocumentPath = null);

    /// <summary>A block of continuous work on one window, ready to become an activity.</summary>
    public sealed class WorkBlock
    {
        public required string App { get; init; }
        public required string? Title { get; init; }
        public required DateTime StartedAt { get; init; }
        public DateTime EndedAt { get; set; }

        /// <summary>The document behind the window, when it could be found.</summary>
        public string? DocumentPath { get; set; }

        private readonly List<string> _signals = [];

        /// <summary>From the title, path and document pages; the document scan may add them while the block is open.</summary>
        public void AddSignals(IEnumerable<string> signals)
        {
            lock (_signals) _signals.AddRange(signals);
        }

        public IReadOnlyList<string> Signals
        {
            get { lock (_signals) return _signals.ToList(); }
        }

        public TimeSpan Length => EndedAt - StartedAt;

        public bool Matches(ForegroundSample s) =>
            string.Equals(App, s.App, StringComparison.OrdinalIgnoreCase) && string.Equals(Title, s.Title, StringComparison.Ordinal);
    }

    /// <summary>
    /// Turns per-second samples into work blocks: a block ends when the window changes, the user is
    /// idle, capture is paused, or it reaches the maximum length. Pure logic, no Windows calls.
    /// </summary>
    public sealed class ActivitySegmenter(CaptureOptions options, Func<string?, string?>? findBrowserPdf = null,
        Func<string?, bool>? firmExcludes = null)
    {
        private WorkBlock? _current;

        public WorkBlock? Current => _current;

        /// <summary>Feeds a sample. Returns the block that was just closed, if any; a new one may have started.</summary>
        public WorkBlock? Add(ForegroundSample sample)
        {
            // A browser's window title is the page title, of any site. It is dropped here, before the block,
            // the local queue or the network can see it. A PDF from the computer or the firm's network that is
            // open in the browser is recorded by its file name.
            if (options.IsBrowser(sample.App))
            {
                var pdf = findBrowserPdf?.Invoke(sample.Title);
                sample = sample with { Title = pdf?[(pdf.LastIndexOf('\\') + 1)..], DocumentPath = pdf };
            }

            var excluded = sample.App is null || options.ExcludedApps.Contains(sample.App, StringComparer.OrdinalIgnoreCase)
                || firmExcludes?.Invoke(sample.App) == true;
            var idle = sample.Idle >= options.IdleThreshold;

            if (_current is not null)
            {
                if (idle)
                    // The work stopped when input stopped, not when we noticed.
                    return Close(sample.At - sample.Idle);
                if (excluded || !_current.Matches(sample))
                {
                    var closed = Close(sample.At);
                    if (!excluded) Start(sample);
                    return closed;
                }
                _current.EndedAt = sample.At;
                if (_current.Length >= options.MaximumBlock)
                {
                    var closed = Close(sample.At);
                    Start(sample);
                    return closed;
                }
                return null;
            }

            if (!idle && !excluded) Start(sample);
            return null;
        }

        /// <summary>Ends the current block now (pause, shutdown, lock).</summary>
        public WorkBlock? Flush(DateTime at) => _current is null ? null : Close(at);

        private void Start(ForegroundSample s) =>
            _current = new WorkBlock { App = s.App!, Title = s.Title, StartedAt = s.At, EndedAt = s.At, DocumentPath = s.DocumentPath };

        private WorkBlock? Close(DateTime at)
        {
            var block = _current!;
            _current = null;
            if (at > block.EndedAt) block.EndedAt = at;
            if (block.EndedAt < block.StartedAt) block.EndedAt = block.StartedAt;
            return block.Length >= options.MinimumBlock ? block : null;
        }

        /// <summary>The API request for a closed block; titles and paths cleaned, BSNs never included.</summary>
        public static ActivityRequest ToRequest(WorkBlock block, Guid deviceId)
        {
            var privateWindow = Redactor.IsPrivateWindow(block.Title);
            var title = privateWindow ? null : Redactor.Clean(block.Title, 500);
            var reference = privateWindow ? null : Redactor.Clean(block.DocumentPath, 1000);
            var signals = privateWindow ? [] : SignalExtractor.Normalize(block.Signals);

            // Same block sent twice (retry after a lost response) → same hash → the server drops the copy.
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{deviceId}|{block.StartedAt.Ticks}|{block.App}|{title}")));

            return new ActivityRequest
            {
                Source = ActivitySource.Desktop,
                StartedAt = DateTime.SpecifyKind(block.StartedAt, DateTimeKind.Utc),
                EndedAt = DateTime.SpecifyKind(block.EndedAt, DateTimeKind.Utc),
                App = Redactor.Clean(block.App, 200) ?? "unknown", // a program chooses its own file name
                Title = title,
                Reference = reference,
                ContentHash = hash,
                Signals = signals.Count == 0 ? null : signals,
            };
        }
    }
}
