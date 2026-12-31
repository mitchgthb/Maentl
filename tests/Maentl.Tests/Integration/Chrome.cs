using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Maentl.Tests.Integration;

/// <summary>
/// The Chrome (or Edge) that is installed on this computer, without a window and with an empty profile, driven over
/// its own debugging connection. No package needed for it. It finds only *.midiora.test, which is this computer:
/// a test that goes wrong cannot reach a real website.
/// </summary>
public sealed class Chrome : IAsyncDisposable
{
    private static readonly string[] Places =
    [
        Environment.GetEnvironmentVariable("CHROME_PATH") ?? "",
        @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        "/usr/bin/google-chrome", "/usr/bin/chromium", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    ];

    public static string? Installed => Places.FirstOrDefault(File.Exists);

    private readonly Process _process;
    private readonly string _profile;
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _waiting = new();
    private readonly SemaphoreSlim _sending = new(1);
    private int _last;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Chrome(Process process, string profile) => (_process, _profile) = (process, profile);

    public static async Task<Chrome> StartAsync()
    {
        var profile = Directory.CreateTempSubdirectory("midiora-chrome-").FullName;
        var start = new ProcessStartInfo(Installed ?? throw new InvalidOperationException("No Chrome found.")) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[]
                 {
                     "--headless=new", "--remote-debugging-port=0", $"--user-data-dir={profile}", "--no-first-run", "--no-default-browser-check",
                     "--disable-background-networking", "--disable-component-update", "--disable-sync", "--disable-extensions", "--no-proxy-server",
                     "--lang=en-US", "--accept-lang=en-US", "--ignore-certificate-errors", "--host-resolver-rules=MAP *.midiora.test 127.0.0.1, MAP * ~NOTFOUND, EXCLUDE 127.0.0.1", "--window-size=1600,2000", "about:blank",
                 })
            start.ArgumentList.Add(argument);
        var process = Process.Start(start)!;
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        var chrome = new Chrome(process, profile);
        try
        {
            var file = Path.Combine(profile, "DevToolsActivePort");
            string[] lines = [];
            for (var i = 0; i < 300 && lines.Length < 2; i++)
            {
                await Task.Delay(100, Ct);
                try { if (File.Exists(file)) lines = await File.ReadAllLinesAsync(file, Ct); }
                catch (IOException) { } // still being written
            }
            Assert.True(lines.Length >= 2, "Chrome did not start.");
            using var http = new HttpClient();
            JsonElement page = default;
            for (var i = 0; i < 50 && page.ValueKind == JsonValueKind.Undefined; i++)
            {
                page = (await http.GetFromJsonAsync<JsonElement>($"http://127.0.0.1:{lines[0]}/json/list", Ct)).EnumerateArray().FirstOrDefault(t => t.GetProperty("type").GetString() == "page");
                if (page.ValueKind == JsonValueKind.Undefined) await Task.Delay(100, Ct);
            }
            await chrome._socket.ConnectAsync(new Uri(page.GetProperty("webSocketDebuggerUrl").GetString()!), Ct);
            _ = chrome.ListenAsync();
            await chrome.SendAsync("Page.enable");
            await chrome.SendAsync("Runtime.enable");
            return chrome;
        }
        catch
        {
            await chrome.DisposeAsync();
            throw;
        }
    }

    private async Task ListenAsync()
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult part;
                do
                {
                    part = await _socket.ReceiveAsync(buffer, CancellationToken.None);
                    if (part.MessageType == WebSocketMessageType.Close) throw new WebSocketException("Chrome closed the connection.");
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                var answer = JsonSerializer.Deserialize<JsonElement>(message.ToArray());
                if (answer.TryGetProperty("id", out var id) && _waiting.TryRemove(id.GetInt32(), out var waiting)) waiting.TrySetResult(answer);
            }
        }
        catch (Exception e)
        {
            foreach (var waiting in _waiting.Values) waiting.TrySetException(new InvalidOperationException("The connection to Chrome ended.", e));
        }
    }

    public async Task<JsonElement> SendAsync(string method, JsonObject? parameters = null)
    {
        var id = Interlocked.Increment(ref _last);
        var answer = _waiting[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await _sending.WaitAsync(Ct);
        try { await _socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters ?? [] }), WebSocketMessageType.Text, true, Ct); }
        finally { _sending.Release(); }
        var result = await answer.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        Assert.False(result.TryGetProperty("error", out var error), $"{method}: {error}");
        return result.GetProperty("result");
    }

    /// <summary>Runs a script in the page, as the page, and gives its (awaited) value. A script that fails gives "failed: ...".</summary>
    public async Task<JsonElement> RunAsync(string script)
    {
        var result = await SendAsync("Runtime.evaluate", new() { ["expression"] = script, ["awaitPromise"] = true, ["returnByValue"] = true, ["allowUnsafeEvalBlockedByCSP"] = false });
        if (result.TryGetProperty("exceptionDetails", out var failed))
            return JsonSerializer.SerializeToElement("failed: " + (failed.TryGetProperty("exception", out var e) && e.TryGetProperty("description", out var d) ? d.GetString() : failed.ToString()));
        return result.GetProperty("result").TryGetProperty("value", out var value) ? value : JsonSerializer.SerializeToElement<object?>(null);
    }

    public async Task GoAsync(string url)
    {
        await SendAsync("Page.navigate", new() { ["url"] = url });
        await Task.Delay(50, Ct);
    }

    /// <summary>The address in the address bar, also when the server's answer was an error without a page.</summary>
    public async Task<Uri> AddressAsync()
    {
        var history = await SendAsync("Page.getNavigationHistory");
        return new Uri(history.GetProperty("entries")[history.GetProperty("currentIndex").GetInt32()].GetProperty("url").GetString()!);
    }

    /// <summary>Puts a file from disk in the page's file field, as a person would.</summary>
    public async Task ChooseFileAsync(string selector, string path)
    {
        var field = await SendAsync("Runtime.evaluate", new() { ["expression"] = $"document.querySelector({JsonSerializer.Serialize(selector)})" });
        var id = field.GetProperty("result").GetProperty("objectId").GetString();
        await SendAsync("DOM.setFileInputFiles", new() { ["files"] = new JsonArray(path), ["objectId"] = id });
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Dispose();
        try { _process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        await _process.WaitForExitAsync(CancellationToken.None);
        _process.Dispose();
        for (var i = 0; i < 20; i++)
        {
            try { Directory.Delete(_profile, recursive: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(200, CancellationToken.None); }
        }
    }
}
