using System.Security.Cryptography;
using System.Text.Json;
using VMap.Bridge;
using VMap.Domain;
using VMap.Map;
using VMap.Models;
using VMap.Persistence;
using VMap.Services;

namespace VMap.ViewModels;

// Application operations: no dialog/clipboard automation and no alternate persistence layer.
public sealed partial class MainViewModel
{
    private MapBridge _automationMap = null!;
    private readonly string _instanceId = Guid.NewGuid().ToString();
    private string _projectToken = Guid.NewGuid().ToString();
    private Project? _tokenProject;
    private bool _bridgeExecuting;
    // Never evict a used key during this app session: eviction could duplicate a delayed create.
    private readonly Dictionary<string, (string Signature, BridgeResult Result)> _bridgeResults = [];

    private string BridgeToken()
    {
        if (!ReferenceEquals(_tokenProject, Project))
        {
            _tokenProject = Project;
            _projectToken = Guid.NewGuid().ToString();
        }
        return _instanceId + ":" + _projectToken;
    }

    private string BridgeRevision() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        token = BridgeToken(), pins = Project?.Pins, areas = Project?.Areas, paths = Project?.Paths,
        images = BridgeImageInventory()
    }, Wire.Json)));

    private object BridgeSelection() => Selection switch
    {
        Selection.Pin s => new { kind = "pin", id = s.Model.ID, pathId = (string?)null },
        Selection.Area s => new { kind = "area", id = s.Model.ID, pathId = (string?)null },
        Selection.PathNode s => new { kind = "pathNode", id = s.Node.ID, pathId = s.Path.ID },
        _ => new { kind = "none", id = (string?)null, pathId = (string?)null }
    };

    private object BridgeState() => new
    {
        instanceId = _instanceId, processId = Environment.ProcessId, projectToken = BridgeToken(), revision = BridgeRevision(),
        projectPath = Project?.Files.XlsxPath, selection = BridgeSelection(),
        counts = new { pins = Project?.Pins.Count ?? 0, areas = Project?.Areas.Count ?? 0, paths = Project?.Paths.Count ?? 0 },
        busy = LiveBusy || _liveChecking, editorDirty = Editor.IsDirty, pendingSaves = HasPendingSaves,
        areasLocked = Project?.AreasStore.IsPoisoned ?? false, pathsLocked = Project?.PathsStore.IsPoisoned ?? false,
        mapReady = _automationMap.IsReady, status = Status.Text,
        replayCapacityRemaining = 1000 - _bridgeResults.Count
    };

    public async Task<BridgeResult> BridgeExecuteAsync(BridgeCall call)
    {
        System.Windows.Application.Current.Dispatcher.VerifyAccess();
        try { Validation.Check(call); }
        catch (ArgumentException ex) { return new(false, "invalid_arguments", ex.Message); }
        var a = call.Arguments;
        bool write = ToolCatalog.IsWrite(call.Tool);
        string? requestId = write ? a.GetProperty("requestId").GetString() : null;
        string signature = call.Tool + ":" + Validation.Canonical(a);
        if (requestId is not null && _bridgeResults.TryGetValue(requestId, out var prior))
            return prior.Signature == signature ? prior.Result : new(false, "request_id_reused", "This requestId already belongs to different arguments.");
        if (call.Tool == "vmap_state") return FreezeBridge(new(true, "ok", Data: BridgeState()));
        if (a.GetProperty("projectToken").GetString() != BridgeToken()) return Fail("wrong_project", "Read state again: the app instance or project has changed.");
        if (LiveBusy || _liveChecking || _bridgeExecuting) return Fail("busy", "The app is loading, reloading, fetching, exporting or showing a dialog. Try again later.");
        if (write)
        {
            if (_bridgeResults.Count >= 1000) return Fail("replay_capacity", "This app session has reached 1000 operations. Restart the bridge-enabled app before submitting new operations.");
            if (Editor.IsDirty || HasPendingSaves) return Fail("unsaved_changes", "Resolve unsaved editor changes or pending saves in VMap first.");
            if (a.GetProperty("expectedRevision").GetString() != BridgeRevision()) return Fail("revision_conflict", "The project changed. Read it again before issuing a new operation.");
        }

        _bridgeExecuting = true;
        BridgeResult result;
        try
        {
            result = await BridgeOperationAsync(call);
        }
        catch (ArgumentException ex)
        {
            result = Fail("invalid_target", ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Keep the key even for an unexpected failure: a mutation may already have happened.
            result = new(false, "operation_failed", ex.Message, new { outcome = "inspect_state_before_new_request", state = BridgeState() });
        }
        finally { _bridgeExecuting = false; }
        result = FreezeBridge(result);
        if (requestId is not null) _bridgeResults.Add(requestId, (signature, result));
        return result;
    }

    private static BridgeResult FreezeBridge(BridgeResult result) => result with
    {
        Data = result.Data is null ? null : JsonSerializer.SerializeToElement(result.Data, Wire.Json)
    };
    private BridgeResult Fail(string code, string message) => FreezeBridge(new(false, code, message, new { state = BridgeState() }));

    private async Task<BridgeResult> BridgeOperationAsync(BridgeCall call)
    {
        var a = call.Arguments;
        string S(string key) => a.GetProperty(key).GetString()!;
        if (call.Tool is "vmap_create_project" or "vmap_open_project")
        {
            string path = S("path");
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || !string.Equals(Path.GetExtension(path), ".xlsx", StringComparison.OrdinalIgnoreCase))
                return Fail("invalid_path", "An absolute local .xlsx path is required.");
            path = Path.GetFullPath(path);
            if (call.Tool == "vmap_create_project")
            {
                if (!Directory.Exists(Path.GetDirectoryName(path))) return Fail("invalid_path", "Parent folder must already exist.");
                if (File.Exists(path) || Directory.Exists(ProjectLocator.DataFolderFor(path))) return Fail("already_exists", "Workbook or sidecar folder already exists.");
                // Exclusive creation, unlike the interactive Save dialog's overwrite semantics.
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(XlsxStore.Serialize([]));
                new ProjectLocator(path).EnsureCreated();
            }
            bool opened = await OpenProjectAsync(path);
            if (!opened) return Fail("open_failed", Status.Text);
            return await BridgeOutcomeAsync(null, true, null);
        }
        var p = Project;
        if (p is null) return Fail("no_project", "Open or create a project first.");
        if (call.Tool is "vmap_get_pin_image" or "vmap_attach_pin_image")
            return await BridgePinImageAsync(call, p);
        if (call.Tool == "vmap_list")
        {
            IEnumerable<object> items = S("kind") switch
            {
                "pin" => p.Pins, "area" => p.Areas,
                "path" => p.Paths.Select(x => (object)new { x.ID, x.Title, nodeCount = x.Nodes.Count }),
                _ => p.Paths.SelectMany(x => x.Nodes.Select(n => (object)new { pathId = x.ID, item = n }))
            };
            int offset = a.TryGetProperty("offset", out var o) ? o.GetInt32() : 0;
            int limit = a.TryGetProperty("limit", out var l) ? l.GetInt32() : 50;
            var all = items.ToList();
            return new(true, "ok", Data: new { state = BridgeState(), total = all.Count, offset, items = all.Skip(offset).Take(limit).ToArray() });
        }
        if (call.Tool is "vmap_get" or "vmap_select")
        {
            string kind = S("kind"), id = S("id");
            Selection selection;
            object item;
            switch (kind)
            {
                case "pin": var pin = Unique(p.Pins, id); item = pin; selection = new Selection.Pin(pin); break;
                case "area": var area = Unique(p.Areas, id); item = area; selection = new Selection.Area(area); break;
                default:
                    string pathId = kind == "path" ? id : a.TryGetProperty("pathId", out var x) ? x.GetString()! : throw new ArgumentException("pathId is required for pathNode.");
                    var paths = p.Paths.Where(x => x.ID == pathId).ToList();
                    if (paths.Count != 1) return Fail("not_unique_or_missing", "Path ID must identify exactly one path.");
                    var path = paths[0];
                    if (kind == "path" && call.Tool == "vmap_get") return new(true, "ok", Data: new { state = BridgeState(), item = path });
                    var node = kind == "path" ? path.Nodes.FirstOrDefault() ?? throw new ArgumentException("Path is empty.") : Unique(path.Nodes, id);
                    item = node; selection = new Selection.PathNode(path, node); break;
            }
            if (call.Tool == "vmap_get") return new(true, "ok", Data: new { state = BridgeState(), item });
            bool focus = a.TryGetProperty("focus", out var f) && f.GetBoolean();
            Select(selection, recenter: focus);
            // Selecting the same item is normally a no-op; explicit focus must still recenter it.
            if (focus) _map.PushSelection(selection, recenter: true);
            return await BridgeOutcomeAsync(item, null, null);
        }

        LocationData target;
        Store store;
        if (call.Tool == "vmap_update_pin")
        {
            target = Unique(p.Pins, S("id"));
            var copy = new LocationData();
            copy.CopyFieldsFrom(target);
            PatchFields(copy, a.GetProperty("fields"));
            target.CopyFieldsFrom(copy);
            store = Store.Pins;
        }
        else if (call.Tool == "vmap_create_pin")
        {
            target = new LocationData { ID = IdAllocator.NextPinId(p.Pins, p.Images.IdsWithImages()), Score = "0", Year = DateTime.Now.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            PatchFields(target, a.GetProperty("fields"));
            p.Pins.Add(target);
            Pins.Add(new PinItemViewModel(target));
            store = Store.Pins;
        }
        else if (call.Tool == "vmap_create_area")
        {
            if (p.AreasStore.IsPoisoned) return Fail("store_locked", "areas.json is unreadable; area edits are disabled.");
            var area = new AreaData { ID = IdAllocator.NextAreaId(p.Areas, p.Images.IdsWithImages()), Score = "1", Year = DateTime.Now.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
                SizeMeters = a.TryGetProperty("sizeMeters", out var size) ? size.GetDouble() : 200,
                IsTL = a.TryGetProperty("isTL", out var tl) && tl.GetBoolean() };
            PatchFields(area, a.GetProperty("fields"));
            p.Areas.Add(area);
            target = area;
            store = Store.Areas;
        }
        else return Fail("unknown_tool", "Unsupported operation.");
        var failure = _projects.Save(store);
        if (ReferenceEquals(Selection.Item, target)) Editor.LoadFrom(target);
        RedrawAfterSave(store);
        Status.Set(failure?.Reason ?? $"Saved {target.ID} through local bridge.");
        return await BridgeOutcomeAsync(target, failure is null, failure?.Reason);
    }

    private static T Unique<T>(IEnumerable<T> items, string id) where T : LocationData
    {
        var matches = items.Where(x => x.ID == id).Take(2).ToList();
        return matches.Count == 1 ? matches[0] : throw new ArgumentException("Item ID must identify exactly one item.");
    }

    private static void PatchFields(LocationData target, JsonElement fields)
    {
        foreach (var f in fields.EnumerateObject())
        {
            switch (f.Name)
            {
                case "title": target.Title = f.Value.GetString(); break;
                case "year": target.Year = f.Value.GetString(); break;
                case "latitude": target.Latitude = f.Value.GetDouble(); break;
                case "longitude": target.Longitude = f.Value.GetDouble(); break;
                case "description": target.Description = f.Value.GetString(); break;
                case "info": target.Info = f.Value.GetString(); break;
                case "search": target.Search = f.Value.GetString(); break;
                case "score": target.Score = f.Value.GetString(); break;
                case "sight": target.Sight = f.Value.GetString(); break;
                case "sightLat": target.SightLat = f.Value.GetDouble(); break;
                case "sightLon": target.SightLon = f.Value.GetDouble(); break;
            }
        }
    }

    private async Task<BridgeResult> BridgeOutcomeAsync(object? item, bool? saved, string? failure)
    {
        // Freeze the application result BEFORE yielding: the user can edit while the page responds.
        var application = JsonSerializer.SerializeToElement(new { applied = true, saved, item, state = BridgeState() }, Wire.Json);
        string token = BridgeToken(), revision = BridgeRevision();
        object map;
        if (!_automationMap.IsReady) map = new { acknowledged = false, reason = "map_not_ready" };
        else
        {
            try
            {
                var observed = await _automationMap.RequestAsync("mapState", timeout: TimeSpan.FromSeconds(3));
                bool stillCurrent = token == BridgeToken() && revision == BridgeRevision();
                map = new { acknowledged = stillCurrent, observed, meaning = stillCurrent
                    ? "Map page processed preceding commands; not a screenshot or tile completion guarantee."
                    : "Application project or revision changed while awaiting map acknowledgement; inspect current state." };
            }
            catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
            { map = new { acknowledged = false, reason = ex.Message }; }
        }
        return new(failure is null, failure is null ? "ok" : "save_failed", failure, new { application, map });
    }
}

