using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Midiora.Desktop.Core.Documents
{
    /// <summary>
    /// Reads a document in a second, short-lived process of the same program. Any document can be made to
    /// break its reader: a PDF of two megabytes overflows the stack, which ends a .NET process at once and cannot be
    /// caught, and one of 3 kB unpacks to gigabytes. Here that ends only the second process: the window is
    /// then recorded with its name and path, as for any document that cannot be read.
    /// The program must call <see cref="RunIfAsked"/> first thing when it starts.
    /// </summary>
    public static class DocumentProcess
    {
        private const string Argument = "--read-document";
        public static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(10);
        private const long MaxMemory = 512L * 1024 * 1024;

        private sealed record Job(string Path, int Pages, long MaxBytes);

        public static string? ReadStart(string path, int pages, long maxBytes, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (!DocumentReader.CanRead(path, maxBytes) || Environment.ProcessPath is not { } program) return null;

            var start = new ProcessStartInfo(program)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            };
            start.ArgumentList.Add(Argument);
            start.Environment["DOTNET_GCHeapHardLimit"] = MaxMemory.ToString("X", CultureInfo.InvariantCulture);
            start.Environment["DOTNET_DbgEnableMiniDump"] = "0"; // a dump would hold the document

            using var process = Process.Start(start);
            if (process is null) return null;
            using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
            time.CancelAfter(MaxTime);
            try
            {
                process.ErrorDataReceived += (_, _) => { }; // read and dropped, so that it never fills up
                process.BeginErrorReadLine();
                // Through standard input: other programs can see the command line.
                process.StandardInput.WriteLine(JsonSerializer.Serialize(new Job(path, pages, maxBytes)));
                process.StandardInput.Close();

                var text = new char[DocumentReader.MaxChars];
                var length = process.StandardOutput.ReadBlockAsync(text.AsMemory(), time.Token).AsTask().GetAwaiter().GetResult();
                process.WaitForExitAsync(time.Token).GetAwaiter().GetResult();
                return process.ExitCode == 0 ? new string(text, 0, length) : null;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; } // too slow
            catch (IOException) { return null; } // it stopped before it had read the job
            finally
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* just gone */ }
            }
        }

        /// <summary>In the second process: reads the one document and ends the process. Otherwise does nothing.</summary>
        public static void RunIfAsked(string[] args)
        {
            if (args is not [.., Argument]) return;
            // When the program that asked is gone, nobody stops this one.
            using var end = new Timer(_ => Environment.Exit(2), null, MaxTime + TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
            var code = 1;
            try
            {
                using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
                if (JsonSerializer.Deserialize<Job>(input.ReadLine() ?? "null") is { } job
                    && DocumentReader.ReadStart(job.Path, job.Pages, job.MaxBytes) is { } text)
                {
                    using var output = Console.OpenStandardOutput();
                    output.Write(new UTF8Encoding(false).GetBytes(text));
                    code = 0;
                }
            }
            catch (Exception) { /* nothing found */ }
            Environment.Exit(code);
        }
    }
}
