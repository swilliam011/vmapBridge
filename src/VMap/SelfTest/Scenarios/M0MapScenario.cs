using System.Text.Json;
using System.Windows;
using VMap.Imaging;

namespace VMap.SelfTest.Scenarios;

/// <summary>M0 acceptance (docs §8 M0): keyless basemap visible, bridge up, no CDN hosts.</summary>
public sealed class M0MapScenario : ISelfTestScenario
{
    private static readonly string[] ForbiddenHosts = ["unpkg.com", "cartocdn.com", "fonts.googleapis.com", "fonts.gstatic.com"];

    public string Name => "m0-map";

    public async Task RunAsync(SelfTestContext ctx)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool ready = await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15));
        ctx.Check("READY within 15 s", ready, $"{sw.ElapsedMilliseconds} ms");
        if (!ready) return;

        string expected = ctx.Options.Basemap ?? "ofm-liberty";
        var stats = await ctx.Bridge.RequestAsync("stats");
        string? basemap = stats.GetProperty("basemap").GetString();
        ctx.Check("stats.basemap", basemap == expected, $"got {basemap}, expected {expected}");
        ctx.Fact("dpr", stats.GetProperty("dpr").GetDouble());
        ctx.Fact("viewport", $"{stats.GetProperty("vw").GetInt32()}x{stats.GetProperty("vh").GetInt32()}");

        // OSM's world-zoom tiles are 8-bit paletted PNGs (about 140 colours for the whole
        // world), so the colour-count rule only means something for vector styles there.
        // The plan's raster acceptance is the z16 shot (docs §8 M0 check 4).
        bool vector = expected.StartsWith("ofm-", StringComparison.Ordinal);
        await Shot(ctx, "z2-world", new { lat = 20.0, lng = 0.0, zoom = 2 }, "setView", requireColours: vector);
        await Shot(ctx, "z16-london", new { lat = 51.5074, lng = -0.1278, zoom = 16 }, "fitPoint");
        await Shot(ctx, "z22-london", new { lat = 51.5074, lng = -0.1278, zoom = (int?)null }, "fitPoint");

        // Hosts: the host filter sees page and (hopefully) worker requests; the page
        // also reports MapLibre's own requests through transformRequest.
        var all = ctx.Factory.RequestedHosts.Keys.Concat(ctx.Report.PageReportedHosts.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var bad = all.Where(h => ForbiddenHosts.Any(f => h.Equals(f, StringComparison.OrdinalIgnoreCase) || h.EndsWith("." + f, StringComparison.OrdinalIgnoreCase))).ToList();
        ctx.Check("no CDN / CARTO / Google Fonts hosts", bad.Count == 0, bad.Count == 0 ? string.Join(", ", all.OrderBy(h => h)) : string.Join(", ", bad));
        if (expected.StartsWith("ofm-", StringComparison.Ordinal))
        {
            bool seen = ctx.Factory.RequestedHosts.ContainsKey("tiles.openfreemap.org");
            ctx.Fact("hostFilterSeesOpenFreeMapTiles", seen);
        }

        var core = await ctx.Window.MapCore;
        var s = core.Settings;
        ctx.Check("map settings: accelerator keys, context menu, zoom control off",
            !s.AreBrowserAcceleratorKeysEnabled && !s.AreDefaultContextMenusEnabled && !s.IsZoomControlEnabled,
            $"accel={s.AreBrowserAcceleratorKeysEnabled} ctx={s.AreDefaultContextMenusEnabled} zoom={s.IsZoomControlEnabled}");

        var (list, map, editor) = ctx.Window.ColumnWidths();
        bool ratio = list > 0 && Math.Abs(map / list - 6) < 0.12 && Math.Abs(editor / list - 2) < 0.04;
        ctx.Check("window maximised, columns 1*:6*:2*", ctx.Window.WindowState == WindowState.Maximized && ratio,
            $"state={ctx.Window.WindowState} widths={list:F0}/{map:F0}/{editor:F0}");
        WindowGrab.SavePng(ctx.Window, Path.Combine(ctx.OutDir, "window.png"));
    }

    private static async Task Shot(SelfTestContext ctx, string name, object view, string cmd, bool requireColours = true)
    {
        var placed = await ctx.Bridge.RequestAsync(cmd, view);
        var idle = await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 20000 }, TimeSpan.FromSeconds(30));
        bool timedOut = idle.GetProperty("timedOut").GetBoolean();
        int ms = idle.GetProperty("ms").GetInt32();
        var (png, st) = await ctx.CaptureMapAsync(name + ".png");
        string detail = $"zoom={Zoom(placed)} idle={ms} ms timedOut={timedOut} {st.Width}x{st.Height} colours={st.DistinctColours} top={st.TopColourShare:P1}";
        if (requireColours) ctx.Check($"{name}: idle and non-blank", !timedOut && st.IsNonBlank, detail);
        else
        {
            ctx.Check($"{name}: idle", !timedOut && st.TopColourShare <= 0.90, detail);
            ctx.Fact($"{name}.pixels", detail);
        }

        // "Idle" must mean settled: a second capture 700 ms later has to be the same
        // picture. A capture taken mid tile-fade or mid label-fade fails this.
        await Task.Delay(700);
        var (later, _) = await ctx.CaptureMapAsync(name + "-later.png");
        double diff = ImageCheck.DiffFraction(png, later);
        ctx.Check($"{name}: settled (same picture 700 ms later)", diff < 0.005, $"differing pixels {diff:P2}");
    }

    private static string Zoom(JsonElement placed) =>
        placed.ValueKind == JsonValueKind.Object && placed.TryGetProperty("zoom", out var z) ? z.ToString() : "?";
}
