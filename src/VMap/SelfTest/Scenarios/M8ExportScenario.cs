using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Export;
using VMap.Imaging;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M8 acceptance (docs §8 M8): automated Export Path against the golden documents.
/// churches' golden is untouched videoMap output, so its structure must match element for
/// element; BOE's golden was later edited in Word, so it gets the loose check (node count,
/// route nodes absent). Also: captures without the sight, the view restored, the guard,
/// a locked target, capture freshness and the route-only refusal.
/// </summary>
public sealed class M8ExportScenario : ISelfTestScenario
{
    public string Name => "m8-export";

    public async Task RunAsync(SelfTestContext ctx)
    {
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        string sandbox = Path.GetDirectoryName(xlsx)!;
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }
        var p = vm.Project!;
        if (p.Paths.Count == 0) { ctx.Check("fixture has a path", false); return; }
        var path = p.Paths[0];
        var exportable = path.Nodes.Where(n => !n.IsRouteNode).ToList();
        await Post(ctx, "SELECT_PATH", new { pathId = path.ID, nodeId = (string?)null });

        // Export (Auto), checking the guard while it runs and the view before/after.
        var before = await vm.Captures!.GetViewAsync();
        string out1 = Path.Combine(ctx.OutDir, "export-auto.docx");
        ctx.Dialogs.DocxAnswers.Enqueue(out1);
        ctx.Dialogs.ChoiceAnswers.Enqueue(1);
        var run = vm.ExportPathCommand.ExecuteAsync(null);
        for (int i = 0; i < 100 && !vm.IsExporting && !run.IsCompleted; i++) await Task.Delay(20);
        bool guarded = vm.IsExporting && !vm.ExportPathCommand.CanExecute(null) && !vm.SaveCommand.CanExecute(null)
                       && !vm.DeleteCommand.CanExecute(null) && !vm.LoadListCommand.CanExecute(null) && !vm.IsNotExporting;
        await run;
        var after = await vm.Captures.GetViewAsync();
        ctx.Check("while exporting, Export/Save/Delete/Load are off and the panels disabled", guarded);
        ctx.Check("export written", File.Exists(out1) && vm.Status.Text == $"Export written: {out1}", vm.Status.Text);
        ctx.Check("the map view is restored after the export",
            Math.Abs(before.Lat - after.Lat) < 1e-9 && Math.Abs(before.Lng - after.Lng) < 1e-9 && before.Zoom == after.Zoom, $"{before} -> {after}");
        if (!File.Exists(out1)) return;
        byte[] ours = await File.ReadAllBytesAsync(out1);
        var sig = DocxSignature.Of(ours);
        await File.WriteAllLinesAsync(Path.Combine(ctx.OutDir, "signature-ours.txt"), sig);

        // 1. Golden structure.
        string golden = Path.Combine(sandbox, "golden", "New Path.docx");
        if (File.Exists(golden))
        {
            byte[] g = await File.ReadAllBytesAsync(golden);
            var gsig = DocxSignature.Of(g);
            await File.WriteAllLinesAsync(Path.Combine(ctx.OutDir, "signature-golden.txt"), gsig);
            if (IsPureExport(g))
            {
                var diffs = Enumerable.Range(0, Math.Max(sig.Count, gsig.Count))
                    .Where(i => i >= sig.Count || i >= gsig.Count || sig[i] != gsig[i])
                    .Select(i => $"#{i}: ours '{(i < sig.Count ? sig[i] : "-")}' golden '{(i < gsig.Count ? gsig[i] : "-")}'").ToList();
                ctx.Check("structure matches the golden export element for element", diffs.Count == 0,
                    diffs.Count == 0 ? $"{sig.Count} body elements" : $"{diffs.Count} differ; {string.Join(" | ", diffs.Take(3))}");
            }
            else
            {
                ctx.Fact("golden", "edited in Word after export: loose comparison only");
            }
        }

        // Node sections: one 2,650,000-EMU capture per exportable node, titles in order, route nodes absent.
        int nodeCaptures = sig.Count(l => l.Contains($"|{DocxWriter.NodeCaptureEmu}x{DocxWriter.NodeCaptureEmu}|", StringComparison.Ordinal));
        var texts = sig.Select(l => l[(l.LastIndexOf('|') + 1)..]).ToList();
        bool inOrder = IsSubsequence(exportable.Select(n => string.IsNullOrWhiteSpace(n.Title) ? "(untitled)" : n.Title!).ToList(), texts);
        var routeOnlyTitles = path.Nodes.Where(n => n.IsRouteNode).Select(n => n.Title).Where(t => !exportable.Any(e => e.Title == t)).ToList();
        ctx.Check("one node capture per exportable node, titles in order, route nodes left out",
            nodeCaptures == exportable.Count && inOrder && routeOnlyTitles.All(t => !texts.Contains(t ?? "")),
            $"{nodeCaptures} captures for {exportable.Count} nodes ({path.Nodes.Count - exportable.Count} route)");

        // 3. Captures: JPEG, the cover the size of the map view, node captures square and non-blank.
        var media = DocxSignature.Media(ours);
        var st = await ctx.Bridge.RequestAsync("stats");
        int vw = st.GetProperty("vw").GetInt32(), vh = st.GetProperty("vh").GetInt32();
        var sizes = media.Select(Size).ToList();
        var nodeImgs = media.Skip(1).Take(exportable.Count).ToList();
        bool jpegs = media.All(m => m.Length > 3 && m[0] == 0xFF && m[1] == 0xD8);
        // At zoom 22 a node inside an area is mostly that area's flat fill (97% in one CH
        // capture), so "rendered" here means: not one flat colour, not empty.
        bool squares = nodeImgs.All(m => Size(m) is var s && s.W == s.H && s.W == (int)Math.Round(Math.Min(vw, vh) * 0.5))
                       && nodeImgs.All(m => ImageCheck.Analyse(m) is var a && a.DistinctColours > 100 && a.TopColourShare < 0.99);
        ctx.Check("captures: JPEG; cover = map view; node captures square, half the view, rendered",
            jpegs && sizes.Count > 0 && sizes[0] == (vw, vh) && squares, $"cover {sizes.FirstOrDefault()} view {vw}x{vh}; nodes {string.Join(",", nodeImgs.Select(m => Size(m).W))}");

