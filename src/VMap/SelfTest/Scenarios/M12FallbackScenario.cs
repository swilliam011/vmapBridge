using System.Diagnostics;
using System.Text.Json;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M12 acceptance 2 (docs §8 M12, §7): run with <c>--block-host tiles.openfreemap.org</c>, every
/// OpenFreeMap request is answered 503 from the start (cache off), and the map must fall back
/// to OSM within 20 s of the process starting, with the status fact, and leave the saved
/// choice alone. That fails on the style. Run with <c>--block-host tiles.openfreemap.org/planet/</c>
/// only the tiles fail while the style loads: the tile rule (no tile ever delivered, four errors)
/// must trigger it instead.
/// </summary>
public sealed class M12FallbackScenario : ISelfTestScenario
{
    public string Name => "m12-fallback";

    public async Task RunAsync(SelfTestContext ctx)
    {
        var started = Process.GetCurrentProcess().StartTime;
        if (ctx.Options.BlockHost is null) { ctx.Check("run with --block-host", false); return; }
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }

        string? basemap = null;
        while ((DateTime.Now - started).TotalSeconds < 25)
        {
            basemap = (await ctx.Bridge.RequestAsync("stats")).GetProperty("basemap").GetString();
            if (basemap == "osm") break;
            await Task.Delay(100);
        }
        double secs = (DateTime.Now - started).TotalSeconds;
        var vm = ctx.Window.ViewModel;
        ctx.Fact("fallback after (s, from process start)", Math.Round(secs, 1));
        ctx.Check("OpenFreeMap blocked → OSM within 20 s of start, with the status fact",
            basemap == "osm" && secs <= 20 && vm.Status.Text == "Basemap: OpenStreetMap (OpenFreeMap Liberty unavailable).",
            $"{basemap} after {secs:F1} s; status '{vm.Status.Text}'");

        int blocked = ctx.Factory.BlockedRequests;
        bool tilesOnly = ctx.Options.BlockHost.Contains('/');
        string failing = ctx.Window.DebugLog.Text.Split('\n').FirstOrDefault(l => l.Contains("Basemap ofm-liberty failing", StringComparison.Ordinal))?.Trim() ?? "";
        if (tilesOnly)
        {
            // The style loaded; the tile rule fired, not the style rule.
            var status = failing.Length > 0 ? JsonDocument.Parse(failing[(failing.IndexOf('(') + 1)..failing.LastIndexOf(')')]).RootElement : default;
            bool obj = status.ValueKind == JsonValueKind.Object;
            int errors = obj ? status.GetProperty("errors").GetInt32() : 0;
            string kind = obj && status.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
            ctx.Check("tiles only refused: the style loaded, and the tile rule (not the style rule) triggered the fallback",
                kind == "tile" && errors >= 4 && blocked >= 4 && ctx.Factory.RequestedHosts.GetValueOrDefault("tiles.openfreemap.org") > blocked, failing);
        }
        else
        {
            int seen = ctx.Factory.RequestedHosts.TryGetValue(ctx.Options.BlockHost, out int n) ? n : 0;
            ctx.Check("every OpenFreeMap request was refused (none got through)", blocked > 0 && blocked == seen, $"{blocked} blocked of {seen}; {failing}");
        }

        var st = await ctx.Bridge.RequestAsync("stats");
        string? settingsFile = Path.Combine(ctx.OutDir, "settings.json");
        string? saved = File.Exists(settingsFile) ? JsonDocument.Parse(await File.ReadAllTextAsync(settingsFile)).RootElement.GetProperty("BasemapId").GetString() : null;
        ctx.Check("the fallback is for this session only; the picker shows OpenStreetMap",
            (saved is null || saved == "ofm-liberty") && st.GetProperty("picker").GetProperty("checked").GetString() == "OpenStreetMap",
            $"saved {saved ?? "(no file: default)"}; checked {st.GetProperty("picker").GetProperty("checked")}");

        await ctx.Bridge.RequestAsync("fitPoint", new { lat = 51.5055, lng = -0.0754, zoom = 16 });
        var idle = await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 8000 }, TimeSpan.FromSeconds(12));
        var (_, stats) = await ctx.CaptureMapAsync("osm-fallback.png");
        ctx.Check("the OSM fallback draws the map", !idle.GetProperty("timedOut").GetBoolean() && stats.DistinctColours > 1000,
            $"{stats.DistinctColours} colours");
    }
}
