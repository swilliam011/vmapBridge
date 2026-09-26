using System.Text.Json;
using System.Text.Json.Serialization;

namespace VMap.Map;

/// <summary>
/// One entry of wwwroot\config\basemaps.json. Serialised camelCase because it is handed
/// to basemap.js as-is (these are new bridge arguments, not PascalCase data models).
/// </summary>
public sealed record BasemapProvider
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = "raster";
    [JsonPropertyName("style")] public string? Style { get; init; }
    [JsonPropertyName("url")] public string? Url { get; init; }
    [JsonPropertyName("subdomains")] public string? Subdomains { get; init; }
    [JsonPropertyName("attribution")] public string Attribution { get; init; } = "";
    [JsonPropertyName("nativeMaxZoom")] public int NativeMaxZoom { get; init; } = 19;
    [JsonPropertyName("maxZoom")] public int MaxZoom { get; init; } = 22;
    [JsonPropertyName("captureZoom")] public int CaptureZoom { get; init; } = 22;
    [JsonPropertyName("optIn")] public bool OptIn { get; init; }
    [JsonPropertyName("fallback")] public string? Fallback { get; init; }

    public bool IsVector => Kind == "vector";
}

public sealed class BasemapCatalog
{
    public const string DefaultId = "ofm-liberty";

    public IReadOnlyList<BasemapProvider> All { get; }

    public BasemapCatalog(string configPath)
    {
        All = JsonSerializer.Deserialize<List<BasemapProvider>>(File.ReadAllText(configPath)) ?? [];
        if (All.Count == 0) throw new InvalidDataException($"No basemaps in {configPath}.");
    }

    public BasemapProvider? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>The provider for <paramref name="id"/>, else the default. Opt-in providers
    /// resolve only when enabled.</summary>
    public BasemapProvider Resolve(string? id, bool optInEnabled)
    {
        var p = Find(id);
        if (p is not null && (!p.OptIn || optInEnabled)) return p;
        return Find(DefaultId) ?? All[0];
    }

    public IEnumerable<BasemapProvider> Visible(bool optInEnabled) => All.Where(p => !p.OptIn || optInEnabled);
}
