using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VMap.Imaging;

/// <summary>Decoding helpers shared by drop, paste, download and fetch.</summary>
public static class ImageCodec
{
    /// <summary>
    /// Decodes the first frame, upright (EXIF orientation applied), as a plain frozen
    /// Bgra32 pixel buffer. Detaching from the decoder matters: a decoded frame keeps
    /// thread affinity (through its metadata) even when frozen, so one decoded off the UI
    /// thread could not be encoded on it.
    /// </summary>
    public static BitmapSource Decode(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        return Detach(ApplyOrientation(frame, Orientation(frame)));
    }

    private static BitmapSource Detach(BitmapSource src)
    {
        var bgra = src.Format == PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bgra.CopyPixels(px, stride, 0);
        var copy = BitmapSource.Create(w, h, src.DpiX, src.DpiY, PixelFormats.Bgra32, null, px, stride);
        copy.Freeze();
        return copy;
    }

    public static BitmapSource DecodeFile(string path) => Decode(File.ReadAllBytes(path));

    /// <summary>
    /// A bitmap from the clipboard's DIB often has every alpha byte 0, which saves as a
    /// transparent (black-looking) PNG. Drop the alpha channel (docs §9 F-28).
    /// </summary>
    public static BitmapSource Flatten(BitmapSource src)
    {
        var flat = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
        flat.Freeze();
        return flat;
    }

    private static ushort Orientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata md && md.ContainsQuery("System.Photo.Orientation") &&
                md.GetQuery("System.Photo.Orientation") is ushort o)
                return o;
        }
        catch (NotSupportedException) { }
        catch (InvalidOperationException) { }
        catch (ArgumentException) { }
        return 1;
    }

    private static BitmapSource ApplyOrientation(BitmapSource src, ushort o)
    {
        Transform? t = o switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(270) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(90) } },
            8 => new RotateTransform(270),
            _ => null
        };
        return t is null ? src : new TransformedBitmap(src, t);
    }
}

/// <summary>
/// videoMap's Fetch Image crop (cs:983-1006), unchanged. The rectangle was measured on a
/// 544x740 capture of DuckDuckGo image results: a square of side 401 at (-6, 170),
/// which frames several result thumbnails as a small overview. It is expressed as
/// fractions so it scales, then clamped into the bitmap.
/// </summary>
public static class FetchCrop
{
    public const int CaptureWidth = 544;
    public const int CaptureHeight = 740;
    private const double RefW = 544.0, RefH = 740.0, RefX = -6.0, RefY = 170.0, RefSide = 401.0;

    public static Int32Rect For(int width, int height)
    {
        int x = (int)Math.Round(RefX / RefW * width);
        int y = (int)Math.Round(RefY / RefH * height);
        int side = (int)Math.Round(Math.Min(RefSide / RefW * width, RefSide / RefH * height));
        if (x < 0) x = 0;
        if (y < 0) y = 0;
        if (side < 1) side = 1;
        if (x + side > width) side = width - x;
        if (y + side > height) side = height - y;
        if (side < 1) side = 1;
        return new Int32Rect(x, y, side, side);
    }
}
