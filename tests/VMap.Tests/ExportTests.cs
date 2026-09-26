using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using VMap.Domain;
using VMap.Export;
using VMap.Imaging;
using VMap.Models;
using VMap.Persistence;

namespace VMap.Tests;

/// <summary>M8 acceptance 2 (docs §8): the export rules and document shapes, without a map.</summary>
public sealed class ExportTests : TempDirTest
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public void SyntheticProject_RowsGridsAppendixAndRouteNodes()
    {
        var files = new ProjectLocator(Path.Combine(Dir, "Syn.xlsx"));
        files.EnsureCreated();
        var pins = new List<LocationData>();

        // A normal 500 m area (anchor = bottom-right) holding 7 pins with images.
        var area = new AreaData { ID = "A1", Title = "Area", Latitude = 51.500, Longitude = -0.100, SizeMeters = 500 };
        int[] descLens = [5, 30, 10, 30, 50, 1, 20];
        for (int i = 0; i < 7; i++) pins.Add(Pin($"{i + 1}", 51.501 + i * 0.0003, -0.102, new string('d', descLens[i]), files));
        // Two TL areas with 6 and 3 pins.
        var tl6 = new AreaData { ID = "A2", Title = "TL six", Latitude = 51.520, Longitude = -0.100, SizeMeters = 500, IsTL = true };
        for (int i = 0; i < 6; i++) pins.Add(Pin($"{10 + i}", 51.521 + i * 0.0003, -0.102, "x", files));
        var tl3 = new AreaData { ID = "A3", Title = "TL three", Latitude = 51.540, Longitude = -0.100, SizeMeters = 500, IsTL = true };
        for (int i = 0; i < 3; i++) pins.Add(Pin($"{20 + i}", 51.541 + i * 0.0003, -0.102, "x", files));
        // An orphan: outside every area, blank Year, a control character in its Description.
        var orphan = Pin("30", 51.60, -0.20, "bad\u0001char", files);
        orphan.Year = "";
        orphan.Title = "Orphan pin";
        pins.Add(orphan);

        var path = new PathData
        {
            ID = "P1",
            Title = "Syn Path",
            Nodes =
            [
                new() { ID = "PN1", Title = "In the area", Latitude = 51.502, Longitude = -0.101 },
                new() { ID = "PN2", Title = "Route bend", Latitude = 51.55, Longitude = -0.15, IsRouteNode = true },
                new() { ID = "PN3", Title = "Out on its own", Latitude = 51.58, Longitude = -0.15 }
            ]
        };
        var project = new Project
        {
            Files = files,
            Xlsx = new XlsxStore(files.XlsxPath),
            AreasStore = new JsonListStore<AreaData>(files.AreasFile),
            PathsStore = new JsonListStore<PathData>(files.PathsFile),
            Images = new ImageStore(files.ImagesFolder),
            LookedAt = new LookedAtLog(files.LookedAtFile),
            Pins = pins,
            Areas = [area, tl6, tl3],
            Paths = [path]
        };

        var plan = ExportPlan.Build(project, path);
        Assert.Equal(["In the area", "Out on its own"], plan.Nodes.Select(n => n.Title));   // route node left out
        // Longest descriptions first, ties in spreadsheet order: 50, 30(#2), 30(#4), 20, 10.
        Assert.Equal(["5", "2", "4", "7", "3"], plan.NodeImageFiles[0].Select(f => ImageStore.IdOf(Path.GetFileName(f))));
        Assert.Empty(plan.NodeImageFiles[1]);
        Assert.Equal(7, plan.PinsByNode[0].Count);
        Assert.Equal(["30"], plan.Orphans.Select(o => o.ID));   // TL pins get no appendix page

        byte[] jpeg = ExportImaging.ToJpeg(Solid(40, 30));
        byte[] docx = DocxWriter.Build(plan, jpeg, [new NodeCapture(jpeg, false), new NodeCapture(jpeg, false)], ExportImaging.PinImageJpeg);

        var body = Body(docx);
        var tables = body.Elements(W + "tbl").ToList();
        Assert.Equal(3, tables.Count);
        Assert.Equal(5, tables[0].Descendants(W + "tc").Count());                        // the node's image row
        Assert.Equal(5, tables[1].Element(W + "tblGrid")!.Elements(W + "gridCol").Count()); // TL six: 5 columns
        Assert.Equal(2, tables[1].Elements(W + "tr").Count());                            //   2 rows
        Assert.Equal(4, tables[1].Descendants(W + "tc").Count(tc => !tc.Descendants(W + "drawing").Any()));   // 4 padding cells
        Assert.Equal(3, tables[2].Element(W + "tblGrid")!.Elements(W + "gridCol").Count()); // TL three: 3 columns
        Assert.Single(tables[2].Elements(W + "tr"));
        Assert.DoesNotContain(tables[2].Descendants(W + "tc"), tc => !tc.Descendants(W + "drawing").Any());

        var texts = body.Elements(W + "p").Select(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value))).ToList();
        int appendix = texts.IndexOf("Appendix");
        Assert.True(appendix > 0 && texts.IndexOf("Orphan pin") > appendix);
        Assert.Contains("GPS: 51.600000, -0.200000", texts);   // no "Year:" prefix for a blank Year
        Assert.Contains("badchar", texts);                      // control character stripped, document saved
        Assert.DoesNotContain("Route bend", texts);
        Assert.Equal("Syn Path", texts.First(t => t.Length > 0));
    }

    [Fact]
    public void FitWithinBox_AndSanitizedName()
    {
        byte[] wide = ExportImaging.ToJpeg(Solid(1707, 1369));
        Assert.Equal((5580000L, 4475114L), DocxWriter.FitWithinBox(wide, DocxWriter.FullPageImageWidthEmu, DocxWriter.FullPageImageHeightEmu));   // the golden cover
        Assert.Equal("New Path", ViewModels.MainViewModel.SanitizeFileName("New Path"));
        Assert.Equal("ab", ViewModels.MainViewModel.SanitizeFileName("a/b"));
        Assert.Equal("path", ViewModels.MainViewModel.SanitizeFileName("  "));
    }

    [Theory]
    [InlineData("""{"status":"auto"}""", Map.SnipStatus.Auto)]
    [InlineData("""{"status":"cancel"}""", Map.SnipStatus.Cancel)]
    [InlineData("""{}""", Map.SnipStatus.Cancel)]              // a missing status counts as cancel
    [InlineData("""{"status":"weird"}""", Map.SnipStatus.Cancel)]
    [InlineData("""{"status":1}""", Map.SnipStatus.Cancel)]
    [InlineData("""null""", Map.SnipStatus.Cancel)]
    public void SnipResult_StatusParsing(string json, Map.SnipStatus expected)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(expected, Map.SnipResult.Parse(doc.RootElement).Status);
    }

    [Fact]
    public void SnipResult_CropMapping()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{"status":"ok","x":100,"y":80,"w":300,"h":200,"dpr":1.5,"vw":1000,"vh":800}""");
        var ok = Map.SnipResult.Parse(doc.RootElement);
        Assert.Equal(Map.SnipStatus.Ok, ok.Status);
        Assert.Equal((100, 80, 300, 200), ok.CropIn(1000, 800));   // 1:1
        Assert.Equal((150, 120, 450, 300), ok.CropIn(1500, 1200)); // scaled by bitmap / viewport, not by dpr
        // No viewport reported: devicePixelRatio, then 1.
        Assert.Equal((150, 120, 450, 300), (ok with { Vw = 0, Vh = 0 }).CropIn(1500, 1200));
        Assert.Equal((100, 80, 300, 200), (ok with { Vw = 0, Vh = 0, Dpr = 0 }).CropIn(1500, 1200));
        // Clamped inside the bitmap.
        Assert.Equal((900, 700, 100, 100), (ok with { X = 900, Y = 700 }).CropIn(1000, 800));
        Assert.Equal((0, 0, 1000, 800), (ok with { X = -50, Y = -20, W = 5000, H = 5000 }).CropIn(1000, 800));
        Assert.Equal((999, 799, 1, 1), (ok with { X = 2000, Y = 2000 }).CropIn(1000, 800));
    }

    private static LocationData Pin(string id, double lat, double lng, string desc, ProjectLocator files)
    {
        File.WriteAllBytes(Path.Combine(files.ImagesFolder, $"{id}_20260101000000.png"), Png(Solid(12, 10)));
        return new LocationData { ID = id, Title = "Pin " + id, Year = "1900", Latitude = lat, Longitude = lng, Description = desc };
    }

    private static XElement Body(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        using var s = zip.GetEntry("word/document.xml")!.Open();
        return XDocument.Load(s).Root!.Element(W + "body")!;
    }

    private static BitmapSource Solid(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = 90; px[i + 1] = 160; px[i + 2] = 220; px[i + 3] = 255; }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static byte[] Png(BitmapSource src)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
