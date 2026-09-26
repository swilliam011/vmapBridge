using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Imaging;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M6 acceptance (docs §8 M6) on a fresh TH sandbox: file / data: / URL drops (the URL
/// one landing on the item selected at the drop), PNG and DIB paste, Delete Image, Fetch
/// Image with the original 544x740 → 401x401 crop (a live DuckDuckGo search), the Title
/// fallback, skips, blank pages, disabled states, and Fetch All Missing with Stop.
/// </summary>
public sealed class M6ImagesScenario : ISelfTestScenario
{
    public string Name => "m6-images";

    public async Task RunAsync(SelfTestContext ctx)
    {
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        var files = new ProjectLocator(xlsx);
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }
        await vm.ThumbnailsLoaded;
        var p = vm.Project!;
        if (p.Pins.Count < 8) { ctx.Check("fixture has 8+ pins", false); return; }
        var pins = p.Pins.ToList();

        // 1. A dropped 800x600 file saves as a 600x600 square; the old image moves to _deleted\; the thumbnail updates.
        var a = pins[0];
        string oldA = p.Images.FirstImage(a.ID)!;
        var rowA = vm.Pins.First(r => ReferenceEquals(r.Model, a));
        var thumbBefore = rowA.Thumbnail;
        string dropFile = Path.Combine(ctx.OutDir, "drop-800x600.png");
        await File.WriteAllBytesAsync(dropFile, Png(Gradient(800, 600)));
        await Select(ctx, a);
        var fileDrop = new DataObject(DataFormats.FileDrop, new[] { dropFile });
        bool dropped = await vm.DropImageAsync(fileDrop);
        string? newA = p.Images.FirstImage(a.ID);
        ctx.Check("file drop: 600x600 square saved, old image to _deleted, thumbnail updated",
            dropped && newA != oldA && Size(newA) == (600, 600) && File.Exists(Path.Combine(files.DeletedImagesFolder, Path.GetFileName(oldA)))
            && rowA.Thumbnail is not null && !ReferenceEquals(rowA.Thumbnail, thumbBefore) && vm.Images.SingleImages.Count == 1,
            $"{Path.GetFileName(newA)} {Size(newA)} status='{vm.Status.Text}'");

        // 2. data: URIs, base64 and percent-encoded.
        byte[] small = Png(Gradient(50, 30));
        await Select(ctx, pins[1]);
        bool b64 = await vm.DropImageAsync(new DataObject(DataFormats.UnicodeText, "data:image/png;base64," + Convert.ToBase64String(small)));
        await Select(ctx, pins[2]);
        bool pct = await vm.DropImageAsync(new DataObject(DataFormats.UnicodeText, "data:image/png," + string.Concat(small.Select(x => "%" + x.ToString("X2")))));
        ctx.Check("data: URIs (base64 and percent-encoded) both save",
            b64 && pct && Size(p.Images.FirstImage(pins[1].ID)) == (30, 30) && Size(p.Images.FirstImage(pins[2].ID)) == (30, 30), vm.Status.Text);

        // 3. A slow URL download lands on the item selected when it was dropped.
        using (var server = new SlowPngServer(Png(Gradient(90, 70)), TimeSpan.FromSeconds(2)))
        {
            var d = pins[3];
            var e = pins[4];
            string eBefore = p.Images.FirstImage(e.ID)!;
            await Select(ctx, d);
            var pending = vm.DropImageAsync(new DataObject(DataFormats.UnicodeText, server.Url));
            await Task.Delay(300);
            await Select(ctx, e);
            bool ok = await pending;
            ctx.Check("URL drop saves to the item selected at the drop",
                ok && Size(p.Images.FirstImage(d.ID)) == (70, 70) && p.Images.FirstImage(e.ID) == eBefore && vm.Selection.Item == e, vm.Status.Text);
        }

        // 6. Paste: a PNG stream, and a DIB-only bitmap (whose zero alpha must not make it black).
        var pngData = new DataObject();
        pngData.SetData("PNG", new MemoryStream(Png(Gradient(40, 20))));
        ctx.Clipboard.Data = pngData;
        await Select(ctx, pins[5]);
        await vm.PasteImageCommand.ExecuteAsync(null);
        bool pngOk = Size(p.Images.FirstImage(pins[5].ID)) == (20, 20);
        var dib = new DataObject();
        dib.SetData(DataFormats.Bitmap, ZeroAlpha(Gradient(64, 64)));
        ctx.Clipboard.Data = dib;
        await Select(ctx, pins[6]);
        await vm.PasteImageCommand.ExecuteAsync(null);
        var dibStats = Mean(p.Images.FirstImage(pins[6].ID));
        ctx.Check("paste: PNG clipboard image, and a DIB-only one not black", pngOk && dibStats > 40, $"png={pngOk} dib mean={dibStats:F1}");

        // Delete Image (no confirm): the file moves to _deleted\.
        await Select(ctx, a);
        string shown = p.Images.FirstImage(a.ID)!;
        await vm.DeleteImageAsync();
        ctx.Check("Delete Image moves the file to _deleted", p.Images.FirstImage(a.ID) is null && File.Exists(Path.Combine(files.DeletedImagesFolder, Path.GetFileName(shown))), vm.Status.Text);

        // 4. Fetch Image: a live DuckDuckGo search, captured at 544x740 and cut to 401x401.
        var h = pins[7];
        await Select(ctx, h);
        vm.Editor.Search = "Big Ben London";
        await vm.FetchImageCommand.ExecuteAsync(null);
        var lf = vm.LastFetch;
        if (lf?.Capture is { } cap) await File.WriteAllBytesAsync(Path.Combine(ctx.OutDir, "fetch-capture.png"), cap);
        if (lf?.SavedFile is { } saved) File.Copy(saved, Path.Combine(ctx.OutDir, "fetch.png"), overwrite: true);
        int looked = File.Exists(files.LookedAtFile) ? File.ReadAllLines(files.LookedAtFile).Count(l => l.Trim() == h.ID) : 0;
        ctx.Check("Fetch Image: capture 544x740, saved 401x401, shown, lookedat once",
            lf is { Outcome: "saved", CaptureWidth: 544, CaptureHeight: 740 } && Size(lf.SavedFile) == (401, 401) && lf.Crop == new Int32Rect(0, 170, 401, 401)
            && vm.Images.SingleImages.Count == 1 && looked == 1 && new XlsxStore(xlsx).Load([]).First(r => r.ID == h.ID).Search == "Big Ben London",
            $"{lf?.Outcome} {lf?.CaptureWidth}x{lf?.CaptureHeight} crop {lf?.Crop} saved {Size(lf?.SavedFile)} lookedat {looked} status '{vm.Status.Text}'");
        await Snap(ctx, "fetched.png");

        // Title fallback, and no term at all.
        await Post(ctx, "NEW_ITEM", new { lat = 51.5007, lng = -0.1246 });
        var titled = (LocationData)vm.Selection.Item!;
        vm.Editor.Title = "Big Ben";
        await vm.FetchImageCommand.ExecuteAsync(null);
        ctx.Check("Fetch uses the Title when Search is blank", vm.LastFetch?.Outcome == "saved" && p.Images.FirstImage(titled.ID) is not null, vm.Status.Text);
        await Post(ctx, "NEW_ITEM", new { lat = 51.5, lng = -0.12 });
        var bare = (LocationData)vm.Selection.Item!;
        vm.Editor.Title = "";
        await vm.FetchImageCommand.ExecuteAsync(null);
        ctx.Check("no Search and no Title: skipped with the fact, lookedat written",
            vm.LastFetch?.Outcome == "skipped" && vm.Status.Text.StartsWith("Fetch skipped", StringComparison.Ordinal)
            && File.ReadAllLines(files.LookedAtFile).Contains(bare.ID), vm.Status.Text);

        // A blank page saves nothing and keeps the existing image.
        await Select(ctx, h);
        string hImage = p.Images.FirstImage(h.ID)!;
        vm.FetchUrl = _ => "about:blank";
        await vm.FetchImageCommand.ExecuteAsync(null);
        vm.FetchUrl = MainViewModel.SearchUrl;
        ctx.Check("a blank page saves nothing and keeps the image", vm.LastFetch?.Outcome == "blank" && p.Images.FirstImage(h.ID) == hImage, vm.Status.Text);

        // Disabled for areas and path nodes.
        await Post(ctx, "CREATE_AREA", new { lat = 51.49, lng = -0.1 });
        bool areaOff = !vm.FetchImageCommand.CanExecute(null) && !vm.FetchAllMissingCommand.CanExecute(null);
        await Post(ctx, "CREATE_PATH", new { lat = 51.48, lng = -0.1 });
        await Post(ctx, "SELECT_PATH", new { pathId = p.Paths[^1].ID, nodeId = (string?)null });
        bool nodeOff = !vm.FetchImageCommand.CanExecute(null) && !vm.FetchAllMissingCommand.CanExecute(null);
        ctx.Check("Fetch Image and Fetch All Missing are off for areas and path nodes", areaOff && nodeOff, $"area={areaOff} node={nodeOff}");

        // 5. Fetch All Missing: pending edits saved first, each missing pin selected in turn.
        var dirtyPin = pins[1];
        await Select(ctx, dirtyPin);
        vm.Editor.Title = "Saved before Fetch All";
        var expected = p.Pins.Where(x => !string.IsNullOrEmpty(x.ID) && p.Images.FirstImage(x.ID) is null).Select(x => x.ID).ToList();
        var visited = new List<string?>();
        void Track() => visited.Add(vm.Selection.Item?.ID);
        vm.SelectionChanged += Track;
        await vm.FetchAllMissingCommand.ExecuteAsync(null);
        vm.SelectionChanged -= Track;
        var looks = File.ReadAllLines(files.LookedAtFile);
        ctx.Check("Fetch All Missing: edits saved first, every missing pin selected and tried in order",
            new XlsxStore(xlsx).Load([]).First(r => r.ID == dirtyPin.ID).Title == "Saved before Fetch All"
            && visited.SequenceEqual(expected) && expected.All(id => looks.Contains(id)) && vm.Status.Text.StartsWith("Fetch complete", StringComparison.Ordinal),
            $"expected [{string.Join(",", expected)}] visited [{string.Join(",", visited)}] '{vm.Status.Text}'");

        // Stop after the current pin.
        var stopIds = new List<string?>();
        for (int i = 0; i < 2; i++)
        {
            await Post(ctx, "NEW_ITEM", new { lat = 51.51 + i * 0.001, lng = -0.09 });
            vm.Editor.Title = i == 0 ? "Tower Bridge" : "Tate Modern";
            stopIds.Add(vm.Selection.Item?.ID);
        }
        await Select(ctx, pins[0]);
        var run = vm.FetchAllMissingCommand.ExecuteAsync(null);
        await Task.Delay(500);
        bool showsStop = vm.FetchAllText == "Stop" && vm.FetchAllMissingCommand.CanExecute(null);
        vm.FetchAllMissingCommand.Execute(null);   // Stop
        await run;
        int tried = stopIds.Count(id => File.ReadAllLines(files.LookedAtFile).Contains(id));
        ctx.Check("Stop ends Fetch All Missing after the current pin", showsStop && tried == 1 && vm.FetchAllText == "Fetch All Missing", $"stop shown={showsStop} tried={tried} of {stopIds.Count}");

        // The search popup: its own window, 90% of the map width, on DuckDuckGo images.
        await Select(ctx, pins[3]);
        vm.Editor.Search = "Guildhall London";
        vm.SearchImagesCommand.Execute(null);
        await Task.Delay(2500);
        var popup = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title == "Search: Guildhall London");
        string? src = (popup?.Content as Microsoft.Web.WebView2.Wpf.WebView2)?.Source?.ToString();
        double mapW = ctx.Window.MapControl.ActualWidth;
        ctx.Check("search popup: titled, owned, 90% of the map width, DuckDuckGo images",
            popup is not null && ReferenceEquals(popup.Owner, ctx.Window) && Math.Abs(popup.Width - mapW * 0.9) < 1
            && src is not null && src.StartsWith("https://duckduckgo.com/", StringComparison.Ordinal) && src.Contains("iax=images", StringComparison.Ordinal),
            $"{popup?.Title} {popup?.Width:F0}/{mapW * 0.9:F0} {src}");
        popup?.Close();
    }

    private static async Task Select(SelfTestContext ctx, LocationData pin)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action = "SELECT", data = new { id = pin.ID } });
        await Task.Delay(60);
        if (ctx.Window.ViewModel.Images.Loaded is { } t) await t;
    }

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(60);
    }

    private static async Task Snap(SelfTestContext ctx, string name)
    {
        await Task.Delay(200);
        WindowGrab.SavePng(ctx.Window, Path.Combine(ctx.OutDir, name));
    }

    private static (int W, int H) Size(string? file)
    {
        if (file is null || !File.Exists(file)) return (0, 0);
        var f = BitmapDecoder.Create(new Uri(file), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return (f.PixelWidth, f.PixelHeight);
    }

    private static double Mean(string? file)
    {
        if (file is null) return 0;
        var src = new FormatConvertedBitmap(BitmapDecoder.Create(new Uri(file), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgr32, null, 0);
        var px = new byte[src.PixelWidth * src.PixelHeight * 4];
        src.CopyPixels(px, src.PixelWidth * 4, 0);
        double sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += (px[i] + px[i + 1] + px[i + 2]) / 3.0;
        return sum / (px.Length / 4);
    }

    private static BitmapSource Gradient(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)(x * 255 / Math.Max(1, w - 1));
                px[i + 1] = (byte)(y * 255 / Math.Max(1, h - 1));
                px[i + 2] = (byte)((x + y) * 127 / Math.Max(1, w + h - 2) + 64);
                px[i + 3] = 255;
            }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>What a clipboard DIB often looks like: colour bytes present, every alpha byte 0.</summary>
    private static BitmapSource ZeroAlpha(BitmapSource src)
    {
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        for (int i = 3; i < px.Length; i += 4) px[i] = 0;
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static byte[] Png(BitmapSource src)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>A one-shot local HTTP server that answers with a PNG after a delay.</summary>
    private sealed class SlowPngServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public string Url { get; }

        public SlowPngServer(byte[] png, TimeSpan delay)
        {
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/image.png";
            _ = Task.Run(async () =>
            {
                using var client = await _listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var buf = new byte[8192];
                await stream.ReadAtLeastAsync(buf, 1, throwOnEndOfStream: false);
                await Task.Delay(delay);
                byte[] head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: {png.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(head);
                await stream.WriteAsync(png);
            });
        }

        public void Dispose() => _listener.Stop();
    }
}
