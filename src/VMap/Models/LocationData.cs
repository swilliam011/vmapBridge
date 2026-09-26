using System.Text.Json.Serialization;

namespace VMap.Models;

// The persisted shapes are exactly videoMap's (cs:3946-4037): PascalCase names, text
// fields that may be null, and the same property order. The explicit JsonPropertyOrder
// pins the order the old files were written in, with AreaData's own fields first
// (docs §4.3), instead of relying on reflection order.

/// <summary>A spreadsheet pin, and the field set shared by areas and path nodes.</summary>
public class LocationData
{
    [JsonPropertyOrder(10)] public string? ID { get; set; }
    [JsonPropertyOrder(11)] public string? Title { get; set; }
    [JsonPropertyOrder(12)] public string? Year { get; set; }
    [JsonPropertyOrder(13)] public double Latitude { get; set; }
    [JsonPropertyOrder(14)] public double Longitude { get; set; }
    [JsonPropertyOrder(15)] public string? Description { get; set; }
    [JsonPropertyOrder(16)] public string? Info { get; set; }
    [JsonPropertyOrder(17)] public string? Search { get; set; }
    [JsonPropertyOrder(18)] public string? Score { get; set; }
    [JsonPropertyOrder(19)] public string? Sight { get; set; }
    [JsonPropertyOrder(20)] public double SightLat { get; set; }
    [JsonPropertyOrder(21)] public double SightLon { get; set; }

    /// <summary>
    /// Path nodes only: a route node just shapes the drawn line. It carries no
    /// information or images, is drawn small and black, and is left out of the export.
    /// </summary>
    [JsonPropertyOrder(22)] public bool IsRouteNode { get; set; }

    /// <summary>Copies every data field (not the ID) from <paramref name="other"/>.</summary>
    public void CopyFieldsFrom(LocationData other)
    {
        Title = other.Title;
        Year = other.Year;
        Latitude = other.Latitude;
        Longitude = other.Longitude;
        Description = other.Description;
        Info = other.Info;
        Search = other.Search;
        Score = other.Score;
        Sight = other.Sight;
        SightLat = other.SightLat;
        SightLon = other.SightLon;
        IsRouteNode = other.IsRouteNode;
    }
}

/// <summary>
/// An area: the pin field set plus its shape. Latitude/Longitude is the BOTTOM-RIGHT
/// corner (the anchor); the other three corners are offsets from it in degrees.
/// Stored in areas.json, never in the spreadsheet.
/// </summary>
public class AreaData : LocationData
{
    /// <summary>Side of the default square, used while <see cref="Corners"/> is null.</summary>
    [JsonPropertyOrder(1)] public double SizeMeters { get; set; } = 200;

    /// <summary>
    /// A "TL area": drawn orange, owns no images of its own, and on export collects the
    /// first image of every pin inside it into a grid on its own appendix page.
    /// </summary>
    [JsonPropertyOrder(2)] public bool IsTL { get; set; }

    /// <summary>Null until the corners are first dragged; then the default square no longer applies.</summary>
    [JsonPropertyOrder(3)] public AreaCorners? Corners { get; set; }
}

/// <summary>Offsets of the three non-anchor corners; lower-case keys match the map JS.</summary>
public class AreaCorners
{
    [JsonPropertyName("tl")] public CornerOffset? TopLeft { get; set; }
    [JsonPropertyName("tr")] public CornerOffset? TopRight { get; set; }
    [JsonPropertyName("bl")] public CornerOffset? BottomLeft { get; set; }
}

public class CornerOffset
{
    [JsonPropertyName("dLat")] public double DLat { get; set; }
    [JsonPropertyName("dLng")] public double DLng { get; set; }
}

/// <summary>
/// A single, non-forking chain of nodes. Node order IS the drawn and exported order;
/// only the first and last nodes can be extended. Stored in paths.json.
/// </summary>
public class PathData
{
    public string? ID { get; set; }
    public string? Title { get; set; }
    public List<LocationData> Nodes { get; set; } = [];
}
