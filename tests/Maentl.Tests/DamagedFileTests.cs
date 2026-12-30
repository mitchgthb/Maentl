using System.Text;
using BL;
using BL.Import;
using DTO;
using Maentl.Tests.Integration;
using Midiora.Fuzzing;

namespace Maentl.Tests;

/// <summary>
/// Thousands of damaged uploads. A reader may refuse a file with a message (DomainException) and nothing else:
/// anything else would be a server error, and a file that takes long or fills the memory stops everyone.
/// </summary>
public class DamagedFileTests
{
    private static readonly string[] ClientRow = ["1001", "Jansen BV", "12345678", "NL123456789B01", "jansen.nl, x.nl", "Piet", "piet@jansen.nl", "0201234567"];
    private static readonly string[] ClientHeader = ["klantnummer", "naam", "kvk", "btw", "domeinen", "contactpersoon", "email", "telefoon"];
    private static readonly string[] NotesHeader = ["datum", "van", "tot", "klant", "wat"];
    private static readonly string[] NotesRow = ["28-12-2026", "9:30", "10:45", "1001", "Aangifte"];
    private static readonly string[] CsvWords =
        [";", ",", "\t", "\"", "\"\"", "\r\n", "\n", "\r", "\xEF\xBB\xBF", "\0", "klantnummer", "datum", "29-3-2026;2:30;3:30;1001", "46384.5", "0.9999999", "1e400", "31-12-9999", "\x85", "=cmd|' /C calc'!A0"];
    private static readonly NotesClient[] Clients = [new(Guid.NewGuid(), "1001", "Jansen BV"), new(Guid.NewGuid(), "1002", "Smit")];

    private static void Read(byte[] file, string name)
    {
        try
        {
            var table = TableReader.Read(new MemoryStream(file), name);
            Assert.True(table.Rows.Count <= TableReader.MaxRows && table.Headers.Count <= TableReader.MaxColumns);
            Assert.All(table.Rows.Take(50), row => Assert.Equal(table.Headers.Count, row.Count));
            NotesReader.Read(table, Clients);
        }
        catch (DomainException) { /* refused with a message */ }
    }

    [Fact]
    public void Damaged_workbooks_are_read_or_refused() => Assert.True(Fuzzer.Run("xlsx",
        [
            XlsxBuilder.Build([ClientHeader, ClientRow, ClientRow]), XlsxBuilder.Build([NotesHeader, NotesRow, ["46384", "0.4", "0.5", "Smit", ""]]),
            InputLimitsTests.Workbook("<si><t>datum</t></si><si><r><t>van</t></r></si><si><t>tot</t></si><si><t>klant</t></si>",
                """<row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>2</v></c><c r="D1" t="s"><v>3</v></c></row><row r="2"><c r="A2"><v>46384</v></c><c r="B2" t="b"><v>1</v></c></row>"""),
        ],
        (r, f) => Fuzzer.Package(r, f, Fuzzer.OfficeWords), f => Read(f, "x.xlsx"), files: 4_000) > 3_000);

    [Fact]
    public void Damaged_csv_files_are_read_or_refused() => Assert.True(Fuzzer.Run("csv",
        new[] { (ClientHeader, ClientRow), (NotesHeader, NotesRow) }.SelectMany(t => new[] { ";", ",", "\t" }
            .Select(d => Encoding.UTF8.GetBytes(string.Join(d, t.Item1) + "\r\n" + string.Join(d, t.Item2) + "\r\n\"" + string.Join($"\"{d}\"", t.Item2) + "\"\r\n"))).ToList(),
        (r, f) => Fuzzer.Words(r, f, CsvWords), f => Read(f, "x.csv"), files: 6_000) > 5_000);

    // ---------- Files made to cost a lot, that got through before ----------

    private static string Repeat(string text, int times) => string.Concat(Enumerable.Repeat(text, times));

    /// <summary>One tag with two million attributes, 5 MB as a file: kept the server busy for minutes.</summary>
    [Fact]
    public void A_tag_with_millions_of_attributes_is_refused_at_once()
    {
        var sheet = Workbook($"<worksheet {string.Join(' ', Enumerable.Range(0, 2_000_000).Select(i => $"a{i}=\"\""))}/>");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<DomainException>(() => TableReader.ReadXlsx(new MemoryStream(sheet)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"{watch.Elapsed}");
    }

    /// <summary>The same cell two million times in 57 kB: used 16 GB of memory in passing.</summary>
    [Fact]
    public void More_cells_than_a_sheet_can_have_are_refused()
    {
        var sheet = Workbook($"<worksheet><sheetData><row>{Repeat("<c><v>1</v></c>", 2_000_000)}</row></sheetData></worksheet>");
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<DomainException>(() => TableReader.ReadXlsx(new MemoryStream(sheet)));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 300L * 1024 * 1024);
    }

    /// <summary>The longest cell Excel can save, all of it characters that take five bytes in the file.</summary>
    [Fact]
    public void The_longest_possible_cell_is_still_read()
    {
        var table = TableReader.ReadXlsx(new MemoryStream(XlsxBuilder.Build([["naam"], [new string('&', 32_767)]])));
        Assert.Equal(32_767, table.Rows[0][0].Length);
    }

    private static byte[] Workbook(string sheet)
    {
        using var buffer = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            XlsxBuilder.Write(zip, "xl/worksheets/sheet1.xml", sheet);
        return buffer.ToArray();
    }
}
