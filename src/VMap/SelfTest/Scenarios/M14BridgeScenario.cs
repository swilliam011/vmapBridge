using System.Diagnostics;
using System.Text.Json;
using VMap.Bridge;
using VMap.Models;
using VMap.Persistence;

namespace VMap.SelfTest.Scenarios;

/// <summary>Real stdio MCP → same-user pipe → UI operations → persistence and WebView acknowledgement.</summary>
public sealed class M14BridgeScenario : ISelfTestScenario
{
    public string Name => "m14-bridge";

    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(20))) { ctx.Check("map ready", false); return; }
        string endpoint = ctx.Options.BridgeEndpoint ?? throw new InvalidOperationException("--bridge is required.");
        string executable = Path.GetFullPath("src/VMap.Mcp/bin/Debug/net10.0-windows/VMap.Mcp.exe");
        using var client = new Client(executable, endpoint);
        var init = await client.Rpc("initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "VMap-integration", version = "1" } });
        ctx.Check("MCP initialize", init.GetProperty("result").GetProperty("protocolVersion").GetString() == "2025-11-25");
        var listed = await client.Rpc("tools/list", new { });
        ctx.Check("eleven bounded tools", listed.GetProperty("result").GetProperty("tools").GetArrayLength() == 11);
        var vm = ctx.Window.ViewModel;
        vm.LiveReloadEnabled = false; // explicitly stage races; automatic reload checked below
        var state = await State();
        ctx.Check("instance state matches running process", state.GetProperty("processId").GetInt32() == Environment.ProcessId);
        string folder = Path.GetFullPath(Path.Combine(ctx.OutDir, "project-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        string xlsx = Path.Combine(folder, "BridgeTest.xlsx");
        var create = await Write("vmap_create_project", new() { ["path"] = xlsx });
        ctx.Check("create project through MCP", Ok(create) && File.Exists(xlsx), create.GetRawText());
        var createArgs = await Args(new() { ["fields"] = new { title = "Bridge pin", latitude = 51.508, longitude = -0.128, description = "Original description", year = "1840s" } });
        var pinResult = await client.Tool("vmap_create_pin", createArgs);
        var app = pinResult.GetProperty("data").GetProperty("application");
        string id = app.GetProperty("item").GetProperty("id").GetString()!;
        ctx.Check("pin saved through app", Ok(pinResult) && app.GetProperty("saved").GetBoolean() && vm.Project!.Pins.Count == 1);
        var map = pinResult.GetProperty("data").GetProperty("map");
        ctx.Check("map acknowledged pin coordinates", map.GetProperty("acknowledged").GetBoolean() &&
            map.GetProperty("observed").GetProperty("pinColors")[0].GetProperty("lat").GetDouble() == 51.508);
        var duplicate = await client.Tool("vmap_create_pin", createArgs);
        ctx.Check("retried create does not duplicate", duplicate.GetRawText() == pinResult.GetRawText() && vm.Project!.Pins.Count == 1);
        var altered = new Dictionary<string, object?>(createArgs) { ["fields"] = new { title = "Wrong retry", latitude = 0, longitude = 0 } };
        ctx.Check("reused request id rejected", Code(await client.Tool("vmap_create_pin", altered)) == "request_id_reused");
        var stale = await Args(new() { ["id"] = id, ["fields"] = new { info = "stale" } });
        var update = await Write("vmap_update_pin", new() { ["id"] = id, ["fields"] = new { title = "Updated by MCP", latitude = 51.509, info = "direct application edit" } });
        ctx.Check("partial update preserves omitted fields", Ok(update) && vm.Project!.Pins[0].Description == "Original description" && vm.Project.Pins[0].Year == "1840s");
        ctx.Check("stale revision refused", Code(await client.Tool("vmap_update_pin", stale)) == "revision_conflict");
        var persisted = new XlsxStore(xlsx).Load([]);
        ctx.Check("persisted workbook matches app", persisted.Single().Title == "Updated by MCP" && persisted[0].Latitude == 51.509);
        var selection = await Write("vmap_select", new() { ["kind"] = "pin", ["id"] = id, ["focus"] = true });
        ctx.Check("select acknowledged by map", Ok(selection) && selection.GetProperty("data").GetProperty("map").GetProperty("observed").GetProperty("selection").GetProperty("pin").GetString() == id);
        vm.Editor.Title = "Unsaved human edit";
        ctx.Check("dirty editor blocks remote overwrite", Code(await Write("vmap_update_pin", new() { ["id"] = id, ["fields"] = new { title = "overwrite" } })) == "unsaved_changes");
        vm.Editor.LoadFrom(vm.Selection.Item);
        var invalid = await Write("vmap_create_pin", new() { ["fields"] = new { title = "Invalid", latitude = 91, longitude = 0 } });
        ctx.Check("invalid coordinates refused", Code(invalid) == "invalid_arguments" && vm.Project!.Pins.Count == 1);
        var area = await Write("vmap_create_area", new() { ["fields"] = new { title = "Bridge TL", latitude = 51.51, longitude = -0.12 }, ["isTL"] = true, ["sizeMeters"] = 300 });
        ctx.Check("TL area saved and map acknowledged", Ok(area) && vm.Project!.Areas.Single().IsTL && File.Exists(vm.Project.Files.AreasFile) && area.GetProperty("data").GetProperty("map").GetProperty("observed").GetProperty("areas").GetInt32() == 1);

        var lockedArgs = await Args(new() { ["id"] = id, ["fields"] = new { info = "pending save" } });
        JsonElement locked;
        using (var fileLock = new FileStream(xlsx, FileMode.Open, FileAccess.Read, FileShare.None))
            locked = await client.Tool("vmap_update_pin", lockedArgs);
        ctx.Check("save failure reports applied but unsaved", Code(locked) == "save_failed" &&
            locked.GetProperty("data").GetProperty("application").GetProperty("applied").GetBoolean() &&
            !locked.GetProperty("data").GetProperty("application").GetProperty("saved").GetBoolean() && vm.HasPendingSaves);
        ctx.Check("pending save blocks new mutations", Code(await Write("vmap_create_pin", new() { ["fields"] = new { title = "Blocked", latitude = 0, longitude = 0 } })) == "unsaved_changes");
        vm.PersistSelected();
        ctx.Check("app save recovers pending edit", !vm.HasPendingSaves && new XlsxStore(xlsx).Load([])[0].Info == "pending save");
        ctx.Check("retry preserves original failure receipt", (await client.Tool("vmap_update_pin", lockedArgs)).GetRawText() == locked.GetRawText());

        // Exercise a disk edit and a real path without importing any user project.
        var paths = new[] { new PathData { ID = "P1", Title = "Fixture path", Nodes = [new() { ID = "PN1", Title = "Stop", Latitude = 51.5, Longitude = -0.1 }, new() { ID = "PN2", IsRouteNode = true, Latitude = 51.51, Longitude = -0.1 }] } };
        File.WriteAllText(vm.Project!.Files.PathsFile, JsonSerializer.Serialize(paths, VMapJson.Options));
        var pins = new XlsxStore(xlsx).Load([]);
        pins.Add(new LocationData { ID = "001", Title = "External edit", Latitude = 51.52, Longitude = -0.11 });
        File.WriteAllBytes(xlsx, XlsxStore.Serialize(pins));
        vm.LiveReloadEnabled = true;
        for (int i = 0; i < 30 && vm.Project.Pins.Count != 2; i++) await Task.Delay(100);
        ctx.Check("one-second live reload still works", vm.Project.Pins.Count == 2 && vm.Project.Paths.Count == 1);
        vm.LiveReloadEnabled = false;
        state = await State();
        var read = await client.Tool("vmap_get", new { projectToken = state.GetProperty("projectToken").GetString(), kind = "pin", id = "001" });
        ctx.Check("two-way reads include external edits and string IDs", Ok(read) && read.GetProperty("data").GetProperty("item").GetProperty("id").GetString() == "001");
        var pathSelect = await Write("vmap_select", new() { ["kind"] = "pathNode", ["pathId"] = "P1", ["id"] = "PN2", ["focus"] = true });
        ctx.Check("route node selection", Ok(pathSelect) && vm.Selection.Item?.IsRouteNode == true);
        ctx.Dialogs.IsShowing = true;
        ctx.Check("modal dialog blocks remote changes", Code(await Write("vmap_update_pin", new() { ["id"] = id, ["fields"] = new { title = "Blocked by dialog" } })) == "busy");
        ctx.Dialogs.IsShowing = false;
        var page = await client.Tool("vmap_list", new { projectToken = state.GetProperty("projectToken").GetString(), kind = "pin", offset = 1, limit = 1 });
        ctx.Check("bounded list pagination", page.GetProperty("data").GetProperty("items").GetArrayLength() == 1 && page.GetProperty("data").GetProperty("total").GetInt32() == 2);
        string oldToken = (await State()).GetProperty("projectToken").GetString()!;
        ctx.Check("existing project create refused", Code(await Write("vmap_create_project", new() { ["path"] = xlsx })) == "already_exists");
        ctx.Check("open existing project", Ok(await Write("vmap_open_project", new() { ["path"] = xlsx })));
        ctx.Check("project reopen changes identity", (await State()).GetProperty("projectToken").GetString() != oldToken);
        ctx.Check("wrong project read refused", Code(await client.Tool("vmap_get", new { projectToken = oldToken, kind = "pin", id })) == "wrong_project");
        using (var reconnect = new Client(executable, endpoint))
        {
            await reconnect.Rpc("initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "reconnected", version = "1" } });
            ctx.Check("retry survives MCP process reconnection", (await reconnect.Tool("vmap_create_pin", createArgs)).GetRawText() == pinResult.GetRawText() && vm.Project!.Pins.Count == 2);
        }
        try
        {
            using var duplicateServer = new Services.LocalBridgeServer(endpoint, vm, ctx.Window.Dispatcher, new Services.LogService());
            ctx.Check("second instance cannot claim same endpoint", false);
        }
        catch (IOException) { ctx.Check("second instance cannot claim same endpoint", true); }
        File.WriteAllText(vm.Project!.Files.AreasFile, "{broken");
        await Write("vmap_open_project", new() { ["path"] = xlsx });
        var poisoned = await Write("vmap_create_area", new() { ["fields"] = new { title = "Blocked", latitude = 0, longitude = 0 } });
        ctx.Check("corrupt area store refuses edits", Code(poisoned) == "store_locked" && File.ReadAllText(vm.Project!.Files.AreasFile) == "{broken");
        await ctx.CaptureMapAsync("bridge-map.png");
        ctx.Fact("disposable project", xlsx);
        ctx.Fact("transport", "MCP stdio process -> current-user named pipe -> UI dispatcher -> ProjectService + MapBridge");

        async Task<JsonElement> State() => (await client.Tool("vmap_state", new { })).GetProperty("data");
        async Task<Dictionary<string, object?>> Args(Dictionary<string, object?> extra)
        {
            var s = await State();
            extra["projectToken"] = s.GetProperty("projectToken").GetString();
            extra["expectedRevision"] = s.GetProperty("revision").GetString();
            extra["requestId"] = Guid.NewGuid().ToString();
            return extra;
        }
        async Task<JsonElement> Write(string tool, Dictionary<string, object?> extra) => await client.Tool(tool, await Args(extra));
    }

    private static bool Ok(JsonElement e) => e.GetProperty("ok").GetBoolean();
    private static string? Code(JsonElement e) => e.GetProperty("code").GetString();

    internal sealed class Client : IDisposable
    {
        private readonly Process _process;
        private int _id;
        public Client(string executable, string endpoint)
        {
            _process = Process.Start(new ProcessStartInfo(executable)
            {
                ArgumentList = { "--endpoint", endpoint }, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            }) ?? throw new InvalidOperationException("MCP process failed to start.");
        }
        public async Task<JsonElement> Rpc(string method, object args)
        {
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_id, method, @params = args }));
            await _process.StandardInput.FlushAsync();
            string line = await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(35)) ?? throw new IOException("MCP exited.");
            return JsonSerializer.Deserialize<JsonElement>(line);
        }
        public async Task<JsonElement> Tool(string name, object arguments) => (await Rpc("tools/call", new { name, arguments })).GetProperty("result").GetProperty("structuredContent");
        public void Dispose()
        {
            _process.StandardInput.Close();
            if (!_process.WaitForExit(2000)) _process.Kill();
            _process.Dispose();
        }
    }
}
