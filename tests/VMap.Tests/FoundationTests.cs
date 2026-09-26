using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Imaging;
using VMap.Map;
using VMap.Persistence;

namespace VMap.Tests;

public sealed class FoundationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vmap-tests-" + Guid.NewGuid().ToString("N"));

    public FoundationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public void AtomicWrite_CreatesNewFile_AndReplacesExisting()
    {
        string path = Path.Combine(_dir, "a.json");
        AtomicFile.WriteAllText(path, "one");
        Assert.Equal("one", File.ReadAllText(path));
        AtomicFile.WriteAllText(path, "two");
        Assert.Equal("two", File.ReadAllText(path));
        Assert.False(File.Exists(path + AtomicFile.TempSuffix));
    }

    [Fact]
    public void AtomicWrite_LockedTarget_FailsAndLeavesOriginal()
    {
        string path = Path.Combine(_dir, "locked.json");
        File.WriteAllText(path, "original");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => AtomicFile.WriteAllText(path, "new"));
        }
        Assert.Equal("original", File.ReadAllText(path));
        Assert.False(File.Exists(path + AtomicFile.TempSuffix));
    }

    [Fact]
    public void BasemapCatalog_ShipsKeylessDefaultWithFallback()
    {
        var cat = new BasemapCatalog(Path.Combine(WebViewFactory.WwwRoot, "config", "basemaps.json"));
        var def = cat.Resolve(null, optInEnabled: false);
        Assert.Equal("ofm-liberty", def.Id);
        Assert.True(def.IsVector);
        Assert.Equal("osm", def.Fallback);
        Assert.Equal(22, def.CaptureZoom);
        // Opt-in Esri resolves to the default unless enabled.
        Assert.Equal("ofm-liberty", cat.Resolve("esri-imagery", optInEnabled: false).Id);
        Assert.Equal("esri-imagery", cat.Resolve("esri-imagery", optInEnabled: true).Id);
        Assert.DoesNotContain(cat.All, p => (p.Url ?? p.Style ?? "").Contains("cartocdn", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AppOptions_ParsesSelftestArguments()
    {
        var o = AppOptions.Parse(["--selftest", "m0-map", "--out", "x", "--basemap", "osm", "--culture", "de-DE", "--devtools"]);
        Assert.Equal("m0-map", o.SelfTest);
        Assert.Equal("x", o.OutDir);
        Assert.Equal("osm", o.Basemap);
        Assert.Equal("de-DE", o.Culture);
        Assert.True(o.DevTools);
        Assert.True(o.IsSelfTest);
    }

    [Fact]
    public void ImageCheck_BlankVersusDetailed()
    {
        var blank = Render(64, 64, (x, y) => 0xFFEEEEEE);
        Assert.False(ImageCheck.Analyse(blank).IsNonBlank);

        var detailed = Render(64, 64, (x, y) => 0xFF000000u | (uint)(x * 4) << 16 | (uint)(y * 4) << 8 | (uint)((x + y) * 2));
        var st = ImageCheck.Analyse(detailed);
        Assert.True(st.IsNonBlank, $"colours={st.DistinctColours} top={st.TopColourShare}");
    }

    private static byte[] Render(int w, int h, Func<int, int, uint> pixel)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = pixel(x, y);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
