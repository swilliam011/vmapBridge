using System.Text;
using System.Text.Json;

namespace VMap.Persistence;

/// <summary>
/// areas.json / paths.json: a JSON array of models, written whole on every save with
/// <see cref="VMapJson.Options"/> (docs §4.3-4.4).
/// A file that fails to parse makes the store <b>poisoned</b>: saves are refused, so
/// the user's file is never replaced by an empty list. videoMap loaded [] on error and
/// then saved [] over the file.
/// </summary>
public sealed class JsonListStore<T>(string path)
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private FileFingerprint? _known;

    public string FilePath { get; } = path;
    public bool IsPoisoned { get; private set; }
    public string? PoisonReason { get; private set; }

    public List<T> Load()
    {
        IsPoisoned = false;
        PoisonReason = null;
        if (!File.Exists(FilePath))
        {
            _known = null;
            return [];
        }
        byte[] bytes = File.ReadAllBytes(FilePath);
        _known = FileFingerprint.Of(bytes);
        ReadOnlySpan<byte> body = bytes.AsSpan().StartsWith(Bom) ? bytes.AsSpan(3) : bytes;
        string json = Encoding.UTF8.GetString(body);
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, VMapJson.Options) ?? [];
        }
        catch (JsonException ex)
        {
            IsPoisoned = true;
            PoisonReason = $"{Path.GetFileName(FilePath)} could not be read ({ex.Message})";
            return [];
        }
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
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SaveFailure($"Save failed: {name}: {ex.Message}");
        }
    }
}
