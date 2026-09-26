using System.Text.Json;
using VMap.Domain;
using VMap.Imaging;
using VMap.Map;
using VMap.Models;
using VMap.Services;

namespace VMap.Export;

/// <summary>The window side of map captures.</summary>
public interface IMapCapture
{
    /// <summary>Restores and activates the window so the map is composited (docs §9 F-51).</summary>
    void BringToFront();

    /// <summary>A PNG screenshot of the whole map WebView, in device pixels.</summary>
    Task<byte[]> CaptureMapPngAsync();
}

/// <summary>
/// Map captures for Export Path (docs §5.5, §7; videoMap cs:2851-3097):
///  - export mode hides the sight circle, closes any menu and blocks map input;
///  - every capture waits for the basemap to be really idle (tiles loaded, fades done)
///    instead of videoMap's fixed 1.4 s;
///  - screenshots are cropped as PNG and encoded to JPEG 80 once.
/// </summary>
public sealed class CaptureService(MapBridge bridge, LogService log)
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(12);

    public IMapCapture? Window { get; set; }

    public async Task EnterExportModeAsync(bool allowPanZoom)
    {
        Window?.BringToFront();
        await bridge.RequestAsync("setExportMode", new { on = true, allowPanZoom });
    }

    public async Task ExitExportModeAsync()
    {
        try { await bridge.RequestAsync("setExportMode", new { on = false, allowPanZoom = true }); }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException) { log.Log($"Export mode not cleared: {ex.Message}"); }
    }

    public async Task<(double Lat, double Lng, double Zoom)> GetViewAsync()
    {
        var v = await bridge.RequestAsync("getView");
        return (v.GetProperty("lat").GetDouble(), v.GetProperty("lng").GetDouble(), v.GetProperty("zoom").GetDouble());
    }

    public Task SetViewAsync((double Lat, double Lng, double Zoom) view) =>
        bridge.RequestAsync("setView", new { lat = view.Lat, lng = view.Lng, zoom = view.Zoom });

    /// <summary>
    /// Page 1: the whole project — every pin, path node and area corner — fitted with 60 px
    /// padding; a degenerate box is widened by 0.0015°. An empty project captures the
    /// current screen (cs:3027-3055).
    /// </summary>
    public async Task<byte[]?> CoverAsync(Project p)
    {
        var pts = p.Pins.Select(x => new LatLng(x.Latitude, x.Longitude))
            .Concat(p.Paths.SelectMany(x => x.Nodes).Select(n => new LatLng(n.Latitude, n.Longitude)))
            .Concat(p.Areas.SelectMany(a => { var (tl, tr, br, bl) = AreaGeometry.Corners(a); return new[] { tl, tr, br, bl }; }))
            .ToList();
        if (pts.Count > 0)
        {
            double s = pts.Min(x => x.Lat), n = pts.Max(x => x.Lat), w = pts.Min(x => x.Lng), e = pts.Max(x => x.Lng);
            if (Math.Abs(n - s) < 1e-6) { n += 0.0015; s -= 0.0015; }
            if (Math.Abs(e - w) < 1e-6) { e += 0.0015; w -= 0.0015; }
            await bridge.RequestAsync("fitBounds", new { s, w, n, e, pad = 60 });
            await IdleAsync();
        }
        return await CaptureJpegAsync(scale: null);
    }

    /// <summary>
    /// A node's automated capture: centred on the node at the provider's capture zoom (22),
    /// the node ringed, then a centred square half the shorter side — "hugging the pin"
    /// (cs:3086-3097).
    /// </summary>
    public async Task<byte[]?> NodeAutoAsync(PathData path, LocationData node)
    {
        await bridge.RequestAsync("fitPoint", new { lat = node.Latitude, lng = node.Longitude, zoom = (int?)null });
        await bridge.RequestAsync("setSelection", new { kind = "path", id = (string?)null, pathId = path.ID, nodeId = node.ID, recenter = false });
        await IdleAsync();
        return await CaptureJpegAsync(scale: 0.5);
    }

    /// <summary>
    /// A node's manual snip (docs §5.5; cs:3119-3182): the map is put on the node at the
    /// capture zoom with the node ringed, and the banner waits for the user. Returns the
    /// snipped region as JPEG 80, or null for "Auto" (or a failed crop), after which the
    /// caller uses the automated capture. "Cancel Export", a page reload, a failed map
    /// process or the window closing throw <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task<byte[]?> NodeManualAsync(PathData path, LocationData node, int index, int count)
    {
        await bridge.RequestAsync("fitPoint", new { lat = node.Latitude, lng = node.Longitude, zoom = (int?)null });
        await IdleAsync();
        await bridge.RequestAsync("setSelection", new { kind = "path", id = (string?)null, pathId = path.ID, nodeId = node.ID, recenter = false });

        string title = string.IsNullOrWhiteSpace(node.Title) ? "(untitled)" : node.Title;
        var pending = bridge.ArmSnip();
        try
        {
            await bridge.RequestAsync("beginSnip", new { label = $"Node {index} of {count} — {title}" });
            var result = await pending;
            switch (result.Status)
            {
                case SnipStatus.Cancel:
                    throw new OperationCanceledException("Export cancelled from the snip.");
                case SnipStatus.Auto:
                    log.Log($"Node {index}/{count}: automated capture.");
                    return null;
            }
            // The page hid its UI and waited two frames before posting: capture now, before
            // anything can move the view away from what was under the box.
            byte[]? jpeg = await SnipJpegAsync(result);
            if (jpeg is null) log.Log($"Node {index}/{count}: snip capture failed; automated capture used.");
            return jpeg;
        }
        finally
        {
            bridge.DisarmSnip();
            bridge.Send("cancelSnip");
        }
    }

    private async Task<byte[]?> SnipJpegAsync(SnipResult snip)
    {
        if (Window is null) return null;
        try
        {
            var frame = ImageCodec.Decode(await Window.CaptureMapPngAsync());
            var (x, y, w, h) = snip.CropIn(frame.PixelWidth, frame.PixelHeight);
            var cropped = new System.Windows.Media.Imaging.CroppedBitmap(frame, new System.Windows.Int32Rect(x, y, w, h));
            cropped.Freeze();
            return ExportImaging.ToJpeg(cropped);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            log.Log($"Snip capture failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Waits for the basemap to settle; falls back to videoMap's 1.4 s if the idle check itself fails.</summary>
    public async Task IdleAsync()
    {
        try
        {
            var r = await bridge.RequestAsync("whenIdle", new { timeoutMs = 8000 }, IdleTimeout);
            if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("timedOut", out var t) && t.GetBoolean())
                log.Log("Map did not settle within 8 s; capturing anyway.");
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
        {
            log.Log($"Idle check failed ({ex.Message}); waiting 1.4 s.");
            await Task.Delay(1400);
        }
    }

    /// <summary>Screenshot → optional centred square at <paramref name="scale"/> → JPEG 80.</summary>
    public async Task<byte[]?> CaptureJpegAsync(double? scale)
    {
        if (Window is null) return null;
        try
        {
            byte[] png = await Window.CaptureMapPngAsync();
            var frame = ImageCodec.Decode(png);
            return ExportImaging.ToJpeg(scale is { } s ? ExportImaging.CentreSquare(frame, s) : frame);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            log.Log($"Map capture failed: {ex.Message}");
            return null;
        }
    }
}
