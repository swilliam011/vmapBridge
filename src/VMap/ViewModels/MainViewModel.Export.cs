using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VMap.Export;
using VMap.Persistence;

namespace VMap.ViewModels;

// Export Path to Word (docs §6 C-01..C-30; videoMap cs:2285-2562).
public sealed partial class MainViewModel
{
    /// <summary>While true, every main-window command is off and map gestures are ignored (docs §9 F-48).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotExporting))]
    [NotifyCanExecuteChangedFor(nameof(ExportPathCommand), nameof(SaveCommand), nameof(DeleteCommand), nameof(NewListCommand),
        nameof(LoadListCommand), nameof(ImportCsvCommand), nameof(PasteCoordinatesCommand), nameof(PasteSightCommand),
        nameof(CopyPinCommand), nameof(PasteImageCommand), nameof(SearchImagesCommand), nameof(FetchImageCommand),
        nameof(FetchAllMissingCommand), nameof(ToggleColorModeCommand))]
    public partial bool IsExporting { get; private set; }

    public bool IsNotExporting => !IsExporting;

    /// <summary>The capture machinery; wired by the composition root.</summary>
    public CaptureService? Captures { get; set; }

    public static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "path";
        char[] invalid = Path.GetInvalidFileNameChars();
        string cleaned = new string(name.Where(c => Array.IndexOf(invalid, c) < 0).ToArray()).Trim();
        return cleaned.Length == 0 ? "path" : cleaned;
    }

    /// <summary>
    /// Export Path: needs a selected path node and at least one exportable (non-route) node.
    /// Every map capture is taken before the document is written, so a cancel leaves no
    /// file; a failed write keeps the captures and asks for another file name. The map's
    /// view and the selection are put back afterwards.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private async Task ExportPath()
    {
        var p = Project;
        if (p is null || Selection is not Selection.PathNode pn) { Status.Set("Select a path first."); return; }
        AutoSave();
        var path = pn.Path;
        if (!path.Nodes.Any(n => !n.IsRouteNode)) { Status.Set("The selected path has no pins to export."); return; }
        if (Captures is null) return;

        string? file = _dialogs.SaveDocx(_settings.Current.LastFolder, SanitizeFileName(path.Title) + ".docx");
        if (file is null) return;
        int mode = _dialogs.Choose("Export Path", "Manual", "Auto");
        if (mode < 0) return;
        bool manual = mode == 0;

        IsExporting = true;
        (double Lat, double Lng, double Zoom)? view = null;
        try
        {
            var plan = ExportPlan.Build(p, path);
            view = await Captures.GetViewAsync();
            await Captures.EnterExportModeAsync(allowPanZoom: manual);
            byte[]? cover = await Captures.CoverAsync(p);
            var captures = new List<NodeCapture>();
            for (int i = 0; i < plan.Nodes.Count; i++)
            {
                var node = plan.Nodes[i];
                if (manual && await ManualCaptureAsync(path, node, i + 1, plan.Nodes.Count) is { } snip)
                {
                    captures.Add(new NodeCapture(snip, Manual: true));
                    continue;
                }
                captures.Add(new NodeCapture(await Captures.NodeAutoAsync(path, node), Manual: false));
            }
            await Captures.ExitExportModeAsync();
            await RestoreAfterExportAsync(view.Value);
            view = null;

            byte[] docx = await Task.Run(() => DocxWriter.Build(plan, cover, captures, ExportImaging.PinImageJpeg));
            while (true)
            {
                try
                {
                    AtomicFile.WriteAllBytes(file, docx);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The captures are kept: ask for another name rather than lose them.
                    Status.Set($"Save failed: {Path.GetFileName(file)}: {ex.Message}");
                    file = _dialogs.SaveDocx(Path.GetDirectoryName(file), Path.GetFileName(file));
                    if (file is null) { Status.Set("Export cancelled."); return; }
                }
            }
            Status.Set($"Export written: {file}");
        }
        catch (OperationCanceledException)
        {
            Status.Set("Export cancelled.");
        }
        finally
        {
            if (view is not null)
            {
                await Captures.ExitExportModeAsync();
                await RestoreAfterExportAsync(view.Value);
            }
            IsExporting = false;
        }
    }

    private async Task RestoreAfterExportAsync((double Lat, double Lng, double Zoom) view)
    {
        try { await Captures!.SetViewAsync(view); }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException) { _log.Log($"View not restored: {ex.Message}"); }
        _map.PushSelection(Selection, recenter: false);
        _map.PushSight(Selection.Item);
    }

    /// <summary>Manual snips arrive with M9; until then every node uses the automated capture.</summary>
    private Task<byte[]?> ManualCaptureAsync(Models.PathData path, Models.LocationData node, int index, int count) =>
        Task.FromResult<byte[]?>(null);
}
