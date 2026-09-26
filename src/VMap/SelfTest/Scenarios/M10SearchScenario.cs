using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using VMap.Imaging;
using VMap.Map;
using VMap.Views;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M10 acceptance (docs §8 M10): the Area Search window, its query builder, the clipboard
/// round trip (Overpass JSON / GeoJSON → CSV → Import CSV), the stripped hints, and the page →
/// host macro messages. Macros are dry-run in selftests (recorded, no input sent); the live
/// macros against overpass-turbo are the user's manual check.
/// </summary>
public sealed class M10SearchScenario : ISelfTestScenario
{
    public string Name => "m10-search";

    private const string Header = "ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon";

    // Overpass JSON: a node with an address and quotes/commas in its name, a way with a
    // centre and a building tag, a relation without a coordinate (dropped), a nameless node.
    private const string OverpassSample = """
        {"version":0.6,"elements":[
          {"type":"node","id":101,"lat":52.2053,"lon":0.1218,"tags":{"amenity":"place_of_worship","name":"St Bene't's, \"Old\" Church","addr:housenumber":"2","addr:street":"Bene't Street","addr:city":"Cambridge","addr:postcode":"CB2 3QN","start_date":"c.1033"}},
          {"type":"way","id":202,"center":{"lat":52.2081234,"lon":0.1170987},"tags":{"amenity":"place_of_worship","building":"church","name":"The Round Church"}},
          {"type":"relation","id":303,"tags":{"amenity":"place_of_worship","name":"No centre"}},
          {"type":"node","id":404,"lat":52.1,"lon":0.2,"tags":{"amenity":"place_of_worship"}}
        ]}
        """;

    private static readonly string OverpassCsv = string.Join("\n",
        Header,
        ""","St Bene't's, ""Old"" Church",1033,52.2053000,0.1218000,,"2 Bene't Street, Cambridge, CB2 3QN","Cambridge St Bene't's, ""Old"" Church",0,,0,0""",
        ",The Round Church,,52.2081234,0.1170987,Church,,Round Church,0,,0,0",
        ",(place_of_worship),,52.1000000,0.2000000,,,(place_of_worship),0,,0,0");

    // GeoJSON as overpass-turbo exports it: a polygon way (centroid) and a point node.
    private const string GeoJsonSample = """
        {"type":"FeatureCollection","features":[
          {"type":"Feature","properties":{"@id":"way/555","building":"chapel","name":"King's College Chapel"},"geometry":{"type":"Polygon","coordinates":[[[0.1160,52.2040],[0.1170,52.2040],[0.1170,52.2050],[0.1160,52.2050]]]}},
          {"type":"Feature","properties":{"@id":"node/666","amenity":"place_of_worship","name":"Little St Mary's"},"geometry":{"type":"Point","coordinates":[0.1195,52.2019]}}
        ]}
        """;

    private static readonly string GeoJsonCsv = string.Join("\n",
        Header,
        ",King's College Chapel,,52.2045000,0.1165000,Chapel,,King's College Chapel,0,,0,0",
        ",Little St Mary's,,52.2019000,0.1195000,,,Little St Mary's,0,,0,0");

