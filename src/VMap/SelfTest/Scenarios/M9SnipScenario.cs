using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Export;
using VMap.Imaging;
using VMap.Models;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M9 acceptance (docs §8 M9, §5.5): Export Path with manual snips. The snips are real
/// right-button drags dispatched into the page, so they go through the capture-phase
/// listeners, snipFinish and SNIP_RESULT exactly as a mouse would. Run 1 snips every node
/// but node 2 (Auto); run 2 is cancelled from the banner; run 3 reloads the page mid-snip.
/// </summary>
public sealed class M9SnipScenario : ISelfTestScenario
{
    public string Name => "m9-snip";

    // Synthetic mouse and key events at CSS-pixel positions (document capture phase first).
    private const string Events = """
        window.__m9 = {
          mouse: function (type, x, y, button) {
            var t = type === 'mousedown' ? (document.elementFromPoint(x, y) || document.body) : document;
            return t.dispatchEvent(new MouseEvent(type, { bubbles: true, cancelable: true, view: window,
              clientX: x, clientY: y, button: button, buttons: type === 'mouseup' ? 0 : (button === 2 ? 2 : 1) }));
          },
          drag: function (x0, y0, x1, y1) {
            this.mouse('mousedown', x0, y0, 2); this.mouse('mousemove', x1, y1, 2); this.mouse('mouseup', x1, y1, 2);
          },
          banner: function () {
            var b = document.getElementById('snip-banner');
            if (!b) return null;
            return { shown: getComputedStyle(b).display !== 'none', label: document.getElementById('snip-node-label').textContent,
              buttons: Array.prototype.map.call(b.querySelectorAll('button'), function (x) { return x.textContent; }),
              children: b.children.length, hint: !!b.querySelector('.snip-hint'), text: b.innerText };
          }
        };
        true;
        """;

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }
        var p = vm.Project!;
        if (p.Paths.Count == 0 || p.Pins.Count == 0) { ctx.Check("fixture has a path and pins", false); return; }
        var path = p.Paths[0];
        var nodes = path.Nodes.Where(n => !n.IsRouteNode).ToList();
        if (nodes.Count < 3) { ctx.Check("fixture path has 3+ exportable nodes", false); return; }
        await Post(ctx, "SELECT_PATH", new { pathId = path.ID, nodeId = (string?)null });

        var st = await ctx.Bridge.RequestAsync("stats");
        int vw = st.GetProperty("vw").GetInt32(), vh = st.GetProperty("vh").GetInt32();
        var (probe, _) = await ctx.CaptureMapAsync("probe.png");
        var (bmpW, bmpH) = Size(probe);
        ctx.Fact("viewport", $"{vw}x{vh} CSS px, capture {bmpW}x{bmpH} px");

        // ── Run 1: node 1 snip (and the armed-state checks), node 2 Auto, the rest snips ──
        var before = await vm.Captures!.GetViewAsync();
        string out1 = Path.Combine(ctx.OutDir, "export-manual.docx");
        ctx.Dialogs.DocxAnswers.Enqueue(out1);
        ctx.Dialogs.ChoiceAnswers.Enqueue(0);
        var run = vm.ExportPathCommand.ExecuteAsync(null);

        var rects = new Dictionary<int, (int X, int Y, int W, int H)>();
        for (int i = 0; i < nodes.Count; i++)
        {
            string label = $"Node {i + 1} of {nodes.Count} — {Title(nodes[i])}";
            if (!await WaitArmedAsync(ctx, label, run)) { ctx.Check($"node {i + 1} armed with '{label}'", false, vm.Status.Text); break; }
            if (i == 0)
            {
                await ArmedChecksAsync(ctx, vm, p, path, nodes, label);
                rects[0] = (100, 80, 300, 200);
            }
            else if (i == 1)
            {
                await ctx.EvalAsync("document.getElementById('snip-btn-auto').click(); true;");
                continue;
            }
            else
            {
                // Around the node (the view's centre), so the snip has the ringed pin in it.
                rects[i] = (vw / 2 - 160 + 10 * i, vh / 2 - 120, 320, 240);
            }
            var r = rects[i];
            await ctx.EvalAsync(Inv($"__m9.drag({r.X}, {r.Y}, {r.X + r.W}, {r.Y + r.H}); true;"));
        }
        await run.WaitAsync(TimeSpan.FromSeconds(60));
        var after = await vm.Captures.GetViewAsync();
        ctx.Check("export written", File.Exists(out1) && vm.Status.Text == $"Export written: {out1}", vm.Status.Text);
        ctx.Check("the map view is restored after the export", Same(before, after), $"{before} -> {after}");
        var endState = await ctx.Bridge.RequestAsync("mapState");
        var banner = await Banner(ctx);
        ctx.Check("afterwards: export mode off, drags back on, banner hidden, no snip pending",
            !endState.GetProperty("exportMode").GetBoolean() && endState.GetProperty("draggable").GetInt32() > 0
            && banner is { } b0 && !b0.GetProperty("shown").GetBoolean() && !ctx.Bridge.IsSnipPending,
            $"draggable {endState.GetProperty("draggable").GetInt32()}");
        if (!File.Exists(out1)) return;

        var caps = NodeCaptures(await File.ReadAllBytesAsync(out1), nodes);
        if (caps.Count != nodes.Count) { ctx.Check("one capture per node", false, $"{caps.Count} for {nodes.Count}"); return; }
        var sizes = caps.Select(c => Size(c.Jpeg)).ToList();
        ctx.Fact("node captures", string.Join(", ", caps.Select((c, k) => $"{k + 1}: {sizes[k].W}x{sizes[k].H} px, {c.Cx}x{c.Cy} EMU")));

        // 2. The node 1 snip: the dragged box mapped onto the capture, fitted inside 8 cm.
        var want = ((int)Math.Round(300.0 * bmpW / vw), (int)Math.Round(200.0 * bmpH / vh));
        var fit1 = DocxWriter.FitWithinBox(caps[0].Jpeg, DocxWriter.HalfPageImageEmu, DocxWriter.HalfPageImageEmu);
        ctx.Check("node 1 snip: JPEG of the dragged box, fitted inside 8 cm",
            IsJpeg(caps[0].Jpeg) && sizes[0] == want && (caps[0].Cx, caps[0].Cy) == fit1 && Math.Max(caps[0].Cx, caps[0].Cy) == DocxWriter.HalfPageImageEmu,
            $"{sizes[0]} want {want}; {caps[0].Cx}x{caps[0].Cy} EMU");

        // 3. Auto for node 2 only: the automated square at 2,650,000 EMU; every other node is a snip.
        int side = (int)Math.Round(Math.Min(bmpW, bmpH) * 0.5);
        bool node2Auto = caps[1].Cx == DocxWriter.NodeCaptureEmu && caps[1].Cy == DocxWriter.NodeCaptureEmu && sizes[1] == (side, side);
        bool othersManual = Enumerable.Range(0, nodes.Count).Where(k => k != 1).All(k =>
            rects.TryGetValue(k, out var rr) && sizes[k] == ((int)Math.Round(rr.W * (double)bmpW / vw), (int)Math.Round(rr.H * (double)bmpH / vh))
            && Math.Max(caps[k].Cx, caps[k].Cy) == DocxWriter.HalfPageImageEmu);
        ctx.Check("Auto gives the automated capture for that node only", node2Auto && othersManual,
            $"node 2 {sizes[1]} {caps[1].Cx}x{caps[1].Cy}; others manual: {othersManual}");

        // The snip is the view that was under the box: node 3 again, same selection, same crop.
        var n3 = nodes[2];
        await Post(ctx, "SELECT_PATH", new { pathId = path.ID, nodeId = n3.ID });
        await ctx.Bridge.RequestAsync("fitPoint", new { lat = n3.Latitude, lng = n3.Longitude, zoom = (int?)null });
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 8000 }, TimeSpan.FromSeconds(12));
        var (live, _) = await ctx.CaptureMapAsync("node3-live.png");
        var r3 = rects[2];
        var crop = new Int32Rect((int)Math.Round(r3.X * (double)bmpW / vw), (int)Math.Round(r3.Y * (double)bmpH / vh), sizes[2].W, sizes[2].H);
        double same = FarPixels(caps[2].Jpeg, live, crop);
        double shifted = FarPixels(caps[2].Jpeg, live, crop with { X = crop.X + 60, Y = crop.Y + 45 });
        await File.WriteAllBytesAsync(Path.Combine(ctx.OutDir, "node3-snip.jpg"), caps[2].Jpeg);
        ctx.Check("the snip matches the live map under the same box (control: shifted box)",
            same < 0.01 && shifted > same * 3, $"far pixels {same:P2}, shifted {shifted:P2}");

        // ── Run 2: Cancel Export from the banner ──
        var before2 = await vm.Captures.GetViewAsync();
        string out2 = Path.Combine(ctx.OutDir, "export-cancelled.docx");
        ctx.Dialogs.DocxAnswers.Enqueue(out2);
        ctx.Dialogs.ChoiceAnswers.Enqueue(0);
        run = vm.ExportPathCommand.ExecuteAsync(null);
        bool armed2 = await WaitArmedAsync(ctx, $"Node 1 of {nodes.Count} — {Title(nodes[0])}", run);
        await ctx.EvalAsync("document.getElementById('snip-btn-cancel').click(); true;");
        await run.WaitAsync(TimeSpan.FromSeconds(30));
        var after2 = await vm.Captures.GetViewAsync();
        var st2 = await ctx.Bridge.RequestAsync("mapState");
        ctx.Check("Cancel Export: no file, the view restored, export mode off",
            armed2 && !File.Exists(out2) && vm.Status.Text == "Export cancelled." && Same(before2, after2)
            && !st2.GetProperty("exportMode").GetBoolean() && !vm.IsExporting && !ctx.Bridge.IsSnipPending,
            $"{vm.Status.Text}; {before2} -> {after2}");

        // ── Run 3: the page reloads mid-snip (F-49) ──
        string out3 = Path.Combine(ctx.OutDir, "export-reloaded.docx");
        ctx.Dialogs.DocxAnswers.Enqueue(out3);
        ctx.Dialogs.ChoiceAnswers.Enqueue(0);
        run = vm.ExportPathCommand.ExecuteAsync(null);
        bool armed3 = await WaitArmedAsync(ctx, $"Node 1 of {nodes.Count} — {Title(nodes[0])}", run);
        await ctx.EvalAsync("setTimeout(function () { location.reload(); }, 0); true;");
        bool ended = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) == run;
        await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15));
        await Task.Delay(300);
        var pin = p.Pins[^1];
        await Post(ctx, "SELECT", new { id = pin.ID });
        ctx.Check("a reload mid-snip cancels the export; map messages flow again afterwards",
            armed3 && ended && !File.Exists(out3) && vm.Status.Text == "Export cancelled." && vm.Selection is Selection.Pin sp && sp.Model == pin,
            $"ended {ended}; {vm.Status.Text}; selection {vm.Selection.GetType().Name}");
    }

    /// <summary>Checks made while node 1 is armed (acceptance 1 and 5, plus the snip gestures).</summary>
    private static async Task ArmedChecksAsync(SelfTestContext ctx, MainViewModel vm, Domain.Project p, PathData path, List<LocationData> nodes, string label)
    {
        // 1. The banner: the label, Auto and Cancel Export, nothing else.
        var b = await Banner(ctx);
        ctx.Check("banner: label, Auto and Cancel Export, no hint line",
            b is { } x && x.GetProperty("shown").GetBoolean() && x.GetProperty("label").GetString() == label
            && x.GetProperty("buttons").EnumerateArray().Select(e => e.GetString()).SequenceEqual(["Auto", "Cancel Export"])
            && x.GetProperty("children").GetInt32() == 3 && !x.GetProperty("hint").GetBoolean(),
            b?.GetProperty("text").GetString()?.Replace('\n', ' ') ?? "no banner");
        ctx.Fact("banner label", label);

        // Framing stays possible: no shield, map pan and wheel zoom enabled.
        var s = await ctx.Bridge.RequestAsync("mapState");
        ctx.Check("while armed the map pans and zooms (no shield)",
            !s.GetProperty("shield").GetBoolean() && s.GetProperty("panZoom").GetBoolean());

        // 5. SELECT is ignored; path pins cannot be dragged or ringed from the page.
        var selBefore = vm.Selection;
        string? ringBefore = s.GetProperty("selection").GetProperty("node").GetString();
        string? pathBefore = s.GetProperty("selection").GetProperty("path").GetString();
        await Post(ctx, "SELECT", new { id = p.Pins[0].ID });
        // Press and click another path pin: ungated, that would ring it (same path) or
        // emphasise its path (another path).
        var clicked = await ctx.EvalAsync(Inv($$"""
            (function () {
              var target = null;
              map.eachLayer(function (l) { if (!target && l._nodeId && l._nodeId !== {{JsonSerializer.Serialize(ringBefore)}} && l._icon) target = l; });
              if (!target) return null;
              ['mousedown', 'mouseup', 'click'].forEach(function (t) {
                target._icon.dispatchEvent(new MouseEvent(t, { bubbles: true, cancelable: true, view: window, button: 0, buttons: t === 'mousedown' ? 1 : 0 }));
              });
              return target._nodeId;
            })();
            """));
        await Task.Delay(100);
        var s2 = await ctx.Bridge.RequestAsync("mapState");
        var sel2 = s2.GetProperty("selection");
        ctx.Check("while armed: SELECT ignored, path pins not draggable, a pin press/click changes nothing",
            vm.Selection.IsSame(selBefore) && s2.GetProperty("draggable").GetInt32() == 0 && clicked.ValueKind == JsonValueKind.String
            && sel2.GetProperty("node").GetString() == ringBefore && sel2.GetProperty("path").GetString() == pathBefore && ctx.Bridge.IsSnipPending,
            $"selection {vm.Selection.GetType().Name}, draggable {s2.GetProperty("draggable").GetInt32()}, clicked {clicked}, ring {sel2.GetProperty("node")} (was {ringBefore})");

        // Right-button gestures: a tiny drag and an Esc'd drag keep the snip armed; the
        // context menu is swallowed.
        await ctx.EvalAsync("__m9.drag(100, 100, 104, 104); true;");
        await Task.Delay(150);
        bool tiny = ctx.Bridge.IsSnipPending && (await Banner(ctx))?.GetProperty("shown").GetBoolean() == true;
        await ctx.CaptureMapAsync("armed-banner.png");
        await ctx.EvalAsync("__m9.mouse('mousedown', 120, 120, 2); __m9.mouse('mousemove', 400, 330, 2); true;");
        await ctx.CaptureMapAsync("armed-dragging.png");
        var esc = await ctx.EvalAsync("""
            (function () {
              var drawn = getComputedStyle(document.getElementById('snip-rect')).display === 'block';
              document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
              var hidden = getComputedStyle(document.getElementById('snip-rect')).display === 'none';
              __m9.mouse('mouseup', 400, 330, 2);
              var menuTarget = document.elementFromPoint(500, 500);
              var menuAllowed = menuTarget.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, view: window, clientX: 500, clientY: 500, button: 2 }));
              return { drawn: drawn, hidden: hidden, menuAllowed: menuAllowed, menuShown: getComputedStyle(document.getElementById('custom-menu')).display !== 'none' };
            })();
            """);
        await Task.Delay(150);
        bool stillArmed = ctx.Bridge.IsSnipPending && (await Banner(ctx))?.GetProperty("shown").GetBoolean() == true;
        ctx.Check("a drag under 8 px and an Esc'd drag keep the snip armed; the context menu is swallowed",
            tiny && stillArmed && esc.GetProperty("drawn").GetBoolean() && esc.GetProperty("hidden").GetBoolean()
            && !esc.GetProperty("menuAllowed").GetBoolean() && !esc.GetProperty("menuShown").GetBoolean(),
            esc.ToString());
    }

    private static async Task<bool> WaitArmedAsync(SelfTestContext ctx, string label, Task run)
    {
        for (int i = 0; i < 600 && !run.IsCompleted; i++)
        {
            if (ctx.Bridge.IsSnipPending)
            {
                if (await ctx.EvalAsync("window.__m9 ? true : false") is { ValueKind: JsonValueKind.False }) await ctx.EvalAsync(Events);
                if (await Banner(ctx) is { } b && b.GetProperty("shown").GetBoolean() && b.GetProperty("label").GetString() == label) return true;
            }
            await Task.Delay(50);
        }
        return false;
    }

    private static async Task<JsonElement?> Banner(SelfTestContext ctx)
    {
        var r = await ctx.EvalAsync("window.__m9 ? __m9.banner() : (document.getElementById('snip-banner') ? { shown: getComputedStyle(document.getElementById('snip-banner')).display !== 'none' } : null)");
        return r.ValueKind == JsonValueKind.Object ? r : null;
    }

    /// <summary>Each exportable node's capture in the document: its extent and its JPEG (heading, then the capture paragraph).</summary>
    private static List<(long Cx, long Cy, byte[] Jpeg)> NodeCaptures(byte[] docx, List<LocationData> nodes)
    {
        var sig = DocxSignature.Of(docx);
        var media = DocxSignature.Media(docx);
        var parts = sig.Select(l => l.Split('|')).ToList();   // kind, pb, br, ext, text
        var list = new List<(long, long, byte[])>();
        int from = 0;
        foreach (var n in nodes)
        {
            int h = parts.FindIndex(from, x => x[3].Length == 0 && x[4] == Title(n));
            if (h < 0 || h + 1 >= parts.Count || parts[h + 1][3].Length == 0) break;
            int mediaIndex = parts.Take(h + 1).Sum(x => x[3].Length == 0 ? 0 : x[3].Split(';').Length);
            var ext = parts[h + 1][3].Split(';')[0].Split('x');
            list.Add((long.Parse(ext[0]), long.Parse(ext[1]), media[mediaIndex]));
            from = h + 2;
        }
        return list;
    }

    /// <summary>Share of pixels differing by more than 64 in any channel between a JPEG and a crop of a PNG.</summary>
    private static double FarPixels(byte[] jpeg, byte[] png, Int32Rect crop)
    {
        var a = Bgr(new FormatConvertedBitmap(Decode(jpeg), PixelFormats.Bgr32, null, 0));
        var src = Decode(png);
        crop.Width = Math.Min(crop.Width, src.PixelWidth - crop.X);
        crop.Height = Math.Min(crop.Height, src.PixelHeight - crop.Y);
        var bb = Bgr(new FormatConvertedBitmap(new CroppedBitmap(src, crop), PixelFormats.Bgr32, null, 0));
        if (a.W != bb.W || a.H != bb.H) return 1;
        int far = 0;
        for (int i = 0; i < a.Px.Length; i += 4)
            if (Math.Abs(a.Px[i] - bb.Px[i]) > 64 || Math.Abs(a.Px[i + 1] - bb.Px[i + 1]) > 64 || Math.Abs(a.Px[i + 2] - bb.Px[i + 2]) > 64) far++;
        return (double)far / (a.Px.Length / 4);
    }

    private static (byte[] Px, int W, int H) Bgr(BitmapSource s)
    {
        var px = new byte[s.PixelWidth * s.PixelHeight * 4];
        s.CopyPixels(px, s.PixelWidth * 4, 0);
        return (px, s.PixelWidth, s.PixelHeight);
    }

    private static BitmapSource Decode(byte[] img) =>
        BitmapDecoder.Create(new MemoryStream(img), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];

    private static (int W, int H) Size(byte[] img)
    {
        var f = BitmapDecoder.Create(new MemoryStream(img), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return (f.PixelWidth, f.PixelHeight);
    }

    private static bool IsJpeg(byte[] b) => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8;

    private static bool Same((double Lat, double Lng, double Zoom) a, (double Lat, double Lng, double Zoom) b) =>
        Math.Abs(a.Lat - b.Lat) < 1e-9 && Math.Abs(a.Lng - b.Lng) < 1e-9 && a.Zoom == b.Zoom;

    private static string Title(LocationData n) => string.IsNullOrWhiteSpace(n.Title) ? "(untitled)" : n.Title!;

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(60);
    }
}