        // No sight circle in node captures (control: the detector does see it on the live map).
        var node0 = exportable[0];
        await Post(ctx, "SELECT_PATH", new { pathId = path.ID, nodeId = node0.ID });
        vm.Editor.SightCoordinates = EditorViewModel.FormatCoordinates(node0.Latitude, node0.Longitude);
        vm.SaveCommand.Execute(null);
        string out2 = Path.Combine(ctx.OutDir, "export-sight.docx");
        ctx.Dialogs.DocxAnswers.Enqueue(out2);
        ctx.Dialogs.ChoiceAnswers.Enqueue(1);
        await vm.ExportPathCommand.ExecuteAsync(null);
        double inExport = File.Exists(out2) ? SightShare(DocxSignature.Media(await File.ReadAllBytesAsync(out2))[1]) : 1;
        await ctx.Bridge.RequestAsync("fitPoint", new { lat = node0.Latitude, lng = node0.Longitude, zoom = (int?)null });
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 8000 }, TimeSpan.FromSeconds(12));
        var (live, _) = await ctx.CaptureMapAsync("sight-control.png");
        double onMap = SightShare(live);
        ctx.Check("no sight circle in the capture (control: it shows on the live map)", inExport < 0.05 && onMap > 0.30, $"export {inExport:P1}, live map {onMap:P1}");

        // 5. A locked target: the captures are kept and another name is asked for.
        string locked = Path.Combine(ctx.OutDir, "locked.docx");
        string second = Path.Combine(ctx.OutDir, "second.docx");
        await File.WriteAllBytesAsync(locked, [0]);
        int asks = ctx.Dialogs.Asked.Count(a => a.StartsWith("save docx", StringComparison.Ordinal));
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            ctx.Dialogs.DocxAnswers.Enqueue(locked);
            ctx.Dialogs.DocxAnswers.Enqueue(second);
            ctx.Dialogs.ChoiceAnswers.Enqueue(1);
            await vm.ExportPathCommand.ExecuteAsync(null);
        }
        ctx.Check("locked target: asked again, written to the second name",
            File.Exists(second) && ctx.Dialogs.Asked.Count(a => a.StartsWith("save docx", StringComparison.Ordinal)) == asks + 2 && vm.Status.Text == $"Export written: {second}", vm.Status.Text);

        // 7. Two captures 150 m apart at z22 differ (the idle wait follows the GL map).
        await ctx.Bridge.RequestAsync("fitPoint", new { lat = node0.Latitude, lng = node0.Longitude, zoom = (int?)null });
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 8000 }, TimeSpan.FromSeconds(12));
        var (c1, _) = await ctx.CaptureMapAsync("fresh-1.png");
        await ctx.Bridge.RequestAsync("fitPoint", new { lat = node0.Latitude + 150 / 111320.0, lng = node0.Longitude, zoom = (int?)null });
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 8000 }, TimeSpan.FromSeconds(12));
        var (c2, _) = await ctx.CaptureMapAsync("fresh-2.png");
        double differ = ImageCheck.DiffFraction(c1, c2);
        ctx.Check("consecutive captures 150 m apart differ", differ > 0.05, $"{differ:P1} of pixels differ");

        // 8. A path of route nodes only is refused before any dialog.
        await Post(ctx, "CREATE_PATH", new { lat = 51.5, lng = -0.12 });
        var routeOnly = p.Paths[^1];
        foreach (var n in routeOnly.Nodes) n.IsRouteNode = true;
        await Post(ctx, "SELECT_PATH", new { pathId = routeOnly.ID, nodeId = (string?)null });
        int asked = ctx.Dialogs.Asked.Count;
        await vm.ExportPathCommand.ExecuteAsync(null);
        ctx.Check("a route-only path is refused with the fact", vm.Status.Text == "The selected path has no pins to export." && ctx.Dialogs.Asked.Count == asked, vm.Status.Text);
    }

    private static bool IsPureExport(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        return zip.GetEntry("word/styles.xml") is null;
    }

    private static bool IsSubsequence(List<string> needle, List<string> hay)
    {
        int j = 0;
        foreach (string h in hay) if (j < needle.Count && h == needle[j]) j++;
        return j == needle.Count;
    }

    private static (int W, int H) Size(byte[] img)
    {
        var f = BitmapDecoder.Create(new MemoryStream(img), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return (f.PixelWidth, f.PixelHeight);
    }

    /// <summary>Share of pixels tinted by the sight circle's yellow fill (#f1c40f at 50% over the map).</summary>
    private static double SightShare(byte[] img)
    {
        var src = new FormatConvertedBitmap(BitmapDecoder.Create(new MemoryStream(img), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgr32, null, 0);
        var px = new byte[src.PixelWidth * src.PixelHeight * 4];
        src.CopyPixels(px, src.PixelWidth * 4, 0);
        int hits = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            int b = px[i], g = px[i + 1], r = px[i + 2];
            if (r > 180 && g > 140 && b < 150 && r - b > 80) hits++;
        }
        return (double)hits / (px.Length / 4);
    }

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(60);
    }
}
