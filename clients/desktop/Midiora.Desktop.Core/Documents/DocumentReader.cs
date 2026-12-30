using System.IO.Compression;
using System.Text;
using System.Xml;
using DTO;
using UglyToad.PdfPig;

namespace Midiora.Desktop.Core.Documents
{
    /// <summary>
    /// Reads the text at the start of a document (the first pages), only to find client
    /// identifiers on this device. The text is never stored or sent.
    /// Supported: Word (.docx/.docm), Excel (.xlsx/.xlsm), PowerPoint (.pptx), PDF, plain text.
    /// Files are copied to memory first (no lock on the user's file), size-limited, and parsed
    /// with DTDs and external entities disabled. Text is read in small pieces and never kept past
    /// what the scan needs, so a crafted document (one huge text run, a packed part that unpacks to
    /// gigabytes) costs no more memory than an ordinary one. That does not hold for PDFs, which a library reads:
    /// use it through <see cref="DocumentProcess"/>.
    /// </summary>
    public static class DocumentReader
    {
        /// <summary>About one page of text, for formats without real pages.</summary>
        public const int CharsPerPage = 4000;

        /// <summary>No document gives more text than this, whatever it holds.</summary>
        public const int MaxChars = 3 * CharsPerPage * 2;

        private const long MaxZipEntryBytes = 20 * 1024 * 1024;
        /// <summary>Excel's own limit for one cell.</summary>
        private const int MaxCellChars = 32_767;
        /// <summary>All of a workbook's shared strings that are kept to look cells up in.</summary>
        private const int MaxSharedChars = 1_000_000;

        private static readonly string[] Extensions = [".docx", ".docm", ".xlsx", ".xlsm", ".pptx", ".pdf", ".txt", ".csv", ".eml"];

        /// <summary>Whether it is a file of a kind and size that is read at all.</summary>
        public static bool CanRead(string path, long maxBytes)
        {
            if (!Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) return false;
            try { return new FileInfo(path) is { Exists: true, Length: > 0 } file && file.Length <= maxBytes; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
        }

        /// <summary>Used again for every piece of text: a file can hold millions.</summary>
        [ThreadStatic] private static char[]? _chunk;

        public static string? ReadStart(string path, int pages, long maxBytes, CancellationToken ct = default)
        {
            pages = Math.Clamp(pages, 1, 3);
            byte[] bytes;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0 || info.Length > maxBytes) return null;
                // Office keeps documents open; share everything so the user is never disturbed.
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                bytes = new byte[info.Length];
                stream.ReadExactly(bytes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or EndOfStreamException)
            {
                return null;
            }

            try
            {
                var text = Path.GetExtension(path).ToLowerInvariant() switch
                {
                    ".docx" or ".docm" => Word(bytes, pages, ct),
                    ".xlsx" or ".xlsm" => Excel(bytes, pages, ct),
                    ".pptx" => PowerPoint(bytes, pages, ct),
                    ".pdf" => Pdf(bytes, pages, ct),
                    ".txt" or ".csv" or ".eml" => PlainText(bytes, pages),
                    _ => null,
                };
                return text?.Length > MaxChars ? text[..MaxChars] : text;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                // Corrupt, encrypted or unusual files: fall back to the name and path only.
                return null;
            }
        }

        private static string PlainText(byte[] bytes, int pages)
        {
            var text = new UTF8Encoding(false, false).GetString(bytes, 0, Math.Min(bytes.Length, pages * CharsPerPage * 2));
            return text.Length > pages * CharsPerPage ? text[..(pages * CharsPerPage)] : text;
        }

        // Word: w:t text until the requested number of page breaks (manual or as last rendered by Word).
        private static string Word(byte[] bytes, int pages, CancellationToken ct)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var text = new StringBuilder();
            var breaks = 0;
            using var reader = OpenXml(zip, "word/document.xml");
            if (reader is null) return string.Empty;
            reader.Read();
            while (!reader.EOF && text.Length < pages * CharsPerPage)
            {
                ct.ThrowIfCancellationRequested();
                if (reader.NodeType == XmlNodeType.Element)
                {
                    switch (reader.LocalName)
                    {
                        case "t":
                            // Moves the reader past the element itself: no extra Read().
                            text.Append(ReadText(reader, pages * CharsPerPage - text.Length));
                            continue;
                        case "p" or "tab" or "cr":
                            text.Append(' ');
                            break;
                        case "lastRenderedPageBreak":
                        case "br" when reader.GetAttribute("type", reader.NamespaceURI) == "page":
                            if (++breaks >= pages) return text.ToString();
                            break;
                    }
                }
                reader.Read();
            }
            return text.ToString();
        }

