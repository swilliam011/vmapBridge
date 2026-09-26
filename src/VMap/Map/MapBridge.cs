using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using VMap.Persistence;
using VMap.Services;

namespace VMap.Map;

/// <summary>
/// Typed C#&lt;-&gt;JS messaging for one page (docs §5.1).
/// C#→JS: PostWebMessageAsJson({cmd, id, args}); commands are queued until the page posts
/// READY. A command sent through <see cref="RequestAsync"/> gets exactly one REPLY.
/// JS→C#: {action, data}; every message is handled inside its own try/catch.
/// All calls happen on the UI thread (WebView2 raises its events there).
/// </summary>
public sealed class MapBridge(LogService log)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private CoreWebView2? _core;
    private readonly Queue<string> _queued = new();
    private readonly Dictionary<int, TaskCompletionSource<JsonElement>> _requests = [];
    private int _seq;
    private TaskCompletionSource<SnipResult>? _snip;

    public bool IsReady { get; private set; }

    /// <summary>True from <see cref="ArmSnip"/> until <see cref="DisarmSnip"/>.</summary>
    public bool IsSnipPending => _snip is not null;

    /// <summary>Raised on every READY, including after a page reload.</summary>
    public event Action? Ready;

    /// <summary>Any action other than READY/REPLY/JS_ERROR/JS_LOG/SNIP_RESULT, while no snip is pending.</summary>
    public event Action<string, JsonElement>? MessageReceived;

    /// <summary>Test-only JS_LOG payloads (for example requested URLs).</summary>
    public event Action<JsonElement>? JsLog;

    public void Attach(CoreWebView2 core)
    {
        _core = core;
        core.WebMessageReceived += OnWebMessage;
        core.NavigationStarting += (_, _) =>
        {
            IsReady = false;
            FailAll("page navigated");
        };
        core.ProcessFailed += (_, _) =>
        {
            IsReady = false;
            FailAll("WebView2 process failed");
            CancelSnip("the map process failed");
        };
    }

    /// <summary>
    /// Arms the pending snip (docs §5.5). Until <see cref="DisarmSnip"/>, every action except
    /// SNIP_RESULT, REPLY, JS_ERROR, JS_LOG and READY is dropped. The task has no timeout:
    /// it completes with the SNIP_RESULT, or as cancelled on READY, a failed WebView2
    /// process or <see cref="CancelSnip"/>.
    /// </summary>
    public Task<SnipResult> ArmSnip()
    {
        _snip?.TrySetResult(SnipResult.Cancelled);
        _snip = new TaskCompletionSource<SnipResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        return _snip.Task;
    }

    public void DisarmSnip() => _snip = null;

    /// <summary>Completes a pending snip as cancelled; nothing happens when none is pending.</summary>
    public void CancelSnip(string reason)
    {
        if (_snip is null) return;
        log.Log($"Snip cancelled: {reason}.");
        _snip.TrySetResult(SnipResult.Cancelled);
    }

    public void Send(string cmd, object? args = null) => Post(Serialize(cmd, null, args));

    public async Task<JsonElement> RequestAsync(string cmd, object? args = null, TimeSpan? timeout = null)
    {
        int id = ++_seq;
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests[id] = tcs;
        Post(Serialize(cmd, id, args));
        try
        {
            return await tcs.Task.WaitAsync(timeout ?? DefaultTimeout);
        }
        catch (TimeoutException)
        {
            log.Log($"Map request '{cmd}' timed out.");
            throw;
        }
        finally
        {
            _requests.Remove(id);
        }
    }

    private static string Serialize(string cmd, int? id, object? args) =>
        JsonSerializer.Serialize(new Envelope(cmd, id, args ?? new { }), VMapJson.Options);

    private void Post(string json)
    {
        if (_core is null || !IsReady)
        {
            _queued.Enqueue(json);
            return;
        }
        _core.PostWebMessageAsJson(json);
    }

    private void Flush()
    {
        while (_core is not null && _queued.Count > 0) _core.PostWebMessageAsJson(_queued.Dequeue());
    }

    private void FailAll(string reason)
    {
        foreach (var tcs in _requests.Values) tcs.TrySetException(new InvalidOperationException(reason));
        _requests.Clear();
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string action = "?";
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            JsonElement root = doc.RootElement;
            // Some pages post a JSON string rather than an object; unwrap it once.
            if (root.ValueKind == JsonValueKind.String)
            {
                using var inner = JsonDocument.Parse(root.GetString() ?? "{}");
                Dispatch(inner.RootElement, ref action);
            }
            else
            {
                Dispatch(root, ref action);
            }
        }
        catch (Exception ex)
        {
            log.Log($"Map message '{action}' failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Dispatch(JsonElement root, ref string action)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("action", out var a)) return;
        action = a.GetString() ?? "?";
        JsonElement data = root.TryGetProperty("data", out var d) ? d.Clone() : default;

        switch (action)
        {
            case "READY":
                // A reload loses the banner: the export cannot wait on it (F-49).
                CancelSnip("the map page reloaded");
                IsReady = true;
                Flush();
                Ready?.Invoke();
                break;
            case "SNIP_RESULT":
                _snip?.TrySetResult(SnipResult.Parse(data));
                break;
            case "REPLY":
                CompleteRequest(data);
                break;
            case "JS_ERROR":
                log.Log($"JS error: {Str(data, "message")} ({Str(data, "source")}:{Num(data, "line")})");
                break;
            case "JS_LOG":
                JsLog?.Invoke(data);
                break;
            default:
                if (_snip is not null) break;   // snip gating (cs:139-162)
                MessageReceived?.Invoke(action, data);
                break;
        }
    }

    private void CompleteRequest(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("id", out var idEl)) return;
        if (!_requests.TryGetValue(idEl.GetInt32(), out var tcs)) return;
        bool ok = data.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        if (ok) tcs.TrySetResult(data.TryGetProperty("result", out var r) ? r.Clone() : default);
        else tcs.TrySetException(new InvalidOperationException(Str(data, "error")));
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ToString() : "";

    private static string Num(JsonElement e, string name) => Str(e, name);

    private sealed record Envelope(
        [property: JsonPropertyName("cmd")] string Cmd,
        [property: JsonPropertyName("id")] int? Id,
        [property: JsonPropertyName("args")] object Args);
}
