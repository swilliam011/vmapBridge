using System.Text.Json;
using VMap.Models;
using VMap.Persistence;
using VMap.Services;
using VMap.ViewModels;

namespace VMap.Map;

/// <summary>
/// Pushes app state to the map page (docs §5.3). On every READY — including after a page
/// reload — it sends the basemap and then raises <see cref="StateRequested"/> so the owner
/// re-sends pins, areas, paths, selection, sight and the paste latch. It also reacts to a
/// failing basemap by switching to that provider's fallback for the session (§7).
/// </summary>
public sealed class MapSync
{
    private readonly MapBridge _bridge;
    private readonly BasemapCatalog _catalog;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly LogService _log;

    public BasemapProvider Active { get; private set; }

    /// <summary>The page is (re)ready and needs the full state.</summary>
    public event Action? StateRequested;

    public MapSync(MapBridge bridge, BasemapCatalog catalog, SettingsStore settings, AppOptions options, StatusService status, LogService log)
    {
        _bridge = bridge;
        _catalog = catalog;
        _settings = settings;
        _status = status;
        _log = log;
        bool optIn = settings.Current.EsriEnabled || options.Basemap is not null;
        Active = catalog.Resolve(options.Basemap ?? settings.Current.BasemapId, optIn);
        bridge.Ready += OnReady;
        bridge.MessageReceived += OnMessage;
    }

    private void OnReady()
    {
        SendBasemap();
        StateRequested?.Invoke();
    }

    /// <summary>The picker's entries: every provider not hidden behind its opt-in, plus the active one.</summary>
    public IReadOnlyList<BasemapProvider> Choices =>
        _catalog.Visible(_settings.Current.EsriEnabled).Append(Active).Distinct().ToList();

    private void SendBasemap() =>
        _bridge.Send("setBasemap", new { provider = Active, choices = Choices.Select(p => new { id = p.Id, name = p.Name }) });

    /// <summary>A provider picked in the layers control: used now and saved for the next start.</summary>
    private void Choose(string id)
    {
        var p = _catalog.Find(id);
        if (p is null || !Choices.Contains(p)) return;
        Active = p;
        SendBasemap();
        try
        {
            _settings.Update(s => s with { BasemapId = p.Id });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Set($"Settings not saved: {ex.Message}");
        }
        _log.Log($"Basemap: {p.Name}.");
    }

    public void PushPins(IReadOnlyList<LocationData> pins, bool byScore, bool fit)
    {
        // Year range from the strict integer years only (cs:339-349); the page colours
        // with a lenient parseInt, so "1850s" is coloured but does not stretch the range.
        var years = pins.Select(p => int.TryParse(p.Year, out int y) ? y : (int?)null).Where(y => y.HasValue).Select(y => y!.Value).ToList();
        int min = years.Count > 0 ? years.Min() : 0, max = years.Count > 0 ? years.Max() : 0;
        _bridge.Send("setPins", new { pins, mode = byScore ? "score" : "year", minYear = min, maxYear = max, fit });
    }

    public void PushAreas(IReadOnlyList<AreaData> areas) => _bridge.Send("setAreas", new { areas });

    public void PushPaths(IReadOnlyList<PathData> paths) => _bridge.Send("setPaths", new { paths });

    public void PushSelection(Selection selection, bool recenter) => _bridge.Send("setSelection", selection switch
    {
        Selection.Pin p => new { kind = "pin", id = p.Model.ID, pathId = (string?)null, nodeId = (string?)null, recenter },
        Selection.Area a => new { kind = "area", id = a.Model.ID, pathId = (string?)null, nodeId = (string?)null, recenter },
        Selection.PathNode n => new { kind = "path", id = (string?)null, pathId = n.Path.ID, nodeId = n.Node.ID, recenter },
        _ => new { kind = "none", id = (string?)null, pathId = (string?)null, nodeId = (string?)null, recenter }
    });

    /// <summary>The 50 m sight circle for an item, or none when both of its values are 0.</summary>
    public void PushSight(LocationData? item)
    {
        if (item is null || (item.SightLat == 0 && item.SightLon == 0) || double.IsNaN(item.SightLat) || double.IsNaN(item.SightLon))
            _bridge.Send("showSight", new { });
        else
            _bridge.Send("showSight", new { lat = item.SightLat, lng = item.SightLon });
    }

    public void PushPastePinAvailable(bool available) => _bridge.Send("setPastePinAvailable", new { available });

    private void OnMessage(string action, JsonElement data)
    {
        if (action == "BASEMAP_CHOSEN")
        {
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var chosen) && chosen.ValueKind == JsonValueKind.String)
                Choose(chosen.GetString()!);
            return;
        }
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
        SendBasemap();
        _status.Set($"Basemap: {fallback.Name} ({failedName} unavailable).");
    }
}
