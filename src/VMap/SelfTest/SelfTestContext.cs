using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using VMap.Imaging;
using VMap.Map;
using VMap.Views;

namespace VMap.SelfTest;

public sealed record SelfTestCheck(string Name, bool Pass, string Detail);

public sealed class SelfTestReport
{
    public string Scenario { get; init; } = "";
    public DateTime Started { get; init; } = DateTime.Now;
    public List<SelfTestCheck> Checks { get; } = [];
    public SortedDictionary<string, int> HostFilterHosts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SortedDictionary<string, int> PageReportedHosts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object?> Facts { get; } = [];

    [JsonIgnore] public bool Passed => Checks.Count > 0 && Checks.All(c => c.Pass);
    public string Result => Passed ? "PASS" : "FAIL";
}

/// <summary>What a scenario can reach: the real window, its map bridge, and the report.</summary>
public sealed class SelfTestContext
{
    private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true };

    public required MainWindow Window { get; init; }
    public required MapBridge Bridge { get; init; }
    public required WebViewFactory Factory { get; init; }
    public required AppOptions Options { get; init; }
    public required string OutDir { get; init; }
    public required SelfTestReport Report { get; init; }
    public required TestDialogService Dialogs { get; init; }
    public required TestClipboardService Clipboard { get; init; }

    public void Check(string name, bool pass, string detail = "") => Report.Checks.Add(new SelfTestCheck(name, pass, detail));

    public void Fact(string name, object? value) => Report.Facts[name] = value;

    public async Task<bool> WaitMapReadyAsync(TimeSpan timeout)
    {
        await Window.MapCore;
        if (Bridge.IsReady) return true;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReady() => tcs.TrySetResult();
        Bridge.Ready += OnReady;
        try
        {
            await tcs.Task.WaitAsync(timeout);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            Bridge.Ready -= OnReady;
        }
    }

    /// <summary>Runs a script in the map page (tests only) and returns its JSON result.</summary>
    public async Task<JsonElement> EvalAsync(string script)
    {
        var core = await Window.MapCore;
        string json = await core.ExecuteScriptAsync(script);
        using var doc = JsonDocument.Parse(string.IsNullOrEmpty(json) ? "null" : json);
        return doc.RootElement.Clone();
    }

    /// <summary>Screenshot of the map WebView (device pixels), saved as <paramref name="fileName"/>.</summary>
    public async Task<(byte[] Png, PixelStats Stats)> CaptureMapAsync(string fileName)
    {
        var core = await Window.MapCore;
        using var ms = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
        byte[] png = ms.ToArray();
        await File.WriteAllBytesAsync(Path.Combine(OutDir, fileName), png);
        return (png, ImageCheck.Analyse(png));
    }

    public async Task WriteReportAsync()
    {
        Directory.CreateDirectory(OutDir);
        foreach (var kv in Factory.RequestedHosts) Report.HostFilterHosts[kv.Key] = kv.Value;
        await File.WriteAllTextAsync(Path.Combine(OutDir, "report.json"), JsonSerializer.Serialize(Report, ReportJson));
    }
}
