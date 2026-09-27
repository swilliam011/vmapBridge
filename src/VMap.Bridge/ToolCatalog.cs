namespace VMap.Bridge;

public static class ToolCatalog
{
    public static readonly string[] ReadTools = ["vmap_state", "vmap_list", "vmap_get", "vmap_get_pin_image"];
    public static readonly string[] WriteTools = ["vmap_create_project", "vmap_open_project", "vmap_create_pin", "vmap_update_pin", "vmap_create_area", "vmap_select", "vmap_attach_pin_image"];
    public static bool IsWrite(string name) => WriteTools.Contains(name);
    public static bool IsKnown(string name) => IsWrite(name) || ReadTools.Contains(name);

    private static object Text(string description) => new { type = "string", description, minLength = 1, maxLength = 32768 };
    private static object Number(double min, double max) => new { type = "number", minimum = min, maximum = max };
    public static readonly Dictionary<string, object> Fields = new()
    {
        ["title"] = new { type = "string", maxLength = 32768 }, ["year"] = new { type = "string", maxLength = 32768 },
        ["latitude"] = Number(-90, 90), ["longitude"] = Number(-180, 180),
        ["description"] = new { type = "string", maxLength = 32768 }, ["info"] = new { type = "string", maxLength = 32768 },
        ["search"] = new { type = "string", maxLength = 32768 }, ["score"] = new { type = "string", maxLength = 32768 },
        ["sight"] = new { type = "string", maxLength = 32768 }, ["sightLat"] = Number(-90, 90), ["sightLon"] = Number(-180, 180)
    };

    public static object[] Tools() => ReadTools.Concat(WriteTools).Select(name =>
    {
        var props = new Dictionary<string, object>();
        var required = new List<string>();
        void Add(string key, object schema, bool need = true) { props[key] = schema; if (need) required.Add(key); }
        if (name != "vmap_state") Add("projectToken", Text("Opaque project session token from vmap_state. Changes whenever a project is opened."));
        if (IsWrite(name))
        {
            Add("expectedRevision", Text("Revision from a fresh read; stale edits are refused."));
            Add("requestId", Text("Unique UUID for this operation. Retry an uncertain outcome with the SAME ID and identical arguments; never generate a new ID for a retry."));
        }
        if (name is "vmap_list" or "vmap_get" or "vmap_select")
            Add("kind", new { type = "string", @enum = new[] { "pin", "area", "pathNode", "path" } });
        if (name is "vmap_get" or "vmap_select" or "vmap_update_pin" or "vmap_get_pin_image" or "vmap_attach_pin_image") Add("id", Text("Exact string ID; numeric-looking IDs remain strings."));
        if (name == "vmap_attach_pin_image")
        {
            Add("sourceKind", new { type = "string", @enum = new[] { "file", "url" } });
            Add("source", Text("Absolute local image file or direct HTTP/HTTPS image URL, matching sourceKind. Not a webpage/search URL. Cropped to a centered square. Existing images are never replaced by this tool."));
        }
        if (name is "vmap_get" or "vmap_select") Add("pathId", Text("Required for pathNode, to identify its containing path."), false);
        if (name == "vmap_list")
        {
            Add("offset", new { type = "integer", minimum = 0 }, false);
            Add("limit", new { type = "integer", minimum = 1, maximum = 100 }, false);
        }
        if (name is "vmap_create_project" or "vmap_open_project") Add("path", Text("Absolute local .xlsx path. Create refuses existing files and sidecar folders; parent folder must exist."));
        if (name is "vmap_create_pin" or "vmap_update_pin" or "vmap_create_area")
            Add("fields", new { type = "object", properties = Fields, additionalProperties = false,
                required = name == "vmap_update_pin" ? Array.Empty<string>() : new[] { "title", "latitude", "longitude" } });
        if (name == "vmap_create_area")
        {
            Add("isTL", new { type = "boolean" }, false);
            Add("sizeMeters", Number(1, 100000), false);
        }
        if (name == "vmap_select") Add("focus", new { type = "boolean" }, false);
        string description = name switch
        {
            "vmap_state" => "Read the connected running VMap instance, active project identity/revision, busy/unsaved flags, selection and map readiness. No file editing.",
            "vmap_list" => "Page through current app pins, areas, paths or path nodes. Paths are summaries; use get for nodes. Includes revision for subsequent operations.",
            "vmap_get" => "Read one unambiguous item from the running app. Includes revision. Duplicate IDs are refused.",
            "vmap_get_pin_image" => "Read image attachment state for an explicit pin: active files, displayed file, bytes and SHA-256. No image means files is empty. Includes fresh project revision.",
            "vmap_attach_pin_image" => "Attach an image file or direct HTTP/HTTPS image URL to an explicit pin through VMap's image pipeline. Refuses any existing image, ambiguous image IDs, stale project/revision or dirty editor. Does not change selection. Returns imageSaved and refresh separately; image persistence does not edit XLSX. Retry uncertain outcomes with identical requestId and arguments.",
            "vmap_create_project" => "Create a new empty map through VMap and open it. Never overwrites a project. Refuses busy or unsaved state.",
            "vmap_open_project" => "Open an existing map through VMap. Refuses busy or unsaved state and stale project identity.",
            "vmap_create_pin" => "Create a pin with an app-allocated ID, save through VMap and refresh the map. Returns saved separately from map acknowledgement.",
            "vmap_update_pin" => "Patch supplied fields of one pin, preserving omitted fields. Requires current revision and clean editor. Save failure can leave an applied pending edit: inspect result before retry.",
            "vmap_create_area" => "Create a normal or TL square area. Latitude/longitude is the bottom-right anchor; default size 200m. TL images are derived from enclosed pins.",
            _ => "Select an explicit pin, area or path node and optionally focus it. For path, selects its first node. Refuses unsaved editor state. Map acknowledgement is not a screenshot or tile-completion guarantee."
        };
        return (object)new { name, description, inputSchema = new { type = "object", properties = props, required, additionalProperties = false },
            annotations = new { readOnlyHint = !IsWrite(name), destructiveHint = name == "vmap_update_pin", idempotentHint = false, openWorldHint = name == "vmap_attach_pin_image" } };
    }).ToArray();
}
