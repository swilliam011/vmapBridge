using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using VMap.Services;

namespace VMap.Search;

/// <summary>
/// The host half of Area Search (docs §5.6; videoMap cs:3689-3943). The page posts
/// JSON strings (or objects):
///  - COPY {text}: text to the clipboard;
///  - READ_CLIPBOARD: the clipboard back through window.__deliverClipboard(text);
///  - MACRO_PASTE_RUN / MACRO_DATA_COPY {coords}: synthesised input into the cross-origin
///    overpass-turbo frame through the DevTools protocol, which the same-origin policy
///    cannot block (the page cannot reach into the frame itself).
/// Outcomes go to the page's debug console through window.hostLog. Clipboard access goes
/// through <see cref="IClipboardService"/>. With <c>dryRunMacros</c> (selftests) the
/// macros are recorded and no input is sent, so no test types into overpass-turbo or
/// pastes the user's real clipboard into it.
/// </summary>
public sealed class SearchHost
{
    private readonly CoreWebView2 _core;
    private readonly IClipboardService _clipboard;
    private readonly LogService _log;
    private readonly bool _dryRunMacros;

    public SearchHost(CoreWebView2 core, IClipboardService clipboard, LogService log, bool dryRunMacros)
    {
        _core = core;
        _clipboard = clipboard;
        _log = log;
        _dryRunMacros = dryRunMacros;
        core.WebMessageReceived += OnWebMessage;
    }

    /// <summary>Macros received while dry-running (selftests): the action and its coordinates.</summary>
    public List<(string Action, Dictionary<string, double> Coords)> RecordedMacros { get; } = [];

    /// <summary>
    /// Reads one page message. The page posts <c>JSON.stringify(obj)</c>, which arrives as a
    /// string; a posted object arrives as JSON. A JSON string literal is unwrapped once
    /// (cs:3689-3711). False when there is no object with a string "action".
    /// </summary>
    public static bool TryParse(string? asString, string? asJson, out string action, out JsonElement root)
    {
        action = "";
        root = default;
        string? json = !string.IsNullOrEmpty(asString) ? asString : asJson;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            if (json.TrimStart().StartsWith('"') && JsonSerializer.Deserialize<string>(json) is { Length: > 0 } inner)
                json = inner;
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("action", out var a) || a.ValueKind != JsonValueKind.String)
                return false;
            action = a.GetString()!;
            root = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? asString = null;
        try { asString = e.TryGetWebMessageAsString(); }
        catch (ArgumentException) { /* an object, not a string */ }
        if (!TryParse(asString, e.WebMessageAsJson, out string action, out JsonElement root)) return;
        try
        {
            switch (action)
            {
                case "COPY" when root.TryGetProperty("text", out var t):
                    Copy(t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : t.ToString());
                    break;
                case "READ_CLIPBOARD":
                    DeliverClipboard();
                    break;
                case "MACRO_PASTE_RUN":
                    PasteAndRun(Coords(root, "editX", "editY", "runX", "runY"));
                    break;
                case "MACRO_DATA_COPY":
                    DataCopy(Coords(root, "dataTabX", "dataTabY", "dataPaneX", "dataPaneY"));
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException or JsonException or KeyNotFoundException)
        {
            HostLog("Host failed to handle message: " + ex.Message);
        }
    }

    private void Copy(string text)
    {
        try
        {
            _clipboard.SetText(text);
            HostLog($"Clipboard set OK ({text.Length} chars).");
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            HostLog($"Clipboard write FAILED: {ex.Message}");
        }
    }

    private void DeliverClipboard()
    {
        string text = "";
        try
        {
            text = _clipboard.GetText() ?? "";
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            HostLog("Clipboard read FAILED: " + ex.Message);
        }
        _ = EvalAsync("window.__deliverClipboard && window.__deliverClipboard(" + JsonSerializer.Serialize(text) + ");");
    }

    // ── Macros (videoMap cs:3851-3943, same steps and gaps) ────────────────────

    private void PasteAndRun(Dictionary<string, double> c)
    {
        HostLog(Inv($"MACRO_PASTE_RUN recv: edit=({c["editX"]},{c["editY"]}) run=({c["runX"]},{c["runY"]})"));
        if (Record("MACRO_PASTE_RUN", c)) return;
        _ = RunPasteAndRunAsync(c["editX"], c["editY"], c["runX"], c["runY"]);
    }

