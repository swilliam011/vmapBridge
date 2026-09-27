using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Export;
using VMap.Imaging;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M12 acceptance 4 (docs §8 M12): a full cycle on a fresh project — New List (the sidecar is
/// created), New Item, an image paste, an area, a path with a route node, then an automated
/// Export whose document passes the M8 structure checks. Run against the published exe.
/// </summary>
public sealed class M12CycleScenario : ISelfTestScenario
{
    public string Name => "m12-cycle";

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        ctx.Fact("exe", Environment.ProcessPath);

        // New List: X.xlsx and X_data\ at once.
        string dir = Path.Combine(ctx.OutDir, "cycle");
        Directory.CreateDirectory(dir);
        string xlsx = Path.Combine(dir, "Cycle.xlsx");
        ctx.Dialogs.SaveAnswers.Enqueue(xlsx);
        await vm.NewListCommand.ExecuteAsync(null);
        var files = new ProjectLocator(xlsx);
        ctx.Check("New List creates the xlsx and its sidecar", File.Exists(xlsx) && Directory.Exists(files.ImagesFolder) && vm.Project?.Files.XlsxPath == xlsx, vm.Status.Text);
        if (vm.Project is null) return;

        // New Item (inside the area made next), titled and saved, with a pasted image.
        await Post(ctx, "NEW_ITEM", new { lat = 51.5008, lng = -0.1212 });
        var pin = vm.Selection is Selection.Pin sp ? sp.Model : null;
        vm.Editor.Title = "Cycle pin";
        vm.Editor.Description = "A pin made by the published build.";
        vm.SaveCommand.Execute(null);
        var data = new DataObject();
        data.SetData("PNG", new MemoryStream(Png(Gradient(48, 32))));
        ctx.Clipboard.Data = data;
        await vm.PasteImageCommand.ExecuteAsync(null);
        string? image = pin is null ? null : vm.Project.Images.FirstImage(pin.ID);
        var rows = new XlsxStore(xlsx).Load([]);
        ctx.Check("New Item saved to the xlsx, with its pasted image in the sidecar",
            pin is not null && rows.Count == 1 && rows[0].Title == "Cycle pin" && image is not null
            && Path.GetDirectoryName(image) == files.ImagesFolder && Size(image) == (32, 32),
            $"{rows.Count} row(s); image {image}");

        // An area around it, then a path whose start is inside the area, plus a route node.
        await Post(ctx, "CREATE_AREA", new { lat = 51.5000, lng = -0.1200 });
        await Post(ctx, "CREATE_PATH", new { lat = 51.5006, lng = -0.1210 });
        var path = vm.Project.Paths.LastOrDefault();
        if (path is null || path.Nodes.Count < 2) { ctx.Check("path created", false); return; }
        double midLat = (path.Nodes[0].Latitude + path.Nodes[1].Latitude) / 2, midLng = (path.Nodes[0].Longitude + path.Nodes[1].Longitude) / 2;
        await Post(ctx, "INSERT_ROUTE_NODE", new { pathId = path.ID, lat = midLat, lng = midLng, segIndex = 0 });
        var areasOnDisk = new JsonListStore<AreaData>(files.AreasFile).Load();
        var pathsOnDisk = new JsonListStore<PathData>(files.PathsFile).Load();
        var diskPath = pathsOnDisk.FirstOrDefault(x => x.ID == path.ID);
        ctx.Check("the area and the path (3 nodes, one a route node) are on disk",
            areasOnDisk.Count == 1 && diskPath is { Nodes.Count: 3 } && diskPath.Nodes.Count(n => n.IsRouteNode) == 1,
            $"{areasOnDisk.Count} area(s); path nodes {diskPath?.Nodes.Count}");

        // Export (Auto) and the M8 structure checks.
        await Post(ctx, "SELECT_PATH", new { pathId = path.ID, nodeId = (string?)null });
        string docx = Path.Combine(dir, "Cycle Path.docx");
        ctx.Dialogs.DocxAnswers.Enqueue(docx);
        ctx.Dialogs.ChoiceAnswers.Enqueue(1);
        await vm.ExportPathCommand.ExecuteAsync(null);
        ctx.Check("export written", File.Exists(docx) && vm.Status.Text == $"Export written: {docx}", vm.Status.Text);
        if (!File.Exists(docx)) return;

        byte[] bytes = await File.ReadAllBytesAsync(docx);
        var sig = DocxSignature.Of(bytes);
        var media = DocxSignature.Media(bytes);
        var texts = sig.Select(l => l[(l.LastIndexOf('|') + 1)..]).ToList();
        var exportable = diskPath!.Nodes.Where(n => !n.IsRouteNode).Select(n => n.Title!).ToList();
        int nodeCaptures = sig.Count(l => l.Contains($"|{DocxWriter.NodeCaptureEmu}x{DocxWriter.NodeCaptureEmu}|", StringComparison.Ordinal));
        int start = texts.IndexOf(exportable[0]);
        bool inOrder = start >= 0 && texts.IndexOf(exportable[1], start + 1) > start;
        bool pinPage = start >= 0 && texts.IndexOf("Cycle pin", start + 1) > start && texts.Contains("A pin made by the published build.");
        ctx.Check("structure: one 2,650,000-EMU capture per exportable node, titles in order, the route node absent, the pin's page under its node",
            nodeCaptures == exportable.Count && inOrder && !texts.Contains("Route Node") && pinPage,
            $"{nodeCaptures} captures for {exportable.Count} nodes; titles {string.Join("/", exportable)}; pin page {pinPage}");

        var st = await ctx.Bridge.RequestAsync("stats");
        int vw = st.GetProperty("vw").GetInt32(), vh = st.GetProperty("vh").GetInt32();
        var sizes = media.Select(m => Size(m)).ToList();
        int side = (int)Math.Round(Math.Min(vw, vh) * 0.5);
        bool jpegs = media.All(m => m.Length > 3 && m[0] == 0xFF && m[1] == 0xD8);
        // Pin images are squares at their own size, so only node captures are half the view.
        var squares = media.Where(m => Size(m) == (side, side)).ToList();
        bool nodesOk = squares.Count == exportable.Count
                       && squares.All(m => ImageCheck.Analyse(m) is var a && a.DistinctColours > 100 && a.TopColourShare < 0.99);
        ctx.Check("captures: JPEG; the cover is the map view; node captures square, half the view, rendered",
            jpegs && sizes.Count > 0 && sizes[0] == (vw, vh) && nodesOk,
            $"cover {sizes.FirstOrDefault()} view {vw}x{vh}; sizes {string.Join(",", sizes.Select(s => $"{s.W}x{s.H}"))}");
    }

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(80);
    }

    private static (int W, int H) Size(string file) => Size(File.ReadAllBytes(file));

    private static (int W, int H) Size(byte[] img)
    {
        var f = BitmapDecoder.Create(new MemoryStream(img), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return (f.PixelWidth, f.PixelHeight);
    }

    private static BitmapSource Gradient(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)(x * 255 / w); px[i + 1] = (byte)(y * 255 / h); px[i + 2] = 180; px[i + 3] = 255;
            }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static byte[] Png(BitmapSource src)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
