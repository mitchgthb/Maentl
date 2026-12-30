using DTO;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Core.Documents;

namespace Midiora.Desktop.Tests;

public sealed class BrowserPdfTests
{
    private static readonly DateTime T0 = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>The recently opened files, by name.</summary>
    private sealed class Recent(params string[] paths) : IDocumentLocator
    {
        public int Asked { get; private set; }

        public string? Find(string documentName)
        {
            Asked++;
            return paths.FirstOrDefault(p => p.EndsWith(@"\" + documentName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static readonly string[] Files =
    [
        @"K:\Klanten\1043 Jansen BV\Aanslag 2025.pdf",
        @"\\server\klanten\1002 Bakker\Bakker - IB 2025.pdf",
        @"C:\Users\test\Downloads\bloeduitslag.pdf",
        @"C:\Users\test\Downloads2\offerte.pdf",
        @"C:\Klanten\brief.docx",
    ];

    private static BrowserPdfs Pdfs(IDocumentLocator? recent = null, TimeProvider? clock = null) =>
        new(recent ?? new Recent(Files), [@"C:\Users\test\Downloads"], clock);

    [Theory]
    [InlineData("Aanslag 2025.pdf - Persoonlijk - Microsoft\u200B Edge", 0)]
    [InlineData("Aanslag 2025.pdf en nog 2 pagina's - Persoonlijk - Microsoft\u200B Edge", 0)]
    [InlineData("AANSLAG 2025.PDF - Google Chrome", 0)]
    [InlineData("Voorlopige aanslag - Aanslag 2025.pdf — Mozilla Firefox", 0)] // the document's own title first
    [InlineData("Bakker - IB 2025.pdf - Google Chrome", 1)]                     // a dash in the name
    [InlineData("offerte.pdf - Google Chrome", 3)]                              // "Downloads2" is not the download folder
    [InlineData("bloeduitslag.pdf - Google Chrome", null)]                      // download folder: the browser may have listed it itself
    [InlineData("Aanslag 2025.pdf - Microsoft Edge [InPrivate]", null)]
    [InlineData("Onbekend.pdf - Google Chrome", null)]
    [InlineData("Aanslag 2025.pdfx - Google Chrome", null)]
    [InlineData("Aanslag 2025 - Google Chrome", null)]
    [InlineData("brief.docx - Google Chrome", null)]
    [InlineData("Mijn bloeduitslag - huisarts.nl", null)]
    [InlineData(".pdf", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_a_recently_opened_pdf_outside_the_download_folder_matches(string? title, int? file) =>
        Assert.Equal(file is { } i ? Files[i] : null, Pdfs().Find(title));

    [Fact]
    public void The_answer_is_kept_while_the_title_stays_and_a_crafted_title_costs_little()
    {
        var recent = new Recent(Files);
        var pdfs = Pdfs(recent);
        for (var i = 0; i < 100; i++) pdfs.Find("Onbekend.pdf - Google Chrome");
        Assert.Equal(1, recent.Asked);

        recent = new Recent(Files);
        Assert.Null(Pdfs(recent).Find(string.Concat(Enumerable.Repeat("a - b.pdf ", 100))));
        Assert.InRange(recent.Asked, 1, 12);
    }

    [Fact]
    public void An_unreadable_list_of_recent_files_gives_nothing() => Assert.Null(Pdfs(new Broken()).Find("Aanslag 2025.pdf - Google Chrome"));

    private sealed class Broken : IDocumentLocator
    {
        public string? Find(string documentName) => throw new UnauthorizedAccessException();
    }

    [Fact]
    public void The_file_is_recorded_and_the_next_page_is_not()
    {
        var s = new ActivitySegmenter(new CaptureOptions(), Pdfs().Find);
        s.Add(new ForegroundSample(T0, "msedge", "Aanslag 2025.pdf - Persoonlijk - Microsoft Edge", TimeSpan.Zero));
        var pdf = s.Add(new ForegroundSample(T0.AddMinutes(5), "msedge", "Vacatures - Persoonlijk - Microsoft Edge", TimeSpan.Zero));
        var page = s.Add(new ForegroundSample(T0.AddMinutes(8), "EXCEL", "A.xlsx - Excel", TimeSpan.Zero));

        var sent = ActivitySegmenter.ToRequest(pdf!, Guid.NewGuid());
        Assert.Equal(("msedge", "Aanslag 2025.pdf", Files[0]), (sent.App, sent.Title, sent.Reference)); // the file name, not the window title
        Assert.True(Browsers.IsLocalPdf(sent.Title, sent.Reference)); // the server keeps it

        var other = ActivitySegmenter.ToRequest(page!, Guid.NewGuid());
        Assert.Equal(("msedge", null, null), (other.App, other.Title, other.Reference));
    }

    [Fact]
    public void A_bsn_in_the_file_name_is_removed_and_the_file_still_counts()
    {
        const string path = @"K:\Klanten\1043 Jansen\Aangifte 111222333.pdf";
        var s = new ActivitySegmenter(new CaptureOptions(), Pdfs(new Recent(path)).Find);
        s.Add(new ForegroundSample(T0, "chrome", "Aangifte 111222333.pdf - Google Chrome", TimeSpan.Zero));
        var sent = ActivitySegmenter.ToRequest(s.Flush(T0.AddMinutes(1))!, Guid.NewGuid());

        Assert.Equal("Aangifte [bsn].pdf", sent.Title);
        Assert.True(Browsers.IsLocalPdf(sent.Title, sent.Reference));
    }

    [Fact]
    public void A_known_path_gives_the_client_from_its_folder()
    {
        var scan = new DocumentScanner(new Recent(), new CaptureOptions(), () => true).ScanFile(Files[0], TestContext.Current.CancellationToken);
        Assert.Equal(Files[0], scan.Path);
        Assert.Contains("client:1043", scan.Signals);
    }

    [Theory]
    [InlineData("a.pdf", @"C:\x\a.pdf", true)]
    [InlineData("a.pdf", @"\\server\x\a.pdf", true)]
    [InlineData("a.pdf - Microsoft Edge", @"C:\x\a.pdf", false)]
    [InlineData("Uitslag", @"C:\x\a.pdf", false)]
    [InlineData("a.pdf", @"C:\x\bla.pdf", false)]
    [InlineData("a.pdf", "https://huisarts.example/a.pdf", false)]
    [InlineData("a.pdf", @"C:\https://huisarts.example\a.pdf", false)]
    [InlineData("a.pdf", null, false)]
    [InlineData(null, @"C:\x\a.pdf", false)]
    public void The_shared_rule_accepts_only_a_file_and_its_own_name(string? title, string? reference, bool expected) =>
        Assert.Equal(expected, Browsers.IsLocalPdf(title, reference));
}
