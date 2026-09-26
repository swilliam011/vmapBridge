using System.Text.Json;
using VMap.Persistence;
using VMap.Services;

namespace VMap.Map;

/// <summary>
/// Pushes app state to the map page on every READY (and, from M2, after changes) and
/// reacts to page-level notices such as a failing basemap (docs §5.1, §7).
/// </summary>
public sealed class MapSync
{
    private readonly MapBridge _bridge;
    private readonly BasemapCatalog _catalog;
    private readonly StatusService _status;
    private readonly LogService _log;

    public BasemapProvider Active { get; private set; }

    public MapSync(MapBridge bridge, BasemapCatalog catalog, SettingsStore settings, AppOptions options, StatusService status, LogService log)
    {
        _bridge = bridge;
        _catalog = catalog;
        _status = status;
        _log = log;
        bool optIn = settings.Current.EsriEnabled || options.Basemap is not null;
        Active = catalog.Resolve(options.Basemap ?? settings.Current.BasemapId, optIn);
        bridge.Ready += PushAll;
        bridge.MessageReceived += OnMessage;
    }

    private void PushAll()
    {
        _bridge.Send("setBasemap", new { provider = Active });
    }

    private void OnMessage(string action, JsonElement data)
    {
        if (action != "BASEMAP_STATUS") return;
        string failingId = data.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
        _log.Log($"Basemap {failingId} failing ({data}).");
        if (failingId != Active.Id || Active.Fallback is null) return;
        var fallback = _catalog.Find(Active.Fallback);
        if (fallback is null) return;
        string failedName = Active.Name;
        // Session only: the saved choice is left alone so the preferred provider is
        // tried again on the next start.
        Active = fallback;
        _bridge.Send("setBasemap", new { provider = Active });
        _status.Set($"Basemap: {fallback.Name} ({failedName} unavailable).");
    }
}
