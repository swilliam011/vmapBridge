using System.Text;
using System.Text.Json;
using VMap.Domain;

namespace VMap.Persistence;

/// <summary>
/// areas.json / paths.json: a JSON array of models, written whole on every save with
/// <see cref="VMapJson.Options"/> (docs §4.3-4.4).
/// A file that fails to parse makes the store <b>poisoned</b>: saves are refused, so
/// the user's file is never replaced by an empty list. videoMap loaded [] on error and
/// then saved [] over the file.
/// </summary>
public sealed class JsonListStore<T>(string path) where T : class
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private FileFingerprint? _known;

    public string FilePath { get; } = path;
    public bool IsPoisoned { get; private set; }
    public string? PoisonReason { get; private set; }

    /// <summary>The file's content as VMap last read or wrote it (null: no file).</summary>
    public FileFingerprint? Known => _known;

    /// <summary>The items as VMap last read or wrote them: the base of a live-reload merge.</summary>
    public StoreSnapshot Base { get; private set; } = StoreSnapshot.Empty;

    public List<T> Load()
    {
        IsPoisoned = false;
        PoisonReason = null;
        Base = StoreSnapshot.Empty;
        if (!File.Exists(FilePath))
        {
            _known = null;
            return [];
        }
        byte[] bytes = File.ReadAllBytes(FilePath);
        _known = FileFingerprint.Of(bytes);
        if (TryParse(bytes, out var items, out string? error))
        {
            Base = StoreSnapshot.Of(items);
            return items;
        }
        IsPoisoned = true;
        PoisonReason = $"{Path.GetFileName(FilePath)} could not be read ({error})";
        return [];
    }

    /// <summary>Parses the file's bytes (a UTF-8 BOM is allowed; blank means an empty list).</summary>
    public static bool TryParse(byte[] bytes, out List<T> items, out string? error)
    {
        items = [];
        error = null;
        ReadOnlySpan<byte> body = bytes.AsSpan().StartsWith(Bom) ? bytes.AsSpan(3) : bytes;
        string json = Encoding.UTF8.GetString(body);
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            items = JsonSerializer.Deserialize<List<T>>(json, VMapJson.Options) ?? [];
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Live reload took the file's version <paramref name="fingerprint"/> (whose items are
    /// <paramref name="theirs"/>). A store poisoned by an unreadable file is readable again.
    /// </summary>
    public void Accept(FileFingerprint fingerprint, StoreSnapshot theirs)
    {
        _known = fingerprint;
        Base = theirs;
        IsPoisoned = false;
        PoisonReason = null;
    }

    public static byte[] Serialize(List<T> items) => JsonSerializer.SerializeToUtf8Bytes(items, VMapJson.Options);

    public SaveFailure? Save(List<T> items)
    {
        string name = Path.GetFileName(FilePath);
        if (IsPoisoned) return new SaveFailure($"{name} could not be read; not overwritten.");
        try
        {
            if (FileFingerprint.OfFile(FilePath) != _known) return new SaveFailure($"{name} changed on disk; not saved.");
            byte[] bytes = Serialize(items);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            AtomicFile.WriteAllBytes(FilePath, bytes);
            _known = FileFingerprint.Of(bytes);
            Base = StoreSnapshot.Of(items);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SaveFailure($"Save failed: {name}: {ex.Message}");
        }
    }
}
