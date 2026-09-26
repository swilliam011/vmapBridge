using System.Text.Json;
using VMap.Domain;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M5 acceptance (docs §8 M5), on BOE and CH sandboxes: New Path, Insert Pin with the
/// clicked segment, Add Route Node, Extend Path, Copy/Paste Pin (route flag and image
/// copies), node drags auto-saving the previous item, deletes and the paste latch.
/// Every expectation is read back from paths.json and the xlsx.
/// </summary>
public sealed class M5PathsScenario : ISelfTestScenario
{
    public string Name => "m5-paths";

    public async Task RunAsync(SelfTestContext ctx)
    {
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        var files = new ProjectLocator(xlsx);
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }
        var p = vm.Project!;
        if (p.Paths.Count == 0 || p.Paths[0].Nodes.Count < 4) { ctx.Check("fixture has a path of 4+ nodes", false); return; }
        var path0 = p.Paths[0];
        string pid = path0.ID!;

        // 1. New Path: P{n} with "Path Start" at the click and "Path Point" 100 m away; not selected.
        int maxNode = MaxNum(p.Paths.SelectMany(x => x.Nodes).Select(n => n.ID).Concat(p.Images.IdsWithImages()), "PN");
        string newPathId = "P" + (MaxNum(p.Paths.Select(x => x.ID), "P") + 1);
        await Post(ctx, "CREATE_PATH", new { lat = 51.52, lng = -0.10 });
        var np = FilePaths(files).FirstOrDefault(x => x.ID == newPathId);
        double dist = np is { Nodes.Count: 2 } ? Metres(np.Nodes[0], np.Nodes[1]) : -1;
        ctx.Check("New Path: two nodes, IDs, titles, 100 m apart, not selected",
            np is { Title: "New Path", Nodes.Count: 2 } && np.Nodes[0].ID == $"PN{maxNode + 1}" && np.Nodes[1].ID == $"PN{maxNode + 2}"
            && np.Nodes[0].Title == "Path Start" && np.Nodes[1].Title == "Path Point" && np.Nodes[0].Latitude == 51.52 && np.Nodes[0].Longitude == -0.10
            && Math.Abs(dist - 100) <= 0.5 && vm.Selection is Selection.NoneSelection,
            $"{np?.ID} {string.Join(",", np?.Nodes.Select(n => n.ID + ":" + n.Title) ?? [])} {dist:F2} m sel={vm.Selection.Item?.ID}");

        // 2. Insert Pin uses the clicked segment: segIndex 2 at a point nearest segment 0 lands at index 3.
        var mid0 = Mid(path0.Nodes[0], path0.Nodes[1]);
        int nearest = PathMath.NearestSegment(path0.Nodes, mid0.Lat, mid0.Lng);
        await Post(ctx, "INSERT_PATH_NODE", new { pathId = pid, lat = mid0.Lat, lng = mid0.Lng, segIndex = 2 });
        var f = FilePaths(files).First(x => x.ID == pid);
        ctx.Check("Insert Pin goes into the clicked segment (not the nearest)",
            nearest == 0 && f.Nodes.Count == path0.Nodes.Count && f.Nodes[3].Title == "Path Point" && f.Nodes[3].Latitude == mid0.Lat
            && vm.Selection is Selection.PathNode sel2 && sel2.Node.ID == f.Nodes[3].ID,
            $"nearest={nearest} index3={f.Nodes[3].ID}:{f.Nodes[3].Title}");

        // 3. Add Route Node.
        var mid1 = Mid(path0.Nodes[0], path0.Nodes[1]);
        await Post(ctx, "INSERT_ROUTE_NODE", new { pathId = pid, lat = mid1.Lat + 0.00001, lng = mid1.Lng, segIndex = 0 });
        f = FilePaths(files).First(x => x.ID == pid);
        var routeNode = f.Nodes[1];
        ctx.Check("Add Route Node: index 1, route flag, \"Route Node\"", routeNode.IsRouteNode && routeNode.Title == "Route Node", $"{routeNode.ID} {routeNode.Title} {routeNode.IsRouteNode}");

