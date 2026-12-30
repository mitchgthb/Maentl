using System.IO.Compression;
using System.Text;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Documents;

namespace Midiora.Desktop.Tests;

/// <summary>Builds minimal Office files and Windows shortcuts for the tests.</summary>
internal static class Samples
{
    public static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        return buffer.ToArray();
    }

    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>A Word document with one paragraph per page, separated by manual page breaks.</summary>
    public static byte[] Docx(params string[] pages) => Zip(("word/document.xml",
        $"""<?xml version="1.0" encoding="UTF-8"?><w:document xmlns:w="{W}"><w:body>""" +
        string.Join("""<w:p><w:r><w:br w:type="page"/></w:r></w:p>""", pages.Select(p => $"<w:p><w:r><w:t>{p}</w:t></w:r></w:p>")) +
        "</w:body></w:document>"));

    public static byte[] Xlsx(params string[] sharedStrings) => Zip(
        ("xl/sharedStrings.xml", """<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""" +
            string.Concat(sharedStrings.Select(s => $"<si><t>{s}</t></si>")) + "</sst>"),
        ("xl/worksheets/sheet1.xml", """<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1">""" +
            string.Concat(sharedStrings.Select((_, i) => $"""<c r="A{i + 1}" t="s"><v>{i}</v></c>""")) +
            """<c r="B1"><v>12345678</v></c></row></sheetData></worksheet>"""));

    /// <summary>A PDF as the PDF library itself writes it, or with its parts in the open so that damage reaches them.</summary>
    public static byte[] Pdf(bool twoPages)
    {
        using var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var font = builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        for (var i = 0; i < (twoPages ? 2 : 1); i++)
            builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText("Jansen BV KvK 12345678", 12, new UglyToad.PdfPig.Core.PdfPoint(25, 700), font);
        return builder.Build();
    }

    public static byte[] PdfObjects(string content = "BT /F1 12 Tf 10 100 Td (KvK 12345678) Tj ET /X Do", string? kids = null) => PdfOf(
        "<< /Type /Catalog /Pages 2 0 R >>",
        $"<< /Type /Pages /Kids {kids ?? "[3 0 R]"} /Count 1 /MediaBox [0 0 595 842] >>",
        "<< /Type /Page /Parent 2 0 R /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> /XObject << /X 6 0 R >> >> >>",
        $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        "<< /Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources << /XObject << /X 6 0 R >> >> /Length 6 >>\nstream\nq Q   \nendstream");

    /// <summary>A file of these objects, numbered from 1, with a right table of where they are. Characters are bytes.</summary>
    public static byte[] PdfOf(params string[] objects)
    {
        var text = new StringBuilder("%PDF-1.4\n");
        var at = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            at.Add(text.Length);
            text.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var table = text.Length;
        text.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in at) text.Append($"{offset:D10} 00000 n \n");
        text.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    /// <summary>A shortcut with a LinkInfo block pointing at a local path ([MS-SHLLINK]).</summary>
    public static byte[] Lnk(string target, bool unicode)
    {
        var header = new byte[0x4C];
        BitConverter.GetBytes(0x4C).CopyTo(header, 0);
        BitConverter.GetBytes(0x02u).CopyTo(header, 0x14); // HasLinkInfo

        var headerSize = unicode ? 0x24 : 0x1C;
        var volume = new byte[0x11];
        BitConverter.GetBytes(0x11).CopyTo(volume, 0);
        BitConverter.GetBytes(0x10).CopyTo(volume, 0x0C);

        var ansiPath = Encoding.Latin1.GetBytes(target + "\0");
        var ansiSuffix = new byte[] { 0 };
        var uniPath = unicode ? Encoding.Unicode.GetBytes(target + "\0") : [];
        var uniSuffix = unicode ? new byte[] { 0, 0 } : [];

        var volumeOffset = headerSize;
        var pathOffset = volumeOffset + volume.Length;
        var suffixOffset = pathOffset + ansiPath.Length;
        var uniPathOffset = suffixOffset + ansiSuffix.Length;
        var uniSuffixOffset = uniPathOffset + uniPath.Length;
        var size = uniSuffixOffset + uniSuffix.Length;

        var info = new byte[size];
        BitConverter.GetBytes(size).CopyTo(info, 0);
        BitConverter.GetBytes(headerSize).CopyTo(info, 4);
        BitConverter.GetBytes(1).CopyTo(info, 8); // VolumeIDAndLocalBasePath
        BitConverter.GetBytes(volumeOffset).CopyTo(info, 0x0C);
        BitConverter.GetBytes(pathOffset).CopyTo(info, 0x10);
        BitConverter.GetBytes(0).CopyTo(info, 0x14);
        BitConverter.GetBytes(suffixOffset).CopyTo(info, 0x18);
        if (unicode)
        {
            BitConverter.GetBytes(uniPathOffset).CopyTo(info, 0x1C);
            BitConverter.GetBytes(uniSuffixOffset).CopyTo(info, 0x20);
        }
        volume.CopyTo(info, volumeOffset);
        ansiPath.CopyTo(info, pathOffset);
        ansiSuffix.CopyTo(info, suffixOffset);
        uniPath.CopyTo(info, uniPathOffset);
        uniSuffix.CopyTo(info, uniSuffixOffset);

        return [.. header, .. info];
    }
}

