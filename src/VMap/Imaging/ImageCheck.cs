using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VMap.Imaging;

public readonly record struct PixelStats(int Width, int Height, int DistinctColours, double TopColourShare)
{
    /// <summary>
    /// The shared "is there really a picture here" rule (docs §6 B-10, §8 M0): more than
    /// 200 distinct colours and no single colour covering over 90% of the pixels.
    /// </summary>
    public bool IsNonBlank => DistinctColours > 200 && TopColourShare <= 0.90;
}

public static class ImageCheck
{
    public static PixelStats Analyse(byte[] encoded)
    {
        using var ms = new MemoryStream(encoded);
        var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        return Analyse(frame);
    }

    /// <summary>Share of pixels that differ between two same-sized images (1.0 if sizes differ).</summary>
    public static double DiffFraction(byte[] encodedA, byte[] encodedB)
    {
        int[] a = Pixels(encodedA, out int wa, out int ha);
        int[] b = Pixels(encodedB, out int wb, out int hb);
        if (wa != wb || ha != hb) return 1.0;
        int diff = 0;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) diff++;
        return a.Length == 0 ? 0 : (double)diff / a.Length;
    }

    private static int[] Pixels(byte[] encoded, out int w, out int h)
    {
        using var ms = new MemoryStream(encoded);
        BitmapSource src = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        if (src.Format != PixelFormats.Bgra32) src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        w = src.PixelWidth;
        h = src.PixelHeight;
        var px = new int[w * h];
        src.CopyPixels(px, w * 4, 0);
        return px;
    }

    public static PixelStats Analyse(BitmapSource source)
    {
        var bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var px = new int[w * h];
        bgra.CopyPixels(px, w * 4, 0);

        var counts = new Dictionary<int, int>();
        foreach (int p in px)
        {
            counts.TryGetValue(p, out int n);
            counts[p] = n + 1;
        }
        int top = counts.Count == 0 ? 0 : counts.Values.Max();
        return new PixelStats(w, h, counts.Count, px.Length == 0 ? 1.0 : (double)top / px.Length);
    }
}
