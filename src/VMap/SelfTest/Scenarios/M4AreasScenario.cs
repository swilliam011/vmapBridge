using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using VMap.Domain;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M4 acceptance (docs §8 M4) on a fresh CH sandbox: create areas and TL areas, drag
/// corners, delete from the menu (no confirm) and with Delete (confirm), recolour by
/// Score, and check the drawn quads match the C# geometry.
/// </summary>
public sealed class M4AreasScenario : ISelfTestScenario
{
    private static readonly string[] AreaKeyOrder =
        ["SizeMeters", "IsTL", "Corners", "ID", "Title", "Year", "Latitude", "Longitude", "Description", "Info", "Search", "Score", "Sight", "SightLat", "SightLon", "IsRouteNode"];

    public string Name => "m4-areas";

    public async Task RunAsync(SelfTestContext ctx)
    {
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        var files = new ProjectLocator(xlsx);
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }
        var p = vm.Project!;
        var untouchedBefore = FileAreas(files).ToDictionary(o => o["ID"]!.GetValue<string>(), o => o.ToJsonString());
        string expectedId = "A" + (p.Areas.Select(a => int.TryParse(a.ID?.TrimStart('A', 'a'), out int n) ? n : 0).DefaultIfEmpty(0).Max() + 1);

        // 1. Create Area: exact key order, defaults, BR at the click, selected.
        await Post(ctx, "CREATE_AREA", new { lat = 51.5105, lng = -0.0905 });
        var created = FileAreas(files).LastOrDefault();
        var keys = created?.Select(kv => kv.Key).ToArray() ?? [];
        bool shape = created is not null && keys.SequenceEqual(AreaKeyOrder)
                     && created["ID"]!.GetValue<string>() == expectedId && created["SizeMeters"]!.GetValue<double>() == 200
                     && !created["IsTL"]!.GetValue<bool>() && created["Corners"] is null && created["Title"]!.GetValue<string>() == "New Area"
                     && created["Score"]!.GetValue<string>() == "1" && created["Latitude"]!.GetValue<double>() == 51.5105 && created["Longitude"]!.GetValue<double>() == -0.0905;
        var st = await State(ctx);
        ctx.Check("Create Area: key order, defaults, BR at the click", shape, created?.ToJsonString() ?? "none");
        ctx.Check("new area selected and highlighted", vm.Selection is Selection.Area sa && sa.Model.ID == expectedId && st.GetProperty("selection").GetProperty("area").GetString() == expectedId,
            st.GetProperty("selection").ToString());

        // 2. Corner drag with the Title dirty: corners written, the typed title still dirty and intact.
        vm.Editor.Title = "Typed but not saved";
        var corners = new { tl = new { dLat = 0.004, dLng = -0.006 }, tr = new { dLat = 0.0035, dLng = 0.0005 }, bl = new { dLat = -0.0004, dLng = -0.0055 } };
        await Post(ctx, "AREA_MOVED", new { id = expectedId, lat = 51.5102, lng = -0.0901, corners });
        var moved = FileAreas(files).First(o => o["ID"]!.GetValue<string>() == expectedId);
        bool written = moved["Latitude"]!.GetValue<double>() == 51.5102 && moved["Longitude"]!.GetValue<double>() == -0.0901
                       && moved["Corners"]?["tl"]?["dLng"]?.GetValue<double>() == -0.006 && moved["Corners"]?["bl"]?["dLat"]?.GetValue<double>() == -0.0004;
        ctx.Check("AREA_MOVED writes the anchor and corners", written, moved.ToJsonString());
        ctx.Check("the typed title survives the drag, still unsaved",
            vm.Editor.Title == "Typed but not saved" && vm.Editor.IsDirty && moved["Title"]!.GetValue<string>() == "New Area"
            && vm.Editor.Coordinates == EditorViewModel.FormatCoordinates(51.5102, -0.0901),
            $"title='{vm.Editor.Title}' dirty={vm.Editor.IsDirty} file='{moved["Title"]}' coords='{vm.Editor.Coordinates}'");

        // 4. The drawn quad agrees with AreaGeometry on 50 points around it.
        var area = p.FindArea(expectedId)!;
        var rng = new Random(4);
        var pts = Enumerable.Range(0, 50).Select(_ => new { lat = 51.5102 - 0.001 + rng.NextDouble() * 0.0065, lng = -0.0901 - 0.0075 + rng.NextDouble() * 0.0095 }).ToList();
        var js = await ctx.Bridge.RequestAsync("areaContains", new { id = expectedId, points = pts });
        var jsIn = js.EnumerateArray().Select(e => e.GetBoolean()).ToList();
        int disagree = pts.Select((pt, i) => AreaGeometry.Contains(area, pt.lat, pt.lng) != jsIn[i]).Count(x => x);
        ctx.Check("drawn quad = C# geometry on 50 points", disagree == 0 && jsIn.Count == 50, $"{disagree} disagree, {jsIn.Count(b => b)} inside");