public sealed class DocumentReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("midiora-tests-").FullName;

    private string Save(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    [Fact]
    public void Word_reads_only_the_first_pages()
    {
        var path = Save("a.docx", Samples.Docx("Voorblad", "Jansen BV KvK 12345678", "Pagina drie: geheim NL999999999B99"));

        var two = DocumentReader.ReadStart(path, pages: 2, maxBytes: 1_000_000)!;
        Assert.Contains("KvK 12345678", two);
        Assert.DoesNotContain("NL999999999B99", two);

        var one = DocumentReader.ReadStart(path, pages: 1, maxBytes: 1_000_000)!;
        Assert.DoesNotContain("12345678", one); // the cover page only: why the default is two
    }

    [Fact]
    public void Excel_resolves_shared_strings_and_numbers()
    {
        var text = DocumentReader.ReadStart(Save("b.xlsx", Samples.Xlsx("Klant", "Jansen BV")), 2, 1_000_000)!;
        Assert.Contains("Jansen BV", text);
        Assert.Contains("12345678", text);
    }

    [Fact]
    public void Too_large_corrupt_or_unknown_files_give_nothing()
    {
        Assert.Null(DocumentReader.ReadStart(Save("c.docx", Samples.Docx("x")), 2, maxBytes: 10));
        Assert.Null(DocumentReader.ReadStart(Save("d.docx", "not a zip"u8.ToArray()), 2, 1_000_000));
        Assert.Null(DocumentReader.ReadStart(Save("e.pdf", "%PDF-broken"u8.ToArray()), 2, 1_000_000));
        Assert.Null(DocumentReader.ReadStart(Save("f.exe", [1, 2, 3]), 2, 1_000_000));
    }

    [Fact]
    public void A_crafted_document_costs_no_more_than_the_pages_that_are_read()
    {
        // One text run of 15 million characters packs to a few dozen kilobytes; only the first pages are unpacked.
        var hugeRun = Samples.Docx("Jansen BV KvK 12345678 " + new string('x', 15_000_000));
        Assert.True(hugeRun.Length < 1_000_000);
        var word = DocumentReader.ReadStart(Save("h.docx", hugeRun), 2, 25_000_000);
        Assert.NotNull(word);
        Assert.Contains("12345678", word);
        Assert.True(word.Length <= 2 * DocumentReader.CharsPerPage);

        // Past 20 MB unpacked the part is not opened at all.
        var bomb = Samples.Docx("KvK 12345678 " + new string('x', 30_000_000));
        Assert.Equal(string.Empty, DocumentReader.ReadStart(Save("j.docx", bomb), 2, 25_000_000));

        var hugeCells = Samples.Xlsx("Jansen BV", new string('y', 5_000_000), new string('z', 5_000_000));
        var excel = DocumentReader.ReadStart(Save("i.xlsx", hugeCells), 2, 25_000_000);
        Assert.NotNull(excel);
        Assert.Contains("Jansen BV", excel);
        Assert.True(excel.Length < 100_000);
    }

    [Fact]
    public void Every_regex_stops_after_the_time_limit()
    {
        var found = 0;
        foreach (var type in typeof(DocumentReader).Assembly.GetTypes())
        foreach (var method in type.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
        {
            if (method.GetCustomAttributes(typeof(System.Text.RegularExpressions.GeneratedRegexAttribute), false).Length == 0) continue;
            var regex = (System.Text.RegularExpressions.Regex)method.Invoke(null, null)!;
            Assert.True(regex.MatchTimeout == TimeSpan.FromMilliseconds(DTO.RegexTimeout.Milliseconds), $"{type.FullName}.{method.Name}");
            found++;
        }
        Assert.True(found >= 8, $"Only {found} regexes found: the search itself is broken.");
    }

    [Fact]
    public void Xml_with_a_dtd_is_refused()
    {
        var evil = Samples.Zip(("word/document.xml",
            """<?xml version="1.0"?><!DOCTYPE x [<!ENTITY e SYSTEM "file:///c:/windows/win.ini">]><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>&e;</w:t></w:r></w:p></w:body></w:document>"""));
        Assert.Null(DocumentReader.ReadStart(Save("g.docx", evil), 2, 1_000_000));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shortcut_targets_are_read(bool unicode)
    {
        Assert.Equal(@"C:\Klanten\1043 Jansen BV\IB 2025.xlsx", LnkParser.TryGetTarget(Samples.Lnk(@"C:\Klanten\1043 Jansen BV\IB 2025.xlsx", unicode)));
    }

    [Fact]
    public void Broken_shortcuts_give_null()
    {
        var lnk = Samples.Lnk(@"C:\a.xlsx", unicode: true);
        Assert.Null(LnkParser.TryGetTarget(lnk.AsSpan(0, 0x50)));
        Assert.Null(LnkParser.TryGetTarget(new byte[200]));
    }

    [Fact]
    public void Scanner_finds_the_document_through_recent_files_and_collects_signals()
    {
        var recent = Directory.CreateDirectory(Path.Combine(_folder, "Recent")).FullName;
        var clientFolder = Directory.CreateDirectory(Path.Combine(_folder, "Klanten", "1043 Jansen BV")).FullName;
        var document = Path.Combine(clientFolder, "IB 2025.docx");
        File.WriteAllBytes(document, Samples.Docx("Voorblad", "KvK 12345678, piet@jansen.nl"));
        File.WriteAllBytes(Path.Combine(recent, "IB 2025.docx.lnk"), Samples.Lnk(document, unicode: true));

        var scanner = new DocumentScanner(new RecentDocuments(recent), new CaptureOptions(), () => true);
        var scan = scanner.Scan("IB 2025.docx - Word", CancellationToken.None);

        Assert.Equal(document, scan.Path);
        Assert.Contains("client:1043", scan.Signals);
        Assert.Contains("name:Jansen BV", scan.Signals);
        Assert.Contains("kvk:12345678", scan.Signals);
        Assert.Contains("domain:jansen.nl", scan.Signals);
    }

    [Fact]
    public void A_document_that_may_not_be_read_is_not_opened_and_its_name_and_path_still_count()
    {
        var clientFolder = Directory.CreateDirectory(Path.Combine(_folder, "Klanten", "1044 Smit BV")).FullName;
        var document = Path.Combine(clientFolder, "Brief 23456789.docx");
        File.WriteAllBytes(document, Samples.Docx("KvK 12345678"));
        var allowed = true;
        var scanner = new DocumentScanner(new OfficeRecentFiles(() => [$"[F00000000][T01DD858DB0FD34D0][O00000000]*{document}"]), new CaptureOptions(), () => allowed);
        string[] Found() => [.. scanner.Scan("Brief 23456789.docx - Word", CancellationToken.None).Signals.Distinct()];
        Assert.Contains("kvk:12345678", Found());

        allowed = false; // also not what was found before
        var scan = scanner.Scan("Brief 23456789.docx - Word", CancellationToken.None);
        Assert.Equal((document, true), (scan.Path, scan.Signals.Contains("client:1044")));
        Assert.DoesNotContain("kvk:12345678", scan.Signals);

        // Not even opened: another program that holds it for itself alone does not notice, and a later version is unread too.
        File.WriteAllBytes(document, Samples.Docx("KvK 87654321"));
        File.SetLastWriteTimeUtc(document, DateTime.UtcNow.AddHours(1));
        Assert.DoesNotContain(Found(), s => s.StartsWith("kvk:", StringComparison.Ordinal));
        allowed = true;
        Assert.Contains("kvk:87654321", Found()); // so it was not remembered as read either

        // Zero pages: off on this computer, whatever the firm set.
        var off = new DocumentScanner(new OfficeRecentFiles(() => []), new CaptureOptions { DocumentPages = 0 }, () => true);
        Assert.DoesNotContain(off.ScanFile(document, CancellationToken.None).Signals, s => s.StartsWith("kvk:", StringComparison.Ordinal));
    }

    [Fact]
    public void Office_recent_file_entries_give_the_path_and_when_it_was_opened()
    {
        var parsed = OfficeRecentFiles.Parse(@"[F00000000][T01DD858DB0FD34D0][O00000000]*C:\Klanten\1001 Jansen\Jaarrekening 2025.docx");
        Assert.Equal(@"C:\Klanten\1001 Jansen\Jaarrekening 2025.docx", parsed!.Value.Path);
        Assert.Equal(DateTime.FromFileTimeUtc(0x01DD858DB0FD34D0), parsed.Value.OpenedAt);

        Assert.Equal(@"\\server\klanten\x.xlsx", OfficeRecentFiles.Parse(@"[F00000000][T01DD858DB0FD34D0]*\\server\klanten\x.xlsx")!.Value.Path);
        Assert.Null(OfficeRecentFiles.Parse("[F00000000][T01DD858DB0FD34D0]*https://contoso.sharepoint.com/x.docx")); // cloud: no file
        Assert.Null(OfficeRecentFiles.Parse("no star"));
        Assert.Null(OfficeRecentFiles.Parse(null));
    }

    [Fact]
    public void Scanner_finds_the_document_through_Office_when_Windows_recent_items_are_off()
    {
        var emptyRecent = Directory.CreateDirectory(Path.Combine(_folder, "Recent-off")).FullName;
        var clientFolder = Directory.CreateDirectory(Path.Combine(_folder, "Klanten", "1002 Bakkerij De Vries VOF")).FullName;
        var document = Path.Combine(clientFolder, "Btw 2026.docx");
        File.WriteAllBytes(document, Samples.Docx("Btw-aangifte", "KvK 23456789"));
        var older = Path.Combine(_folder, "Btw 2026.docx"); // same name elsewhere, opened earlier

        var office = new OfficeRecentFiles(() =>
        [
            $"[F00000000][T01DD000000000000][O00000000]*{older}",
            $"[F00000000][T01DD858DB0FD34D0][O00000000]*{document}",
        ]);
        var scanner = new DocumentScanner(new DocumentLocators(new RecentDocuments(emptyRecent), office), new CaptureOptions(), () => true);
        var scan = scanner.Scan("Btw 2026 - Word", CancellationToken.None); // Word hides the extension

        Assert.Equal(document, scan.Path); // the most recently opened one
        Assert.Contains("client:1002", scan.Signals);
        Assert.Contains("kvk:23456789", scan.Signals);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
