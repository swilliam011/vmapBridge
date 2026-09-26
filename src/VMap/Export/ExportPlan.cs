using VMap.Domain;
using VMap.Models;

namespace VMap.Export;

/// <summary>
/// What goes where in an Export Path document (videoMap cs:2380-2558, 2612-2712), as
/// plain data so it can be tested without a map:
///  - route nodes are left out entirely (they only shape the line);
///  - pins inside any TL area get no appendix page (TL areas get their own grid pages);
///  - every other pin follows the FIRST exported node whose non-TL area contains it,
///    and the rest are orphans for the trailing "Appendix";
///  - a node's image row is the first image of each pin in its non-TL area, the five
///    with the longest Descriptions (stable), else the node's own first image.
/// </summary>
public sealed class ExportPlan
{
    public const int MaxImagesPerRow = 5;

    public required PathData Path { get; init; }
    public required IReadOnlyList<LocationData> Nodes { get; init; }
    public required IReadOnlyList<IReadOnlyList<LocationData>> PinsByNode { get; init; }
    public required IReadOnlyList<LocationData> Orphans { get; init; }
    public required IReadOnlyList<IReadOnlyList<string>> NodeImageFiles { get; init; }
    public required IReadOnlyList<(AreaData Area, IReadOnlyList<string> Files)> TlPages { get; init; }

    /// <summary>The first image file of a pin, for its appendix page.</summary>
    public required Func<string?, string?> FirstImage { get; init; }

    public static ExportPlan Build(Project p, PathData path)
    {
        var nodes = path.Nodes.Where(n => !n.IsRouteNode).ToList();
        var tlAreas = p.Areas.Where(a => a.IsTL).ToList();
        var normalPins = p.Pins.Where(pin => !tlAreas.Any(a => AreaGeometry.Contains(a, pin.Latitude, pin.Longitude))).ToList();
        var nodeAreas = nodes.Select(n => AreaGeometry.FirstContaining(p.Areas, n.Latitude, n.Longitude, includeTl: false)).ToList();

        var byNode = nodes.Select(_ => new List<LocationData>()).ToList();
        var orphans = new List<LocationData>();
        foreach (var pin in normalPins)
        {
            int i = nodeAreas.FindIndex(a => a is not null && AreaGeometry.Contains(a, pin.Latitude, pin.Longitude));
            if (i >= 0) byNode[i].Add(pin);
            else orphans.Add(pin);
        }

        var rows = new List<IReadOnlyList<string>>();
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodeAreas[i] is { } area)
            {
                rows.Add(p.Pins
                    .Where(pin => AreaGeometry.Contains(area, pin.Latitude, pin.Longitude))
                    .Select(pin => (File: p.Images.FirstImage(pin.ID), Len: (pin.Description ?? "").Length))
                    .Where(c => c.File is not null)
                    .OrderByDescending(c => c.Len)   // stable: ties keep spreadsheet order
                    .Take(MaxImagesPerRow)
                    .Select(c => c.File!)
                    .ToList());
            }
            else
            {
                rows.Add(p.Images.FirstImage(nodes[i].ID) is { } own ? [own] : []);
            }
        }

        var tlPages = tlAreas
            .Select(a => (a, (IReadOnlyList<string>)p.Pins
                .Where(pin => AreaGeometry.Contains(a, pin.Latitude, pin.Longitude))
                .Select(pin => p.Images.FirstImage(pin.ID))
                .Where(f => f is not null)
                .Select(f => f!)
                .ToList()))
            .ToList();

        return new ExportPlan
        {
            Path = path,
            Nodes = nodes,
            PinsByNode = byNode,
            Orphans = orphans,
            NodeImageFiles = rows,
            TlPages = tlPages,
            FirstImage = id => p.Images.FirstImage(id)
        };
    }
}
