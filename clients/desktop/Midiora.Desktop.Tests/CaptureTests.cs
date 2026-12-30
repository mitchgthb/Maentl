using DTO;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Core.Documents;

namespace Midiora.Desktop.Tests;

public sealed class RedactorTests
{
    [Theory]
    [InlineData("Aangifte 111222333.pdf", "Aangifte [bsn].pdf")]
    [InlineData("BSN 1112.22.333 Jansen", "BSN [bsn] Jansen")]
    [InlineData("Order 123456789", "Order 123456789")]   // fails the elfproef: not a BSN
    [InlineData("KvK 12345678", "KvK 12345678")]          // 8 digits
    public void Bsns_are_replaced(string input, string expected) => Assert.Equal(expected, Redactor.RedactBsns(input));

    [Fact]
    public void Url_query_strings_and_fragments_are_cut()
    {
        Assert.Equal("Portal https://mijn.example.nl/dossier - Edge",
            Redactor.Clean("Portal https://mijn.example.nl/dossier?token=abc&bsn=111222333#x - Edge", 500));
    }

    [Theory]
    [InlineData("Nieuw tabblad - Persoonlijk - Microsoft Edge [InPrivate]", true)]
    [InlineData("Google - Google Chrome (Incognito)", true)]
    [InlineData("Jansen IB 2025.xlsx - Excel", false)]
    public void Private_windows_are_recognised(string title, bool expected) => Assert.Equal(expected, Redactor.IsPrivateWindow(title));
}

public sealed class SignalExtractorTests
{
    [Fact]
    public void Finds_labelled_kvk_vat_and_mail()
    {
        var signals = SignalExtractor.FromText(
            "Jansen BV, KvK-nummer: 12345678, btw NL 123456789 B01. Contact piet@jansen.nl of p.jansen@gmail.com. Order 87654321.").ToList();

        Assert.Contains("kvk:12345678", signals);
        Assert.Contains("vat:NL123456789B01", signals);
        Assert.Contains("email:piet@jansen.nl", signals);
        Assert.Contains("domain:jansen.nl", signals);
        Assert.Contains("email:p.jansen@gmail.com", signals);
        Assert.DoesNotContain("domain:gmail.com", signals);   // free mail says nothing about the client
        Assert.DoesNotContain("kvk:87654321", signals);       // bare 8 digits are not a KvK number
    }

    [Fact]
    public void Client_numbers_and_names_come_from_folder_names()
    {
        var signals = SignalExtractor.FromPath(@"\\server\Klanten\1043 Jansen BV\2025\IB\Aangifte.pdf").ToList();
        Assert.Contains("client:1043", signals);
        Assert.Contains("name:Jansen BV", signals);
        Assert.DoesNotContain(signals, s => s.StartsWith("client:2025")); // a year is not a client
    }

    [Fact]
    public void Normalize_dedupes_ranks_limits_and_never_passes_a_bsn()
    {
        var many = Enumerable.Range(0, 40).Select(i => $"email:p{i}@x.nl")
            .Append("client:1043").Append("client:1043").Append("name:111222333").Append("kvk:12345678");
        var result = SignalExtractor.Normalize(many);

        Assert.Equal(SignalExtractor.MaxSignals, result.Count);
        Assert.Equal("client:1043", result[0]);
        Assert.Equal("kvk:12345678", result[1]);
        Assert.DoesNotContain("name:111222333", result);
    }
}

/// <summary>"Don't record a window" in the tray menu.</summary>
public sealed class PrivateWindowTests
{
    private readonly HashSet<WindowId> _open = [.. Enumerable.Range(1, 20).Select(i => W(i))];
    private static WindowId W(int handle, uint process = 7) => new(handle, process);
    private PrivateWindows Create() => new(_open.Contains);

    [Fact]
    public void Only_the_picked_window_is_private_and_until_it_is_taken_back()
    {
        var windows = Create();
        Assert.False(windows.Seen(W(1), "WINWORD"));
        Assert.False(windows.Seen(W(2), "WINWORD")); // the same program

        windows.Set(W(1), true);
        Assert.True(windows.Seen(W(1), "WINWORD"));
        Assert.False(windows.Seen(W(2), "WINWORD"));
        Assert.Equal([(W(2), "WINWORD", false), (W(1), "WINWORD", true)], windows.List());

        windows.Set(W(1), false);
        Assert.False(windows.Seen(W(1), "WINWORD"));
        Assert.Equal(0, windows.Count);
    }

