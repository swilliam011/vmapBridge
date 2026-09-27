using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VMap.Imaging;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

public sealed class M15BridgeImagesScenario : ISelfTestScenario
{
    public string Name => "m15-bridge-images";
    public async Task RunAsync(SelfTestContext ctx)
    {
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(20))) { ctx.Check("map ready", false); return; }
        using var client = new M14BridgeScenario.Client(Path.GetFullPath("src/VMap.Mcp/bin/Debug/net10.0-windows/VMap.Mcp.exe"), ctx.Options.BridgeEndpoint!);
        await client.Rpc("initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = Name, version = "1" } });
        var vm = ctx.Window.ViewModel;
        vm.LiveReloadEnabled = false;
        string folder = Path.GetFullPath(Path.Combine(ctx.OutDir, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        await Write("vmap_create_project", new() { ["path"] = Path.Combine(folder, "Images.xlsx") });
        for (int i = 1; i <= 5; i++) await Write("vmap_create_pin", new() { ["fields"] = new { title = "Pin " + i, latitude = 51.5, longitude = -0.1 } });
        byte[] pixels = Enumerable.Repeat(new byte[] { 0, 0, 255, 255 }, 8).SelectMany(x => x).ToArray();
        var bmp = BitmapSource.Create(4, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 16);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var buffer = new MemoryStream(); encoder.Save(buffer); byte[] png = buffer.ToArray();
        string source = Path.Combine(folder, "source.png"); File.WriteAllBytes(source, png);
        await Write("vmap_select", new() { ["kind"] = "pin", ["id"] = "2" });
        var originalRevision = (await State()).GetProperty("revision").GetString();
        var args = await Args(new() { ["id"] = "1", ["sourceKind"] = "file", ["source"] = source });
        var attached = await client.Tool("vmap_attach_pin_image", args);
        ctx.Check("local file saved to explicit unselected pin", Ok(attached) && attached.GetProperty("data").GetProperty("imageSaved").GetBoolean() && vm.Project!.Images.FirstImage("1") is not null && vm.Project.Images.FirstImage("2") is null && vm.Selection.Item?.ID == "2");
        var image = ImageCodec.DecodeFile(vm.Project!.Images.FirstImage("1")!);
        ctx.Check("existing square crop pipeline", image.PixelWidth == 2 && image.PixelHeight == 2);
        ctx.Check("thumbnail refreshed without claiming selected panel", attached.GetProperty("data").GetProperty("refresh").GetProperty("thumbnailPresent").GetBoolean() && !attached.GetProperty("data").GetProperty("refresh").GetProperty("targetStillSelected").GetBoolean());
        ctx.Check("image changes project revision", (await State()).GetProperty("revision").GetString() != originalRevision);
        ctx.Check("duplicate attachment replays exact receipt", (await client.Tool("vmap_attach_pin_image", args)).GetRawText() == attached.GetRawText());
        var s = await State();
        var read = await client.Tool("vmap_get_pin_image", new { projectToken = s.GetProperty("projectToken").GetString(), id = "1" });
        string hash = read.GetProperty("data").GetProperty("image").GetProperty("files")[0].GetProperty("sha256").GetString()!;
        ctx.Check("attachment state readable with digest", hash.Length == 64 && read.GetProperty("data").GetProperty("image").GetProperty("files").GetArrayLength() == 1);
        ctx.Check("existing image not replaced", Code(await Write("vmap_attach_pin_image", new() { ["id"] = "1", ["sourceKind"] = "file", ["source"] = source })) == "image_target_refused");
        File.WriteAllText(Path.Combine(folder, "bad.png"), "Not an image");
        var invalid = await Write("vmap_attach_pin_image", new() { ["id"] = "2", ["sourceKind"] = "file", ["source"] = Path.Combine(folder, "bad.png") });
        ctx.Check("invalid image makes no attachment", Code(invalid) == "image_not_saved" && vm.Project.Images.FirstImage("2") is null);
        ctx.Check("unsupported URL scheme refused", Code(await Write("vmap_attach_pin_image", new() { ["id"] = "2", ["sourceKind"] = "url", ["source"] = "file:///C:/image.png" })) == "invalid_source");

        var http = new TcpListener(IPAddress.Loopback, 0); http.Start();
        try
        {
            string url = "http://127.0.0.1:" + ((IPEndPoint)http.LocalEndpoint).Port + "/image.png";
            var response = Serve(() => { vm.Select(new Selection.Pin(vm.Project.Pins[0]), false); return Task.CompletedTask; });
            var download = await Write("vmap_attach_pin_image", new() { ["id"] = "2", ["sourceKind"] = "url", ["source"] = url });
            await response;
            ctx.Check("HTTP image attaches original target despite selection change", Ok(download) && vm.Project.Images.FirstImage("2") is not null && vm.Selection.Item?.ID == "1");
            var race = Serve(() => { vm.Editor.Title = "Unsaved while downloading"; return Task.CompletedTask; });
            var refused = await Write("vmap_attach_pin_image", new() { ["id"] = "3", ["sourceKind"] = "url", ["source"] = url });
            await race;
            ctx.Check("recheck after download refuses newly dirty editor", Code(refused) == "image_not_saved" && vm.Project.Images.FirstImage("3") is null);
            vm.Editor.LoadFrom(vm.Selection.Item);

            async Task Serve(Func<Task> during)
            {
                using var connection = await http.AcceptTcpClientAsync();
                using var stream = connection.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                await during();
                byte[] header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: {png.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header); await stream.WriteAsync(png);
            }
        }
        finally { http.Stop(); }
        await Write("vmap_select", new() { ["kind"] = "pin", ["id"] = "3" });
        var selected = await Write("vmap_attach_pin_image", new() { ["id"] = "3", ["sourceKind"] = "file", ["source"] = source });
        ctx.Check("selected image panel refreshed", Ok(selected) && selected.GetProperty("data").GetProperty("refresh").GetProperty("selectedPanelHasImage").GetBoolean());
        ctx.Check("no project save pending", !vm.HasPendingSaves && !vm.Editor.IsDirty);
        ctx.Fact("disposable project", vm.Project.Files.XlsxPath);

        async Task<JsonElement> State() => (await client.Tool("vmap_state", new { })).GetProperty("data");
        async Task<Dictionary<string, object?>> Args(Dictionary<string, object?> extra)
        {
            var state = await State(); extra["projectToken"] = state.GetProperty("projectToken").GetString();
            extra["expectedRevision"] = state.GetProperty("revision").GetString(); extra["requestId"] = Guid.NewGuid().ToString(); return extra;
        }
        async Task<JsonElement> Write(string name, Dictionary<string, object?> extra) => await client.Tool(name, await Args(extra));
    }
    private static bool Ok(JsonElement e) => e.GetProperty("ok").GetBoolean();
    private static string? Code(JsonElement e) => e.GetProperty("code").GetString();
}
