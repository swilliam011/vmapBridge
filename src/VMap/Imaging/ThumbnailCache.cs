using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VMap.Imaging;

/// <summary>
/// Frozen, cached image decodes made off the UI thread: list thumbnails (64 px wide),
/// the 256 px square crops of the grids, and the single-image panel. Image files are
/// never rewritten in place (a new save gets a new name), so keying by path is safe;
/// <see cref="Forget"/> covers the same-second overwrite case.
/// </summary>
public sealed class ThumbnailCache
{
    private readonly ConcurrentDictionary<(string File, string Kind), BitmapSource?> _cache = new();

    public Task<BitmapSource?> ThumbnailAsync(string? file) => Get(file, "thumb", f => Decode(f, 64));

    public Task<BitmapSource?> PanelImageAsync(string? file) => Get(file, "panel", f => Decode(f, 480));

    /// <summary>The largest centred square, scaled down to <paramref name="target"/> if bigger (cs:473-506).</summary>
    public Task<BitmapSource?> SquareCropAsync(string? file, int target = 256) => Get(file, "sq" + target, f =>
    {
        var full = Decode(f, 0);
        if (full is null) return null;
        int side = Math.Min(full.PixelWidth, full.PixelHeight);
        if (side <= 0) return null;
        BitmapSource cropped = new CroppedBitmap(full, new Int32Rect((full.PixelWidth - side) / 2, (full.PixelHeight - side) / 2, side, side));
        double scale = (double)target / side;
        BitmapSource result = scale < 1.0 ? new TransformedBitmap(cropped, new ScaleTransform(scale, scale)) : cropped;
        result.Freeze();
        return result;
    });

    public void Forget(string file)
    {
        foreach (var key in _cache.Keys.Where(k => string.Equals(k.File, file, StringComparison.OrdinalIgnoreCase)).ToList())
            _cache.TryRemove(key, out _);
    }

    private Task<BitmapSource?> Get(string? file, string kind, Func<string, BitmapSource?> load)
    {
        if (string.IsNullOrEmpty(file)) return Task.FromResult<BitmapSource?>(null);
        if (_cache.TryGetValue((file, kind), out var hit)) return Task.FromResult(hit);
        return Task.Run(() =>
        {
            var bmp = load(file);
            _cache[(file, kind)] = bmp;
            return bmp;
        });
    }

    /// <summary>Decodes without locking the file; <paramref name="width"/> 0 means full size.</summary>
    private static BitmapSource? Decode(string file, int width)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 0) bi.DecodePixelWidth = width;
            bi.UriSource = new Uri(file, UriKind.Absolute);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
