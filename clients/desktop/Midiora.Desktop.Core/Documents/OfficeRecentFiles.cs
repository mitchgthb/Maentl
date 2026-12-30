using System.Globalization;
using System.Text.RegularExpressions;
using DTO;

namespace Midiora.Desktop.Core.Documents
{
    /// <summary>Finds the full path of an open document from the name in its window title.</summary>
    public interface IDocumentLocator
    {
        string? Find(string documentName);
    }

    /// <summary>Asks each locator in turn; the first that knows the document wins.</summary>
    public sealed class DocumentLocators(params IDocumentLocator[] locators) : IDocumentLocator
    {
        public string? Find(string documentName)
        {
            foreach (var locator in locators)
                if (locator.Find(documentName) is { } path) return path;
            return null;
        }
    }

    /// <summary>
    /// Finds documents through Office's own list of recently opened files (Word, Excel and
    /// PowerPoint keep it in the user's registry, "File MRU"). This works when Windows' own list of
    /// recent items is turned off, which many firms do. Only the paths are read; Office is not touched.
    /// Entries look like <c>[F00000000][T01DD858DB0FD34D0][O00000000]*C:\Klanten\1001 Jansen\IB 2025.docx</c>,
    /// where T is when the file was last opened.
    /// </summary>
    public sealed partial class OfficeRecentFiles(Func<IEnumerable<string>> readEntries, TimeProvider? clock = null) : IDocumentLocator
    {
        private readonly TimeProvider _clock = clock ?? TimeProvider.System;
        private readonly Lock _gate = new();
        private List<(string Path, DateTime OpenedAt)>? _entries;
        private DateTimeOffset _readAt;

        public string? Find(string documentName)
        {
            if (string.IsNullOrWhiteSpace(documentName)) return null;
            var candidates = DocumentNames.Candidates(documentName);
            return Entries()
                .Where(e => candidates.Contains(Path.GetFileName(e.Path), StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(e => e.OpenedAt)
                .Select(e => e.Path)
                .FirstOrDefault();
        }

        /// <summary>The path and open time of one entry, or null when it is not a local or network file.</summary>
        public static (string Path, DateTime OpenedAt)? Parse(string? entry)
        {
            if (string.IsNullOrWhiteSpace(entry)) return null;
            var star = entry.IndexOf('*');
            if (star < 0) return null;
            var path = entry[(star + 1)..].Trim();
            // Local drives and network shares only; cloud entries (https://...) have no file to read.
            // Elsewhere than on Windows a path starts with a slash; only the tests run there.
            if (!(path.Length > 2 && path[1] == ':' || path.StartsWith(@"\\", StringComparison.Ordinal)
                  || !OperatingSystem.IsWindows() && path.StartsWith('/'))) return null;
            var time = OpenedTag().Match(entry[..star]);
            var opened = time.Success
                         && long.TryParse(time.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var fileTime)
                         && fileTime > 0 && fileTime < DateTime.MaxValue.ToFileTimeUtc()
                ? DateTime.FromFileTimeUtc(fileTime)
                : DateTime.MinValue;
            return (path, opened);
        }

        // The registry is read again at most every 15 seconds: a new window every few seconds should not reread it.
        private List<(string Path, DateTime OpenedAt)> Entries()
        {
            lock (_gate)
            {
                var now = _clock.GetUtcNow();
                if (_entries is null || now - _readAt > TimeSpan.FromSeconds(15))
                {
                    try
                    {
                        _entries = readEntries().Select(Parse).Where(e => e is not null).Select(e => e!.Value).ToList();
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        _entries = [];
                    }
                    _readAt = now;
                }
                return _entries;
            }
        }

        /// <summary>The "[T...]" tag: when the file was last opened, as a Windows file time in hex.</summary>
        [GeneratedRegex(@"\[T([0-9A-Fa-f]{1,16})\]", RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex OpenedTag();
    }

    /// <summary>The file names a window title can stand for.</summary>
    public static class DocumentNames
    {
        public static readonly string[] Extensions =
            [".docx", ".docm", ".doc", ".xlsx", ".xlsm", ".xls", ".pptx", ".pdf", ".txt", ".csv", ".eml", ".msg", ".rtf", ".odt", ".ods"];

        /// <summary>"Jansen IB 2025.xlsx" exactly, or "Jansen IB 2025" + each extension when the title hides it.</summary>
        public static IReadOnlyList<string> Candidates(string documentName) =>
            Path.HasExtension(documentName) && Extensions.Contains(Path.GetExtension(documentName), StringComparer.OrdinalIgnoreCase)
                ? [documentName]
                : Extensions.Select(ext => documentName + ext).ToList();
    }
}
