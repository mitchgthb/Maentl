using System.Text;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Core.Documents;
using Midiora.Fuzzing;

namespace Midiora.Desktop.Tests;

/// <summary>
/// Thousands of damaged documents and shortcuts. The tray app opens whatever its user opens, also a mail
/// attachment, so no file may crash it, keep it busy or fill the memory. Unreadable means: nothing found.
/// </summary>
public abstract class DamagedFiles : IDisposable
{
    protected readonly string _folder = Directory.CreateTempSubdirectory("midiora-fuzz-").FullName;

    protected void Read(byte[] file, string extension)
    {
        var path = Path.Combine(_folder, $"{Environment.CurrentManagedThreadId}{extension}");
        File.WriteAllBytes(path, file);
        var text = DocumentReader.ReadStart(path, 3, 25 * 1024 * 1024);
        Assert.True(text is null || text.Length <= DocumentReader.MaxChars, $"{text?.Length} characters");
        Assert.True(SignalExtractor.Normalize(SignalExtractor.FromText(text)).Count <= SignalExtractor.MaxSignals);
    }

    protected static byte[] Office(Random r, byte[] f) => Fuzzer.Package(r, f, Fuzzer.OfficeWords);

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}

// One class per kind of file: classes run side by side.
public sealed class DamagedWordTests : DamagedFiles
{
    [Fact]
    public void Damaged_Word_files() => Assert.True(Fuzzer.Run("docx", [Samples.Docx("Voorblad", "Jansen BV KvK 12345678, piet@jansen.nl", "Drie")], Office, f => Read(f, ".docx"), 1_000) > 900);
}

public sealed class DamagedExcelTests : DamagedFiles
{
    [Fact]
    public void Damaged_Excel_files() => Assert.True(Fuzzer.Run("xlsx", [Samples.Xlsx("Klant", "Jansen BV", "NL123456789B01")], Office, f => Read(f, ".xlsx"), 1_000) > 900);

    [Fact]
    public void Damaged_PowerPoint_files() => Assert.True(Fuzzer.Run("pptx",
        [Samples.Zip(("ppt/slides/slide1.xml", "<p><t>KvK 12345678</t></p>"), ("ppt/slides/slide2.xml", "<p><t>Twee</t></p>"))], Office, f => Read(f, ".pptx"), 1_000) > 900);
}

public sealed class DamagedPdfTests : DamagedFiles
{
    [Fact]
    public void Damaged_PDF_files() => Assert.True(Fuzzer.Run("pdf", [Samples.Pdf(false), Samples.Pdf(true), Samples.PdfObjects()],
        (r, f) => r.Next(3) == 0 ? Fuzzer.Bytes(r, f) : Fuzzer.Words(r, f, PdfWords), f => Read(f, ".pdf"), 1_500) > 1_400);


    private static readonly string[] PdfWords =
    [
        "<<", ">>", "[", "]", "(", ")", "<", ">", "/Kids", "/Parent 1 0 R", "/Kids [2 0 R]", "/Contents 4 0 R", "/Length 99999999", "/Filter /FlateDecode", "/Filter [/FlateDecode /FlateDecode]",
        "/Filter /LZWDecode", "/Filter /ASCII85Decode", "/Filter /RunLengthDecode", "/DecodeParms << /Predictor 12 /Columns 2147483647 >>", "/Encrypt 1 0 R", "/Type /ObjStm", "/Type /XRef", "/Prev 0", "/Root 1 0 R",
        "endobj", "endstream", "stream\n", "xref\n", "trailer\n", "startxref\n0\n", "1 0 R ", "2 0 R ", "3 0 R ", "4 0 R ", "5 0 R ", "q ", "Q ", "BT ", "ET ", "/X Do ", "Tj ", "/F1 1e30 Tf ", "%", "\\", "/Count 2147483647",
    ];
}

public sealed class DamagedShortcutAndTitleTests
{
    [Fact]
    public void Damaged_shortcuts() => Assert.True(Fuzzer.Run("lnk", [Samples.Lnk(@"C:\Klanten\1043 Jansen\a.xlsx", false), Samples.Lnk(@"C:\Klanten\é.xlsx", true)],
        Fuzzer.Bytes, f => LnkParser.TryGetTarget(f), 20_000) > 19_000);

