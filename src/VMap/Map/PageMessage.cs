using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace VMap.Map;

/// <summary>
/// Messages from the ported helper pages (Area Search, Prompt Builder). They post either
/// <c>JSON.stringify(obj)</c>, which arrives as a string, or an object, which arrives as JSON.
/// A JSON string literal is unwrapped once (cs:3689-3711).
/// </summary>
public static class PageMessage
{
    public static bool TryRead(CoreWebView2WebMessageReceivedEventArgs e, out string action, out JsonElement root)
    {
        string? asString = null;
        try { asString = e.TryGetWebMessageAsString(); }
        catch (ArgumentException) { /* an object, not a string */ }
        return TryParse(asString, e.WebMessageAsJson, out action, out root);
    }

    /// <summary>False when there is no object with a string "action".</summary>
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
}