    [Fact]
    public void A_closed_window_is_forgotten_and_another_that_gets_its_number_is_not_private()
    {
        var windows = Create();
        windows.Seen(W(1), "WINWORD");
        windows.Set(W(1), true);
        _open.Remove(W(1));
        _open.Add(W(1, process: 8));
        Assert.False(windows.Seen(W(1, process: 8), "EXCEL"));
        Assert.Equal([(W(1, 8), "EXCEL", false)], windows.List());

        windows.Set(W(1), true); // the menu was still open on the old one
        Assert.Equal(0, windows.Count);
    }

    [Fact]
    public void The_menu_stays_short_and_a_private_window_never_drops_out_of_it()
    {
        var windows = Create();
        windows.Seen(W(1), "Signal");
        windows.Set(W(1), true);
        for (var i = 2; i <= 20; i++) windows.Seen(W(i), "EXCEL");
        windows.Seen(W(20), "EXCEL");
        windows.Seen(W(3), "explorer", offer: false); // the taskbar, on the way to the menu
        var list = windows.List();
        Assert.Equal(PrivateWindows.Offered + 1, list.Count);
        Assert.Equal(W(20), list[0].Window);
        Assert.Equal((W(1), "Signal", true), list[^1]);
        Assert.True(windows.Seen(W(1), "Signal"));
    }
}

public sealed class SegmenterTests
{
    private static readonly DateTime T0 = new(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc);
    private static readonly CaptureOptions Options = new() { ExcludedApps = ["Spotify"] };

    private static ForegroundSample At(int seconds, string? app, string? title, int idleSeconds = 0) =>
        new(T0.AddSeconds(seconds), app, title, TimeSpan.FromSeconds(idleSeconds));

    [Fact]
    public void A_window_change_closes_the_block()
    {
        var s = new ActivitySegmenter(Options);
        Assert.Null(s.Add(At(0, "EXCEL", "A.xlsx - Excel")));
        Assert.Null(s.Add(At(30, "EXCEL", "A.xlsx - Excel")));
        var closed = s.Add(At(60, "WINWORD", "B.docx - Word"));

        Assert.NotNull(closed);
        Assert.Equal("EXCEL", closed!.App);
        Assert.Equal(TimeSpan.FromSeconds(60), closed.Length);
        Assert.Equal("WINWORD", s.Current!.App);
    }

    [Fact]
    public void Idle_ends_the_block_when_input_stopped()
    {
        var s = new ActivitySegmenter(Options);
        s.Add(At(0, "EXCEL", "A.xlsx - Excel"));
        s.Add(At(100, "EXCEL", "A.xlsx - Excel"));
        var closed = s.Add(At(300, "EXCEL", "A.xlsx - Excel", idleSeconds: 150)); // last input at 150 s

        Assert.Equal(T0.AddSeconds(150), closed!.EndedAt);
        Assert.Null(s.Current);
    }

    [Fact]
    public void Flicker_excluded_apps_and_long_blocks()
    {
        var s = new ActivitySegmenter(Options);
        s.Add(At(0, "EXCEL", "A"));
        Assert.Null(s.Add(At(1, "explorer", "B")));       // 1 s of Excel: too short, dropped
        Assert.NotNull(s.Add(At(10, "Spotify", "Song")));  // explorer closed (9 s), Spotify not started
        Assert.Null(s.Current);

        s.Add(At(20, "EXCEL", "A"));
        var split = s.Add(At(20 + 30 * 60, "EXCEL", "A"));  // reaches the 30-minute maximum
        Assert.NotNull(split);
        Assert.Equal("EXCEL", s.Current!.App);             // and goes on in a new block
    }

