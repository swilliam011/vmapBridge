using System.Collections.Specialized;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;

namespace VMap.Imaging;

/// <summary>What a drop or a paste offered: a bitmap, a local file, or a URL to download.</summary>
public sealed record ImageInput(BitmapSource? Bitmap = null, string? File = null, string? Url = null);

/// <summary>
/// Reads drops and the clipboard into an <see cref="ImageInput"/> (docs §6 B-04..B-06).
/// Works on any IDataObject, so tests can hand it one without the system clipboard.
/// </summary>
public static partial class ImageInputReader
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".jfif"];

    [GeneratedRegex("""<img[^>]+src\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex ImgSrc();

    /// <summary>
    /// Drops: an image URL first (what a browser image drag carries: URL formats, text,
    /// or an &lt;img src&gt; in HTML), then a dropped local file, then a virtual file's bytes.
    /// </summary>
    public static ImageInput? ReadDrop(IDataObject d)
    {
        foreach (string f in new[] { "UniformResourceLocatorW", "UniformResourceLocator" })
            if (d.GetDataPresent(f) && ReadText(d.GetData(f), unicode: f.EndsWith('W')) is { } u && IsImageUrl(u)) return new ImageInput(Url: u.Trim('\0', ' ', '\r', '\n'));
        if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string t && IsImageUrl(t)) return new ImageInput(Url: t.Trim());
        if (d.GetDataPresent(DataFormats.Text) && d.GetData(DataFormats.Text) is string t2 && IsImageUrl(t2)) return new ImageInput(Url: t2.Trim());
        if (d.GetDataPresent(DataFormats.Html) && d.GetData(DataFormats.Html) is string html && ImgSrc().Match(html) is { Success: true } m && IsImageUrl(WebUtility.HtmlDecode(m.Groups[1].Value)))
            return new ImageInput(Url: WebUtility.HtmlDecode(m.Groups[1].Value));
        if (FirstImageFile(d) is { } file) return new ImageInput(File: file);
        if (d.GetDataPresent("FileContents") && d.GetData("FileContents") is MemoryStream ms && ms.Length > 0)
        {
            try { return new ImageInput(Bitmap: ImageCodec.Decode(ms.ToArray())); }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException) { }
        }
        return null;
    }

    /// <summary>
    /// Paste: a PNG stream first (keeps transparency right), then a copied file, then the
    /// DIB/bitmap flattened so a zero alpha channel can't make it black, then a URL in text.
    /// </summary>
    public static ImageInput? ReadClipboard(IDataObject d)
    {
        if (d.GetDataPresent("PNG") && d.GetData("PNG") is MemoryStream png && png.Length > 0)
        {
            try { return new ImageInput(Bitmap: ImageCodec.Decode(png.ToArray())); }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException) { }
        }
        if (FirstImageFile(d) is { } file) return new ImageInput(File: file);
        if (d.GetDataPresent(DataFormats.Bitmap) && d.GetData(DataFormats.Bitmap) is BitmapSource bmp) return new ImageInput(Bitmap: ImageCodec.Flatten(bmp));
        if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string t && IsImageUrl(t)) return new ImageInput(Url: t.Trim());
        return null;
    }

    private static string? FirstImageFile(IDataObject d)
    {
        if (!d.GetDataPresent(DataFormats.FileDrop)) return null;
        var files = d.GetData(DataFormats.FileDrop) switch
        {
            string[] a => a,
            StringCollection sc => sc.Cast<string>().ToArray(),
            _ => []
        };
        return files.FirstOrDefault(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && System.IO.File.Exists(f));
    }

    private static string? ReadText(object? o, bool unicode) => o switch
    {
        string s => s,
        MemoryStream ms => (unicode ? Encoding.Unicode : Encoding.ASCII).GetString(ms.ToArray()),
        _ => null
    };

    /// <summary>http, https or data URLs; schemes compared case-insensitively.</summary>
    public static bool IsImageUrl(string? s)
    {
        s = s?.Trim('\0', ' ', '\r', '\n');
        return !string.IsNullOrEmpty(s) &&
               (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("data:", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Image downloads: one shared HttpClient with the browser's own user agent and a DuckDuckGo
/// referer, 30 s timeout; data: URIs decoded locally, base64 or percent-encoded (docs §9 F-27).
/// </summary>
public static class ImageDownloader
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private static string _userAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0.0.0";

    /// <summary>Set once the WebView2 environment reports its real user agent.</summary>
    public static void UseUserAgent(string ua)
    {
        if (!string.IsNullOrWhiteSpace(ua)) _userAgent = ua;
    }

    public static async Task<byte[]> GetBytesAsync(string url, CancellationToken ct = default)
    {
        url = url.Trim('\0', ' ', '\r', '\n');
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return DecodeDataUri(url);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
        req.Headers.Referrer = new Uri("https://duckduckgo.com/");
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    public static byte[] DecodeDataUri(string uri)
    {
        int comma = uri.IndexOf(',');
        if (comma < 0) throw new FormatException("Invalid data URI.");
        string meta = uri[5..comma];
        string payload = uri[(comma + 1)..];
        return meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
            ? Convert.FromBase64String(Uri.UnescapeDataString(payload))
            : PercentDecode(payload);
    }

    /// <summary>%XX → byte, everything else as-is ('+' stays '+': this is not form encoding).</summary>
    private static byte[] PercentDecode(string s)
    {
        var bytes = new List<byte>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '%' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
            {
                bytes.Add((byte)((Uri.FromHex(s[i + 1]) << 4) | Uri.FromHex(s[i + 2])));
                i += 2;
            }
            else
            {
                bytes.Add((byte)s[i]);
            }
        }
        return bytes.ToArray();
    }
}
