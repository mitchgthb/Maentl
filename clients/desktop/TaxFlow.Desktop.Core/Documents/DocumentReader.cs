using System.IO.Compression;
using System.Text;
using System.Xml;
using UglyToad.PdfPig;

namespace TaxFlow.Desktop.Core.Documents
{
    /// <summary>
    /// Reads the text at the start of a document (the first pages), only to find client
    /// identifiers on this device. The text is never stored or sent.
    /// Supported: Word (.docx/.docm), Excel (.xlsx/.xlsm), PowerPoint (.pptx), PDF, plain text.
    /// Files are copied to memory first (no lock on the user's file), size-limited, and parsed
    /// with DTDs and external entities disabled.
    /// </summary>
    public static class DocumentReader
    {
        /// <summary>About one page of text, for formats without real pages.</summary>
        public const int CharsPerPage = 4000;

        private const long MaxZipEntryBytes = 20 * 1024 * 1024;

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
                return Path.GetExtension(path).ToLowerInvariant() switch
                {
                    ".docx" or ".docm" => Word(bytes, pages, ct),
                    ".xlsx" or ".xlsm" => Excel(bytes, pages, ct),
                    ".pptx" => PowerPoint(bytes, pages, ct),
                    ".pdf" => Pdf(bytes, pages, ct),
                    ".txt" or ".csv" or ".eml" => PlainText(bytes, pages),
                    _ => null,
                };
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
                            text.Append(reader.ReadElementContentAsString());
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
            using (var reader = OpenXml(zip, "xl/sharedStrings.xml"))
            {
                while (reader is not null && reader.Read() && shared.Count < 50_000)
                {
                    ct.ThrowIfCancellationRequested();
                    if (reader is { NodeType: XmlNodeType.Element, LocalName: "si" })
                    {
                        using var item = reader.ReadSubtree();
                        shared.Add(ReadAllText(item));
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
            while (!sheetReader.EOF && cells < pages * 250)
            {
                ct.ThrowIfCancellationRequested();
                if (sheetReader.NodeType == XmlNodeType.Element)
                {
                    if (sheetReader.LocalName == "c") { type = sheetReader.GetAttribute("t"); cells++; }
                    else if (sheetReader.LocalName == "v")
                    {
                        var value = sheetReader.ReadElementContentAsString(); // already advanced
                        text.Append(type == "s" && int.TryParse(value, out var i) && i >= 0 && i < shared.Count ? shared[i] : value).Append(' ');
                        continue;
                    }
                    else if (sheetReader.LocalName == "is")
                    {
                        using var inline = sheetReader.ReadSubtree();
                        text.Append(ReadAllText(inline)).Append(' ');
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
                text.Append(ReadAllText(reader, ct)).Append(' ');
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
            return XmlReader.Create(entry.Open(), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                MaxCharactersInDocument = MaxZipEntryBytes,
                CloseInput = true,
            });
        }

        private static string ReadAllText(XmlReader reader, CancellationToken ct = default)
        {
            var text = new StringBuilder();
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) text.Append(reader.Value).Append(' ');
            }
            return text.ToString();
        }
    }
}
