using System.Globalization;
using VMap.Models;

namespace VMap.Domain;

/// <summary>
/// max+1 IDs as in videoMap: numeric pins, "A{n}" areas, "P{n}" paths, "PN{n}" nodes
/// (project-wide). The prefixes keep IDs apart because images are stored by ID in one
/// folder. VMap also counts the IDs found in image file names, so a new item never
/// reuses a deleted item's ID and inherits its leftover image (docs §9 F-25).
/// </summary>
public static class IdAllocator
{
    public static string NextPinId(IEnumerable<LocationData> pins, IEnumerable<string> imageIds)
    {
        int max = 0;
        foreach (var p in pins) max = Math.Max(max, AsInt(p.ID));
        foreach (string id in imageIds) max = Math.Max(max, AsInt(id));
        return (max + 1).ToString(CultureInfo.InvariantCulture);
    }

    public static string NextAreaId(IEnumerable<AreaData> areas, IEnumerable<string> imageIds)
    {
        int max = 0;
        foreach (var a in areas) max = Math.Max(max, AsInt(a.ID?.TrimStart('A', 'a')));
        foreach (string id in imageIds)
            if (id.Length > 1 && (id[0] == 'A' || id[0] == 'a')) max = Math.Max(max, AsInt(id[1..]));
        return "A" + (max + 1).ToString(CultureInfo.InvariantCulture);
    }

    public static string NextPathId(IEnumerable<PathData> paths)
    {
        int max = 0;
        foreach (var p in paths) max = Math.Max(max, AsInt(p.ID?.TrimStart('P', 'p')));
        return "P" + (max + 1).ToString(CultureInfo.InvariantCulture);
    }

    public static string NextNodeId(IEnumerable<PathData> paths, IEnumerable<string> imageIds)
    {
        int max = 0;
        foreach (var p in paths)
            foreach (var n in p.Nodes)
                if (n.ID is { } id && id.StartsWith("PN", StringComparison.Ordinal)) max = Math.Max(max, AsInt(id[2..]));
        foreach (string id in imageIds)
            if (id.StartsWith("PN", StringComparison.Ordinal)) max = Math.Max(max, AsInt(id[2..]));
        return "PN" + (max + 1).ToString(CultureInfo.InvariantCulture);
    }

    // int.TryParse as videoMap used it (current culture, integer style): non-numeric IDs are ignored.
    private static int AsInt(string? s) => int.TryParse(s, out int v) && v > 0 ? v : 0;
}