    [Fact]
    public void Damaged_window_titles()
    {
        string[] words = [" - ", " – ", " | ", ".pdf", ".pdf ", "*", "[Read-Only]", "[", "(", "KvK ", "kvk nummer", "NL", "B01", "@", ".", "a@b.nl", "1043 Jansen", "\\", "/", ":", "111222333", "InPrivate", "https://x?y", "%", "-"];
        var pdfs = new BrowserPdfs(new Nothing(), [@"C:\Downloads"]);
        Assert.True(Fuzzer.Run("titles",
            [.. new[] { "Jansen IB 2025.xlsx - Excel", "* 1043 Jansen BV - Opgeslagen - Word", "KvK 12345678 piet@jansen.nl NL123456789B01 - IB.pdf en nog 2 - Microsoft Edge" }.Select(Encoding.Latin1.GetBytes)],
            (r, f) => Fuzzer.Words(r, f, words), f =>
            {
                var title = Encoding.Latin1.GetString(f);
                if (title.Length > 1024) title = title[..1024]; // as Native.Foreground
                TitleParser.DocumentName(title);
                SignalExtractor.Normalize([.. SignalExtractor.FromText(title), .. SignalExtractor.FromPath(title)]);
                Redactor.Clean(title, 500);
                lock (pdfs) pdfs.Find(title);
                OfficeRecentFiles.Parse(title);
            }, 10_000) > 9_000);
    }

    private sealed class Nothing : IDocumentLocator
    {
        public string? Find(string documentName) => null;
    }
}

public sealed class DocumentsMadeToBreakTests : DamagedFiles
{
    // ---------- Documents made to break their reader, that got through before ----------

    private string? ReadApart(string name, byte[] file)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, file);
        return DocumentProcess.ReadStart(path, 3, 25 * 1024 * 1024, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_good_document_is_read_in_the_second_process()
    {
        Assert.Contains("KvK 12345678", ReadApart("Müller é.pdf", Samples.Pdf(true)), StringComparison.Ordinal);
        Assert.Contains("Café 漢字", ReadApart("a.docx", Samples.Docx("Café 漢字")), StringComparison.Ordinal);
        Assert.Null(ReadApart("a.pdf", "%PDF-broken"u8.ToArray()));
        Assert.Null(ReadApart("a.exe", [1, 2, 3]));
    }

    /// <summary>Thirty thousand page lists inside each other: a stack overflow, which ended the tray app.</summary>
    [Fact]
    public void A_PDF_that_overflows_the_stack_ends_only_the_second_process() =>
        Assert.Null(ReadApart("deep.pdf", Samples.PdfOf([
            "<< /Type /Catalog /Pages 2 0 R >>",
            .. Enumerable.Range(2, 30_000).Select(i => $"<< /Type /Pages /Kids [{i + 1} 0 R] /Count 1 >>"),
            "<< /Type /Page /MediaBox [0 0 9 9] >>"])));

    /// <summary>Twelve drawings that each draw the next one ten times, 3 kB: years of work.</summary>
    [Fact]
    public void A_PDF_that_never_ends_is_stopped()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(ReadApart("endless.pdf", Samples.PdfOf([
            "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 595 842] >>",
            "<< /Type /Page /Parent 2 0 R /Contents 4 0 R /Resources << /XObject << /X 5 0 R >> >> >>", "<< /Length 5 >>\nstream\n/X Do\nendstream",
            .. Enumerable.Range(5, 12).Select(i => $"<< /Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources << /XObject << /X {i + 1} 0 R >> >> /Length 60 >>\nstream\n{string.Concat(Enumerable.Repeat("/X Do ", 10))}\nendstream"),
            "<< /Type /XObject /Subtype /Form /BBox [0 0 9 9] /Length 3 >>\nstream\nq Q\nendstream"])));
        Assert.InRange(watch.Elapsed, DocumentProcess.MaxTime - TimeSpan.FromSeconds(1), DocumentProcess.MaxTime + TimeSpan.FromSeconds(8));
    }

    /// <summary>One cell text used 750 times: 24 million characters to search, from a file of half a kilobyte.</summary>
    [Fact]
    public void A_workbook_gives_no_more_text_than_is_needed()
    {
        var file = Samples.Zip(("xl/sharedStrings.xml", $"<sst><si><t>{string.Concat(Enumerable.Repeat("a@b", 10_900))}</t></si></sst>"),
            ("xl/worksheets/sheet1.xml", $"<w><sheetData><row>{string.Concat(Enumerable.Repeat("<c t=\"s\"><v>0</v></c>", 750))}</row></sheetData></w>"));
        Read(file, ".xlsx");
    }

    /// <summary>Kept the reader busy for minutes.</summary>
    [Fact]
    public void A_tag_with_a_million_attributes_is_given_up_at_once()
    {
        var file = Samples.Zip(("word/document.xml", $"<d {string.Join(' ', Enumerable.Range(0, 1_500_000).Select(i => $"a{i}=\"\""))}/>"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Read(file, ".docx");
        Assert.True(watch.Elapsed < DocumentProcess.MaxTime, $"{watch.Elapsed}"); // a second or two; more when all tests run at once
    }

    /// <summary>Word keeps a copy of a drawing, such as a letterhead, in one attribute.</summary>
    [Fact]
    public void A_Word_file_with_a_drawing_in_a_tag_is_still_read() =>
        Assert.Contains("12345678", ReadApart("letter.docx", Samples.Zip(("word/document.xml",
            $"<d><shape gfxdata=\"{new string('A', 800_000)}\"/><p><t>KvK 12345678</t></p></d>"))), StringComparison.Ordinal);
}
