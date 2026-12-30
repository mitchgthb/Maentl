using System.IO.Compression;
using System.Text;
using System.Xml;
using DTO;

namespace BL.Import
{
    /// <summary>A header row and data rows, all as trimmed strings.</summary>
    public sealed record Table(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows);

    /// <summary>
    /// Reads uploaded CSV and Excel (.xlsx) files into a <see cref="Table"/>.
    /// Uploads are untrusted: sizes, row counts and XML features are limited, and only
    /// framework classes are used (no third-party parser). Every limit below bounds memory and time
    /// whatever the file holds: columns past the 50th are never kept, no cell is read past Excel's
    /// own maximum, and a packed workbook cannot unpack into more than a fixed amount of text.
    /// </summary>
    public static class TableReader
    {
        public const int MaxRows = 10_000;
        public const int MaxColumns = 50;
        /// <summary>Excel's own limit for one cell; a longer value is not a real spreadsheet.</summary>
        public const int MaxCellChars = 32_767;
        /// <summary>All text in a workbook's cells and shared strings together.</summary>
        public const int MaxTextChars = 16_000_000;
        private const int MaxSharedStrings = (MaxRows + 1) * MaxColumns;
        private const long MaxUncompressedEntryBytes = 32 * 1024 * 1024;

        public static Table Read(Stream content, string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            return extension switch
            {
                ".csv" or ".txt" => ReadCsv(content),
                ".xlsx" => ReadXlsx(content),
                ".xls" => throw DomainException.Invalid("Old .xls files are not supported. Save the file as .xlsx or .csv."),
                _ => throw DomainException.Invalid("Upload a .csv or .xlsx file."),
            };
        }

        // ---------- CSV (RFC 4180; Dutch Excel uses ';') ----------

        public static Table ReadCsv(Stream content)
        {
            var text = Decode(content);
            var firstLine = text.Split('\n', 2)[0];
            var delimiter = new[] { ';', ',', '\t' }.OrderByDescending(d => firstLine.Count(c => c == d)).First();

            var records = ParseCsv(text, delimiter);
            if (records.Count == 0) throw DomainException.Invalid("The file is empty.");
            return ToTable(records);
        }

        private static string Decode(Stream content)
        {
            using var buffer = new MemoryStream();
            content.CopyTo(buffer);
            var bytes = buffer.ToArray();
            try
            {
                // Strict UTF-8 first (with or without BOM); Excel's "CSV" in NL is often Windows-1252.
                var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
                return text.TrimStart('﻿');
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(bytes);
            }
        }

