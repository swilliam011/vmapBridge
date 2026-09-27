using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;

namespace VMap.Imaging;

/// <summary>
/// One project's images folder (docs §4.5). Files are "{safeId}_{yyyyMMddHHmmss}.png",
/// plus "_{NNN}" for Paste Pin copies. The FIRST file in ordinal order (the oldest) is
/// the one shown and exported. VMap never hard-deletes an image: superseded and removed
/// files move to images\_deleted\.
/// </summary>
public sealed partial class ImageStore(string imagesFolder)
{
    [GeneratedRegex(@"^(?<id>.+?)_(?<ts>\d{14})(?:_(?<n>\d{3}))?\.png$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    private Dictionary<string, List<string>>? _index;

    public string Folder { get; } = imagesFolder;
    public string DeletedFolder => Path.Combine(Folder, "_deleted");

    /// <summary>The ID with characters illegal in file names removed, then trimmed (cs:758).</summary>
    public static string SafeId(string? id) =>
        new string((id ?? "").Where(c => Array.IndexOf(Invalid, c) < 0).ToArray()).Trim();

    /// <summary>The id part of an image file name, or null if the name does not match.</summary>
    public static string? IdOf(string fileName)
    {
        var m = NamePattern().Match(fileName);
        return m.Success ? m.Groups["id"].Value : null;
    }

    private Dictionary<string, List<string>> Index()
    {
        if (_index is not null) return _index;
        var index = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (Directory.Exists(Folder))
        {
            foreach (string file in Directory.EnumerateFiles(Folder, "*.png", SearchOption.TopDirectoryOnly))
            {
                string? id = IdOf(Path.GetFileName(file));
                if (id is null) continue;
                if (!index.TryGetValue(id, out var list)) index[id] = list = [];
                list.Add(file);
            }
            foreach (var list in index.Values) list.Sort(StringComparer.Ordinal);
        }
        return _index = index;
    }

    public void Invalidate() => _index = null;

    /// <summary>Every image file for an ID, oldest first.</summary>
    public IReadOnlyList<string> FilesFor(string? id)
    {
        string safe = SafeId(id);
        return safe.Length > 0 && Index().TryGetValue(safe, out var list) ? list : [];
    }

    /// <summary>The displayed and exported image: the oldest file for the ID.</summary>
    public string? FirstImage(string? id)
    {
        var files = FilesFor(id);
        return files.Count > 0 ? files[0] : null;
    }

    /// <summary>Every ID that has at least one image (used so a new ID never reuses a deleted one's files).</summary>
    public IEnumerable<string> IdsWithImages() => Index().Keys;

    /// <summary>
    /// The one ID-bound write path for drop, paste and fetch (docs §4.5): crop to the
    /// centred square at source pixels, write the PNG, and only then move the ID's older
    /// files to _deleted\. The old app deleted first, so a failed write lost the image.
    /// </summary>
    public string SaveSquare(string id, BitmapSource source, DateTime now, bool replaceExisting = true)
    {
        string safe = SafeId(id);
        if (safe.Length == 0) throw new ArgumentException("An image needs an item ID.", nameof(id));
        if (!replaceExisting)
        {
            Invalidate();
            if (FilesFor(id).Count != 0) throw new IOException("An image already exists for this item.");
        }
        Directory.CreateDirectory(Folder);
        string target = Path.Combine(Folder, $"{safe}_{now:yyyyMMddHHmmss}.png");
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(CropToSquare(source)));
        using (var ms = new MemoryStream())
        {
            enc.Save(ms);
            if (replaceExisting) Persistence.AtomicFile.WriteAllBytes(target, ms.ToArray());
            else
            {
                // Stage then atomically move without overwrite, even if another process
                // races the bridge's preflight check. Never delete/move existing images.
                string staging = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
                try { File.WriteAllBytes(staging, ms.ToArray()); File.Move(staging, target, overwrite: false); }
                finally { if (File.Exists(staging)) File.Delete(staging); }
            }
        }
        foreach (string old in (replaceExisting ? FilesFor(id) : []).Where(f => !string.Equals(f, target, StringComparison.OrdinalIgnoreCase)).ToList())
            MoveToDeleted(old);
        Invalidate();
        return target;
    }

    /// <summary>Moves every image of an ID to _deleted\ (Delete Image, item deletes).</summary>
    public int MoveAllToDeleted(string? id)
    {
        var files = FilesFor(id).ToList();
        foreach (string f in files) MoveToDeleted(f);
        Invalidate();
        return files.Count;
    }

    /// <summary>Moves one file to _deleted\; a name clash there gets ".{n}" appended.</summary>
    public void MoveToDeleted(string file)
    {
        Directory.CreateDirectory(DeletedFolder);
        string dest = Path.Combine(DeletedFolder, Path.GetFileName(file));
        for (int n = 1; File.Exists(dest); n++) dest = Path.Combine(DeletedFolder, Path.GetFileName(file) + "." + n);
        File.Move(file, dest);
        Invalidate();
    }

    /// <summary>Paste Pin: copies the source's files to "{dst}_{ts}_{NNN}.png", keeping their order (cs:2051-2073).</summary>
    public int CopyImages(string sourceId, string destId, DateTime now)
    {
        string dst = SafeId(destId);
        var files = FilesFor(sourceId);
        if (dst.Length == 0 || files.Count == 0) return 0;
        for (int i = 0; i < files.Count; i++)
            File.Copy(files[i], Path.Combine(Folder, $"{dst}_{now:yyyyMMddHHmmss}_{i:000}.png"), overwrite: false);
        Invalidate();
        return files.Count;
    }

    /// <summary>The largest centred square, at the source's own pixels; nothing is resampled (cs:779-790).</summary>
    public static BitmapSource CropToSquare(BitmapSource src)
    {
        if (src.PixelWidth == src.PixelHeight) return src;
        int side = Math.Min(src.PixelWidth, src.PixelHeight);
        if (side <= 0) return src;
        var cropped = new CroppedBitmap(src, new Int32Rect((src.PixelWidth - side) / 2, (src.PixelHeight - side) / 2, side, side));
        cropped.Freeze();
        return cropped;
    }
}

/// <summary>
/// lookedat.txt: one ID per line, CRLF, append-only, and never read for any decision.
/// Written on every fetch attempt, as videoMap did (cs:812-852).
/// </summary>
public sealed class LookedAtLog(string file)
{
    public string FilePath { get; } = file;

    public IReadOnlySet<string> Ids()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (File.Exists(FilePath))
            foreach (string line in File.ReadAllLines(FilePath))
                if (line.Trim() is { Length: > 0 } id) set.Add(id);
        return set;
    }

    public bool Mark(string? id)
    {
        if (string.IsNullOrEmpty(id) || Ids().Contains(id)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.AppendAllText(FilePath, id + "\r\n");
        return true;
    }
}
