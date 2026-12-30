using System.ComponentModel.DataAnnotations;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BL;
using BL.Import;
using DTO;
using Maentl.Tests.Integration;

namespace Maentl.Tests;

/// <summary>
/// Limits that keep crafted input from tying up the server: every regular expression stops after a
/// fixed time, and uploaded files cannot grow past fixed sizes once read. These tests also guard the
/// rule for code written later: a regex without the time limit, or one built at run time, fails here.
/// </summary>
public partial class InputLimitsTests
{
    private static readonly Assembly[] OurAssemblies =
        [typeof(TableReader).Assembly, typeof(TextPatterns).Assembly, typeof(Maentl.Infrastructure.AppExceptionHandler).Assembly];

    [Fact]
    public void Every_regex_stops_after_the_time_limit()
    {
        var found = 0;
        foreach (var type in OurAssemblies.SelectMany(a => a.GetTypes()))
        foreach (var member in type.GetMembers(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (member.GetCustomAttribute<GeneratedRegexAttribute>() is null) continue;
            var regex = member switch
            {
                MethodInfo m => (Regex)m.Invoke(null, null)!,
                PropertyInfo p => (Regex)p.GetValue(null)!,
                _ => throw new InvalidOperationException(member.Name),
            };
            Assert.True(regex.MatchTimeout == TimeSpan.FromMilliseconds(RegexTimeout.Milliseconds),
                $"{type.FullName}.{member.Name} has no time limit: use RegexTimeout.Milliseconds.");
            found++;
        }
        Assert.True(found >= 10, $"Only {found} regexes found: the search itself is broken.");

        // A regex kept in a field, however it was made ("new(...)" without the name is easy to overlook in the source).
        foreach (var field in OurAssemblies.SelectMany(a => a.GetTypes()).Where(t => t.Namespace?.StartsWith("System", StringComparison.Ordinal) != true && !t.ContainsGenericParameters)
                     .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                     .Where(f => typeof(Regex).IsAssignableFrom(f.FieldType)))
            Assert.True(field.GetValue(null) is Regex { MatchTimeout.TotalMilliseconds: > 0 and <= RegexTimeout.Milliseconds },
                $"{field.DeclaringType!.FullName}.{field.Name} has no time limit: use a [GeneratedRegex] with RegexTimeout.Milliseconds.");

        // Shapes checked on requests (DataAnnotations) have their own limit, which must never be switched off.
        foreach (var property in typeof(TextPatterns).Assembly.GetTypes().SelectMany(t => t.GetProperties()))
        foreach (var check in property.GetCustomAttributes<RegularExpressionAttribute>())
            Assert.True(check.MatchTimeoutInMilliseconds is > 0 and <= 2000, $"{property.DeclaringType}.{property.Name}");
    }

    [GeneratedRegex(@"\bnew\s+(System\.Text\.RegularExpressions\.)?Regex\s*\(|\bRegex\s*\.\s*(IsMatch|Match|Matches|Replace|Split|Count|EnumerateMatches|EnumerateSplits)\s*\(",
        RegexOptions.None, RegexTimeout.Milliseconds)]
    private static partial Regex RunTimeRegex();

    [Fact]
    public void Regexes_are_only_made_at_compile_time()
    {
        // A [GeneratedRegex] carries its time limit and is checked above; a regex built while running is not.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Maentl.sln"))) root = root.Parent!;
        string[] skipped = ["bin", "obj", "node_modules", ".claude", ".git", "tests", "TestResults", "Midiora.Desktop.Tests"];

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root.FullName, "*.cs", SearchOption.AllDirectories))
        {
            var parts = Path.GetRelativePath(root.FullName, file).Split(Path.DirectorySeparatorChar);
            if (parts.Any(p => skipped.Contains(p, StringComparer.OrdinalIgnoreCase))) continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (RunTimeRegex().IsMatch(lines[i])) offenders.Add($"{Path.GetRelativePath(root.FullName, file)}:{i + 1}");
        }
        Assert.True(offenders.Count == 0, "Use a [GeneratedRegex] with RegexTimeout.Milliseconds instead: " + string.Join(", ", offenders));
    }

    [Fact]
    public void A_crafted_pattern_input_ends_in_a_timeout_not_a_hung_thread()
    {
        // The classic catastrophic pattern, with our limit: it gives up instead of running for hours.
        var evil = new Regex("^(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(RegexTimeout.Milliseconds));
        var started = DateTime.UtcNow;
        Assert.Throws<RegexMatchTimeoutException>(() => evil.IsMatch(new string('a', 40) + "!"));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    // ---------- Uploaded client lists ----------

    internal static byte[] Workbook(string sharedStrings, string sheetData)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            XlsxBuilder.Write(zip, "xl/sharedStrings.xml", $"""<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">{sharedStrings}</sst>""");
            XlsxBuilder.Write(zip, "xl/worksheets/sheet1.xml", $"""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>{sheetData}</sheetData></worksheet>""");
        }
        return buffer.ToArray();
    }

    [Fact]
    public void Xlsx_as_Excel_saves_it_with_shared_strings_and_numbers()
    {
        // Excel stores text once in sharedStrings.xml and refers to it by number; numbers are plain values.
        var xlsx = Workbook(
            """<si><t>klantnummer</t></si><si><t>naam</t></si><si><t xml:space="preserve">Jansen BV</t><rPh><t>ヤンセン</t></rPh></si><si/><si><r><t>Smit </t></r><r><t>&amp; Zn</t></r></si>""",
            """<row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>3</v></c></row>""" +
            """<row r="2"><c r="A2"><v>1001</v></c><c r="B2" t="s"><v>2</v></c></row>""" +
            """<row r="3"><c r="A3"><v>1002</v></c><c r="B3" t="s"><v>4</v></c></row>""");
        var table = TableReader.ReadXlsx(new MemoryStream(xlsx));
        Assert.Equal(["klantnummer", "naam"], table.Headers);
        Assert.Equal(["1001", "Jansen BV"], table.Rows[0]);
        Assert.Equal(["1002", "Smit & Zn"], table.Rows[1]);
    }

    [Fact]
    public void A_line_of_a_million_separators_keeps_only_the_columns_that_are_read()
    {
        var csv = "klantnummer;naam" + new string(';', 1_000_000) + "\r\n1001;Jansen BV\r\n";
        var table = TableReader.ReadCsv(new MemoryStream(Encoding.UTF8.GetBytes(csv)));
        Assert.Equal(TableReader.MaxColumns, table.Headers.Count);
        Assert.Equal("Jansen BV", table.Rows[0][1]);
    }

    [Fact]
    public void A_cell_longer_than_Excel_allows_is_refused()
    {
        var csv = "klantnummer;naam\r\n1001;" + new string('x', TableReader.MaxCellChars + 1) + "\r\n";
        Assert.Throws<DomainException>(() => TableReader.ReadCsv(new MemoryStream(Encoding.UTF8.GetBytes(csv))));

        var xlsx = Workbook($"<si><t>{new string('x', TableReader.MaxCellChars + 1)}</t></si>", """<row r="1"><c r="A1" t="s"><v>0</v></c></row>""");
        Assert.Throws<DomainException>(() => TableReader.ReadXlsx(new MemoryStream(xlsx)));
    }

    [Fact]
    public void A_small_workbook_that_unpacks_into_millions_of_characters_is_refused_quickly()
    {
        // Packs to a few hundred kilobytes; unpacked it is more text than any client list holds.
        var many = string.Concat(Enumerable.Repeat($"<si><t>{new string('x', 30_000)}</t></si>", 600));
        var xlsx = Workbook(many, """<row r="1"><c r="A1" t="s"><v>0</v></c></row>""");
        Assert.True(xlsx.Length < 1_000_000);
        var started = DateTime.UtcNow;
        Assert.Throws<DomainException>(() => TableReader.ReadXlsx(new MemoryStream(xlsx)));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));

        var countless = string.Concat(Enumerable.Repeat("<si><t>a</t></si>", (TableReader.MaxRows + 1) * TableReader.MaxColumns + 1));
        Assert.Throws<DomainException>(() => TableReader.ReadXlsx(new MemoryStream(Workbook(countless, "<row r=\"1\"/>"))));
    }

    [Fact]
    public void A_damaged_workbook_is_refused_as_invalid_not_as_a_server_error()
    {
        var broken = Workbook("<si><t>open", """<row r="1"><c r="A1" t="s"><v>0</v></c></row>""");
        var refused = Assert.Throws<DomainException>(() => TableReader.ReadXlsx(new MemoryStream(broken)));
        Assert.Contains("not a valid .xlsx", refused.Message);
    }
}
