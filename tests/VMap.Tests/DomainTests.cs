using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Domain;
using VMap.Imaging;
using VMap.Models;

namespace VMap.Tests;

/// <summary>M1 acceptance 6-8 (docs §8 M1): image index, IDs, geometry against videoMap oracles, CSV.</summary>
public sealed class DomainTests : TempDirTest
{
    // ── 6. Image index ───────────────────────────────────────────────────────

    [Fact]
    public void ImageIndex_OverFrozenFixture_MatchesTheNamePattern()
    {
        string images = Path.Combine(TestPaths.Fixture("TH"), "NewMap_data", "images");
        if (!Directory.Exists(images)) Assert.Skip("Frozen fixture TH is not present (run tools\\New-VMapSandbox.ps1 -Freeze).");
        var files = Directory.GetFiles(images, "*.png");
        int matching = files.Count(f => ImageStore.IdOf(Path.GetFileName(f)) is not null);
        var store = new ImageStore(images);
        Assert.Equal(matching, store.IdsWithImages().Sum(id => store.FilesFor(id).Count));
        foreach (string id in store.IdsWithImages())
        {
            var list = store.FilesFor(id);
            Assert.Equal(list.Order(StringComparer.Ordinal).First(), store.FirstImage(id));
        }
    }

    [Fact]
    public void ImageIndex_StrictNames_OldestFirst_StraysIgnored()
    {
        Touch("12_20260603153705.png");
        Touch("12_20260101000000.png");          // older: wins
        Touch("1_20260603153705.png");           // "1" must not collect "12"'s files
        Touch("12_20260603153705_000.png");      // Paste Pin copy
        Touch("A_1_20260603153705.png");         // an ID containing '_'
        Touch("3_20260604105701.PNG");           // extension is case-insensitive
        Touch("notes.png");
        Touch("12_2026.png");
        Touch("12_20260603153705.jpg");
        var store = new ImageStore(Dir);
        Assert.Equal(3, store.FilesFor("12").Count);
        Assert.EndsWith("12_20260101000000.png", store.FirstImage("12"));
        Assert.Single(store.FilesFor("1"));
        Assert.Single(store.FilesFor("A_1"));
        Assert.Single(store.FilesFor("3"));
        Assert.Null(store.FirstImage("notes"));
        Assert.Null(store.FirstImage(null));
    }

