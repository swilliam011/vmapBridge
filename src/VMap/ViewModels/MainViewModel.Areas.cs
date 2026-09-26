using System.Globalization;
using System.Text.Json;
using VMap.Domain;
using VMap.Models;
using VMap.Services;

namespace VMap.ViewModels;

// Areas and TL areas (docs §6 B-29..B-35; videoMap cs:1486-1578).
public sealed partial class MainViewModel
{
    /// <summary>An unreadable areas.json switches area edits off, so it is never overwritten.</summary>
    private bool AreasLocked(Project p)
    {
        if (!p.AreasStore.IsPoisoned) return false;
        Status.Set("areas.json could not be read; area edits are off.");
        _map.PushAreas(p.Areas);   // undo anything the page already moved
        return true;
    }

    /// <summary>
    /// Create Area / Create TL Area at the clicked point, which becomes the bottom-right
    /// corner of a default 200 m square (Score "1"). The new area is selected.
    /// </summary>
    private void CreateArea(double lat, double lng, bool isTl)
    {
        var p = Project;
        if (p is null) { Status.Set("No project open."); return; }
        if (AreasLocked(p)) return;
        AutoSave();
        var area = new AreaData
        {
            ID = IdAllocator.NextAreaId(p.Areas, p.Images.IdsWithImages()),
            Title = isTl ? "New TL Area" : "New Area",
            Latitude = lat,
            Longitude = lng,
            Score = "1",
            Year = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture),
            SizeMeters = 200,
            IsTL = isTl
        };
        p.Areas.Add(area);
        var failure = _projects.Save(Store.Areas);
        _map.PushAreas(p.Areas);
        Select(new Selection.Area(area), recenter: false);
        Status.Set(failure?.Reason ?? $"Added {(isTl ? "TL area" : "area")} {area.ID}.");
    }

    /// <summary>
    /// A corner was dragged: the bottom-right pin's position becomes the anchor and the
    /// other corners are stored as offsets from it (a missing offset reads as 0,
    /// cs:1543-1552). If the area is selected, only its coordinates field is re-baselined,
    /// so other edits typed but not saved stay dirty (docs §9 F-06).
    /// </summary>
    private void MoveArea(string? id, double lat, double lng, JsonElement corners)
    {
        var p = Project;
        var area = p?.FindArea(id);
        if (p is null || area is null) return;
        if (AreasLocked(p)) return;
        area.Latitude = lat;
        area.Longitude = lng;
        area.Corners = new AreaCorners
        {
            TopLeft = ReadOffset(corners, "tl"),
            TopRight = ReadOffset(corners, "tr"),
            BottomLeft = ReadOffset(corners, "bl")
        };
        var failure = _projects.Save(Store.Areas);
        // Redraw from the model, so what is drawn is exactly what is stored.
        _map.PushAreas(p.Areas);
        if (Selection is Selection.Area sa && ReferenceEquals(sa.Model, area)) Editor.SetCoordinatesFromMove(lat, lng);
        Status.Set(failure?.Reason ?? $"Area {area.ID} moved.");
    }

    private static CornerOffset ReadOffset(JsonElement corners, string key) =>
        corners.ValueKind == JsonValueKind.Object && corners.TryGetProperty(key, out var el)
            ? new CornerOffset { DLat = el.Num("dLat") ?? 0, DLng = el.Num("dLng") ?? 0 }
            : new CornerOffset();

    /// <summary>
    /// Removes an area: from its map menu without a confirm (videoMap parity), or
    /// through Delete after "Delete this area?". Its images move to _deleted\.
    /// </summary>
    private void DeleteArea(AreaData area)
    {
        var p = Project;
        if (p is null || AreasLocked(p)) return;
        p.Areas.Remove(area);
        if (!p.Areas.Any(o => o.ID == area.ID) && !p.Pins.Any(o => o.ID == area.ID)) p.Images.MoveAllToDeleted(area.ID);
        if (Selection is Selection.Area sa && ReferenceEquals(sa.Model, area)) ClearSelection();
        var failure = _projects.Save(Store.Areas);
        _map.PushAreas(p.Areas);
        Status.Set(failure?.Reason ?? $"Deleted area {area.ID}.");
    }
}
