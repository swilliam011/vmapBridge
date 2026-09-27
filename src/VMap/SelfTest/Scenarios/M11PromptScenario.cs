using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using VMap.Views;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M11 acceptance (docs §8 M11): the Prompt Builder window, generate() with the defaults and
/// with edits, Copy with its toast, local fonts only, and the dropped subtitles.
/// </summary>
public sealed class M11PromptScenario : ISelfTestScenario
{
    public string Name => "m11-prompt";

    private static readonly string Defaults = string.Join("\n",
        "command:newList <length> <location> <rad km> <type> <cond>",
        "method:research <type>@<location>in<rad km>,rank/<cond>↑",
        "output as csv with header row: ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon",
        "data put within \"\" = Title, Year, Description, Info, Search, Sight",
        "data put without \"\" = Latitude, Longitude, Score, SightLat, SightLon",
        "Description = ~10 sec spiel",
        "Info = ~10 sec notable architectural features",
        "Search = precise image search term for the item",
        "Score always = 0",
        "Sight = most photogenic sight within 0.5km",
        "newList 10 \"Anywhere\" 2 \"Anything\" \"Anyhow\"");

    private static readonly string[] Dropped = ["Research parameters", "Generated command", "fonts.googleapis.com", "fonts.gstatic.com"];

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }

        // 1. The window.
        var win = ctx.Window.OpenPromptBuilder();
        var core = await win.Core.WaitAsync(TimeSpan.FromSeconds(15));
        bool loaded = await WaitAsync(async () => (await Eval(core, "document.readyState === 'complete' && document.getElementById('output').value.length > 0")).ValueKind == JsonValueKind.True, 15000);
        var area = SystemParameters.WorkArea;
        double wantW = Math.Min(900, Math.Floor(area.Width * 0.95)), wantH = Math.Min(1200, Math.Floor(area.Height * 0.95));
        ctx.Check("Prompt Builder opens at min(900x1200, 95% of the work area), owned, on the vmap.example page",
            win.Title == "Prompt Builder" && win.Width == wantW && win.Height == wantH && ReferenceEquals(win.Owner, ctx.Window)
            && core.Source == "https://vmap.example/prompt/generator.html" && loaded,
            $"{win.Width}x{win.Height} (want {wantW}x{wantH}); {core.Source}; loaded {loaded}");
        ctx.Check("the Build Prompt button reuses the open window", ReferenceEquals(ctx.Window.OpenPromptBuilder(), win)
            && ctx.Window.OwnedWindows.OfType<PromptBuilderWindow>().Count() == 1);

        // 2. generate(): on load and on demand with the defaults, then with edits.
        string onLoad = (await Eval(core, "document.getElementById('output').value")).GetString() ?? "";
        string again = (await Eval(core, "generate(); document.getElementById('output').value")).GetString() ?? "";
        ctx.Check("generate() with the defaults gives the expected 11 lines (on load and on demand)",
            onLoad == Defaults && again == Defaults && Defaults.Split('\n').Length == 11,
            onLoad == Defaults ? "11 lines" : onLoad.Replace("\n", "\\n"));
        string edited = (await Eval(core, """
            (function () {
              function set(id, v) { document.getElementById(id).value = v; }
              set('length', ' 25 '); set('location', 'Cambridge'); set('radius', '5'); set('type', 'churches');
              set('condition', 'oldest'); set('descSec', '20'); set('descType', 'history'); set('infoLen', '15'); set('infoType', 'bells');
              generate();
              return document.getElementById('output').value;
            })()
            """)).GetString() ?? "";
        var lines = edited.Split('\n');
        ctx.Check("edited fields flow into the Description, Info and newList lines (trimmed)",
            lines.Length == 11 && lines[5] == "Description = ~20 sec history" && lines[6] == "Info = ~15 sec bells"
            && lines[10] == "newList 25 \"Cambridge\" 5 \"churches\" \"oldest\"",
            string.Join(" | ", lines.Skip(5).Take(2).Append(lines.LastOrDefault() ?? "")));

        // 3. Copy: the text to the clipboard, the "Copied" toast for 1.8 s.
        ctx.Clipboard.Text = "before";
        await Eval(core, "document.querySelector('button.ghost').click(); true");
        await Task.Delay(300);
        var toast = await Eval(core, "({ show: document.getElementById('toast').classList.contains('show'), text: document.getElementById('toast').textContent })");
        await File.WriteAllBytesAsync(Path.Combine(ctx.OutDir, "prompt-builder.png"), await CaptureAsync(core));
        await Task.Delay(2000);
        bool hidden = (await Eval(core, "document.getElementById('toast').classList.contains('show')")).ValueKind == JsonValueKind.False;
        ctx.Check("Copy puts the output on the clipboard and shows \"Copied\", which clears after 1.8 s",
            ctx.Clipboard.Text == edited && toast.GetProperty("show").GetBoolean() && toast.GetProperty("text").GetString() == "Copied" && hidden,
            $"clipboard {(ctx.Clipboard.Text == edited ? "ok" : ctx.Clipboard.Text)}; toast {toast}; hidden after {hidden}");

        // 4. Fonts: local files only, and they are the ones rendering.
        var fonts = await Eval(core, """
            (async function () {
              await document.fonts.ready;
              await document.fonts.load("600 30px 'Cormorant Garamond'");
              await document.fonts.load("16px 'Spectral'");
              var loaded = Array.from(document.fonts).filter(function (f) { return f.status === 'loaded'; })
                .map(function (f) { return f.family.replace(/["']/g, '') + ' ' + f.weight + ' ' + f.style; });
              var c = document.createElement('canvas').getContext('2d');
              function w(font) { c.font = font; return c.measureText('List Builder Output Hamburgefonstiv').width; }
              var woff = performance.getEntriesByType('resource').map(function (r) { return r.name; }).filter(function (n) { return /\.woff2?$/.test(n); });
              return { loaded: loaded, cg: w("600 30px 'Cormorant Garamond'"), serif: w('600 30px serif'),
                       sp: w("16px 'Spectral'"), spSerif: w('16px serif'),
                       h1: getComputedStyle(document.querySelector('h1')).fontFamily, woff: woff };
            })()
            """);
        var loadedFaces = fonts.GetProperty("loaded").EnumerateArray().Select(e => e.GetString()).ToList();
        var woff = fonts.GetProperty("woff").EnumerateArray().Select(e => e.GetString() ?? "").ToList();
        var googleHosts = ctx.Factory.RequestedHosts.Keys.Where(h => h.Contains("fonts.g", StringComparison.OrdinalIgnoreCase)).ToList();
        ctx.Check("fonts: no Google Fonts requests; Cormorant Garamond and Spectral load from vmap.example and render",
            googleHosts.Count == 0 && loadedFaces.Contains("Cormorant Garamond 600 normal") && loadedFaces.Contains("Spectral 400 normal")
            && woff.Count > 0 && woff.All(u => u.StartsWith("https://vmap.example/lib/fonts/", StringComparison.Ordinal))
            && Math.Abs(fonts.GetProperty("cg").GetDouble() - fonts.GetProperty("serif").GetDouble()) > 1
            && Math.Abs(fonts.GetProperty("sp").GetDouble() - fonts.GetProperty("spSerif").GetDouble()) > 1,
            $"loaded [{string.Join(", ", loadedFaces)}]; {woff.Count} woff2 from vmap.example; widths CG {fonts.GetProperty("cg").GetDouble():0} vs serif {fonts.GetProperty("serif").GetDouble():0}");
        ctx.Fact("font files requested", woff.Select(u => u[(u.LastIndexOf('/') + 1)..]).ToList());

        // Dropped subtitles and no hint attributes; nothing in the shipped pages points at Google Fonts.
        var dom = await Eval(core, "({ sub: document.querySelectorAll('.sub').length, attrs: document.querySelectorAll('[title],[placeholder]').length, text: document.body.innerText })");
        string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var hits = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).StartsWith("lib" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .Where(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => Dropped.Where(s => File.ReadAllText(f).Contains(s, StringComparison.Ordinal)).Select(s => $"{Path.GetRelativePath(root, f)}: {s}"))
            .ToList();
        string text = dom.GetProperty("text").GetString() ?? "";
        ctx.Check("no subtitles or hint attributes; no Google Fonts reference in the shipped pages",
            dom.GetProperty("sub").GetInt32() == 0 && dom.GetProperty("attrs").GetInt32() == 0 && hits.Count == 0
            && !text.Contains("Research parameters", StringComparison.Ordinal) && !text.Contains("Generated command", StringComparison.Ordinal)
            && text.Contains("List Builder", StringComparison.Ordinal) && text.Contains("Output", StringComparison.Ordinal),
            hits.Count > 0 ? string.Join("; ", hits) : $"{dom.GetProperty("sub").GetInt32()} .sub, {dom.GetProperty("attrs").GetInt32()} attrs");

        // Close and reopen.
        win.Close();
        await Task.Delay(200);
        var next = ctx.Window.OpenPromptBuilder();
        bool fresh = !ReferenceEquals(next, win) && await next.Core.WaitAsync(TimeSpan.FromSeconds(15)) is not null;
        next.Close();
        ctx.Check("closing and reopening gives a fresh window", fresh);
    }

    private static async Task<JsonElement> Eval(CoreWebView2 core, string script)
    {
        // An async function's promise is awaited through the DevTools protocol.
        if (script.TrimStart().StartsWith("(async", StringComparison.Ordinal))
        {
            string args = JsonSerializer.Serialize(new { expression = script, awaitPromise = true, returnByValue = true });
            string res = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            using var r = JsonDocument.Parse(res);
            return r.RootElement.GetProperty("result").TryGetProperty("value", out var v) ? v.Clone() : default;
        }
        string json = await core.ExecuteScriptAsync(script);
        using var doc = JsonDocument.Parse(string.IsNullOrEmpty(json) ? "null" : json);
        return doc.RootElement.Clone();
    }

    private static async Task<bool> WaitAsync(Func<Task<bool>> condition, int timeoutMs)
    {
        for (int waited = 0; waited <= timeoutMs; waited += 50)
        {
            if (await condition()) return true;
            await Task.Delay(50);
        }
        return false;
    }

    private static async Task<byte[]> CaptureAsync(CoreWebView2 core)
    {
        using var ms = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
        return ms.ToArray();
    }
}