    [Fact]
    public void SaveSquare_WritesCropped_ThenMovesOlderToDeleted()
    {
        Touch("5_20260101000000.png");
        var store = new ImageStore(Dir);
        string saved = store.SaveSquare("5", Solid(800, 600), new DateTime(2026, 9, 26, 12, 0, 0));
        Assert.Equal(Path.Combine(Dir, "5_20260926120000.png"), saved);
        var frame = BitmapDecoder.Create(new Uri(saved), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(600, frame.PixelWidth);
        Assert.Equal(600, frame.PixelHeight);
        Assert.Equal(new[] { saved }, store.FilesFor("5"));
        Assert.True(File.Exists(Path.Combine(Dir, "_deleted", "5_20260101000000.png")));
    }

    [Fact]
    public void SaveSquare_AppendOnlyRefusesExistingWithoutMovingOrOverwriting()
    {
        var store = new ImageStore(Dir);
        var stamp = new DateTime(2026, 9, 27, 12, 0, 0);
        string file = store.SaveSquare("5", Solid(4, 2), stamp, replaceExisting: false);
        byte[] before = File.ReadAllBytes(file);
        Assert.Throws<IOException>(() => store.SaveSquare("5", Solid(8, 6), stamp, replaceExisting: false));
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Single(store.FilesFor("5"));
        Assert.False(Directory.Exists(store.DeletedFolder));
    }

    [Fact]
    public void MoveAllToDeleted_AndNameClash_GetsSuffix()
    {
        Touch("7_20260101000000.png");
        Directory.CreateDirectory(Path.Combine(Dir, "_deleted"));
        File.WriteAllText(Path.Combine(Dir, "_deleted", "7_20260101000000.png"), "earlier");
        var store = new ImageStore(Dir);
        Assert.Equal(1, store.MoveAllToDeleted("7"));
        Assert.Empty(store.FilesFor("7"));
        Assert.True(File.Exists(Path.Combine(Dir, "_deleted", "7_20260101000000.png.1")));
    }

    [Fact]
    public void CopyImages_UsesNumberedCopyNames()
    {
        Touch("PN3_20260101000000.png");
        Touch("PN3_20260102000000.png");
        var store = new ImageStore(Dir);
        Assert.Equal(2, store.CopyImages("PN3", "PN9", new DateTime(2026, 9, 26, 8, 0, 0)));
        Assert.Equal(new[] { "PN9_20260926080000_000.png", "PN9_20260926080000_001.png" }, store.FilesFor("PN9").Select(Path.GetFileName).ToArray());
    }

    [Fact]
    public void LookedAt_AppendsEachIdOnce_Crlf()
    {
        var log = new LookedAtLog(Path.Combine(Dir, "lookedat.txt"));
        Assert.True(log.Mark("12"));
        Assert.False(log.Mark("12"));
        Assert.True(log.Mark("A3"));
        Assert.Equal("12\r\nA3\r\n", File.ReadAllText(log.FilePath));
    }

    private void Touch(string name) => File.WriteAllBytes(Path.Combine(Dir, name), [1]);

    private static BitmapSource Solid(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = 40; px[i + 1] = 120; px[i + 2] = 200; px[i + 3] = 255; }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    // ── IDs ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Ids_AreMaxPlusOne_AndSkipIdsStillHoldingImages()
    {
        var pins = new[] { new LocationData { ID = "3" }, new LocationData { ID = "x" }, new LocationData { ID = "10" } };
        Assert.Equal("11", IdAllocator.NextPinId(pins, []));
        Assert.Equal("13", IdAllocator.NextPinId(pins, ["12", "A40", "PN2"]));   // a deleted pin 12 still has an image
        var areas = new[] { new AreaData { ID = "A1" }, new AreaData { ID = "a7" } };
        Assert.Equal("A8", IdAllocator.NextAreaId(areas, []));
        Assert.Equal("A41", IdAllocator.NextAreaId(areas, ["A40", "12"]));
        var paths = new[]
        {
            new PathData { ID = "P3", Nodes = [new() { ID = "PN1" }, new() { ID = "PN7" }, new() { ID = "PN3" }] },
            new PathData { ID = "P1", Nodes = [new() { ID = "PN2" }] }
        };
        Assert.Equal("P4", IdAllocator.NextPathId(paths));
        Assert.Equal("PN8", IdAllocator.NextNodeId(paths, []));
        Assert.Equal("PN21", IdAllocator.NextNodeId(paths, ["PN20"]));
    }

    // ── 7. Geometry against the old implementations ─────────────────────────

    [Fact]
    public void Geometry_AgreesWithVideoMapOracles_On10000Cases()
    {
        var rng = new Random(20260926);
        for (int k = 0; k < 10000; k++)
        {
            var area = RandomArea(rng);
            double lat = area.Latitude + (rng.NextDouble() - 0.5) * 0.02;
            double lng = area.Longitude + (rng.NextDouble() - 0.5) * 0.03;
            bool a = AreaGeometry.Contains(area, lat, lng);
            Assert.Equal(OldPointInArea(lat, lng, area), a);
            Assert.Equal(OldIsPointInArea(lat, lng, area), a);

            double aLat = lat + (rng.NextDouble() - 0.5) * 0.01, aLng = lng + (rng.NextDouble() - 0.5) * 0.01;
            double bLat = lat + (rng.NextDouble() - 0.5) * 0.01, bLng = lng + (rng.NextDouble() - 0.5) * 0.01;
            Assert.Equal(OldDistanceToSegment(lat, lng, aLat, aLng, bLat, bLng), PathMath.DistanceToSegment(lat, lng, aLat, aLng, bLat, bLng));
        }
    }

    [Fact]
    public void Geometry_LegacySize_UsesTheDrawnRule()
    {
        var area = new AreaData { Latitude = 51.5, Longitude = -0.1, SizeMeters = 0, Score = "3" };
        Assert.Equal(300, AreaGeometry.DefaultSide(area));
        area.Score = "x";
        Assert.Equal(100, AreaGeometry.DefaultSide(area));
        area.SizeMeters = 200;
        Assert.Equal(200, AreaGeometry.DefaultSide(area));
    }

    [Fact]
    public void Offset_Is100m_AndNearestSegmentPicksClosest()
    {
        var rng = new Random(1);
        for (int i = 0; i < 100; i++)
        {
            var p = PathMath.Offset(51.5, -0.1, 100, rng);
            double dy = (p.Lat - 51.5) * AreaGeometry.MetresPerDegree;
            double dx = (p.Lng + 0.1) * AreaGeometry.MetresPerDegree * Math.Cos(51.5 * Math.PI / 180);
            Assert.InRange(Math.Sqrt(dx * dx + dy * dy), 99.5, 100.5);
        }
        var nodes = new List<LocationData> { new() { Latitude = 0, Longitude = 0 }, new() { Latitude = 0, Longitude = 1 }, new() { Latitude = 1, Longitude = 1 } };
        Assert.Equal(0, PathMath.NearestSegment(nodes, -0.1, 0.5));
        Assert.Equal(1, PathMath.NearestSegment(nodes, 0.5, 1.1));
    }

    private static AreaData RandomArea(Random rng)
    {
        var area = new AreaData
        {
            Latitude = 51 + rng.NextDouble(),
            Longitude = -1 + rng.NextDouble(),
            SizeMeters = 50 + rng.NextDouble() * 900   // > 0: outside the unified legacy-size rule
        };
        if (rng.Next(3) > 0)
        {
            area.Corners = new AreaCorners
            {
                TopLeft = new() { DLat = rng.NextDouble() * 0.01, DLng = -rng.NextDouble() * 0.01 },
                TopRight = new() { DLat = rng.NextDouble() * 0.01, DLng = (rng.NextDouble() - 0.5) * 0.004 },
                BottomLeft = new() { DLat = (rng.NextDouble() - 0.5) * 0.004, DLng = -rng.NextDouble() * 0.01 }
            };
        }
        return area;
    }

    // videoMap cs:1365-1411, verbatim apart from names.
    private static bool OldPointInArea(double lat, double lng, AreaData area)
    {
        double[][] poly;
        if (area.Corners?.TopLeft != null && area.Corners?.TopRight != null && area.Corners?.BottomLeft != null)
        {
            poly =
            [
                [area.Latitude + area.Corners.TopLeft.DLat, area.Longitude + area.Corners.TopLeft.DLng],
                [area.Latitude + area.Corners.TopRight.DLat, area.Longitude + area.Corners.TopRight.DLng],
                [area.Latitude, area.Longitude],
                [area.Latitude + area.Corners.BottomLeft.DLat, area.Longitude + area.Corners.BottomLeft.DLng],
            ];
        }
        else
        {
            double size = area.SizeMeters > 0 ? area.SizeMeters : 200;
            double dLat = size / 111320.0;
            double cosLat = Math.Cos(area.Latitude * Math.PI / 180.0);
            if (Math.Abs(cosLat) < 1e-6) cosLat = 1e-6;
            double dLng = size / (111320.0 * cosLat);
            poly =
            [
                [area.Latitude + dLat, area.Longitude - dLng],
                [area.Latitude + dLat, area.Longitude],
                [area.Latitude, area.Longitude],
                [area.Latitude, area.Longitude - dLng],
            ];
        }
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            double yi = poly[i][0], xi = poly[i][1];
            double yj = poly[j][0], xj = poly[j][1];
            bool intersect = ((yi > lat) != (yj > lat)) && (lng < (xj - xi) * (lat - yi) / (yj - yi) + xi);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    // videoMap cs:2718-2762, verbatim apart from names.
    private static bool OldIsPointInArea(double lat, double lng, AreaData area)
    {
        double brLat = area.Latitude, brLng = area.Longitude;
        double[][] poly;
        if (area.Corners != null && area.Corners.TopLeft != null && area.Corners.TopRight != null && area.Corners.BottomLeft != null)
        {
            poly =
            [
                [brLat + area.Corners.TopLeft.DLat, brLng + area.Corners.TopLeft.DLng],
                [brLat + area.Corners.TopRight.DLat, brLng + area.Corners.TopRight.DLng],
                [brLat, brLng],
                [brLat + area.Corners.BottomLeft.DLat, brLng + area.Corners.BottomLeft.DLng],
            ];
        }
        else
        {
            double sizeMeters = area.SizeMeters > 0 ? area.SizeMeters : 200;
            double dLat = sizeMeters / 111320.0;
            double cosLat = Math.Cos(brLat * Math.PI / 180.0);
            if (Math.Abs(cosLat) < 1e-9) cosLat = 1e-9;
            double dLng = sizeMeters / (111320.0 * cosLat);
            poly = [[brLat + dLat, brLng - dLng], [brLat + dLat, brLng], [brLat, brLng], [brLat, brLng - dLng]];
        }
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            double yi = poly[i][0], xi = poly[i][1];
            double yj = poly[j][0], xj = poly[j][1];
            bool intersect = ((yi > lat) != (yj > lat)) && (lng < (xj - xi) * (lat - yi) / ((yj - yi) == 0 ? 1e-12 : (yj - yi)) + xi);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    // videoMap cs:1924-1938, verbatim apart from names.
    private static double OldDistanceToSegment(double pLat, double pLng, double aLat, double aLng, double bLat, double bLng)
    {
        double cosLat = Math.Cos(pLat * Math.PI / 180.0);
        double px = pLng * cosLat, py = pLat;
        double ax = aLng * cosLat, ay = aLat;
        double bx = bLng * cosLat, by = bLat;
        double dx = bx - ax, dy = by - ay;
        double len2 = dx * dx + dy * dy;
        double t = len2 <= 0 ? 0 : ((px - ax) * dx + (py - ay) * dy) / len2;
        t = Math.Max(0, Math.Min(1, t));
        double cx = ax + t * dx, cy = ay + t * dy;
        double ex = px - cx, ey = py - cy;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    // ── 8. CSV ───────────────────────────────────────────────────────────────

    private const string Header = "ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon";

    [Fact]
    public void Csv_Rfc4180_EscapesCommasAndLineBreaks()
    {
        string csv = Header + "\r\n" +
                     ",\"St Mary, \"\"the\"\" Church\",1850,51.5,-0.1,\"line one\nline two\",,,0,,0,0\r\n";
        var p = Assert.Single(CsvParser.ParseLocations(csv));
        Assert.Equal("St Mary, \"the\" Church", p.Title);
        Assert.Equal("line one\nline two", p.Description);
        Assert.Equal(51.5, p.Latitude);
        Assert.Equal("", p.ID);
    }

    [Fact]
    public void Csv_Leniencies_BlankLines_Spaces_QuotedHeaders_Cr()
    {
        string csv = "﻿\"id\", \"TITLE\" ,Year,latitude,Longitude\n" +
                     "\n" +
                     "1, \"St Mary, Church\", \"1850\", 51.5, -0.1\r" +
                     "   \n" +
                     ",,,,\n" +
                     "2,Plain  ,  ,52.25,1\n\n";
        var pins = CsvParser.ParseLocations(csv);
        Assert.Equal(2, pins.Count);
        Assert.Equal("1", pins[0].ID);
        Assert.Equal("St Mary, Church", pins[0].Title);
        Assert.Equal("1850", pins[0].Year);
        Assert.Equal(-0.1, pins[0].Longitude);
        Assert.Equal("Plain", pins[1].Title);
        Assert.Equal("", pins[1].Year);
        Assert.Equal(52.25, pins[1].Latitude);
    }

    [Fact]
    public void Csv_SearchmapOutput_RoundTrips()
    {
        // buildCsv (search:1406-1453): blank ID, 7 dp, quotes only when needed, \n rows.
        string csv = Header + "\n" +
                     ",\"Hall, \"\"Old\"\"\",1890,51.5000000,-0.1000000,Civic,\"1 High St, Luton, LU1\",Luton Hall,0,,0,0\n" +
                     ",Chapel,,52.0000000,0.5000000,,,Chapel,0,,0,0";
        var pins = CsvParser.ParseLocations(csv);
        Assert.Equal(2, pins.Count);
        Assert.Equal("Hall, \"Old\"", pins[0].Title);
        Assert.Equal("1 High St, Luton, LU1", pins[0].Info);
        Assert.Equal("0", pins[1].Score);
        Assert.Equal(0.5, pins[1].Longitude);
    }

    [Fact]
    public void Csv_RealFile_MatchesTheOldParser()
    {
        if (!File.Exists(TestPaths.RealCsv)) Assert.Skip("The real Town Halls data.csv is not present.");
        string text = File.ReadAllText(TestPaths.CopyTo(TestPaths.RealCsv, Dir), Encoding.UTF8);
        var old = OldParseCsvText(text);
        var now = CsvParser.ParseLocations(text);
        Assert.True(now.Count > 0);
        Assert.Equal(old.Count, now.Count);
        for (int i = 0; i < old.Count; i++)
        {
            Assert.Equal(old[i].ID, now[i].ID);
            Assert.Equal(old[i].Title, now[i].Title);
            Assert.Equal(old[i].Year, now[i].Year);
            Assert.Equal(old[i].Latitude, now[i].Latitude);
            Assert.Equal(old[i].Longitude, now[i].Longitude);
            Assert.Equal(old[i].Description, now[i].Description);
            Assert.Equal(old[i].Score, now[i].Score);
        }
    }

    // videoMap cs:2144-2175, verbatim apart from names (the oracle for plain real-world files).
    private static List<LocationData> OldParseCsvText(string csvText)
    {
        var list = new List<LocationData>();
        var lines = csvText.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n').Where(l => l.Length > 0).ToArray();
        if (lines.Length < 2) return list;
        var hs = lines[0].Split(',').Select(h => h.Trim().Replace("\"", "")).ToList();
        for (int i = 1; i < lines.Length; i++)
        {
            var vs = OldParseCsvLine(lines[i]);
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int j = 0; j < hs.Count && j < vs.Count; j++) d[hs[j]] = vs[j];
            list.Add(new LocationData
            {
                ID = d.GetValueOrDefault("ID", "").Trim(),
                Title = d.GetValueOrDefault("Title", ""),
                Year = d.GetValueOrDefault("Year", ""),
                Latitude = double.TryParse(d.GetValueOrDefault("Latitude", "0"), out double lat) ? lat : 0,
                Longitude = double.TryParse(d.GetValueOrDefault("Longitude", "0"), out double lon) ? lon : 0,
                Description = d.GetValueOrDefault("Description", ""),
                Score = d.GetValueOrDefault("Score", ""),
            });
        }
        return list;
    }

    private static List<string> OldParseCsvLine(string line)
    {
        List<string> v = [];
        bool q = false;
        var sb = new StringBuilder();
        foreach (char c in line)
        {
            if (c == '"') q = !q;
            else if (c == ',' && !q) { v.Add(sb.ToString().Trim()); sb.Clear(); }
            else sb.Append(c);
        }
        v.Add(sb.ToString().Trim());
        return v;
    }
}
