using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using VMap.Models;
using VMap.Persistence;

namespace VMap.Tests;

/// <summary>M1 acceptance 1-5 and 10 (docs §8 M1): layout, JSON and xlsx formats, atomic and guarded writes.</summary>
public sealed class DataCompatTests(ITestOutputHelper output) : TempDirTest
{
    // ── 1. Project layout ────────────────────────────────────────────────────

    [Theory]
    [InlineData(@"C:\a\NewMap.xlsx", @"C:\a\NewMap_data")]
    [InlineData(@"C:\Users\swill\Desktop\Masonic Halls\data.xlsx", @"C:\Users\swill\Desktop\Masonic Halls\data_data")]
    [InlineData(@"C:\x\map - Copy.xlsx", @"C:\x\map - Copy_data")]
    [InlineData(@"C:\x\a.b.xlsx", @"C:\x\a.b_data")]
    public void DataFolder_IsNameDataBesideTheXlsx(string xlsx, string expected)
    {
        var p = new ProjectLocator(xlsx);
        Assert.Equal(expected, p.DataFolder);
        Assert.Equal(Path.Combine(expected, "images"), p.ImagesFolder);
        Assert.Equal(Path.Combine(expected, "images", "_deleted"), p.DeletedImagesFolder);
        Assert.Equal(Path.Combine(expected, "areas.json"), p.AreasFile);
    }

