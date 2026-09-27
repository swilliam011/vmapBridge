using System.Windows;
using System.Windows.Threading;
using VMap.Map;
using VMap.Services;
using VMap.Views;

namespace VMap.SelfTest;

public interface ISelfTestScenario
{
    string Name { get; }
    Task RunAsync(SelfTestContext ctx);
}

/// <summary>
/// Runs one scenario against the real window (docs §8), writes report.json plus any
/// screenshots to --out, and exits 0 only if every check passed.
/// </summary>
public sealed class SelfTestRunner(AppOptions options, MainWindow window, MapBridge bridge, WebViewFactory factory, LogService log,
                                    TestDialogService dialogs, TestClipboardService clipboard)
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromMinutes(4);

    private static readonly Dictionary<string, Func<ISelfTestScenario>> Scenarios = new(StringComparer.OrdinalIgnoreCase)
    {
        ["m0-map"] = () => new Scenarios.M0MapScenario(),
        ["m2-view"] = () => new Scenarios.M2ViewScenario(),
        ["m3-edit"] = () => new Scenarios.M3EditScenario(),
        ["m4-areas"] = () => new Scenarios.M4AreasScenario(),
        ["m5-paths"] = () => new Scenarios.M5PathsScenario(),
        ["m6-images"] = () => new Scenarios.M6ImagesScenario(),
        ["m7-csv"] = () => new Scenarios.M7CsvScenario(),
        ["m8-export"] = () => new Scenarios.M8ExportScenario(),
        ["m9-snip"] = () => new Scenarios.M9SnipScenario(),
        ["m10-search"] = () => new Scenarios.M10SearchScenario(),
        ["m11-prompt"] = () => new Scenarios.M11PromptScenario(),
        ["m12-basemap"] = () => new Scenarios.M12BasemapScenario(),
        ["m12-restart"] = () => new Scenarios.M12RestartScenario(),
        ["m12-fallback"] = () => new Scenarios.M12FallbackScenario(),
        ["m12-cycle"] = () => new Scenarios.M12CycleScenario(),
        ["m13-live"] = () => new Scenarios.M13LiveScenario(),
        ["m14-bridge"] = () => new Scenarios.M14BridgeScenario(),
        ["m15-bridge-images"] = () => new Scenarios.M15BridgeImagesScenario(),
    };

    public async Task<int> RunAsync()
    {
        string outDir = options.OutDir ?? Path.Combine(AppContext.BaseDirectory, "selftest-out", options.SelfTest!);
        Directory.CreateDirectory(outDir);
        var ctx = new SelfTestContext
        {
            Window = window,
            Bridge = bridge,
            Factory = factory,
            Options = options,
            OutDir = outDir,
            Report = new SelfTestReport { Scenario = options.SelfTest! },
            Dialogs = dialogs,
            Clipboard = clipboard
        };
        bridge.JsLog += data =>
        {
            if (data.TryGetProperty("kind", out var k) && k.GetString() == "request" &&
                data.TryGetProperty("url", out var u) && Uri.TryCreate(u.GetString(), UriKind.Absolute, out var uri))
            {
                ctx.Report.PageReportedHosts[uri.Host] = ctx.Report.PageReportedHosts.GetValueOrDefault(uri.Host) + 1;
            }
        };

        if (!Scenarios.TryGetValue(options.SelfTest!, out var make))
        {
            ctx.Check("scenario exists", false, $"unknown scenario '{options.SelfTest}'");
        }
        else
        {
            try
            {
                await make().RunAsync(ctx).WaitAsync(Watchdog);
            }
            catch (Exception ex)
            {
                ctx.Check("scenario completed", false, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        await ctx.WriteReportAsync();
        log.Log($"Selftest {options.SelfTest}: {ctx.Report.Result} ({ctx.Report.Checks.Count(c => c.Pass)}/{ctx.Report.Checks.Count}) -> {outDir}");
        return ctx.Report.Passed ? 0 : 1;
    }

    public static void Start(App app, SelfTestRunner runner)
    {
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
        {
            int code = 2;
            try
            {
                code = await runner.RunAsync();
            }
            finally
            {
                app.Shutdown(code);
            }
        });
    }
}