        private static List<List<string>> ParseCsv(string text, char delimiter)
        {
            var records = new List<List<string>>();
            var record = new List<string>();
            var field = new StringBuilder();
            var inQuotes = false;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (inQuotes)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else if (c == '"') inQuotes = false;
                    else field.Append(c);
                }
                else if (c == '"' && field.Length == 0) inQuotes = true;
                else if (c == delimiter) AddField(record, field);
                else if (c is '\n' or '\r')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    AddField(record, field);
                    AddRecord(records, record);
                    record = [];
                }
                else field.Append(c);
                if (field.Length > MaxCellChars) throw TooLongCell();
            }
            AddField(record, field);
            AddRecord(records, record);
            return records;
        }

        // Columns past the last one read are dropped here, not later: a line of a million separators stays small.
        private static void AddField(List<string> record, StringBuilder field)
        {
            if (record.Count < MaxColumns) record.Add(field.ToString());
            field.Clear();
        }

        private static DomainException TooLongCell() =>
            DomainException.Invalid($"A cell holds more than {MaxCellChars:N0} characters, which Excel itself does not allow.");

        private static DomainException TooLarge() =>
            DomainException.Invalid("The file holds too much text once unpacked. Split it into smaller files.");

        private static void AddRecord(List<List<string>> records, List<string> record)
        {
            if (record.All(string.IsNullOrWhiteSpace)) return;
            if (records.Count > MaxRows) throw DomainException.Invalid($"The file has more than {MaxRows} rows. Split it into smaller files.");
            records.Add(record);
        }

        // ---------- XLSX (first worksheet only) ----------

        public static Table ReadXlsx(Stream content)
        {
            ZipArchive zip;
            try
            {
                zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            }
            catch (InvalidDataException)
            {
                throw DomainException.Invalid("The file is not a valid .xlsx file.");
            }

            using (zip)
            {
                try
                {
                    return ReadWorkbook(zip);
                }
                catch (Exception e) when (e is XmlException or InvalidDataException)
                {
                    // Malformed XML, a DTD, or a damaged packed part: the file, not the server, is wrong.
                    throw DomainException.Invalid("The file is not a valid .xlsx file.");
                }
            }
        }

        private static Table ReadWorkbook(ZipArchive zip)
        {
            var budget = new TextBudget();
            var sharedStrings = ReadSharedStrings(zip, budget);
            var sheetPath = FirstSheetPath(zip);
            var sheet = zip.GetEntry(sheetPath) ?? throw DomainException.Invalid("The workbook has no worksheet.");

            var rows = new SortedDictionary<int, SortedDictionary<int, string>>();
            using var reader = CreateXmlReader(Open(sheet));
            int currentRow = 0, cellCount = 0;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.LocalName == "row")
                {
                    currentRow = int.TryParse(reader.GetAttribute("r"), out var r) ? r : currentRow + 1;
                    if (rows.Count > MaxRows) throw DomainException.Invalid($"The file has more than {MaxRows} rows. Split it into smaller files.");
                }
                else if (reader.LocalName == "c")
                {
                    var column = ColumnIndex(reader.GetAttribute("r"));
                    var type = reader.GetAttribute("t");
                    var value = ReadCellValue(reader, type, sharedStrings, budget);
                    if (column < MaxColumns && !string.IsNullOrEmpty(value))
                    {
                        if (!rows.TryGetValue(currentRow, out var cells)) rows[currentRow] = cells = new SortedDictionary<int, string>();
                        cells[column] = value;
                        // A full sheet has no more cells than this; the same cell a million times over is no sheet.
                        if (++cellCount > MaxSharedStrings) throw TooLarge();
                    }
                }
            }

            var records = rows.Values
                .Select(cells =>
                {
                    var width = cells.Keys.Max() + 1;
                    var list = new List<string>(Enumerable.Repeat(string.Empty, width));
                    foreach (var (col, value) in cells) list[col] = value;
                    return list;
                })
                .Where(r => !r.All(string.IsNullOrWhiteSpace))
                .ToList();

            if (records.Count == 0) throw DomainException.Invalid("The first worksheet is empty.");
            return ToTable(records);
        }

        private static string ReadCellValue(XmlReader reader, string? type, IReadOnlyList<string> sharedStrings, TextBudget budget)
        {
            if (reader.IsEmptyElement) return string.Empty;
            var depth = reader.Depth;
            var text = new StringBuilder();
            string? raw = null;
            // ReadText already moves past the value's end tag, so the next node is looked at without another Read
            // (one Read too many would skip the next cell).
            reader.Read();
            while (!reader.EOF && reader.Depth > depth)
            {
                if (reader is { NodeType: XmlNodeType.Element, LocalName: "v" }) { raw = ReadText(reader, budget); continue; }
                if (reader is { NodeType: XmlNodeType.Element, LocalName: "t" })
                {
                    text.Append(ReadText(reader, budget)); // inline string
                    if (text.Length > MaxCellChars) throw TooLongCell();
                    continue;
                }
                reader.Read();
            }

            if (type == "s")
                return int.TryParse(raw, out var index) && index >= 0 && index < sharedStrings.Count ? sharedStrings[index] : string.Empty;
            if (type == "inlineStr") return text.ToString();
            if (type == "b") return raw == "1" ? "TRUE" : "FALSE";
            return raw ?? text.ToString();
        }

        private static List<string> ReadSharedStrings(ZipArchive zip, TextBudget budget)
        {
            var result = new List<string>();
            var entry = zip.GetEntry("xl/sharedStrings.xml");
            if (entry is null) return result;

            using var reader = CreateXmlReader(Open(entry));
            StringBuilder? current = null;
            reader.Read();
            while (!reader.EOF)
            {
                if (reader is { NodeType: XmlNodeType.Element, LocalName: "si" })
                {
                    if (result.Count >= MaxSharedStrings) throw TooLarge();
                    if (reader.IsEmptyElement) result.Add(string.Empty); // <si/> still takes its number
                    else current = new StringBuilder();
                }
                else if (reader is { NodeType: XmlNodeType.Element, LocalName: "rPh" })
                {
                    reader.Skip(); // phonetic reading for Japanese text, not part of the value
                    continue;
                }
                else if (reader is { NodeType: XmlNodeType.Element, LocalName: "t" } && current is not null)
                {
                    // Plain (<si><t>) and formatted (<si><r><t>) text; ReadText moves past </t> itself.
                    current.Append(ReadText(reader, budget));
                    if (current.Length > MaxCellChars) throw TooLongCell();
                    continue;
                }
                else if (reader is { NodeType: XmlNodeType.EndElement, LocalName: "si" } && current is not null)
                {
                    // Trimmed here, once: trimming in every cell that points at it would make a copy each time.
                    result.Add(current.ToString().Trim());
                    current = null;
                }
                reader.Read();
            }
            return result;
        }

        private static string FirstSheetPath(ZipArchive zip)
        {
            const string fallback = "xl/worksheets/sheet1.xml";
            var workbook = zip.GetEntry("xl/workbook.xml");
            var rels = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (workbook is null || rels is null) return fallback;

            string? relationId = null;
            using (var reader = CreateXmlReader(Open(workbook)))
            {
                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "sheet")
                    {
                        relationId = reader.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
                        break;
                    }
                }
            }
            if (relationId is null) return fallback;

            using var relReader = CreateXmlReader(Open(rels));
            while (relReader.Read())
            {
                if (relReader.NodeType == XmlNodeType.Element && relReader.LocalName == "Relationship"
                    && relReader.GetAttribute("Id") == relationId)
                {
                    var target = relReader.GetAttribute("Target") ?? string.Empty;
                    var path = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
                    // Stay inside the package: no "..", only worksheets.
                    return path.Contains("..") || !path.StartsWith("xl/worksheets/", StringComparison.Ordinal) ? fallback : path;
                }
            }
            return fallback;
        }

        /// <summary>What may still be read from the workbook's text, in characters.</summary>
        private sealed class TextBudget
        {
            public int Left = MaxTextChars;

            /// <summary>Used again for every piece of text: a file can hold millions.</summary>
            public readonly char[] Chunk = new char[4096];
        }

        /// <summary>
        /// The text inside the current element, read in small pieces so that a cell is refused as soon
        /// as it passes the limit, before it is held in memory. Leaves the reader after the end tag,
        /// like ReadElementContentAsString.
        /// </summary>
        private static string ReadText(XmlReader reader, TextBudget budget)
        {
            if (reader.IsEmptyElement) { reader.Read(); return string.Empty; }
            var depth = reader.Depth;
            var text = new StringBuilder();
            var chunk = budget.Chunk;
            reader.Read();
            while (!reader.EOF && reader.Depth > depth)
            {
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
                {
                    int read;
                    while ((read = reader.ReadValueChunk(chunk, 0, chunk.Length)) > 0)
                    {
                        if (text.Length + read > MaxCellChars) throw TooLongCell();
                        if ((budget.Left -= read) < 0) throw TooLarge();
                        text.Append(chunk, 0, read);
                    }
                }
                reader.Read();
            }
            reader.Read(); // past the end tag
            return text.ToString();
        }

        private static Stream Open(ZipArchiveEntry entry)
        {
            if (entry.Length > MaxUncompressedEntryBytes)
                throw DomainException.Invalid("The file is too large once unpacked.");
            return entry.Open();
        }

        // No DTDs, no external resources, bounded size: safe against XXE and entity expansion.
        private static XmlReader CreateXmlReader(Stream stream) => SafeXml.Open(stream, MaxUncompressedEntryBytes);

        /// <summary>"B12" → 1 (zero-based column).</summary>
        private static int ColumnIndex(string? cellReference)
        {
            if (string.IsNullOrEmpty(cellReference)) return 0;
            var index = 0;
            foreach (var c in cellReference)
            {
                if (!char.IsLetter(c)) break;
                index = index * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
                if (index > MaxColumns) return MaxColumns;
            }
            return Math.Max(0, index - 1);
        }

        private static Table ToTable(List<List<string>> records)
        {
            var headers = records[0].Take(MaxColumns).Select(h => h.Trim()).ToList();
            var rows = records.Skip(1)
                .Select(r => (IReadOnlyList<string>)Enumerable.Range(0, headers.Count)
                    .Select(i => i < r.Count ? r[i].Trim() : string.Empty).ToList())
                .ToList();
            return new Table(headers, rows);
        }
    }
}
