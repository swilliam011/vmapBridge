using System.Text.Json;

namespace VMap.Persistence;

/// <summary>
/// The ONE serializer configuration for data files and for model payloads sent to the
/// map page: System.Text.Json defaults, i.e. PascalCase names. map.html reads item.ID,
/// item.Latitude, area.Corners, path.Nodes ... so JsonSerializerDefaults.Web (camelCase)
/// must never be used here — every marker would land at undefined coordinates.
/// </summary>
public static class VMapJson
{
    public static readonly JsonSerializerOptions Options = new();
}
