using System.Diagnostics;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// Live reload (user request 27/09/2026): an agent edits the project files while VMap shows
/// them, and the app follows within about a second. The scenario plays the agent by writing
/// the xlsx (in place, as openpyxl or ClosedXML would), areas.json and paths.json directly.
/// </summary>
public sealed class M13LiveScenario : ISelfTestScenario
{
    public string Name => "m13-live";

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }
        var p = vm.Project!;
        var files = p.Files;
        if (p.Pins.Count < 6 || p.Areas.Count == 0 || p.Paths.Count == 0) { ctx.Check("fixture has 6+ pins, an area and a path", false); return; }

        // 0. Opening, and VMap's own saves, never count as a change on disk.
        await Task.Delay(2500);
        var first = p.Pins[0];
        await Post(ctx, "SELECT", new { id = first.ID });
        vm.Editor.Info = "saved by VMap";
        vm.SaveCommand.Execute(null);
        await Task.Delay(2500);
        ctx.Check("no reload after opening or after VMap's own save", vm.LiveReloads == 0 && vm.Status.Text == "Saved.", $"{vm.LiveReloads} reload(s); {vm.Status.Text}");

        // 1. The agent edits the xlsx: a title changed, a row added, the last row removed.
        var changedPin = p.Pins[1];
        string lastId = p.Pins[^1].ID!;
        int before = p.Pins.Count;
        var sw = Stopwatch.StartNew();
        EditXlsx(xlsx, ws =>
        {
            ws.Cell(3, 2).Value = "Retitled by the agent";
            int last = ws.LastRowUsed()!.RowNumber();
            ws.Row(last).Delete();
            ws.Cell(last, 1).Value = "900";
            ws.Cell(last, 2).Value = "Added by the agent";
            ws.Cell(last, 4).Value = 51.5125;
            ws.Cell(last, 5).Value = -0.0915;
            ws.Cell(last, 9).Value = "5";
        });
        bool reloaded = await WaitAsync(() => vm.LiveReloads == 1, 5000);
        long ms = sw.ElapsedMilliseconds;
        ctx.Fact("reload latency (ms)", ms);
        var st = await ctx.Bridge.RequestAsync("stats");
        bool listOk = vm.Pins.Count == before && vm.Pins.Any(r => r.Title == "Added by the agent") && vm.Pins.All(r => r.ID != lastId)
                      && vm.Pins.First(r => ReferenceEquals(r.Model, changedPin)).Title == "Retitled by the agent";
        ctx.Check("an agent's xlsx edit shows within 2.5 s: list, map, status",
            reloaded && ms <= 2500 && listOk && st.GetProperty("pins").GetInt32() == before
            && vm.Status.Text == $"Reloaded {Path.GetFileName(xlsx)} from disk: 1 added, 1 changed, 1 removed.",
            $"{ms} ms; {vm.Status.Text}");
        ctx.Check("the selection and its list row survive a reload (same objects)",
            vm.Selection is Selection.Pin sp && ReferenceEquals(sp.Model, first) && ReferenceEquals(vm.SelectedPinItem?.Model, first)
            && vm.Editor.Info == "saved by VMap");

        // 2. The user is typing in the form when the agent changes the same item and another.
        var a = p.Pins[2];
        var b = p.Pins[3];
        await Post(ctx, "SELECT", new { id = a.ID });
        vm.Editor.Title = "Typed by the user";
        EditXlsx(xlsx, ws =>
        {
            ws.Cell(RowOf(p, a), 6).Value = "Description by the agent";
            ws.Cell(RowOf(p, b), 2).Value = "B by the agent";
        });
        await WaitAsync(() => vm.LiveReloads == 2, 5000);
        bool formMerged = vm.Editor.Title == "Typed by the user" && vm.Editor.Description == "Description by the agent" && vm.Editor.IsDirty && b.Title == "B by the agent";
        await Post(ctx, "SELECT", new { id = first.ID });    // the switch auto-saves the form
        var rows = new XlsxStore(xlsx).Load([]);
        var aOnDisk = rows.FirstOrDefault(r => r.ID == a.ID);
        ctx.Check("typing is kept, the agent's other field shows, and the save writes both",
            formMerged && aOnDisk is { Title: "Typed by the user", Description: "Description by the agent" } && rows.Any(r => r.Title == "B by the agent"),
            $"form merged {formMerged}; on disk: {aOnDisk?.Title} / {aOnDisk?.Description}");

        // 3. The agent deletes the selected item.
        var c = p.Pins[4];
        await Post(ctx, "SELECT", new { id = c.ID });
        EditXlsx(xlsx, ws => ws.Row(RowOf(p, c)).Delete());
        await WaitAsync(() => vm.LiveReloads == 3, 5000);
        ctx.Check("deleting the selected item clears the selection, with the fact",
            vm.Selection is Selection.NoneSelection && vm.Editor.Title == "" && vm.Status.Text.EndsWith("The selected item was removed.", StringComparison.Ordinal),
            vm.Status.Text);

        // 4. A race: the agent writes just before the user saves. The save is refused, then
        //    the next check merges the two and writes the result.
        vm.LiveReloadEnabled = false;
        var d = p.Pins[0];
        var e = p.Pins[1];
        EditXlsx(xlsx, ws => ws.Cell(RowOf(p, d), 2).Value = "D by the agent");
        await Post(ctx, "SELECT", new { id = e.ID });
        vm.Editor.Title = "E by the user";
        vm.SaveCommand.Execute(null);
        string refused = vm.Status.Text;
        vm.LiveReloadEnabled = true;
        await vm.LiveTickAsync();
        rows = new XlsxStore(xlsx).Load([]);
        ctx.Check("a save refused by the agent's write is merged and written on the next check",
            refused == $"{Path.GetFileName(xlsx)} changed on disk; not saved." && rows.Any(r => r.Title == "D by the agent") && rows.Any(r => r.Title == "E by the user")
            && vm.Status.Text.EndsWith("Unsaved edits kept.", StringComparison.Ordinal) && !IsPending(vm),
            $"refused '{refused}'; then '{vm.Status.Text}'");

        // 5. areas.json and paths.json: an area reshaped, a node added to the selected path.
        var path = p.Paths[0];
        await Post(ctx, "SELECT_PATH", new { pathId = path.ID, nodeId = (string?)null });
        int nodesBefore = (await ctx.Bridge.RequestAsync("stats")).GetProperty("nodes").GetInt32();
        var area = p.Areas[0];
        var areas = JsonNode.Parse(await File.ReadAllTextAsync(files.AreasFile))!.AsArray();
        areas[0]!["Title"] = "Area by the agent";
        areas[0]!["SizeMeters"] = 321;
        await File.WriteAllTextAsync(files.AreasFile, areas.ToJsonString());
        var paths = JsonNode.Parse(await File.ReadAllTextAsync(files.PathsFile))!.AsArray();
        var node = paths[0]!["Nodes"]!.AsArray()[^1]!.DeepClone();
        node["ID"] = "PN900";
        node["Title"] = "Node by the agent";
        node["Latitude"] = node["Latitude"]!.GetValue<double>() + 0.001;
        paths[0]!["Nodes"]!.AsArray().Add(node);
        await File.WriteAllTextAsync(files.PathsFile, paths.ToJsonString());
        await WaitAsync(() => area.Title == "Area by the agent" && path.Nodes.Any(n => n.ID == "PN900"), 5000);
        await Task.Delay(300);
        int nodesAfter = (await ctx.Bridge.RequestAsync("stats")).GetProperty("nodes").GetInt32();
        ctx.Check("areas.json and paths.json edits show: the area reshaped, the new node on the map and in the PATH list",
            area.SizeMeters == 321 && nodesAfter == nodesBefore + 1 && vm.PathNodes.Any(r => r.Title == "Node by the agent")
            && vm.Selection is Selection.PathNode,
            $"size {area.SizeMeters}; nodes {nodesBefore} → {nodesAfter}; list {vm.PathNodes.Count}");

        // 6. A half-written file is not loaded; the finished one is.
        int reloads = vm.LiveReloads;
        byte[] good = BuildXlsx(xlsx, ws => ws.Cell(2, 2).Value = "After the partial write");
        await File.WriteAllBytesAsync(xlsx, good.AsSpan(0, good.Length / 2).ToArray());
        await Task.Delay(2500);
        bool untouched = vm.LiveReloads == reloads && vm.Status.Text.Contains("could not be read; not reloaded", StringComparison.Ordinal);
        string partialStatus = vm.Status.Text;
        await File.WriteAllBytesAsync(xlsx, good);
        await WaitAsync(() => vm.LiveReloads == reloads + 1, 5000);
        ctx.Check("a half-written xlsx is skipped with the fact; the complete write is loaded",
            untouched && vm.Pins.Any(r => r.Title == "After the partial write"), $"{partialStatus} → {vm.Status.Text}");
    }

    private static bool IsPending(MainViewModel vm) => vm.HasPendingSaves;

    /// <summary>The spreadsheet row of a pin: data starts on row 2, in list order.</summary>
    private static int RowOf(Domain.Project p, LocationData pin) => p.Pins.IndexOf(pin) + 2;

    private static void EditXlsx(string xlsx, Action<IXLWorksheet> edit) => File.WriteAllBytes(xlsx, BuildXlsx(xlsx, edit));

    private static byte[] BuildXlsx(string xlsx, Action<IXLWorksheet> edit)
    {
        using var input = new MemoryStream(File.ReadAllBytes(xlsx));
        using var wb = new XLWorkbook(input);
        edit(wb.Worksheet(1));
        using var output = new MemoryStream();
        wb.SaveAs(output);
        return output.ToArray();
    }

    private static async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(80);
    }
}