        // 4. Extend Path: only from an end.
        int before = path0.Nodes.Count;
        var lastNode = path0.Nodes[^1];
        await Post(ctx, "EXTEND_PATH", new { pathId = pid, nodeId = lastNode.ID });
        f = FilePaths(files).First(x => x.ID == pid);
        ctx.Check("Extend Path from the end: new end 100 m on, selected",
            f.Nodes.Count == before + 1 && f.Nodes[^2].ID == lastNode.ID && Math.Abs(Metres(f.Nodes[^2], f.Nodes[^1]) - 100) <= 0.5
            && vm.Selection.Item?.ID == f.Nodes[^1].ID, $"{f.Nodes.Count} nodes, end {f.Nodes[^1].ID}");
        await Post(ctx, "EXTEND_PATH", new { pathId = pid, nodeId = path0.Nodes[2].ID });
        ctx.Check("Extend Path from a middle node: refused with the fact",
            FilePaths(files).First(x => x.ID == pid).Nodes.Count == before + 1 && vm.Status.Text == "Only the start or end of a path can be extended.", vm.Status.Text);

        // 5. Copy a route node and paste it: new ID, route flag kept, at the click.
        await Post(ctx, "SELECT_PATH", new { pathId = pid, nodeId = routeNode.ID });
        vm.CopyPinCommand.Execute(null);
        var latch = (await State(ctx)).GetProperty("pastePinAvailable").GetBoolean();
        var at = Mid(path0.Nodes[3], path0.Nodes[4]);
        int maxBefore = MaxNum(p.Paths.SelectMany(x => x.Nodes).Select(n => n.ID).Concat(p.Images.IdsWithImages()), "PN");
        await Post(ctx, "PASTE_PATH_NODE", new { pathId = pid, lat = at.Lat, lng = at.Lng, segIndex = 3 });
        f = FilePaths(files).First(x => x.ID == pid);
        var pasted = f.Nodes[4];
        ctx.Check("Paste Pin of a route node: new ID, route flag kept, at the click",
            latch && pasted.ID == $"PN{maxBefore + 1}" && pasted.IsRouteNode && pasted.Title == "Route Node" && pasted.Latitude == at.Lat,
            $"latch={latch} {pasted.ID} route={pasted.IsRouteNode}");

        // ... and copying a node with images gives the paste "_NNN" copies of them.
        var withImage = path0.Nodes.First(n => !n.IsRouteNode && n.ID != routeNode.ID);
        Directory.CreateDirectory(files.ImagesFolder);
        await File.WriteAllBytesAsync(Path.Combine(files.ImagesFolder, $"{withImage.ID}_20260101000000.png"), [137, 80, 78, 71]);
        p.Images.Invalidate();
        await Post(ctx, "SELECT_PATH", new { pathId = pid, nodeId = withImage.ID });
        vm.CopyPinCommand.Execute(null);
        var at2 = Mid(path0.Nodes[5], path0.Nodes[6]);
        await Post(ctx, "PASTE_PATH_NODE", new { pathId = pid, lat = at2.Lat, lng = at2.Lng, segIndex = 5 });
        string? copyId = vm.Selection.Item?.ID;
        var copies = Directory.GetFiles(files.ImagesFolder, $"{copyId}_*_000.png");
        ctx.Check("Paste Pin copies the source's images as _NNN files", copyId != withImage.ID && copies.Length == 1, $"{copyId}: {copies.Length} copy");

        // 6. Dragging node B while pin A has unsaved edits: A is saved, then B is selected and moved.
        if (p.Pins.Count > 0)
        {
            var pinA = p.Pins[0];
            await Post(ctx, "SELECT", new { id = pinA.ID });
            vm.Editor.Title = "Dirty before drag";
            var nodeB = path0.Nodes[2];
            double nLat = nodeB.Latitude + 0.0003, nLng = nodeB.Longitude - 0.0002;
            await Post(ctx, "PATH_NODE_MOVED", new { pathId = pid, nodeId = nodeB.ID, lat = nLat, lng = nLng });
            var savedB = FilePaths(files).First(x => x.ID == pid).Nodes.First(n => n.ID == nodeB.ID);
            string? rowA = new XlsxStore(xlsx).Load([]).First(r => r.ID == pinA.ID).Title;
            ctx.Check("node drag: the dirty pin is saved first, the node selected and moved",
                rowA == "Dirty before drag" && vm.Selection is Selection.PathNode sb && sb.Node.ID == nodeB.ID
                && savedB.Latitude == nLat && savedB.Longitude == nLng && vm.Editor.Coordinates == EditorViewModel.FormatCoordinates(nLat, nLng) && !vm.Editor.IsDirty,
                $"pin '{rowA}', sel {vm.Selection.Item?.ID}, saved {savedB.Latitude},{savedB.Longitude}");
        }

