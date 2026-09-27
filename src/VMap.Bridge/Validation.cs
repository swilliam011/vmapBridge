using System.Text.Json;

namespace VMap.Bridge;

/// <summary>Validate on the application boundary too: pipe clients need not be MCP clients.</summary>
public static class Validation
{
    private static readonly Dictionary<string, JsonElement> Schemas = ToolCatalog.Tools()
        .Select(t => JsonSerializer.SerializeToElement(t, Wire.Json))
        .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("inputSchema"));

    public static void Check(BridgeCall call)
    {
        if (!Schemas.TryGetValue(call.Tool, out var schema)) throw new ArgumentException("Unknown tool.");
        CheckValue(call.Arguments, schema, "arguments");
        if (ToolCatalog.IsWrite(call.Tool) && !Guid.TryParse(call.Arguments.GetProperty("requestId").GetString(), out _))
            throw new ArgumentException("requestId must be a UUID.");
    }

    private static void CheckValue(JsonElement value, JsonElement schema, string path)
    {
        string type = schema.GetProperty("type").GetString()!;
        bool valid = type switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "string" => value.ValueKind == JsonValueKind.String,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && double.IsFinite(n),
            _ => false
        };
        if (!valid) throw new ArgumentException($"{path} must be {type}.");
        if (type == "object")
        {
            var props = schema.GetProperty("properties");
            var seen = new HashSet<string>();
            foreach (var p in value.EnumerateObject())
            {
                if (!seen.Add(p.Name) || !props.TryGetProperty(p.Name, out var child)) throw new ArgumentException($"Unknown or duplicate field {path}.{p.Name}.");
                CheckValue(p.Value, child, path + "." + p.Name);
            }
            if (schema.TryGetProperty("required", out var required))
                foreach (var key in required.EnumerateArray())
                    if (!seen.Contains(key.GetString()!)) throw new ArgumentException($"Missing {path}.{key.GetString()}.");
        }
        if (type == "string")
        {
            string s = value.GetString()!;
            if ((schema.TryGetProperty("minLength", out var min) && s.Length < min.GetInt32()) ||
                (schema.TryGetProperty("maxLength", out var max) && s.Length > max.GetInt32())) throw new ArgumentException($"Invalid length for {path}.");
            if (schema.TryGetProperty("enum", out var choices) && !choices.EnumerateArray().Any(c => c.GetString() == s)) throw new ArgumentException($"Invalid {path}.");
        }
        if (type is "number" or "integer")
        {
            double n = value.GetDouble();
            if ((schema.TryGetProperty("minimum", out var min) && n < min.GetDouble()) ||
                (schema.TryGetProperty("maximum", out var max) && n > max.GetDouble())) throw new ArgumentException($"{path} is out of range.");
        }
    }

    // Canonical JSON allows retries with harmless differences in property order/whitespace.
    public static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        _ => value.GetRawText()
    };
}
