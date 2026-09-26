using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M2 acceptance (docs §8 M2) on a sandbox project (--project): everything drawn and
/// listed matches the files, selection by gesture fills the sidebar, and nothing is written.
/// Expectations are read straight from the files, independently of the view model.
/// </summary>
public sealed class M2ViewScenario : ISelfTestScenario
{
    public string Name => "m2-view";

    public async Task RunAsync(SelfTestContext ctx)
    {
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        var files = new ProjectLocator(xlsx);
        string root = Path.GetDirectoryName(xlsx)!;
        var hashesBefore = HashTree(root);

        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        bool opened = await vm.OpenProjectAsync(xlsx);
        ctx.Check("project opens", opened, ctx.Window.ViewModel.Status.Text);
        if (!opened) return;
        await vm.ThumbnailsLoaded;

        // Independent expectations.
        var pins = new XlsxStore(xlsx).Load([]);
        var areas = new JsonListStore<AreaData>(files.AreasFile).Load();
        var paths = new JsonListStore<PathData>(files.PathsFile).Load();
        var images = new Imaging.ImageStore(files.ImagesFolder);

        // 1. Pins drawn and listed; the PascalCase payload put the first pin in the right place.
        var st = await State(ctx);
        ctx.Check("pins drawn = xlsx rows", st.GetProperty("pins").GetInt32() == pins.Count, $"{st.GetProperty("pins").GetInt32()} vs {pins.Count}");
        ctx.Check("pin list = xlsx rows", vm.Pins.Count == pins.Count, $"{vm.Pins.Count}");
        if (pins.Count > 0)
        {
            var fp = st.GetProperty("firstPin");
            bool at = Math.Abs(fp.GetProperty("lat").GetDouble() - pins[0].Latitude) < 1e-9 && Math.Abs(fp.GetProperty("lng").GetDouble() - pins[0].Longitude) < 1e-9;
            ctx.Check("first marker at first row's coordinates", at, $"{fp}");
        }
        int withImage = pins.Count(p => images.FirstImage(p.ID) is not null);
        int thumbs = vm.Pins.Count(r => r.Thumbnail is not null);
        ctx.Check("thumbnails exactly for pins with an image", thumbs == withImage, $"{thumbs} thumbnails, {withImage} pins with images");
        await Snap(ctx, "pins.png");

        // 2. Areas, paths and colours.
        ctx.Check("areas drawn = areas.json", st.GetProperty("areas").GetInt32() == areas.Count, $"{st.GetProperty("areas").GetInt32()} vs {areas.Count}");
        ctx.Check("paths drawn = paths.json", st.GetProperty("paths").GetInt32() == paths.Count, $"{st.GetProperty("paths").GetInt32()} vs {paths.Count}");
        int nodes = paths.Sum(p => p.Nodes.Count);
        ctx.Check("path nodes drawn = paths.json", st.GetProperty("nodes").GetInt32() == nodes, $"{st.GetProperty("nodes").GetInt32()} vs {nodes}");
        foreach (var a in st.GetProperty("areaColors").EnumerateArray().Where(a => a.GetProperty("tl").GetBoolean()))
            ctx.Check($"TL area {a.GetProperty("id").GetString()} is orange", a.GetProperty("color").GetString() == "rgb(243,156,18)", a.GetProperty("color").GetString() ?? "");
        var colours = st.GetProperty("pinColors").EnumerateArray().ToList();
        int wrong = 0;
        for (int i = 0; i < pins.Count && i < colours.Count; i++)
            if (colours[i].GetProperty("color").GetString() != ExpectedScoreColour(pins[i].Score)) wrong++;
        ctx.Check("pin colours follow the Score ramp", wrong == 0, $"{wrong} of {pins.Count} differ");

        // 3. Selecting the first pin fills the form from its row.
        if (pins.Count > 0)
        {
            await Post(ctx, "SELECT", new { id = pins[0].ID });
            var e = vm.Editor;
            var p0 = pins[0];
            string coords = p0.Latitude.ToString(CultureInfo.InvariantCulture) + ", " + p0.Longitude.ToString(CultureInfo.InvariantCulture);
            string sight = p0.SightLat == 0 && p0.SightLon == 0 ? "" : p0.SightLat.ToString(CultureInfo.InvariantCulture) + ", " + p0.SightLon.ToString(CultureInfo.InvariantCulture);
            bool form = e.Title == (p0.Title ?? "") && e.Score == (p0.Score ?? "") && e.Year == (p0.Year ?? "") && e.Coordinates == coords
                        && e.Description == (p0.Description ?? "") && e.Info == (p0.Info ?? "") && e.Search == (p0.Search ?? "")
                        && e.SightTitle == (p0.Sight ?? "") && e.SightCoordinates == sight;
            ctx.Check("SELECT fills all 9 fields from the row", form, $"coords='{e.Coordinates}' sight='{e.SightCoordinates}'");
            var sel = (await State(ctx)).GetProperty("selection");
            ctx.Check("ring on the selected pin", sel.GetProperty("pin").GetString() == p0.ID, sel.ToString());
            ctx.Check("list row follows the map", ReferenceEquals(vm.SelectedPinItem?.Model, vm.Project!.Pins[0]), vm.SelectedPinItem?.ID ?? "none");

            // 5. S/Y toggle: greyscale year colours and the ring survives.
            vm.ToggleColorModeCommand.Execute(null);
            var yst = await State(ctx);
            bool grey = yst.GetProperty("pinColors").EnumerateArray().All(c => IsGrey(c.GetProperty("color").GetString()));
            ctx.Check("Year mode colours are greyscale", grey && vm.ColorModeText == "Y", yst.GetProperty("mode").GetString() ?? "");
            ctx.Check("ring survives the S/Y toggle", yst.GetProperty("selection").GetProperty("pin").GetString() == p0.ID, yst.GetProperty("selection").ToString());
            vm.ToggleColorModeCommand.Execute(null);
        }

        if (areas.Count > 0)
        {
            var a0 = areas[0];
            await Post(ctx, "SELECT_AREA", new { id = a0.ID });
            var sel = (await State(ctx)).GetProperty("selection");
            ctx.Check("SELECT_AREA selects and highlights the area", vm.Selection is Selection.Area sa && sa.Model.ID == a0.ID && sel.GetProperty("area").GetString() == a0.ID, sel.ToString());
            ctx.Check("area selection clears the pin list row", vm.SelectedPinItem is null);
            await vm.Images.Loaded;
            await Snap(ctx, "area-selected.png");
        }

        // 4. Selecting a path by its line selects node 0, with the PATH sidebar and a ring on node 0.
        if (paths.Count > 0)
        {
            var path = paths[0];
            await Post(ctx, "SELECT_PATH", new { pathId = path.ID, nodeId = (string?)null });
            var sel = (await State(ctx)).GetProperty("selection");
            bool node0 = vm.Selection is Selection.PathNode pn && pn.Node.ID == path.Nodes[0].ID;
            ctx.Check("line click selects node 0", node0, vm.Editor.Title);
            ctx.Check("sidebar in PATH mode with the path's nodes", vm.SidebarHeader == "PATH" && vm.PathNodes.Count == path.Nodes.Count, $"{vm.SidebarHeader} {vm.PathNodes.Count}/{path.Nodes.Count}");
            ctx.Check("ring on node 0", sel.GetProperty("path").GetString() == path.ID && sel.GetProperty("node").GetString() == path.Nodes[0].ID, sel.ToString());
            await vm.Images.Loaded;
            await Snap(ctx, "path-selected.png");
            if (path.Nodes.Count > 1)
            {
                vm.SelectedPathNodeItem = vm.PathNodes[1];
                var sel2 = (await State(ctx)).GetProperty("selection");
                ctx.Check("path list row moves the ring", sel2.GetProperty("node").GetString() == path.Nodes[1].ID, sel2.ToString());
            }
        }

        // 7. A failed load leaves the current project intact.
        string corrupt = Path.Combine(ctx.OutDir, "corrupt.xlsx");
        await File.WriteAllBytesAsync(corrupt, [0x50, 0x4B, 1, 2, 3, 4]);
        int pinsBefore = vm.Pins.Count;
        bool reopened = await vm.OpenProjectAsync(corrupt);
        var after = await State(ctx);
        ctx.Check("corrupt xlsx: load refused, project kept", !reopened && vm.Pins.Count == pinsBefore && after.GetProperty("pins").GetInt32() == pinsBefore
                  && vm.Project?.Files.XlsxPath == xlsx && vm.Status.Text.StartsWith("Load failed", StringComparison.Ordinal), vm.Status.Text);

        // 6. Nothing was written.
        var hashesAfter = HashTree(root);
        var changed = hashesBefore.Keys.Union(hashesAfter.Keys).Where(k => hashesBefore.GetValueOrDefault(k) != hashesAfter.GetValueOrDefault(k)).ToList();
        ctx.Check("nothing written to the project", changed.Count == 0, string.Join(", ", changed));
    }