        // 7. Delete (confirm) on a selected node moves the selection to the node now in its place.
        f = FilePaths(files).First(x => x.ID == pid);
        var victim = f.Nodes[3];
        var successor = f.Nodes[4];
        await Post(ctx, "SELECT_PATH", new { pathId = pid, nodeId = victim.ID });
        await Post(ctx, "DELETE_SELECTED", new { });
        string expectAsk = victim.IsRouteNode ? "Confirm: Delete this route node?" : "Confirm: Delete this path point?";
        f = FilePaths(files).First(x => x.ID == pid);
        ctx.Check("Delete on a node: asks, removes, selects the next node",
            ctx.Dialogs.Asked.LastOrDefault() == expectAsk && f.Nodes.All(n => n.ID != victim.ID) && vm.Selection.Item?.ID == successor.ID,
            $"{ctx.Dialogs.Asked.LastOrDefault()} sel={vm.Selection.Item?.ID}");

        // 8. Deleting a node from the map menu keeps an unrelated selection and its ring (F-21).
        if (p.Pins.Count > 0)
        {
            await Post(ctx, "SELECT", new { id = p.Pins[0].ID });
            await Post(ctx, "DELETE_PATH_NODE", new { pathId = pid, nodeId = f.Nodes[2].ID });
            var s = (await State(ctx)).GetProperty("selection");
            ctx.Check("menu Delete Pin keeps the selected pin and its ring",
                vm.Selection is Selection.Pin && s.GetProperty("pin").GetString() == p.Pins[0].ID && s.GetProperty("path").ValueKind == JsonValueKind.Null, s.ToString());
        }

        // 9. Deleting a node of a 2-node path removes the whole path; Delete Path asks nothing.
        int asked = ctx.Dialogs.Asked.Count;
        await Post(ctx, "DELETE_PATH_NODE", new { pathId = newPathId, nodeId = $"PN{maxNode + 1}" });
        ctx.Check("Delete Pin on a 2-node path removes the path", FilePaths(files).All(x => x.ID != newPathId));
        await Post(ctx, "CREATE_PATH", new { lat = 51.53, lng = -0.11 });
        string doomed = FilePaths(files)[^1].ID!;
        await Post(ctx, "DELETE_PATH", new { pathId = doomed });
        ctx.Check("Delete Path from the menu: removed, no confirm", FilePaths(files).All(x => x.ID != doomed) && ctx.Dialogs.Asked.Count == asked);

        // Drawn = stored.
        var st = await State(ctx);
        var fileNow = FilePaths(files);
        ctx.Check("paths and nodes drawn = paths.json",
            st.GetProperty("paths").GetInt32() == fileNow.Count && st.GetProperty("nodes").GetInt32() == fileNow.Sum(x => x.Nodes.Count),
            $"{st.GetProperty("paths").GetInt32()}/{fileNow.Count} paths, {st.GetProperty("nodes").GetInt32()}/{fileNow.Sum(x => x.Nodes.Count)} nodes");

        await Post(ctx, "SELECT_PATH", new { pathId = pid, nodeId = (string?)null });
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 15000 }, TimeSpan.FromSeconds(20));
        await Task.Delay(150);
        WindowGrab.SavePng(ctx.Window, Path.Combine(ctx.OutDir, "path-render.png"));

        // 10. The paste latch is off after a project switch.
        vm.CopyPinCommand.Execute(null);
        await vm.OpenProjectAsync(xlsx);
        bool latchAfter = (await State(ctx)).GetProperty("pastePinAvailable").GetBoolean();
        ctx.Check("paste latch cleared by a project switch", !latchAfter && !vm.HasCopiedPin);
    }

    private static List<PathData> FilePaths(ProjectLocator files) => new JsonListStore<PathData>(files.PathsFile).Load();

    private static int MaxNum(IEnumerable<string?> ids, string prefix) =>
        ids.Where(i => i is not null && i.StartsWith(prefix, StringComparison.Ordinal) && !(prefix == "P" && i.StartsWith("PN", StringComparison.Ordinal)))
           .Select(i => int.TryParse(i![prefix.Length..], out int n) ? n : 0).DefaultIfEmpty(0).Max();

    private static LatLng Mid(LocationData a, LocationData b) => new((a.Latitude + b.Latitude) / 2, (a.Longitude + b.Longitude) / 2);

    private static double Metres(LocationData a, LocationData b)
    {
        double dy = (b.Latitude - a.Latitude) * AreaGeometry.MetresPerDegree;
        double dx = (b.Longitude - a.Longitude) * AreaGeometry.MetresPerDegree * Math.Cos(a.Latitude * Math.PI / 180);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static async Task<JsonElement> State(SelfTestContext ctx) => await ctx.Bridge.RequestAsync("mapState");

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(60);
    }
}