    private static readonly string[] Forbidden = ["title=", "placeholder=", "emptyHint", "hintline", "pick a feature type", "Import CSV", "Automation only works"];

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }

        // 1. The window, its page and the overpass-turbo frame.
        var win = ctx.Window.OpenSearch();
        var core = await win.Core.WaitAsync(TimeSpan.FromSeconds(15));
        bool pageReady = await WaitAsync(async () => (await Eval(core, "typeof buildQuery === 'function' && typeof window.__onDataCopied === 'function'")).ValueKind == JsonValueKind.True, 15000);
        bool portal = await win.PortalLoaded.WaitAsync(TimeSpan.FromSeconds(30));
        var area = SystemParameters.WorkArea;
        double wantW = Math.Min(1920, Math.Floor(area.Width * 0.95)), wantH = Math.Min(1290, Math.Floor(area.Height * 0.95));
        ctx.Fact("work area", $"{area.Width}x{area.Height} DIP");
        ctx.Check("Area Search opens at min(1920x1290, 95% of the work area), owned, on the vmap.example page; overpass-turbo loads",
            win.Title == "Area Search" && win.Width == wantW && win.Height == wantH && ReferenceEquals(win.Owner, ctx.Window)
            && core.Source == "https://vmap.example/search/searchmap.html" && pageReady && portal
            && ctx.Factory.RequestedHosts.ContainsKey("overpass-turbo.eu"),
            $"{win.Width}x{win.Height} (want {wantW}x{wantH}); {core.Source}; page {pageReady}; portal {portal}");
        ctx.Check("the Search button reuses the open window", ReferenceEquals(ctx.Window.OpenSearch(), win)
            && ctx.Window.OwnedWindows.OfType<SearchWindow>().Count() == 1);

        // 2. buildQuery.
        var q = await Eval(core, """
            (function () {
              function q(f, t, p, c, n) {
                elFeature.value = f; populateTypes(); elOsmType.value = t;
                elPlace.value = p; elCountry.value = c; elNameContains.value = n;
                return buildQuery();
              }
              var r = [
                q('amenity', 'place_of_worship', 'Cambridge', 'United Kingdom', ''),
                q('amenity', 'place_of_worship', 'Cambridge', '', ''),
                q('amenity', 'place_of_worship', 'Cambridge', 'United Kingdom', 'x'),
                q('historic', '', 'Say "hi" \\ there', 'United Kingdom', ''),
                q('amenity', '', '  ', 'United Kingdom', '')
              ];
              q('amenity', '', '', 'United Kingdom', ''); buildPreview();
              return r;
            })()
            """);
        string[] got = q.EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
        string[] want =
        [
            Lines("[out:json][timeout:60];",
                  "area[\"name\"=\"United Kingdom\"][\"boundary\"=\"administrative\"]->.country;",
                  "area[\"name\"=\"Cambridge\"][\"boundary\"=\"administrative\"]->.searchArea;",
                  "(",
                  "  nwr[\"amenity\"=\"place_of_worship\"](area.searchArea)(area.country);",
                  ");",
                  "out tags center;"),
            Lines("[out:json][timeout:60];",
                  "area[\"name\"=\"Cambridge\"][\"boundary\"=\"administrative\"]->.searchArea;",
                  "(",
                  "  nwr[\"amenity\"=\"place_of_worship\"](area.searchArea);",
                  ");",
                  "out tags center;"),
            Lines("[out:json][timeout:60];",
                  "area[\"name\"=\"United Kingdom\"][\"boundary\"=\"administrative\"]->.country;",
                  "area[\"name\"=\"Cambridge\"][\"boundary\"=\"administrative\"]->.searchArea;",
                  "(",
                  "  nwr[\"amenity\"=\"place_of_worship\"][\"name\"~\"x\",i](area.searchArea)(area.country);",
                  ");",
                  "out tags center;"),
            Lines("[out:json][timeout:60];",
                  "area[\"name\"=\"United Kingdom\"][\"boundary\"=\"administrative\"]->.country;",
                  "area[\"name\"=\"Say \\\"hi\\\" \\\\ there\"][\"boundary\"=\"administrative\"]->.searchArea;",
                  "(",
                  "  nwr[\"historic\"](area.searchArea)(area.country);",
                  ");",
                  "out tags center;"),
            ""
        ];
        var bad = Enumerable.Range(0, want.Length).Where(i => i >= got.Length || got[i] != want[i]).ToList();
        ctx.Check("buildQuery: the exact query; no country; a name filter; escaping; a blank place gives none", bad.Count == 0,
            bad.Count == 0 ? "5 cases" : string.Join(" | ", bad.Select(i => $"#{i + 1}: {(i < got.Length ? got[i].Replace("\n", "\\n") : "-")}")));

        // 4. No hints: the page as rendered, and a grep over the shipped wwwroot (vendored libs aside).
        var dom = await Eval(core, """
            ({ attrs: document.querySelectorAll('[title],[placeholder]').length,
               empty: !!document.getElementById('emptyHint') || !!document.querySelector('.hintline'),
               items: document.getElementById('items').children.length,
               ql: document.getElementById('ql').textContent,
               copyData: document.getElementById('copyData').textContent.trim(),
               runOff: document.getElementById('copyQuery').disabled })
            """);
        string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var hits = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).StartsWith("lib" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .Where(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => Forbidden.Where(s => File.ReadAllText(f).Contains(s, StringComparison.Ordinal)).Select(s => $"{Path.GetRelativePath(root, f)}: {s}"))
            .ToList();
        ctx.Check("no placeholders, tooltips or hint strings (page and shipped wwwroot)",
            hits.Count == 0 && dom.GetProperty("attrs").GetInt32() == 0 && !dom.GetProperty("empty").GetBoolean()
            && dom.GetProperty("items").GetInt32() == 0 && dom.GetProperty("ql").GetString() == ""
            && dom.GetProperty("copyData").GetString() == "Copy Data" && dom.GetProperty("runOff").GetBoolean(),
            hits.Count > 0 ? string.Join("; ", hits) : dom.ToString());

        // 3. Clipboard round trip without the macro: sample → __onDataCopied → CSV.
        string? csv1 = await ConvertAsync(ctx, core, OverpassSample);
        var st1 = await PageStatus(core);
        ctx.Check("Overpass JSON → the expected CSV on the clipboard (header, blank IDs, 7 dp, quoting)",
            csv1 == OverpassCsv && st1.Status == "Converted 3 feature(s) → CSV on the clipboard." && st1.Count == "3",
            csv1 == OverpassCsv ? $"{st1.Status} [{st1.Count}]" : $"got: {csv1?.Replace("\n", "\\n")}");

        int before = vm.Project!.Pins.Count;
        ctx.Dialogs.ChoiceAnswers.Enqueue(1);   // Import CSV → Clipboard
        await vm.ImportCsvCommand.ExecuteAsync(null);
        var added = vm.Project.Pins.Skip(before).ToList();
        var first = added.FirstOrDefault();
        ctx.Check("Import CSV (clipboard) adds the 3 pins with the fields intact",
            added.Count == 3 && first is not null && first.Title == "St Bene't's, \"Old\" Church" && first.Year == "1033"
            && first.Latitude == 52.2053 && first.Longitude == 0.1218 && first.Info == "2 Bene't Street, Cambridge, CB2 3QN"
            && first.Search == "Cambridge St Bene't's, \"Old\" Church" && added[1].Description == "Church" && added.All(x => !string.IsNullOrEmpty(x.ID)),
            $"{added.Count} added; {vm.Status.Text}");

        string? csv2 = await ConvertAsync(ctx, core, GeoJsonSample);
        ctx.Check("GeoJSON (overpass-turbo export) → the expected CSV", csv2 == GeoJsonCsv, csv2?.Replace("\n", "\\n") ?? "no CSV");

        ctx.Clipboard.Text = "hello";
        await Eval(core, "window.__onDataCopied(); true");
        await Task.Delay(400);
        var st3 = await PageStatus(core);
        ctx.Check("text that is not JSON: the fact on the status line, the clipboard untouched",
            st3.Status == "No JSON found on the clipboard." && st3.Class == "err" && ctx.Clipboard.Text == "hello", $"{st3.Status} ({st3.Class})");

        // 5 (wiring). The buttons post their macros with coordinates inside the frame; the
        // macros are recorded, not run.
        await Eval(core, "elPlace.value = 'Cambridge'; elPlace.dispatchEvent(new Event('input')); true");
        var query = (await Eval(core, "buildQuery()")).GetString();
        var frame = await Eval(core, "(function () { var r = frameRect(); return { l: r.left, t: r.top, w: r.width, h: r.height }; })()");
        await Eval(core, "document.getElementById('copyQuery').click(); true");
        bool pasted = await WaitAsync(() => Task.FromResult(win.Host!.RecordedMacros.Any(m => m.Action == "MACRO_PASTE_RUN")), 3000);
        var st4 = await PageStatus(core);
        var paste = win.Host!.RecordedMacros.FirstOrDefault(m => m.Action == "MACRO_PASTE_RUN");
        ctx.Check("Paste and Run: the query to the clipboard, then MACRO_PASTE_RUN with points inside the frame",
            pasted && ctx.Clipboard.Text == query && st4.Status == "Query pasted into overpass-turbo and run."
            && Inside(frame, paste.Coords, "editX", "editY") && Inside(frame, paste.Coords, "runX", "runY"),
            pasted ? string.Join(", ", paste.Coords.Select(kv => $"{kv.Key}={kv.Value:0}")) + $"; {st4.Status}" : "no macro");

        ctx.Clipboard.Text = OverpassSample;
        await Eval(core, "document.getElementById('copyData').click(); true");
        bool copied = await WaitAsync(() => Task.FromResult(ctx.Clipboard.Text?.StartsWith(Header, StringComparison.Ordinal) == true), 5000);
        var data = win.Host.RecordedMacros.FirstOrDefault(m => m.Action == "MACRO_DATA_COPY");
        ctx.Check("Copy Data: MACRO_DATA_COPY with points inside the frame, then the conversion",
            copied && ctx.Clipboard.Text == OverpassCsv && data.Coords is not null
            && Inside(frame, data.Coords, "dataTabX", "dataTabY") && Inside(frame, data.Coords, "dataPaneX", "dataPaneY"),
            data.Coords is null ? "no macro" : string.Join(", ", data.Coords.Select(kv => $"{kv.Key}={kv.Value:0}")));

        // Evidence: the window, and the macro targets marked on it (for checking against
        // the live overpass-turbo layout).
        await Task.Delay(1500);
        var png = await CaptureAsync(core);
        await File.WriteAllBytesAsync(Path.Combine(ctx.OutDir, "area-search.png"), png);
        await File.WriteAllBytesAsync(Path.Combine(ctx.OutDir, "macro-targets.png"), MarkTargets(png, (paste.Coords ?? []).Concat(data.Coords ?? []).ToList()));
        var frameStats = ImageCheck.Analyse(CropPng(png, frame));
        ctx.Check("the overpass-turbo frame is rendered", frameStats.DistinctColours > 50 && frameStats.TopColourShare < 0.95,
            $"{frameStats.DistinctColours} colours, top {frameStats.TopColourShare:P0}");

        // The page's own console saw the host.
        var log = await Eval(core, "_logBuffer.join('\\n')");
        ctx.Check("host outcomes reach the page's debug log", log.GetString() is { } l && l.Contains("HOST: Clipboard set OK", StringComparison.Ordinal)
            && l.Contains("HOST: overpass-turbo loaded", StringComparison.Ordinal));

        // Close and reopen.
        win.Close();
        await Task.Delay(200);
        var again = ctx.Window.OpenSearch();
        bool fresh = !ReferenceEquals(again, win) && await again.Core.WaitAsync(TimeSpan.FromSeconds(15)) is not null;
        again.Close();
        ctx.Check("closing and reopening gives a fresh window", fresh);
    }

    private static async Task<string?> ConvertAsync(SelfTestContext ctx, CoreWebView2 core, string sample)
    {
        ctx.Clipboard.Text = sample;
        await Eval(core, "window.__onDataCopied(); true");
        return await WaitAsync(() => Task.FromResult(ctx.Clipboard.Text?.StartsWith(Header, StringComparison.Ordinal) == true), 5000)
            ? ctx.Clipboard.Text : null;
    }

    private static async Task<(string? Status, string? Class, string? Count)> PageStatus(CoreWebView2 core)
    {
        var s = await Eval(core, "({ s: elStatus.textContent, c: elStatus.className, n: elCount.textContent })");
        return (s.GetProperty("s").GetString(), s.GetProperty("c").GetString(), s.GetProperty("n").GetString());
    }

    private static bool Inside(JsonElement frame, Dictionary<string, double>? c, string x, string y)
    {
        if (c is null || !c.TryGetValue(x, out double px) || !c.TryGetValue(y, out double py)) return false;
        double l = frame.GetProperty("l").GetDouble(), t = frame.GetProperty("t").GetDouble();
        return px >= l && px <= l + frame.GetProperty("w").GetDouble() && py >= t && py <= t + frame.GetProperty("h").GetDouble();
    }

    private static async Task<JsonElement> Eval(CoreWebView2 core, string script)
    {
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

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    private static async Task<byte[]> CaptureAsync(CoreWebView2 core)
    {
        using var ms = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
        return ms.ToArray();
    }

    private static byte[] CropPng(byte[] png, JsonElement frame)
    {
        var src = ImageCodec.Decode(png);
        int l = (int)frame.GetProperty("l").GetDouble(), t = (int)frame.GetProperty("t").GetDouble();
        int w = Math.Min((int)frame.GetProperty("w").GetDouble(), src.PixelWidth - l), h = Math.Min((int)frame.GetProperty("h").GetDouble(), src.PixelHeight - t);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(new CroppedBitmap(src, new Int32Rect(l, t, w, h))));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>The capture with a red cross and label at every macro target (CSS px = device px here).</summary>
    private static byte[] MarkTargets(byte[] png, List<KeyValuePair<string, double>> coords)
    {
        var src = ImageCodec.Decode(png);
        var pen = new Pen(Brushes.Red, 3);
        pen.Freeze();
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(src, new Rect(0, 0, src.PixelWidth, src.PixelHeight));
            foreach (var xKey in coords.Select(kv => kv.Key).Where(k => k.EndsWith('X')))
            {
                string name = xKey[..^1];
                var x = coords.First(kv => kv.Key == xKey).Value;
                var y = coords.First(kv => kv.Key == name + "Y").Value;
                dc.DrawLine(pen, new Point(x - 12, y), new Point(x + 12, y));
                dc.DrawLine(pen, new Point(x, y - 12), new Point(x, y + 12));
                var text = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.Red, 1.0);
                dc.DrawText(text, new Point(x + 8, y + 6));
            }
        }
        var rtb = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