    private static async Task<JsonElement> State(SelfTestContext ctx) => await ctx.Bridge.RequestAsync("mapState");

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(50);
    }

    private static async Task Snap(SelfTestContext ctx, string name)
    {
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 15000 }, TimeSpan.FromSeconds(20));
        await Task.Delay(150);
        WindowGrab.SavePng(ctx.Window, Path.Combine(ctx.OutDir, name));
    }

    /// <summary>The page's score ramp (map getColor), computed independently.</summary>
    private static string ExpectedScoreColour(string? score)
    {
        if (string.IsNullOrEmpty(score)) return "#808080";
        if (!double.TryParse(score, NumberStyles.Float, CultureInfo.InvariantCulture, out double s)) return "#808080";
        s = Math.Min(Math.Max(s, 1), 10);
        double t = (s - 1) / 9;
        static int R(double v) => (int)Math.Floor(v + 0.5);   // JS Math.round
        return $"rgb({R(112 + 143 * t)},{R(94 + 121 * t)},{R(82 - 82 * t)})";
    }

    private static bool IsGrey(string? c)
    {
        if (c == "#808080") return true;
        if (c is null || !c.StartsWith("rgb(", StringComparison.Ordinal)) return false;
        var parts = c[4..^1].Split(',');
        return parts.Length == 3 && parts[0] == parts[1] && parts[1] == parts[2];
    }

    private static Dictionary<string, string> HashTree(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
}
