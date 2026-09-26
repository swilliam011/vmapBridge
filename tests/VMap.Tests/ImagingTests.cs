using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Imaging;

namespace VMap.Tests;

/// <summary>M6: the fetch crop, data URIs and what drops/pastes are read as (docs §6 B-04..B-10).</summary>
public sealed class ImagingTests
{
    [Fact]
    public void FetchCrop_At544x740_IsTheOldSquare()
    {
        Assert.Equal(new Int32Rect(0, 170, 401, 401), FetchCrop.For(544, 740));
        // Proportional elsewhere, and always inside the bitmap.
        var r = FetchCrop.For(1088, 1480);
        Assert.Equal(new Int32Rect(0, 340, 802, 802), r);
        var tiny = FetchCrop.For(100, 50);
        Assert.True(tiny.X + tiny.Width <= 100 && tiny.Y + tiny.Height <= 50 && tiny.Width >= 1);
    }

    [Fact]
    public void DataUri_Base64_AndPercentEncoded()
    {
        byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 0x2B, 0x00, 0xFF];
        Assert.Equal(bytes, ImageDownloader.DecodeDataUri("data:image/png;base64," + Convert.ToBase64String(bytes)));
        Assert.Equal(bytes, ImageDownloader.DecodeDataUri("DATA:image/png," + string.Concat(bytes.Select(b => "%" + b.ToString("X2")))));
        Assert.Equal("a+b"u8.ToArray(), ImageDownloader.DecodeDataUri("data:text/plain,a+b"));   // '+' is not a space here
    }

    [Theory]
    [InlineData("https://external-content.duckduckgo.com/iu/?u=x", true)]
    [InlineData("HTTP://example.com/a.png", true)]
    [InlineData("Data:image/png;base64,AAAA", true)]
    [InlineData("ftp://example.com/a.png", false)]
    [InlineData("just words", false)]
    public void ImageUrl_SchemesCaseInsensitive(string url, bool ok) => Assert.Equal(ok, ImageInputReader.IsImageUrl(url));

    [Fact]
    public void Drop_ReadsBrowserFormats()
    {
        var w = new DataObject();
        w.SetData("UniformResourceLocatorW", new MemoryStream(Encoding.Unicode.GetBytes("https://example.com/w.png\0")));
        Assert.Equal("https://example.com/w.png", ImageInputReader.ReadDrop(w)?.Url);

        var html = new DataObject();
        html.SetData(DataFormats.Html, "<html><body><img alt=\"x\" src=\"https://example.com/a.jpg?x=1&amp;y=2\"></body></html>");
        Assert.Equal("https://example.com/a.jpg?x=1&y=2", ImageInputReader.ReadDrop(html)?.Url);

        Assert.Null(ImageInputReader.ReadDrop(new DataObject(DataFormats.UnicodeText, "not a url")));
    }

    [Fact]
    public void Paste_DibWithZeroAlpha_IsFlattenedNotBlack()
    {
        var px = new byte[8 * 8 * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = 200; px[i + 1] = 100; px[i + 2] = 50; px[i + 3] = 0; }
        var dib = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, px, 32);
        var d = new DataObject();
        d.SetData(DataFormats.Bitmap, dib);
        var input = ImageInputReader.ReadClipboard(d);
        Assert.NotNull(input?.Bitmap);
        Assert.Equal(PixelFormats.Bgr32, input.Bitmap.Format);   // no alpha channel left to be zero
    }

    [Fact]
    public async Task Decode_IsUsableFromAnotherThread()
    {
        var px = new byte[4 * 4 * 4];
        var src = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, px, 16);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        byte[] bytes = ms.ToArray();
        var decoded = await Task.Run(() => ImageCodec.Decode(bytes));
        var enc2 = new PngBitmapEncoder();
        enc2.Frames.Add(BitmapFrame.Create(decoded));   // threw "different thread owns it" before Detach
        using var out2 = new MemoryStream();
        enc2.Save(out2);
        Assert.True(out2.Length > 0);
    }
}