    [Theory]
    [InlineData(@"C:\Users\swill\Desktop\churches\NewMap.xlsx", "53C48337")]
    [InlineData(@"C:\Users\swill\Desktop\BOE\NewMap.xlsx", "BE0ED1E3")]
    [InlineData(@"C:\Users\swill\Desktop\Town Halls\NewMap.xlsx", "FBC61DCE")]
    public void SandboxTool_OldKey_MatchesVectors(string xlsx, string key)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(TestPaths.RepoRoot, "tools", "New-VMapSandbox.ps1"), "-Xlsx", xlsx, "-KeyOnly" })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        string got = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        Assert.Equal(key, got);
    }

    // ── 2. JSON: every real areas.json / paths.json ─────────────────────────

    public static TheoryData<string> RealJsonFiles()
    {
        var data = new TheoryData<string>();
        if (Directory.Exists(TestPaths.OldImagesRoot))
            foreach (string f in Directory.EnumerateFiles(TestPaths.OldImagesRoot, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                if (Path.GetFileName(f) is "areas.json" or "paths.json") data.Add(f);
        if (data.Count == 0) data.Add("");
        return data;
    }

    [Theory]
    [MemberData(nameof(RealJsonFiles))]
    public void RealJson_RoundTrips(string file)
    {
        if (file.Length == 0) Assert.Skip("The old store is not present.");
        byte[] input = File.ReadAllBytes(TestPaths.CopyTo(file, Dir));
        var inputArray = JsonNode.Parse(input)!.AsArray();

        byte[] written;
        bool isAreas = Path.GetFileName(file) == "areas.json";
        if (isAreas)
        {
            var list = JsonSerializer.Deserialize<List<AreaData>>(input, VMapJson.Options)!;
            Assert.Equal(inputArray.Count, list.Count);
            foreach (var a in list.Where(a => a.SizeMeters <= 0)) output.WriteLine($"{file}: area {a.ID} has SizeMeters {a.SizeMeters}");
            written = JsonListStore<AreaData>.Serialize(list);
        }
        else
        {
            var list = JsonSerializer.Deserialize<List<PathData>>(input, VMapJson.Options)!;
            Assert.Equal(inputArray.Count, list.Count);
            written = JsonListStore<PathData>.Serialize(list);
        }

        if (HasAllModernKeys(inputArray, isAreas))
        {
            Assert.True(input.AsSpan().SequenceEqual(written), $"{file}: re-serialised bytes differ.\nin : {Excerpt(input)}\nout: {Excerpt(written)}");
        }
        else
        {
            // Legacy file: every original key/value survives; only the missing keys are added.
            var outArray = JsonNode.Parse(written)!.AsArray();
            AssertContains(inputArray, outArray, file);
        }
    }

    private static bool HasAllModernKeys(JsonArray arr, bool isAreas)
    {
        foreach (var item in arr)
        {
            var o = item!.AsObject();
            if (isAreas)
            {
                if (!o.ContainsKey("IsTL") || !o.ContainsKey("IsRouteNode") || !o.ContainsKey("SizeMeters") || !o.ContainsKey("Corners")) return false;
            }
            else
            {
                foreach (var n in o["Nodes"]!.AsArray())
                    if (!n!.AsObject().ContainsKey("IsRouteNode")) return false;
            }
        }
        return true;
    }

    private static void AssertContains(JsonNode? expected, JsonNode? actual, string where)
    {
        switch (expected)
        {
            case JsonObject eo:
                var ao = Assert.IsType<JsonObject>(actual);
                foreach (var (k, v) in eo)
                {
                    Assert.True(ao.ContainsKey(k), $"{where}: key {k} lost");
                    AssertContains(v, ao[k], where + "." + k);
                }
                break;
            case JsonArray ea:
                var aa = Assert.IsType<JsonArray>(actual);
                Assert.Equal(ea.Count, aa.Count);
                for (int i = 0; i < ea.Count; i++) AssertContains(ea[i], aa[i], $"{where}[{i}]");
                break;
            default:
                Assert.True(JsonNode.DeepEquals(expected, actual), $"{where}: {expected?.ToJsonString()} != {actual?.ToJsonString()}");
                break;
        }
    }

    private static string Excerpt(byte[] b) => Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 300));

    // ── 3. xlsx ──────────────────────────────────────────────────────────────

    public static TheoryData<string> RealXlsx()
    {
        var data = new TheoryData<string>();
        foreach (string f in TestPaths.RealXlsx) data.Add(f);
        return data;
    }

    [Theory]
    [MemberData(nameof(RealXlsx))]
    public void RealXlsx_LoadsAndRoundTrips(string xlsx)
    {
        if (!File.Exists(xlsx)) Assert.Skip($"{xlsx} is not present.");
        string copy = TestPaths.CopyTo(xlsx, Dir);

        int expectedRows;
        using (var wb = new XLWorkbook(copy))
            expectedRows = (wb.Worksheet(1).RangeUsed()?.RowsUsed().Count() ?? 1) - 1;

        var warnings = new List<string>();
        var store = new XlsxStore(copy);
        var pins = store.Load(warnings);
        Assert.Equal(expectedRows, pins.Count);
        foreach (string w in warnings) output.WriteLine(w);

        string saved = Path.Combine(Dir, "saved-" + Path.GetFileName(copy));
        Assert.Null(new XlsxStore(saved).Save(pins));
        var reloaded = new XlsxStore(saved).Load([]);
        Assert.Equal(pins.Count, reloaded.Count);
        for (int i = 0; i < pins.Count; i++) AssertSamePin(pins[i], reloaded[i]);
        AssertLayout(saved, pins.Count);
    }

    [Fact]
    public void Xlsx_WrittenLayout_MatchesVideoMap()
    {
        string path = Path.Combine(Dir, "layout.xlsx");
        var pins = new List<LocationData>
        {
            new() { ID = "1", Title = "One", Year = "1850", Latitude = 51.5137904, Longitude = -0.0912, Description = "a\nb", Info = null, Search = "s", Score = "5", Sight = null, SightLat = 51.5, SightLon = -0.1 },
            new() { ID = "2", Title = "Two", Year = null, Latitude = 1, Longitude = 2, Score = "0" },
        };
        Assert.Null(new XlsxStore(path).Save(pins));
        AssertLayout(path, pins.Count);
        var back = new XlsxStore(path).Load([]);
        Assert.Equal("a\nb", back[0].Description);
        Assert.Equal("", back[1].Year);     // null text is written as a blank cell and reads back empty
        Assert.Equal(51.5137904, back[0].Latitude);
    }

    private static void AssertLayout(string path, int rows)
    {
        using var wb = new XLWorkbook(path);
        Assert.Single(wb.Worksheets);
        var ws = wb.Worksheet(1);
        Assert.Equal(XlsxStore.SheetName, ws.Name);
        for (int c = 1; c <= 12; c++)
        {
            var h = ws.Cell(1, c);
            Assert.Equal(XlsxStore.Headers[c - 1], h.GetString());
            Assert.True(h.Style.Font.Bold);
            Assert.Equal("FFE8FF47", h.Style.Fill.BackgroundColor.Color.ToArgb().ToString("X8"));
        }
        for (int r = 2; r < rows + 2; r++)
        {
            foreach (int c in new[] { 1, 3, 9 })
                Assert.True(ws.Cell(r, c).Value.IsText || ws.Cell(r, c).Value.IsBlank, $"R{r}C{c} should be text");
            foreach (int c in new[] { 4, 5, 11, 12 })
                Assert.True(ws.Cell(r, c).Value.IsNumber, $"R{r}C{c} should be a number");
        }
    }

    private static void AssertSamePin(LocationData a, LocationData b)
    {
        Assert.Equal(a.ID, b.ID);
        Assert.Equal(a.Title, b.Title);
        Assert.Equal(a.Year, b.Year);
        Assert.Equal(a.Latitude, b.Latitude);
        Assert.Equal(a.Longitude, b.Longitude);
        Assert.Equal(a.Description, b.Description);
        Assert.Equal(a.Info, b.Info);
        Assert.Equal(a.Search, b.Search);
        Assert.Equal(a.Score, b.Score);
        Assert.Equal(a.Sight, b.Sight);
        Assert.Equal(a.SightLat, b.SightLat);
        Assert.Equal(a.SightLon, b.SightLon);
    }

    [Fact]
    public void Xlsx_TolerantNumbers_BlankAndText()
    {
        string path = Path.Combine(Dir, "hand.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.Worksheets.Add("Anything");
            for (int c = 0; c < 12; c++) ws.Cell(1, c + 1).Value = XlsxStore.Headers[c];
            ws.Cell(2, 1).Value = " 7 ";
            ws.Cell(2, 2).Value = "Hand made";
            ws.Cell(2, 5).Value = "51.5";      // text that looks like a number
            ws.Cell(2, 12).Value = "abc";      // junk in a number column
            wb.SaveAs(path);
        }
        var warnings = new List<string>();
        var pins = new XlsxStore(path).Load(warnings);
        var p = Assert.Single(pins);
        Assert.Equal("7", p.ID);
        Assert.Equal(0, p.Latitude);
        Assert.Equal(51.5, p.Longitude);
        Assert.Equal(0, p.SightLon);
        Assert.Single(warnings);
    }

    [Fact]
    public void Xlsx_EmptySheet_LoadsNoPins()
    {
        string path = Path.Combine(Dir, "empty.xlsx");
        using (var wb = new XLWorkbook())
        {
            wb.Worksheets.Add("Locations");
            wb.SaveAs(path);
        }
        Assert.Empty(new XlsxStore(path).Load([]));
    }

    // ── 4. Atomic and guarded writes ─────────────────────────────────────────

    [Fact]
    public void Xlsx_SaveToNewPath_Succeeds()
    {
        string path = Path.Combine(Dir, "NewMap.xlsx");
        Assert.False(File.Exists(path));
        Assert.Null(new XlsxStore(path).Save([]));
        Assert.Empty(new XlsxStore(path).Load([]));   // a valid, header-only workbook
        Assert.False(File.Exists(path + AtomicFile.TempSuffix));
    }

    [Fact]
    public void Xlsx_LockedTarget_FailsAndKeepsOriginal()
    {
        string path = Path.Combine(Dir, "locked.xlsx");
        var store = new XlsxStore(path);
        Assert.Null(store.Save([new LocationData { ID = "1", Title = "t" }]));
        byte[] before = File.ReadAllBytes(path);
        SaveFailure? failure;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            failure = store.Save([new LocationData { ID = "2", Title = "u" }]);
        Assert.NotNull(failure);
        Assert.Contains("locked", failure.Reason);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + AtomicFile.TempSuffix));
    }

    [Fact]
    public void Xlsx_ChangedOnDisk_IsNotOverwritten()
    {
        string path = Path.Combine(Dir, "ext.xlsx");
        var store = new XlsxStore(path);
        Assert.Null(store.Save([new LocationData { ID = "1" }]));
        // Someone else rewrites the file (Excel, or the old app on a copy).
        Assert.Null(new XlsxStore(path + ".other.xlsx").Save([new LocationData { ID = "9" }]));
        File.Copy(path + ".other.xlsx", path, overwrite: true);
        byte[] theirs = File.ReadAllBytes(path);
        var failure = store.Save([new LocationData { ID = "1" }, new LocationData { ID = "2" }]);
        Assert.NotNull(failure);
        Assert.Contains("changed on disk", failure.Reason);
        Assert.Equal(theirs, File.ReadAllBytes(path));
    }

    // ── 5. Poisoned JSON store ───────────────────────────────────────────────

    [Fact]
    public void Json_CorruptFile_IsNeverOverwritten()
    {
        string path = Path.Combine(Dir, "areas.json");
        File.WriteAllText(path, "[{\"ID\":\"A1\",");
        byte[] before = File.ReadAllBytes(path);
        var store = new JsonListStore<AreaData>(path);
        Assert.Empty(store.Load());
        Assert.True(store.IsPoisoned);
        var failure = store.Save([new AreaData { ID = "A2" }]);
        Assert.NotNull(failure);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Json_MissingFile_LoadsEmpty_AndFirstSaveCreatesIt()
    {
        string path = Path.Combine(Dir, "sub", "paths.json");
        var store = new JsonListStore<PathData>(path);
        Assert.Empty(store.Load());
        Assert.False(store.IsPoisoned);
        Assert.Null(store.Save([new PathData { ID = "P1", Title = "New Path" }]));
        Assert.Equal("[{\"ID\":\"P1\",\"Title\":\"New Path\",\"Nodes\":[]}]", File.ReadAllText(path));
    }

    [Fact]
    public void Json_ChangedOnDisk_IsNotOverwritten()
    {
        string path = Path.Combine(Dir, "areas.json");
        var store = new JsonListStore<AreaData>(path);
        store.Load();
        Assert.Null(store.Save([new AreaData { ID = "A1" }]));
        File.WriteAllText(path, "[]");
        var failure = store.Save([new AreaData { ID = "A1" }, new AreaData { ID = "A2" }]);
        Assert.NotNull(failure);
        Assert.Contains("changed on disk", failure.Reason);
        Assert.Equal("[]", File.ReadAllText(path));
    }

    [Fact]
    public void Backups_OncePerSession_KeepNewest20()
    {
        var project = new ProjectLocator(Path.Combine(Dir, "NewMap.xlsx"));
        project.EnsureCreated();
        File.WriteAllText(project.XlsxPath, "x");
        File.WriteAllText(project.AreasFile, "[]");
        var svc = new BackupService();
        string? first = svc.EnsureSessionBackup(project, new DateTime(2026, 9, 26, 10, 0, 0));
        Assert.NotNull(first);
        Assert.True(File.Exists(Path.Combine(first, "NewMap.xlsx")));
        Assert.True(File.Exists(Path.Combine(first, "areas.json")));
        Assert.False(File.Exists(Path.Combine(first, "paths.json")));
        Assert.Null(svc.EnsureSessionBackup(project, new DateTime(2026, 9, 26, 10, 5, 0)));   // same session: no second set

        for (int i = 0; i < 25; i++)
            new BackupService().EnsureSessionBackup(project, new DateTime(2026, 9, 27, 0, i, 0));
        var sets = Directory.GetDirectories(project.BackupsFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(BackupService.KeepSets, sets.Count);
        Assert.Equal("20260927-002400", sets[^1]);
    }

    // ── 10. Bridge / file serialisation ──────────────────────────────────────

    [Fact]
    public void Serialisation_IsPascalCase_InVideoMapOrder()
    {
        string pin = JsonSerializer.Serialize(new LocationData { ID = "1", Latitude = 51.5 }, VMapJson.Options);
        Assert.StartsWith("{\"ID\":\"1\",\"Title\":null,\"Year\":null,\"Latitude\":51.5,", pin);
        Assert.EndsWith("\"SightLon\":0,\"IsRouteNode\":false}", pin);
        Assert.DoesNotContain("Thumbnail", pin);

        string area = JsonSerializer.Serialize(new AreaData
        {
            ID = "A1",
            Corners = new AreaCorners { TopLeft = new() { DLat = 1, DLng = -1 }, TopRight = new(), BottomLeft = new() }
        }, VMapJson.Options);
        Assert.StartsWith("{\"SizeMeters\":200,\"IsTL\":false,\"Corners\":{\"tl\":{\"dLat\":1,\"dLng\":-1},", area);
        Assert.Contains("\"ID\":\"A1\"", area);
    }
}
