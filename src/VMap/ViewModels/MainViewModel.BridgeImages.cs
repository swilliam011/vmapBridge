using System.Security.Cryptography;
using VMap.Bridge;
using VMap.Domain;
using VMap.Imaging;
using VMap.Models;

namespace VMap.ViewModels;

public sealed partial class MainViewModel
{
    // File metadata participates in the revision so UI image edits invalidate requests.
    // Re-scan rather than relying on ImageStore's cached index for outside file changes.
    private object[] BridgeImageInventory()
    {
        var p = Project;
        if (p is null || !Directory.Exists(p.Images.Folder)) return [];
        return Directory.EnumerateFiles(p.Images.Folder, "*.png").Order(StringComparer.Ordinal)
            .Select(f => { var info = new FileInfo(f); return (object)new { file = info.Name, bytes = info.Length, modified = info.LastWriteTimeUtc.Ticks }; }).ToArray();
    }

    private static object PinImageState(Project project, string id)
    {
        project.Images.Invalidate();
        var files = project.Images.FilesFor(id).Select(f => new
        {
            path = f, bytes = new FileInfo(f).Length,
            sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))
        }).ToArray();
        return new { pinId = id, displayedFile = files.FirstOrDefault()?.path, files };
    }

    private static string? ImageTargetProblem(Project p, LocationData pin)
    {
        string safe = ImageStore.SafeId(pin.ID);
        // Windows filenames are case-insensitive; all item types share the image folder.
        if (safe.Length == 0 || !string.Equals(safe, pin.ID, StringComparison.Ordinal) ||
            p.Pins.Cast<LocationData>().Concat(p.Areas).Concat(p.Paths.SelectMany(x => x.Nodes))
                .Count(x => string.Equals(ImageStore.SafeId(x.ID), safe, StringComparison.OrdinalIgnoreCase)) != 1)
            return "Pin ID does not own an unambiguous image filename.";
        p.Images.Invalidate();
        if (Directory.Exists(p.Images.Folder) && Directory.EnumerateFiles(p.Images.Folder, "*.png")
            .Any(f => string.Equals(ImageStore.IdOf(Path.GetFileName(f)), safe, StringComparison.OrdinalIgnoreCase)))
            return "This pin already has an image. This tool never replaces existing images.";
        return null;
    }

    private async Task<BridgeResult> BridgePinImageAsync(BridgeCall call, Project project)
    {
        var args = call.Arguments;
        string id = args.GetProperty("id").GetString()!;
        var pin = Unique(project.Pins, id);
        if (call.Tool == "vmap_get_pin_image")
            return new(true, "ok", Data: new { state = BridgeState(), image = PinImageState(project, id) });
        if (ImageTargetProblem(project, pin) is { } problem) return Fail("image_target_refused", problem);
        string source = args.GetProperty("source").GetString()!;
        ImageInput input;
        if (args.GetProperty("sourceKind").GetString() == "file")
        {
            if (!Path.IsPathFullyQualified(source) || source.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(source))
                return Fail("invalid_source", "An existing absolute local image file is required.");
            input = new(File: source);
        }
        else
        {
            if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
                return Fail("invalid_source", "A direct HTTP/HTTPS image URL without embedded credentials is required.");
            input = new(Url: source);
        }
        string revision = BridgeRevision();
        var target = new ImageTarget(project, pin);
        var result = await SaveImageInputAsync(target, input, () =>
        {
            if (!ReferenceEquals(project, Project) || !project.Pins.Contains(pin)) return "Target project or pin changed while loading the image.";
            if (LiveBusy || Editor.IsDirty || HasPendingSaves) return "App became busy or has unsaved changes while loading the image.";
            if (revision != BridgeRevision()) return "Project or images changed while loading the image. Read state before a new request.";
            return ImageTargetProblem(project, pin);
        }, replaceExisting: false);
        bool saved = result.SavedFile is not null;
        bool sameProject = ReferenceEquals(project, Project);
        bool selected = sameProject && ReferenceEquals(Selection.Item, pin);
        return new(result.Error is null, result.Error is null ? "ok" : saved ? "image_refresh_failed" : "image_not_saved", result.Error, new
        {
            imageSaved = saved, savedFile = result.SavedFile,
            image = PinImageState(project, id), state = BridgeState(),
            refresh = new
            {
                completed = result.Refreshed && sameProject,
                targetStillSelected = selected,
                thumbnailPresent = sameProject && Pins.FirstOrDefault(r => ReferenceEquals(r.Model, pin))?.Thumbnail is not null,
                selectedPanelHasImage = selected && Images.SingleImages.Count > 0,
                meaning = "Application image cache/panel refresh, not a rendered screenshot or map acknowledgement. Selection is unchanged."
            }
        });
    }
}
