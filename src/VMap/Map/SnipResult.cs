using System.Text.Json;

namespace VMap.Map;

public enum SnipStatus { Ok, Auto, Cancel }

/// <summary>
/// One SNIP_RESULT (docs §5.2, §5.5): the rectangle in CSS pixels plus the viewport size and
/// devicePixelRatio, so it can be mapped onto the device-pixel screenshot.
/// </summary>
public sealed record SnipResult(SnipStatus Status, double X = 0, double Y = 0, double W = 0, double H = 0, double Dpr = 0, double Vw = 0, double Vh = 0)
{
    public static readonly SnipResult Cancelled = new(SnipStatus.Cancel);

    /// <summary>A missing or unknown status counts as cancel; missing numbers read as 0.</summary>
    public static SnipResult Parse(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return Cancelled;
        string? status = data.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        return status switch
        {
            "ok" => new SnipResult(SnipStatus.Ok, Num(data, "x"), Num(data, "y"), Num(data, "w"), Num(data, "h"),
                Num(data, "dpr"), Num(data, "vw"), Num(data, "vh")),
            "auto" => new SnipResult(SnipStatus.Auto),
            _ => Cancelled
        };
    }

    /// <summary>
    /// The crop in bitmap pixels (cs:3201-3213): scaled by bitmap size / viewport size, or by
    /// devicePixelRatio when the viewport is missing, then clamped inside the bitmap.
    /// </summary>
    public (int X, int Y, int W, int H) CropIn(int bitmapW, int bitmapH)
    {
        double fallback = Dpr > 0 ? Dpr : 1.0;
        double sx = Vw > 0 ? bitmapW / Vw : fallback;
        double sy = Vh > 0 ? bitmapH / Vh : fallback;
        int px = (int)Math.Round(X * sx), py = (int)Math.Round(Y * sy);
        int pw = (int)Math.Round(W * sx), ph = (int)Math.Round(H * sy);
        px = Math.Clamp(px, 0, bitmapW - 1);
        py = Math.Clamp(py, 0, bitmapH - 1);
        pw = Math.Clamp(pw, 1, bitmapW - px);
        ph = Math.Clamp(ph, 1, bitmapH - py);
        return (px, py, pw, ph);
    }

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d) ? d : 0;
}
