using System.Globalization;
using VMap.Models;

namespace VMap.Domain;

public readonly record struct LatLng(double Lat, double Lng);

/// <summary>
/// The single area-shape implementation, mirrored by map.html's cornersFromAnchor (map:307).
/// Corners are tl, tr, br, bl, with br the stored anchor.
/// </summary>
public static class AreaGeometry
{
    public const double MetresPerDegree = 111320.0;

    /// <summary>
    /// Side of the default square. The unified rule is the one the map draws with
    /// (map:368-374): SizeMeters when above 0, otherwise max(Score, 1) x 100. videoMap's
    /// C# fell back to 200 instead, so its hit-tests could disagree with the drawing.
    /// </summary>
    public static double DefaultSide(AreaData area)
    {
        if (area.SizeMeters > 0) return area.SizeMeters;
        double sc = double.TryParse(area.Score, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s > 0 ? s : 1;
        return sc * 100;
    }

    public static (LatLng Tl, LatLng Tr, LatLng Br, LatLng Bl) Corners(AreaData area)
    {
        double brLat = area.Latitude, brLng = area.Longitude;
        var c = area.Corners;
        if (c?.TopLeft is { } tl && c.TopRight is { } tr && c.BottomLeft is { } bl)
        {
            return (new LatLng(brLat + tl.DLat, brLng + tl.DLng),
                    new LatLng(brLat + tr.DLat, brLng + tr.DLng),
                    new LatLng(brLat, brLng),
                    new LatLng(brLat + bl.DLat, brLng + bl.DLng));
        }
        // Default square extending north and west of the anchor.
        double size = DefaultSide(area);
        double dLat = size / MetresPerDegree;
        double cosLat = Math.Cos(brLat * Math.PI / 180.0);
        if (Math.Abs(cosLat) < 1e-6) cosLat = 1e-6;
        double dLng = size / (MetresPerDegree * cosLat);
        return (new LatLng(brLat + dLat, brLng - dLng),
                new LatLng(brLat + dLat, brLng),
                new LatLng(brLat, brLng),
                new LatLng(brLat, brLng - dLng));
    }

    /// <summary>Ray-casting point-in-polygon in degree space (x = lng, y = lat), as cs:1400-1410.</summary>
    public static bool Contains(AreaData? area, double lat, double lng)
    {
        if (area is null) return false;
        var (tl, tr, br, bl) = Corners(area);
        Span<LatLng> poly = [tl, tr, br, bl];
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            double yi = poly[i].Lat, xi = poly[i].Lng, yj = poly[j].Lat, xj = poly[j].Lng;
            if ((yi > lat) != (yj > lat) && lng < (xj - xi) * (lat - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    /// <summary>The first area (in list order) containing the point, optionally skipping TL areas.</summary>
    public static AreaData? FirstContaining(IEnumerable<AreaData> areas, double lat, double lng, bool includeTl) =>
        areas.FirstOrDefault(a => (includeTl || !a.IsTL) && Contains(a, lat, lng));
}

public static class PathMath
{
    /// <summary>A point <paramref name="metres"/> away in a random compass direction (equirectangular; cs:1657-1667).</summary>
    public static LatLng Offset(double lat, double lng, double metres, Random rng)
    {
        double bearing = rng.NextDouble() * 2 * Math.PI;
        double dLat = metres * Math.Cos(bearing) / AreaGeometry.MetresPerDegree;
        double cosLat = Math.Cos(lat * Math.PI / 180.0);
        if (Math.Abs(cosLat) < 1e-6) cosLat = 1e-6;
        double dLng = metres * Math.Sin(bearing) / (AreaGeometry.MetresPerDegree * cosLat);
        return new LatLng(lat + dLat, lng + dLng);
    }

    /// <summary>Flat distance from P to segment AB with longitude scaled by cos(lat of P) (cs:1924-1938).</summary>
    public static double DistanceToSegment(double pLat, double pLng, double aLat, double aLng, double bLat, double bLng)
    {
        double cosLat = Math.Cos(pLat * Math.PI / 180.0);
        double px = pLng * cosLat, py = pLat, ax = aLng * cosLat, ay = aLat, bx = bLng * cosLat, by = bLat;
        double dx = bx - ax, dy = by - ay;
        double len2 = dx * dx + dy * dy;
        double t = len2 <= 0 ? 0 : ((px - ax) * dx + (py - ay) * dy) / len2;
        t = Math.Clamp(t, 0, 1);
        double ex = px - (ax + t * dx), ey = py - (ay + t * dy);
        return Math.Sqrt(ex * ex + ey * ey);
    }

    /// <summary>
    /// Index i of the segment (i, i+1) nearest the point: the fallback used only when the
    /// page did not report which segment was clicked (docs §5.2 INSERT_PATH_NODE).
    /// </summary>
    public static int NearestSegment(IReadOnlyList<LocationData> nodes, double lat, double lng)
    {
        int best = 0;
        double bestDist = double.MaxValue;
        for (int i = 0; i < nodes.Count - 1; i++)
        {
            double d = DistanceToSegment(lat, lng, nodes[i].Latitude, nodes[i].Longitude, nodes[i + 1].Latitude, nodes[i + 1].Longitude);
            if (d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }
        return best;
    }
}