        // Excel: the first worksheet's cells, shared strings resolved; about 250 cells per "page".
        private static string Excel(byte[] bytes, int pages, CancellationToken ct)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var shared = new List<string>();
            var sharedChars = 0;
            using (var reader = OpenXml(zip, "xl/sharedStrings.xml"))
            {
                while (reader is not null && reader.Read() && shared.Count < 50_000 && sharedChars < MaxSharedChars)
                {
                    ct.ThrowIfCancellationRequested();
                    if (reader is { NodeType: XmlNodeType.Element, LocalName: "si" })
                    {
                        using var item = reader.ReadSubtree();
                        var value = ReadAllText(item, MaxCellChars, ct);
                        sharedChars += value.Length;
                        shared.Add(value);
                    }
                }
            }

            var sheet = zip.Entries
                .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"))
                .OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName, StringComparer.Ordinal)
                .FirstOrDefault();
            if (sheet is null) return string.Join(' ', shared.Take(pages * 250));

            var text = new StringBuilder();
            var cells = 0;
            using var sheetReader = OpenXml(zip, sheet.FullName)!;
            string? type = null;
            sheetReader.Read();
            while (!sheetReader.EOF && cells < pages * 250 && text.Length < MaxChars)
            {
                ct.ThrowIfCancellationRequested();
                if (sheetReader.NodeType == XmlNodeType.Element)
                {
                    if (sheetReader.LocalName == "c") { type = sheetReader.GetAttribute("t"); cells++; }
                    else if (sheetReader.LocalName == "v")
                    {
                        var value = ReadText(sheetReader, MaxCellChars); // already advanced
                        text.Append(type == "s" && int.TryParse(value, out var i) && i >= 0 && i < shared.Count ? shared[i] : value).Append(' ');
                        continue;
                    }
                    else if (sheetReader.LocalName == "is")
                    {
                        using var inline = sheetReader.ReadSubtree();
                        text.Append(ReadAllText(inline, MaxCellChars, ct)).Append(' ');
                    }
                }
                sheetReader.Read();
            }
            return text.ToString();
        }

        // PowerPoint: the text of the first slides.
        private static string PowerPoint(byte[] bytes, int pages, CancellationToken ct)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var text = new StringBuilder();
            for (var slide = 1; slide <= pages; slide++)
            {
                using var reader = OpenXml(zip, $"ppt/slides/slide{slide}.xml");
                if (reader is null) break;
                text.Append(ReadAllText(reader, pages * CharsPerPage - text.Length, ct)).Append(' ');
            }
            return text.ToString();
        }

        private static string Pdf(byte[] bytes, int pages, CancellationToken ct)
        {
            using var document = PdfDocument.Open(bytes);
            var text = new StringBuilder();
            for (var page = 1; page <= Math.Min(pages, document.NumberOfPages); page++)
            {
                ct.ThrowIfCancellationRequested();
                text.Append(document.GetPage(page).Text).Append(' ');
            }
            return text.Length > pages * CharsPerPage * 2 ? text.ToString(0, pages * CharsPerPage * 2) : text.ToString();
        }

        private static XmlReader? OpenXml(ZipArchive zip, string entryName)
        {
            var entry = zip.GetEntry(entryName);
            if (entry is null || entry.Length > MaxZipEntryBytes) return null; // zip bombs
            return SafeXml.Open(entry.Open(), MaxZipEntryBytes, maxTagBytes: 1024 * 1024);
        }

        /// <summary>All text below the reader's position, at most <paramref name="max"/> characters; the rest is skipped unread.</summary>
        private static string ReadAllText(XmlReader reader, int max, CancellationToken ct)
        {
            var text = new StringBuilder();
            var chunk = _chunk ??= new char[4096];
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                {
                    if (!AppendChunks(reader, text, chunk, max)) break;
                    text.Append(' ');
                }
            }
            return text.ToString();
        }

        /// <summary>
        /// The text inside the current element, at most <paramref name="max"/> characters, read in small
        /// pieces so one enormous text run is never held whole. Leaves the reader after the end tag,
        /// like ReadElementContentAsString, or, once <paramref name="max"/> is reached, right there:
        /// the rest is never unpacked.
        /// </summary>
        private static string ReadText(XmlReader reader, int max)
        {
            if (reader.IsEmptyElement) { reader.Read(); return string.Empty; }
            var depth = reader.Depth;
            var text = new StringBuilder();
            var chunk = _chunk ??= new char[4096];
            reader.Read();
            while (!reader.EOF && reader.Depth > depth)
            {
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace
                    && !AppendChunks(reader, text, chunk, max))
                    return text.ToString();
                reader.Read();
            }
            reader.Read(); // past the end tag
            return text.ToString();
        }

        /// <summary>Appends the current text node up to <paramref name="max"/>; false when full (the rest is left unread).</summary>
        private static bool AppendChunks(XmlReader reader, StringBuilder text, char[] chunk, int max)
        {
            if (text.Length >= max) return false;
            int read;
            while ((read = reader.ReadValueChunk(chunk, 0, Math.Min(chunk.Length, max - text.Length))) > 0)
            {
                text.Append(chunk, 0, read);
                if (text.Length >= max) return false;
            }
            return true;
        }
    }
}
