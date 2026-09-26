using System.Text.Json;

namespace VMap.Persistence;

public sealed record Settings
{
    public string BasemapId { get; init; } = "ofm-liberty";
    public bool EsriEnabled { get; init; }
    public string? LastFolder { get; init; }
}

/// <summary>%LOCALAPPDATA%\VMap\settings.json, written atomically.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;

    public Settings Current { get; private set; }

    public SettingsStore(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VMap", "settings.json");
        Current = Load();
    }

    private Settings Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path), Json) ?? new Settings();
        }
        catch (JsonException)
        {
            // A corrupt settings file just means defaults; it is rewritten on the next change.
        }
        catch (IOException)
        {
        }
        return new Settings();
    }

    public void Update(Func<Settings, Settings> change)
    {
        Current = change(Current);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(Current, Json));
    }
}
