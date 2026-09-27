using System.Diagnostics;
using System.Text.Json;
using VMap.Imaging;
using VMap.Persistence;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M12 acceptance 1 (docs §8 M12, §7): the layers-control picker, the choice saved, export mode
/// hiding it, and the choice surviving a real restart (a second VMap process on the same
/// settings file, <see cref="M12RestartScenario"/>), where EsriEnabled adds Esri to the list.
/// </summary>
public sealed class M12BasemapScenario : ISelfTestScenario
{
    public string Name => "m12-basemap";

    private static readonly string[] Default4 = ["OpenFreeMap Liberty", "OpenFreeMap Bright", "OpenFreeMap Positron", "OpenStreetMap"];

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        string settingsFile = Path.Combine(ctx.OutDir, "settings.json");

        var st = await ctx.Bridge.RequestAsync("stats");
        var picker = st.GetProperty("picker");
        var names = picker.GetProperty("names").EnumerateArray().Select(e => e.GetString()).ToList();
        ctx.Check("the picker sits top-right under the zoom control, lists the four keyless providers, Liberty checked",
            st.GetProperty("basemap").GetString() == "ofm-liberty" && names.SequenceEqual(Default4)
            && picker.GetProperty("checked").GetString() == "OpenFreeMap Liberty" && picker.GetProperty("visible").GetBoolean()
            && picker.GetProperty("corner").GetString()!.Contains("leaflet-right", StringComparison.Ordinal)
            && picker.GetProperty("corner").GetString()!.Contains("leaflet-top", StringComparison.Ordinal)
            && picker.GetProperty("index").GetInt32() == 1,
            picker.ToString());

        // Pick Positron in the control, as a click would.
        await ctx.EvalAsync("""
            (function () {
              var labels = document.querySelectorAll('.leaflet-control-layers-base label');
              for (var i = 0; i < labels.length; i++)
                if (labels[i].textContent.trim() === 'OpenFreeMap Positron') { labels[i].querySelector('input').click(); return true; }
              return false;
            })()
            """);
        bool switched = await WaitAsync(async () => (await ctx.Bridge.RequestAsync("stats")).GetProperty("basemap").GetString() == "ofm-positron", 5000);
        await ctx.Bridge.RequestAsync("fitPoint", new { lat = 51.5055, lng = -0.0754, zoom = 16 });
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 8000 }, TimeSpan.FromSeconds(12));
        var (png, stats) = await ctx.CaptureMapAsync("positron.png");
        string? saved = File.Exists(settingsFile) ? JsonDocument.Parse(await File.ReadAllTextAsync(settingsFile)).RootElement.GetProperty("BasemapId").GetString() : null;
        ctx.Check("choosing Positron switches the map and saves BasemapId",
            switched && saved == "ofm-positron" && stats.DistinctColours > 500, $"switched {switched}; saved {saved}; {stats.DistinctColours} colours");

        // Export mode hides the picker; leaving it shows it again.
        await ctx.Bridge.RequestAsync("setExportMode", new { on = true, allowPanZoom = false });
        bool hiddenInExport = !(await ctx.Bridge.RequestAsync("stats")).GetProperty("picker").GetProperty("visible").GetBoolean();
        var (exportPng, _) = await ctx.CaptureMapAsync("export-mode.png");
        await ctx.Bridge.RequestAsync("setExportMode", new { on = false, allowPanZoom = true });
        bool shownAfter = (await ctx.Bridge.RequestAsync("stats")).GetProperty("picker").GetProperty("visible").GetBoolean();
        ctx.Check("export mode hides the layers control, and it returns afterwards", hiddenInExport && shownAfter);

        // A real restart on the same settings file, with the Esri opt-in switched on.
        new SettingsStore(settingsFile).Update(s => s with { EsriEnabled = true });
        string childOut = Path.Combine(ctx.OutDir, "restart");
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (string a in new[] { "--selftest", "m12-restart", "--out", childOut, "--settings", settingsFile }) psi.ArgumentList.Add(a);
        using var child = Process.Start(psi)!;
        var exited = child.WaitForExitAsync();
        bool finished = await Task.WhenAny(exited, Task.Delay(TimeSpan.FromMinutes(3))) == exited;
        if (!finished) child.Kill();
        string report = Path.Combine(childOut, "report.json");
        string detail = "no report";
        bool childPass = false;
        if (File.Exists(report))
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(report));
            childPass = doc.RootElement.GetProperty("Result").GetString() == "PASS";
            detail = string.Join(" | ", doc.RootElement.GetProperty("Checks").EnumerateArray()
                .Select(c => $"{(c.GetProperty("Pass").GetBoolean() ? "ok" : "FAIL")} {c.GetProperty("Name").GetString()}: {c.GetProperty("Detail").GetString()}"));
        }
        ctx.Check("after a restart the choice is back, and EsriEnabled lists Esri (second process)",
            finished && child.ExitCode == 0 && childPass, detail);
    }

    private static async Task<bool> WaitAsync(Func<Task<bool>> condition, int timeoutMs)
    {
        for (int waited = 0; waited <= timeoutMs; waited += 100)
        {
            if (await condition()) return true;
            await Task.Delay(100);
        }
        return false;
    }
}

/// <summary>The second process of <see cref="M12BasemapScenario"/>: what came back from settings.json.</summary>
public sealed class M12RestartScenario : ISelfTestScenario
{
    public string Name => "m12-restart";

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        await Task.Delay(300);
        var st = await ctx.Bridge.RequestAsync("stats");
        var picker = st.GetProperty("picker");
        var names = picker.GetProperty("names").EnumerateArray().Select(e => e.GetString()).ToList();
        ctx.Check("the saved provider is used at start and checked in the picker",
            st.GetProperty("basemap").GetString() == "ofm-positron" && picker.GetProperty("checked").GetString() == "OpenFreeMap Positron",
            $"{st.GetProperty("basemap").GetString()}, checked {picker.GetProperty("checked").GetString()}");
        ctx.Check("EsriEnabled adds Esri World Imagery to the picker (and nothing is fetched from Esri)",
            names.Count == 5 && names[^1] == "Esri World Imagery" && !ctx.Factory.RequestedHosts.Keys.Any(h => h.Contains("arcgis", StringComparison.OrdinalIgnoreCase)),
            string.Join(", ", names));
    }
}