    private void DataCopy(Dictionary<string, double> c)
    {
        HostLog(Inv($"MACRO_DATA_COPY recv: tab=({c["dataTabX"]},{c["dataTabY"]}) pane=({c["dataPaneX"]},{c["dataPaneY"]})"));
        if (Record("MACRO_DATA_COPY", c))
        {
            // Nothing was copied: the page converts whatever the (test) clipboard holds.
            _ = EvalAsync("window.__onDataCopied && window.__onDataCopied();");
            return;
        }
        _ = RunDataCopyAsync(c["dataTabX"], c["dataTabY"], c["dataPaneX"], c["dataPaneY"]);
    }

    private bool Record(string action, Dictionary<string, double> coords)
    {
        if (!_dryRunMacros) return false;
        RecordedMacros.Add((action, coords));
        HostLog($"{action} recorded; no input sent (selftest).");
        return true;
    }

    /// <summary>Click the editor, select all, paste the query already on the clipboard, click Run.</summary>
    private async Task RunPasteAndRunAsync(double editX, double editY, double runX, double runY)
    {
        try
        {
            if (double.IsNaN(editX) || double.IsNaN(runX)) { HostLog("Paste-and-Run macro: missing coordinates."); return; }
            await ClickAsync(editX, editY);
            await Task.Delay(120);
            await CtrlKeyAsync("a", 65);
            await Task.Delay(60);
            await CtrlKeyAsync("v", 86);
            await Task.Delay(180);
            await ClickAsync(runX, runY);
            HostLog("Paste-and-Run macro dispatched.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException or ArgumentException)
        {
            HostLog("Paste-and-Run macro FAILED: " + ex.Message);
            _log.Log("Area Search: Paste-and-Run macro failed: " + ex.Message);
        }
    }

    /// <summary>Click the Data tab, focus the data pane, select all, copy; then the page converts.</summary>
    private async Task RunDataCopyAsync(double tabX, double tabY, double paneX, double paneY)
    {
        try
        {
            if (double.IsNaN(tabX) || double.IsNaN(paneX)) { HostLog("Data-copy macro: missing coordinates."); return; }
            await ClickAsync(tabX, tabY);
            await Task.Delay(250);
            await ClickAsync(paneX, paneY);
            await Task.Delay(120);
            await CtrlKeyAsync("a", 65);
            await Task.Delay(60);
            await CtrlKeyAsync("c", 67);
            await Task.Delay(150);
            HostLog("Data-copy macro dispatched.");
            await EvalAsync("window.__onDataCopied && window.__onDataCopied();");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException or ArgumentException)
        {
            HostLog("Data-copy macro FAILED: " + ex.Message);
            _log.Log("Area Search: Data-copy macro failed: " + ex.Message);
        }
    }

    /// <summary>A left press and release at (x, y) in top-document CSS px.</summary>
    private async Task ClickAsync(double x, double y)
    {
        foreach (string type in new[] { "mousePressed", "mouseReleased" })
            await _core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                JsonSerializer.Serialize(new { type, x, y, button = "left", buttons = 1, clickCount = 1 }));
    }

    /// <summary>Ctrl + a letter key (CDP modifiers bit 2 = Ctrl).</summary>
    private async Task CtrlKeyAsync(string key, int virtualKeyCode)
    {
        foreach (string type in new[] { "rawKeyDown", "keyUp" })
            await _core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                JsonSerializer.Serialize(new
                {
                    type,
                    modifiers = 2,
                    key,
                    code = "Key" + key.ToUpperInvariant(),
                    windowsVirtualKeyCode = virtualKeyCode,
                    nativeVirtualKeyCode = virtualKeyCode
                }));
    }

    // ── Page helpers ────────────────────────────────────────────────────────────

    /// <summary>A line in the page's debug console (window.hostLog).</summary>
    public void HostLog(string message) =>
        _ = EvalAsync("window.hostLog && window.hostLog(" + JsonSerializer.Serialize(message) + ");");

    private async Task EvalAsync(string script)
    {
        try
        {
            await _core.ExecuteScriptAsync(script);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException or ObjectDisposedException)
        {
            _log.Log("Area Search: page script failed: " + ex.Message);
        }
    }

    /// <summary>The named numbers; NaN for a missing or non-numeric one.</summary>
    private static Dictionary<string, double> Coords(JsonElement root, params string[] names) =>
        names.ToDictionary(n => n, n => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? d : double.NaN);

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);
}