        // The typed title is saved by the next switch, with the dragged corners kept.
        await Post(ctx, "SELECT_AREA", new { id = p.Areas[0].ID });
        var saved = FileAreas(files).First(o => o["ID"]!.GetValue<string>() == expectedId);
        ctx.Check("switching away saves the title and keeps the corners",
            saved["Title"]!.GetValue<string>() == "Typed but not saved" && saved["Corners"]?["tl"]?["dLat"]?.GetValue<double>() == 0.004, saved.ToJsonString());

        // 5b. Score recolours a normal area.
        vm.Editor.Score = "10";
        vm.SaveCommand.Execute(null);
        string colour = AreaColour(await State(ctx), p.Areas[0].ID!);
        ctx.Check("Score 10 recolours the area gold", colour == "rgb(255,215,0)", colour);

        // 3. A TL area is orange whatever its Score, and shows the TL grid.
        await Post(ctx, "CREATE_TL_AREA", new { lat = 51.513, lng = -0.085 });
        var tl = p.Areas[^1];
        vm.Editor.Score = "9";
        vm.SaveCommand.Execute(null);
        string tlColour = AreaColour(await State(ctx), tl.ID!);
        ctx.Check("TL area: orange whatever the Score, TL grid shown",
            tl.IsTL && tl.Title == "New TL Area" && tlColour == "rgb(243,156,18)" && vm.Images.Mode == ImagePanelMode.Grid,
            $"{tl.Title} {tlColour} {vm.Images.Mode}");

        // Open in Google Maps on an area uses its current (dragged) anchor.
        await Post(ctx, "OPEN_GOOGLE", new { kind = "area", id = expectedId });
        ctx.Check("Open in Google Maps (area) uses the current anchor",
            ctx.Dialogs.Urls.LastOrDefault() == "https://www.google.com/maps/search/?api=1&query=51.5102,-0.0901", ctx.Dialogs.Urls.LastOrDefault() ?? "");

        // 5. Delete from the area menu: no confirm; its images move to _deleted\.
        Directory.CreateDirectory(files.ImagesFolder);
        string img = Path.Combine(files.ImagesFolder, $"{expectedId}_20260101000000.png");
        await File.WriteAllBytesAsync(img, [137, 80, 78, 71]);
        p.Images.Invalidate();
        int asked = ctx.Dialogs.Asked.Count;
        await Post(ctx, "DELETE_AREA", new { id = expectedId });
        ctx.Check("DELETE_AREA from the menu: no confirm, removed, image in _deleted",
            ctx.Dialogs.Asked.Count == asked && FileAreas(files).All(o => o["ID"]!.GetValue<string>() != expectedId)
            && File.Exists(Path.Combine(files.DeletedImagesFolder, Path.GetFileName(img))) && !File.Exists(img),
            $"asked={ctx.Dialogs.Asked.Count - asked}");

        // ... and Delete on a selected area asks first.
        await Post(ctx, "SELECT_AREA", new { id = tl.ID });
        await Post(ctx, "DELETE_SELECTED", new { });
        ctx.Check("DELETE_SELECTED on an area asks \"Delete this area?\" and removes it",
            ctx.Dialogs.Asked.LastOrDefault() == "Confirm: Delete this area?" && FileAreas(files).All(o => o["ID"]!.GetValue<string>() != tl.ID)
            && vm.Selection is Selection.NoneSelection, ctx.Dialogs.Asked.LastOrDefault() ?? "");

        // Areas nobody touched are unchanged, apart from A1's saved Score.
        var after = FileAreas(files).ToDictionary(o => o["ID"]!.GetValue<string>(), o => o.ToJsonString());
        var changed = untouchedBefore.Where(kv => kv.Key != p.Areas[0].ID && (!after.TryGetValue(kv.Key, out var now) || now != kv.Value)).Select(kv => kv.Key).ToList();
        ctx.Check("other areas untouched", changed.Count == 0, string.Join(", ", changed));
        await Snap(ctx, "areas.png");
    }

    private static List<JsonObject> FileAreas(ProjectLocator files) =>
        File.Exists(files.AreasFile) ? JsonNode.Parse(File.ReadAllText(files.AreasFile))!.AsArray().Select(n => n!.AsObject()).ToList() : [];

    private static string AreaColour(JsonElement state, string id) =>
        state.GetProperty("areaColors").EnumerateArray().FirstOrDefault(a => a.GetProperty("id").GetString() == id) is { ValueKind: JsonValueKind.Object } a
            ? a.GetProperty("color").GetString() ?? "" : "missing";

    private static async Task<JsonElement> State(SelfTestContext ctx) => await ctx.Bridge.RequestAsync("mapState");

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(60);
    }

    private static async Task Snap(SelfTestContext ctx, string name)
    {
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 15000 }, TimeSpan.FromSeconds(20));
        await Task.Delay(150);
        WindowGrab.SavePng(ctx.Window, Path.Combine(ctx.OutDir, name));
    }
}
