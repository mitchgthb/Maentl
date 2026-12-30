using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace Midiora.Fuzzing;

/// <summary>
/// Makes damaged files out of good ones and feeds them to a reader, to find the ones that crash it, keep it
/// busy or fill the memory. Shared by the tests of the server and of the tray app.
///
/// In the normal test runs it uses fixed seeds and a few seconds per reader, so a run always tries the same files.
/// A long hunt: set MAENTL_FUZZ_MINUTES (new files every time) and MAENTL_FUZZ_KEEP (a folder: the file being
/// read is saved there first, so that one that kills the whole process can still be found).
/// </summary>
internal static class Fuzzer
{
    private static readonly double Minutes = double.TryParse(Environment.GetEnvironmentVariable("MAENTL_FUZZ_MINUTES"),
        System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 0;
    private static readonly string? Keep = Environment.GetEnvironmentVariable("MAENTL_FUZZ_KEEP");

    /// <summary>One file may take this long and use this much memory. Far above a normal file, far below trouble.</summary>
    private static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(5);
    private const long MaxBytes = 600L * 1024 * 1024;

    /// <param name="read">Reads the file. Throws only what is a fault.</param>
    /// <returns>How many files were read, for the test to see that it did something.</returns>
    public static int Run(string name, IReadOnlyList<byte[]> samples, Func<Random, byte[], byte[]> damage, Action<byte[]> read, int files)
    {
        var problems = new Dictionary<string, string>();
        var done = 0;
        var clock = Stopwatch.StartNew();
        var seed = Minutes > 0 ? Random.Shared.Next() : 20261230;

        void Work(int worker)
        {
            var folder = Keep is null ? null : Directory.CreateDirectory(Path.Combine(Keep, name)).FullName;
            using var now = folder is null ? null : new FileStream(Path.Combine(folder, $"now-{worker}"), FileMode.Create, FileAccess.Write, FileShare.Read, 1);
            for (var i = worker; Minutes > 0 ? clock.Elapsed.TotalMinutes < Minutes : i < files; i += Workers)
            {
                var random = new Random(HashCode(seed, i));
                var file = samples[i % samples.Count];
                if (i >= samples.Count) // the first ones as they are
                    file = damage(random, file);
                if (now is not null) { now.Position = 0; now.Write(file); now.SetLength(file.Length); }

                var before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                string? problem = null;
                try { read(file); }
                catch (Exception e)
                {
                    var frame = new StackTrace(e).GetFrames().Select(f => f.GetMethod()).FirstOrDefault(f => f?.DeclaringType?.Namespace is { } n && (n.StartsWith("BL") || n.StartsWith("Midiora.Desktop")));
                    problem = $"{e.GetType().Name} in {frame?.DeclaringType?.Name}.{frame?.Name}: {e.Message.Split('\n')[0]}";
                }
                problem ??= watch.Elapsed > MaxTime ? "took too long"
                    : GC.GetAllocatedBytesForCurrentThread() - before > MaxBytes ? "used too much memory" : null;
                Interlocked.Increment(ref done);
                if (problem is null) continue;
                var key = problem.Split(':')[0];
                lock (problems)
                {
                    if (problems.ContainsKey(key)) continue;
                    var details = $"{problem} (seed {seed}, file {i}, {file.Length} bytes, {watch.ElapsedMilliseconds} ms, {(GC.GetAllocatedBytesForCurrentThread() - before) / 1048576} MB)";
                    if (folder is not null) File.WriteAllBytes(Path.Combine(folder, $"problem-{problems.Count}"), file);
                    problems[key] = details;
                }
            }
        }

        var threads = Enumerable.Range(0, Workers).Select(w => new Thread(() => Work(w), 1024 * 1024)).ToList(); // the stack of a normal thread pool thread at most
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        if (Minutes > 0) File.AppendAllText(Path.Combine(Keep ?? Path.GetTempPath(), "fuzz.txt"), $"{name}: {done} files, {problems.Count} problems\n{string.Join("\n", problems.Values)}\n");
        Assert.True(problems.Count == 0, $"{name}, {done} files:\n" + string.Join("\n", problems.Values));
        return Minutes > 0 ? int.MaxValue : done; // a hunt is over when its time is
    }

    private const int Workers = 3;

    private static int HashCode(int a, int b) => unchecked((a * 397 ^ b) * 16777619);

    // ---------- Damage ----------

    private static readonly byte[] Nasty = [0, 1, 0x7F, 0x80, 0xFF, (byte)'<', (byte)'>', (byte)'&', (byte)'"', (byte)'(', (byte)'[', (byte)'/', (byte)'\n', (byte)';', (byte)'9', (byte)'-'];

    /// <summary>Changes, removes, doubles and swaps pieces, whatever the file is.</summary>
    public static byte[] Bytes(Random r, byte[] file)
    {
        var data = new List<byte>(file);
        for (var n = 1 << r.Next(0, 6); n > 0; n--)
        {
            if (data.Count == 0) { data.Add((byte)r.Next(256)); continue; }
            var at = r.Next(data.Count);
            var length = Math.Min(data.Count - at, 1 << r.Next(0, 10));
            switch (r.Next(8))
            {
                case 0: data[at] = (byte)r.Next(256); break;
                case 1: data[at] ^= (byte)(1 << r.Next(8)); break;
                case 2: data[at] = Nasty[r.Next(Nasty.Length)]; break;
                case 3: data.RemoveRange(at, length); break;
                case 4: data.InsertRange(at, data.GetRange(at, length)); break; // twice
                case 5: data.InsertRange(r.Next(data.Count), data.GetRange(at, length)); break; // somewhere else too
                case 6: if (r.Next(8) == 0) data.RemoveRange(at, data.Count - at); break; // cut off
                case 7: // a number at its limits, as programs store them
                    var number = BitConverter.GetBytes(new[] { 0, 1, -1, int.MaxValue, int.MinValue, 0xFFFF, 0x10000, data.Count, r.Next() }[r.Next(9)]);
                    for (var i = 0; i < number.Length && at + i < data.Count; i++) data[at + i] = number[i];
                    break;
            }
        }
        return [.. data];
    }

    /// <summary>The same with words that mean something in this kind of file, so the damage gets past the first check.</summary>
    public static byte[] Words(Random r, byte[] file, string[] words)
    {
        var text = new StringBuilder(Encoding.Latin1.GetString(file));
        for (var n = r.Next(1, 9); n > 0; n--)
        {
            var at = r.Next(text.Length + 1);
            var word = words[r.Next(words.Length)];
            switch (r.Next(4))
            {
                case 0: text.Insert(at, word); break;
                case 1: text.Remove(at, Math.Min(text.Length - at, word.Length)).Insert(at, word); break;
                case 2: text.Insert(at, string.Concat(Enumerable.Repeat(word, 1 << r.Next(1, 12)))); break; // deep or long
                case 3: // another number where one is
                    while (at < text.Length && !char.IsAsciiDigit(text[at])) at++;
                    var end = at;
                    while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
                    text.Remove(at, end - at).Insert(at, new[] { "0", "-1", "2147483647", "2147483648", "99999999999999999999", "1e308", "NaN", r.Next().ToString() }[r.Next(8)]);
                    break;
            }
        }
        var damaged = Encoding.Latin1.GetBytes(text.ToString());
        return r.Next(3) == 0 ? Bytes(r, damaged) : damaged;
    }

    /// <summary>
    /// Office files: damages a part inside and packs it again, since damage to the packed file mostly stops at
    /// unpacking. Now and then the package itself: a part twice, gone, under another name, or its bytes.
    /// </summary>
    public static byte[] Package(Random r, byte[] file, string[] words)
    {
        if (r.Next(5) == 0) return Bytes(r, file);
        using var original = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        var parts = original.Entries.Select(e =>
        {
            using var stream = e.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return (Name: e.FullName, Data: buffer.ToArray());
        }).ToList();
        for (var n = r.Next(1, 4); n > 0; n--)
        {
            var i = r.Next(parts.Count);
            var part = parts[i];
            switch (r.Next(12))
            {
                case 0: parts.Add(part); break;
                case 1: if (parts.Count > 1) parts.RemoveAt(i); break;
                case 2: parts[i] = (parts[r.Next(parts.Count)].Name, part.Data); break;
                case 3: case 4: parts[i] = (part.Name, Bytes(r, part.Data)); break;
                default: parts[i] = (part.Name, Words(r, part.Data, words)); break;
            }
        }
        using var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in parts)
            {
                using var stream = zip.CreateEntry(name, r.Next(4) == 0 ? CompressionLevel.NoCompression : CompressionLevel.Fastest).Open();
                stream.Write(data);
            }
        return r.Next(10) == 0 ? Bytes(r, result.ToArray()) : result.ToArray();
    }

    public static readonly string[] OfficeWords =
    [
        "<w:t>", "</w:t>", "<w:p>", "</w:p>", "<w:br w:type=\"page\"/>", "<si>", "</si>", "<si/>", "<t>", "</t>", "<r>", "<rPh>", "</rPh>", "<row r=\"1\">", "</row>",
        "<c r=\"A1\" t=\"s\">", "<c r=\"ZZZZZZZZ1\">", "</c>", "<v>", "</v>", "<v>0</v>", "<v>-1</v>", "<is>", "</is>", "<!--", "-->", "<![CDATA[", "]]>", "<?xml version=\"1.0\"?>",
        "<?xml version=\"1.0\" encoding=\"utf-7\"?>", "<?xml version=\"1.0\" encoding=\"utf-16\"?>", "<!DOCTYPE x [<!ENTITY e \"x\">]>", "&e;", "&#0;", "&#xFFFF;", "&#x10FFFF;", "&amp;",
        "<a>", "<a ", "x=\"y\" ", " xmlns:a=\"b\"", "\xEF\xBB\xBF", "\xFF\xFE", "../", "rId1", "KvK 12345678 ", "a@b.nl ", "NL123456789B01 ", "1001 ", "\xED\xA0\x80",
    ];
}
