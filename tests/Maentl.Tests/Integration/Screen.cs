using System.Text.Json;
using System.Text.Json.Nodes;

namespace Maentl.Tests.Integration;

/// <summary>
/// The web app as a person uses it: finds things by the words on the screen, clicks with the mouse and types with the
/// keyboard. Something that is hidden, switched off or covered by something else cannot be clicked here either.
/// </summary>
public sealed class Screen(Chrome browser, string site)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Remembers over pages what a person would not see: failed requests, errors in scripts, refused content.</summary>
    public const string Recorder = """
        {
          const note = (text) => { try { sessionStorage.setItem("trouble", (sessionStorage.getItem("trouble") ?? "") + text + "\n") } catch {} }
          window.addEventListener("error", (e) => { if (e.message) note("error: " + e.message) })
          window.addEventListener("unhandledrejection", (e) => note("not handled: " + e.reason))
          document.addEventListener("securitypolicyviolation", (e) => note("refused: " + e.violatedDirective + " " + e.blockedURI))
          const before = window.fetch
          window.fetch = async (...args) => {
            const answer = await before(...args)
            if (answer.status >= 400) note(answer.status + " " + (args[1]?.method ?? "GET") + " " + new URL(answer.url || args[0], location.href).pathname)
            return answer
          }
          window.confirm = (text) => { window.__asked.push(text); return true }

          const clean = (text) => (text ?? "").replace(/\s+/g, " ").trim()
          const visible = (e) => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== "hidden" }
          const nameOf = (e) => {
            const label = e.labels?.[0] ?? e.closest("label")
            if (e.getAttribute("aria-label")) return clean(e.getAttribute("aria-label"))
            if (e.matches("input[type=checkbox],input[type=radio]")) return clean(label?.innerText)
            if (e.matches("input,select,textarea")) return clean([...(label?.childNodes ?? [])].map((n) => n.nodeType === 3 ? n.data : n.innerText).find(clean) ?? e.placeholder)
            return clean(e.innerText)
          }
          const depth = (e, near) => { let n = 0; for (let at = e; at; at = at.parentElement, n++) if (clean(at.innerText).includes(near)) return n; return 999 }
          // The best match: the whole name before its beginning, and the one closest to the text it belongs to.
          window.__find = (selector, name, near) => {
            const root = document.querySelector("dialog[open]") ?? document
            const all = [...root.querySelectorAll(selector)].filter(visible).map((e) => ({ e, n: nameOf(e) }))
            const exact = all.filter((x) => x.n === name)
            const found = exact.length ? exact : all.filter((x) => x.n.startsWith(name))
            if (near) found.sort((a, b) => depth(a.e, near) - depth(b.e, near))
            return found[0]?.e
          }
          window.__point = (selector, name, near) => {
            const e = window.__find(selector, name, near)
            if (!e) return "not there"
            if (e.disabled) return "switched off"
            e.scrollIntoView({ block: "center" })
            const r = e.getBoundingClientRect()
            const x = r.x + r.width / 2, y = r.y + r.height / 2
            const top = document.elementFromPoint(x, y)
            if (!top || !(e.contains(top) || top.contains(e) || top.closest("label")?.contains(e))) return "covered by " + (top?.outerHTML.slice(0, 120) ?? "nothing")
            return x + " " + y
          }
        }
        """;

    private const string Clickable = "button, a, summary, [role=option], input[type=checkbox], input[type=radio]";
    private const string Fields = "input:not([type=checkbox]):not([type=radio]), select, textarea";

    private static string Js(string? text) => JsonSerializer.Serialize(text);

    private string _who = "";
    private int _shot;

    /// <summary>What went wrong without stopping the day.</summary>
    public List<string> Wrong { get; } = [];

    public Chrome Browser => browser;

    public async Task StartAsync(string who)
    {
        _who = who;
        await TakeTroubleAsync();
    }

    private async Task<string> TextAsync(string script) => (await browser.RunAsync(script)).ToString();

    public Task<string> ReadAsync() => TextAsync("document.body.innerText");

    public Task<string> PathAsync() => TextAsync("location.pathname");

    /// <summary>Everything loaded; then the things no page may ever show.</summary>
    public async Task SettleAsync()
    {
        await BrowserAttackTests.SettleAsync(browser);
        var path = await PathAsync();
        if (await TextAsync("(document.body.innerText.match(/.{0,30}(\\bundefined\\b|\\bNaN\\b|\\bnull\\b|\\[object|Invalid Date).{0,30}/) ?? [''])[0]") is { Length: > 0 } odd)
            Wrong.Add($"{_who}, {path}: shows \"{odd}\"");
        if (await TextAsync("[...document.querySelectorAll('select,input:not([type=checkbox]):not([type=radio]):not([type=file])')].filter((e) => { const s = getComputedStyle(e); return e.clientHeight > 1 && e.clientHeight - parseFloat(s.paddingTop) - parseFloat(s.paddingBottom) < parseFloat(s.fontSize) * 1.3 }).map((e) => e.getAttribute('aria-label') ?? e.closest('label')?.innerText ?? e.placeholder).join(', ')") is { Length: > 0 } cut)
            Wrong.Add($"{_who}, {path}: text cut off in {cut}");
        if (await TextAsync("document.documentElement.scrollWidth > window.innerWidth + 1") == "True") Wrong.Add($"{_who}, {path}: wider than the screen");
    }

    public async Task GoAsync(string path)
    {
        await browser.GoAsync(site + path);
        await SettleAsync();
    }

    private async Task PressAsync(string selector, string name, string? near)
    {
        var at = "";
        for (var i = 0; i < 40; i++)
        {
            at = await TextAsync($"window.__point({Js(selector)}, {Js(name)}, {Js(near)})");
            if (char.IsDigit(at[0])) break;
            await Task.Delay(100, Ct);
        }
        if (!char.IsDigit(at[0])) Assert.Fail($"{_who} on {await PathAsync()}: \"{name}\"{(near is null ? "" : $" at \"{near}\"")} is {at}. On the screen:\n{await ReadAsync()}");
        var point = at.Split(' ').Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
            await browser.SendAsync("Input.dispatchMouseEvent", new() { ["type"] = type, ["x"] = point[0], ["y"] = point[1], ["button"] = type == "mouseMoved" ? "none" : "left", ["clickCount"] = type == "mouseMoved" ? 0 : 1 });
    }

    /// <summary>Clicks on a button, link, choice or tick box; with several, the one closest to the text <paramref name="near"/>.</summary>
    public async Task ClickAsync(string name, string? near = null)
    {
        await PressAsync(Clickable, name, near);
        await SettleAsync();
    }

    private async Task KeyAsync(string key, int code, int modifiers = 0)
    {
        foreach (var type in new[] { "keyDown", "keyUp" })
            await browser.SendAsync("Input.dispatchKeyEvent", new() { ["type"] = type, ["key"] = key, ["code"] = key.Length == 1 ? "Key" + key.ToUpperInvariant() : key, ["windowsVirtualKeyCode"] = code, ["modifiers"] = modifiers, ["commands"] = modifiers == 2 ? new JsonArray("selectAll") : [] });
    }

    /// <summary>Clicks in a field, selects what is there and types over it.</summary>
    public async Task TypeAsync(string field, string text, string? near = null)
    {
        await PressAsync(Fields, field, near);
        await KeyAsync("a", 65, modifiers: 2);
        if (text.Length == 0) await KeyAsync("Delete", 46);
        else await browser.SendAsync("Input.insertText", new() { ["text"] = text });
        await Task.Delay(50, Ct);
    }

    /// <summary>A pick list or date: its pop-up is the browser's own, so the value is set as the browser would.</summary>
    public async Task SetAsync(string field, string value, string? near = null)
    {
        var done = await TextAsync($$"""
            (() => {
              const e = window.__find({{Js(Fields)}}, {{Js(field)}}, {{Js(near)}})
              if (!e) return "not there"
              if (e.disabled) return "switched off"
              const value = e.tagName === "SELECT" ? [...e.options].find((o) => o.text === {{Js(value)}} && !o.disabled)?.value : {{Js(value)}}
              if (value === undefined) return "without that choice: " + [...e.options].map((o) => o.text).join(", ")
              Object.getOwnPropertyDescriptor(Object.getPrototypeOf(e), "value").set.call(e, value)
              e.dispatchEvent(new Event("input", { bubbles: true })); e.dispatchEvent(new Event("change", { bubbles: true }))
              return "ok"
            })()
            """);
        Assert.True(done == "ok", $"{_who} on {await PathAsync()}: \"{field}\" is {done}.");
        await SettleAsync();
    }

    /// <summary>Types in a search list and clicks on what it finds.</summary>
    public async Task PickAsync(string field, string search, string option, string? near = null)
    {
        await PressAsync("[role=combobox]", field, near);
        await browser.SendAsync("Input.insertText", new() { ["text"] = search });
        await Task.Delay(400, Ct); // it waits for more letters before it asks the server
        await SettleAsync();
        await PressAsync("[role=option]", option, null);
        await SettleAsync();
    }

    public async Task SeeAsync(params string[] texts)
    {
        foreach (var text in texts)
        {
            var there = false;
            for (var i = 0; i < 50 && !there; i++)
            {
                there = Clean(await ReadAsync()).Contains(text, StringComparison.OrdinalIgnoreCase);
                if (!there) await Task.Delay(100, Ct);
            }
            if (!there) Assert.Fail($"{_who} on {await PathAsync()} does not see \"{text}\" but:\n{await ReadAsync()}");
        }
    }

    public async Task NotSeeAsync(params string[] texts)
    {
        var shown = Clean(await ReadAsync());
        foreach (var text in texts)
            if (shown.Contains(text, StringComparison.OrdinalIgnoreCase)) Assert.Fail($"{_who} on {await PathAsync()} should not see \"{text}\":\n{shown}");
    }

    public static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>What failed since the last time, one line each. Taking it empties the list.</summary>
    public async Task<string> TakeTroubleAsync() =>
        (await TextAsync("(() => { try { const t = sessionStorage.getItem('trouble') ?? ''; sessionStorage.removeItem('trouble'); return t } catch { return '' } })()")).Trim();

    /// <summary>A picture, only when MIDIORA_SCREENS names a folder: for looking at the pages by eye.</summary>
    public async Task PictureAsync(string name)
    {
        if (Environment.GetEnvironmentVariable("MIDIORA_SCREENS") is not { Length: > 0 } folder) return;
        var picture = await browser.SendAsync("Page.captureScreenshot", new() { ["format"] = "png" });
        await File.WriteAllBytesAsync(Path.Combine(folder, $"{++_shot:00} {_who} {name}.png"), picture.GetProperty("data").GetBytesFromBase64(), Ct);
    }
}