    [Fact]
    public void The_firms_programs_are_not_recorded_from_the_next_second()
    {
        IReadOnlyList<string> firm = [];
        var s = new ActivitySegmenter(new CaptureOptions(), null, app => AppNames.IsOn(firm, app));
        s.Add(At(0, "Signal", "Mam"));
        Assert.Equal("Signal", s.Current!.App);

        firm = ["signal"]; // the list arrives while the program is open
        Assert.NotNull(s.Add(At(10, "Signal", "Mam"))); // what waits is removed before sending (SyncTests)
        Assert.Null(s.Current);
        Assert.Null(s.Add(At(20, "SIGNAL", "Mam")));
        Assert.Null(s.Current);
        s.Add(At(30, "SignalViewer", "A")); // only the exact name
        Assert.NotNull(s.Current);
    }

    [Theory]
    [InlineData("Signal", "signal")]
    [InlineData(" Signal.EXE ", "signal")]
    [InlineData(@"""C:\Program Files\Signal\Signal.exe""", "signal")]
    [InlineData("WhatsApp.Root", "whatsapp.root")]
    [InlineData(null, "")]
    public void Program_names_have_one_spelling(string? typed, string name) => Assert.Equal(name, AppNames.Normalize(typed));

    [Fact]
    public void Requests_are_cleaned_and_hashed_stably()
    {
        var block = new WorkBlock { App = "EXCEL", Title = "Aangifte 111222333.xlsx - Excel", StartedAt = T0, EndedAt = T0.AddMinutes(5), DocumentPath = @"C:\Klanten\1043 Jansen\a.xlsx" };
        block.AddSignals(["client:1043", "client:1043"]);
        var device = Guid.NewGuid();

        var first = ActivitySegmenter.ToRequest(block, device);
        var again = ActivitySegmenter.ToRequest(block, device);

        Assert.Equal("Aangifte [bsn].xlsx - Excel", first.Title);
        Assert.Equal(["client:1043"], first.Signals!);
        Assert.Equal(first.ContentHash, again.ContentHash); // a retry is recognised as a duplicate
        Assert.Matches("^[0-9a-f]{64}$", first.ContentHash!);
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("MSEDGE")]
    [InlineData("firefox")]
    [InlineData("unknownbrowser")] // registered with Windows, not on the built-in list
    public void Browsers_keep_only_the_app_and_time(string app)
    {
        var s = new ActivitySegmenter(new CaptureOptions { BrowserApps = ["UnknownBrowser"] });
        s.Add(At(0, app, "Mijn bloeduitslag - huisarts.nl"));
        Assert.Null(s.Current!.Title); // gone before the document lookup sees the block

        Assert.Null(s.Add(At(30, app, "Vacatures"))); // another page is the same block: not even the switch shows
        var closed = s.Add(At(60, "EXCEL", "A.xlsx - Excel"));

        var request = ActivitySegmenter.ToRequest(closed!, Guid.NewGuid());
        Assert.Equal(app, request.App);
        Assert.Equal(TimeSpan.FromSeconds(60), request.EndedAt - request.StartedAt);
        Assert.Null(request.Title);
        Assert.Null(request.Reference);
        Assert.Null(request.Signals);
        Assert.Equal("A.xlsx - Excel", s.Current!.Title); // other programs keep their title
    }

    [Fact]
    public void Private_windows_keep_only_the_app_and_time()
    {
        var block = new WorkBlock { App = "msedge", Title = "Bank - Microsoft Edge [InPrivate]", StartedAt = T0, EndedAt = T0.AddMinutes(2) };
        block.AddSignals(["domain:bank.nl"]);
        var request = ActivitySegmenter.ToRequest(block, Guid.NewGuid());

        Assert.Null(request.Title);
        Assert.Null(request.Signals);
        Assert.Equal("msedge", request.App);
    }
}

public sealed class TitleParserTests
{
    [Theory]
    [InlineData("Jansen IB 2025.xlsx - Excel", "Jansen IB 2025.xlsx")]
    [InlineData("Aangifte.docx [Compatibiliteitsmodus] - Word", "Aangifte.docx")]
    [InlineData("*notes.txt - Notepad", "notes.txt")]
    [InlineData("Jaarrekening 2025 - Opgeslagen - Word", "Jaarrekening 2025")]
    [InlineData("Brief.pdf - Adobe Acrobat Reader (64-bit)", "Brief.pdf")]
    [InlineData("Inbox", null)]
    [InlineData("", null)]
    public void Document_names_from_titles(string title, string? expected) => Assert.Equal(expected, TitleParser.DocumentName(title));
}
