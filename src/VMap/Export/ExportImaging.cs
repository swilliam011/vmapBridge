using System.IO.Compression;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using VMap.Imaging;

namespace VMap.Export;

/// <summary>Image steps of the export: every JPEG is encoded exactly once, at quality 80.</summary>
public static class ExportImaging
{
    public const int JpegQuality = 80;

    public static byte[] ToJpeg(BitmapSource src)
    {
        var enc = new JpegBitmapEncoder { QualityLevel = JpegQuality };
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>A centred square whose side is the shorter dimension times <paramref name="scale"/> (cs:2994-3023).</summary>
    public static BitmapSource CentreSquare(BitmapSource src, double scale = 1.0)
    {
        if (scale <= 0 || scale > 1) scale = 1;
        int side = Math.Max(1, (int)Math.Round(Math.Min(src.PixelWidth, src.PixelHeight) * scale));
        var cropped = new CroppedBitmap(src, new Int32Rect((src.PixelWidth - side) / 2, (src.PixelHeight - side) / 2, side, side));
        cropped.Freeze();
        return cropped;
    }

    /// <summary>A pin image for the document: centred square at source resolution, JPEG 80; null if unreadable (cs:2805-2837).</summary>
    public static byte[]? PinImageJpeg(string file)
    {
        try
        {
            return ToJpeg(CentreSquare(ImageCodec.DecodeFile(file)));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// The structural fingerprint used to compare exports with the golden documents (docs §8
/// M8): per body child its kind, page-break count, line-break count, text and drawing
/// extents.
/// </summary>
public static class DocxSignature
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    public static List<string> Of(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("No word/document.xml.");
        using var s = entry.Open();
        var body = XDocument.Load(s).Root!.Element(W + "body")!;
        return body.Elements().Select(e =>
        {
            int pages = e.Descendants(W + "br").Count(b => (string?)b.Attribute(W + "type") == "page");
            int breaks = e.Descendants(W + "br").Count(b => b.Attribute(W + "type") is null);
            string text = string.Concat(e.Descendants(W + "t").Select(t => t.Value));
            string ext = string.Join(";", e.Descendants(Wp + "extent").Select(x => $"{x.Attribute("cx")?.Value}x{x.Attribute("cy")?.Value}"));
            return $"{e.Name.LocalName}|pb={pages}|br={breaks}|{ext}|{text}";
        }).ToList();
    }

    /// <summary>The JPEG media in document order of first use.</summary>
    public static List<byte[]> Media(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace pr = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XDocument doc, rels;
        using (var s = zip.GetEntry("word/document.xml")!.Open()) doc = XDocument.Load(s);
        using (var s = zip.GetEntry("word/_rels/document.xml.rels")!.Open()) rels = XDocument.Load(s);
        var targets = rels.Root!.Elements(pr + "Relationship").ToDictionary(x => (string)x.Attribute("Id")!, x => (string)x.Attribute("Target")!);
        var list = new List<byte[]>();
        foreach (var blip in doc.Descendants(a + "blip"))
        {
            string target = targets[(string)blip.Attribute(r + "embed")!];
            string path = target.StartsWith('/') ? target[1..] : "word/" + target;
            var entry = zip.GetEntry(path) ?? zip.GetEntry(target.TrimStart('/'));
            if (entry is null) continue;
            using var es = entry.Open();
            using var ms = new MemoryStream();
            es.CopyTo(ms);
            list.Add(ms.ToArray());
        }
        return list;
    }
}
