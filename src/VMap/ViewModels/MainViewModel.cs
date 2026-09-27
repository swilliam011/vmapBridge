using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VMap.Domain;
using VMap.Imaging;
using VMap.Map;
using VMap.Models;
using VMap.Persistence;
using VMap.Services;

namespace VMap.ViewModels;

/// <summary>
/// The main window's state: the open project, the selection, both lists, the editor
/// and the image panel. The selection is owned here; the map is told what to show.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static readonly Brush ScoreModeBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xd3, 0x54, 0x00)));
    private static readonly Brush YearModeBrush = Brushes.Black;

    private readonly ProjectService _projects;
    private readonly MapSync _map;
    private readonly IDialogService _dialogs;
    private readonly SettingsStore _settings;
    private readonly ThumbnailCache _thumbs;
    private readonly LogService _log;
    private readonly IClipboardService _clipboard;
    private readonly LiveReloadService _live;
    private bool _syncingLists;

    public MainViewModel(StatusService status, LogService log, ProjectService projects, MapBridge bridge, MapSync map,
                         IDialogService dialogs, SettingsStore settings, ThumbnailCache thumbs, IClipboardService clipboard,
                         LiveReloadService live)
    {
        Status = status;
        _log = log;
        _projects = projects;
        _map = map;
        _dialogs = dialogs;
        _settings = settings;
        _thumbs = thumbs;
        _clipboard = clipboard;
        _live = live;
        _automationMap = bridge;
        Images = new ImagePanelViewModel(thumbs);
        map.StateRequested += PushAll;
        bridge.MessageReceived += OnMapMessage;
        StartLiveReload();
    }

    public StatusService Status { get; }
    public EditorViewModel Editor { get; } = new();
    public ImagePanelViewModel Images { get; }
    public ObservableCollection<PinItemViewModel> Pins { get; } = [];
    public ObservableCollection<PathNodeItemViewModel> PathNodes { get; } = [];

    public Project? Project => _projects.Current;

    public Selection Selection { get; private set; } = Selection.None;

    /// <summary>Raised after every selection change (the view scrolls the lists).</summary>
    public event Action? SelectionChanged;

    /// <summary>Completes when the current project's list thumbnails are loaded.</summary>
    public Task ThumbnailsLoaded { get; private set; } = Task.CompletedTask;

    public bool IsPathMode => Selection is Selection.PathNode;
    public string SidebarHeader => IsPathMode ? "PATH" : "PINS";

    // ── Debug panel ─────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DebugToggleText))]
    public partial bool IsDebugVisible { get; set; }

    public string DebugToggleText => IsDebugVisible ? "▼ DEBUG" : "▲ DEBUG";

    [RelayCommand]
    private void ToggleDebug() => IsDebugVisible = !IsDebugVisible;

    // ── Colour mode (S/Y) ───────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColorModeText), nameof(ColorModeBrush))]
    public partial bool IsColorByScore { get; set; } = true;

    public string ColorModeText => IsColorByScore ? "S" : "Y";
    public Brush ColorModeBrush => IsColorByScore ? ScoreModeBrush : YearModeBrush;

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private void ToggleColorMode()
    {
        IsColorByScore = !IsColorByScore;
        if (Project is not null)
        {
            _map.PushPins(Project.Pins, IsColorByScore, fit: false);
            _map.PushSelection(Selection, recenter: false);   // the ring survives the redraw
        }
        _log.Log("Mode: " + (IsColorByScore ? "Score" : "Year"));
    }

    // ── Loading ─────────────────────────────────────────────────────────────

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial int LoadProgress { get; private set; }

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private async Task LoadList()
    {
        if (!ConfirmLeave()) return;
        string? path = _dialogs.OpenXlsx(_settings.Current.LastFolder);
        if (path is null) return;
        RememberFolder(path);
        await OpenProjectAsync(path);
    }

    private void RememberFolder(string file)
    {
        try { _settings.Update(s => s with { LastFolder = Path.GetDirectoryName(file) }); }
        catch (IOException ex) { _log.Log($"Settings not saved: {ex.Message}"); }
    }

    public async Task<bool> OpenProjectAsync(string xlsxPath)
    {
        if (IsLoading) { Status.Set("A project is already loading."); return false; }
        IsLoading = true;
        LoadProgress = 0;
        string? error;
        try
        {
            error = await _projects.OpenAsync(xlsxPath, new Progress<int>(v => LoadProgress = v));
        }
        finally
        {
            IsLoading = false;
        }
        if (error is not null)
        {
            Status.Set($"Load failed: {error}");
            return false;
        }
        ApplyProject();
        return true;
    }

    private void ApplyProject()
    {
        var p = Project!;
        Selection = Selection.None;
        _live.Reset();
        _leaveWarned = false;
        _copiedNode = null;   // a copied pin belongs to the project it came from (F-19)
        _copiedNodeSourceId = null;
        _syncingLists = true;
        try
        {
            Pins.Clear();
            foreach (var pin in p.Pins) Pins.Add(new PinItemViewModel(pin));
            PathNodes.Clear();
            SelectedPinItem = null;
            SelectedPathNodeItem = null;
        }
        finally
        {
            _syncingLists = false;
        }
        Editor.LoadFrom(null);
        _ = Images.ShowAsync(Selection, p);
        OnSelectionPropertiesChanged();
        PushAll(fitPins: true);
        ThumbnailsLoaded = LoadThumbnailsAsync(p);

        foreach (string w in p.Warnings) _log.Log(w);
        Status.Set(p.Warnings.Count > 0
            ? $"{p.Name}: {p.Warnings[0]}"
            : $"Loaded {p.Name}: {p.Pins.Count} pins, {p.Areas.Count} areas, {p.Paths.Count} paths.");
    }

    private async Task LoadThumbnailsAsync(Project p)
    {
        var rows = Pins.ToList();
        var thumbs = await Task.WhenAll(rows.Select(r => _thumbs.ThumbnailAsync(p.Images.FirstImage(r.Model.ID))));
        if (!ReferenceEquals(p, Project)) return;
        for (int i = 0; i < rows.Count; i++) rows[i].Thumbnail = thumbs[i];
    }

    private void PushAll() => PushAll(fitPins: false);

    private void PushAll(bool fitPins)
    {
        var p = Project;
        _map.PushPins(p?.Pins ?? [], IsColorByScore, fitPins);
        _map.PushAreas(p?.Areas ?? []);
        _map.PushPaths(p?.Paths ?? []);
        _map.PushSelection(Selection, recenter: false);
        _map.PushSight(Selection.Item);
        _map.PushPastePinAvailable(HasCopiedPin);
    }

    // ── Lists ───────────────────────────────────────────────────────────────

    [ObservableProperty] public partial PinItemViewModel? SelectedPinItem { get; set; }
    [ObservableProperty] public partial PathNodeItemViewModel? SelectedPathNodeItem { get; set; }

    // A row chosen in the pin list recentres the map on it (at least zoom 6), as
    // videoMap's selectMarker did; the path-node list does not recentre.
    partial void OnSelectedPinItemChanged(PinItemViewModel? value)
    {
        if (_syncingLists || value is null) return;
        Select(new Selection.Pin(value.Model), recenter: true);
    }

    partial void OnSelectedPathNodeItemChanged(PathNodeItemViewModel? value)
    {
        if (_syncingLists || value is null) return;
        Select(new Selection.PathNode(value.Path, value.Node), recenter: false);
    }

    // ── Map messages (docs §5.2) ────────────────────────────────────────────

    private void OnMapMessage(string action, JsonElement data)
    {
        var p = Project;
        if (p is null || IsExporting) return;
        switch (action)
        {
            case "SELECT":
                if (p.FindPin(data.Str("id")) is { } pin) Select(new Selection.Pin(pin), recenter: false);
                break;
            case "SELECT_AREA":
                if (p.FindArea(data.Str("id")) is { } area) Select(new Selection.Area(area), recenter: false);
                break;
            case "SELECT_PATH":
                if (p.FindPath(data.Str("pathId")) is { Nodes.Count: > 0 } path)
                {
                    // A click on the line (no node) selects the first node — with its ring shown.
                    string? nodeId = data.Str("nodeId");
                    var node = string.IsNullOrEmpty(nodeId) ? path.Nodes[0] : path.Nodes.FirstOrDefault(n => n.ID == nodeId);
                    if (node is not null) Select(new Selection.PathNode(path, node), recenter: false);
                }
                break;
            case "NEW_ITEM":
                if (data.Num("lat") is { } lat && data.Num("lng") is { } lng) NewItem(lat, lng);
                break;
            case "DELETE_SELECTED":
                DeleteSelected();
                break;
            case "GET_GPS":
                if (data.Num("lat") is { } glat && data.Num("lng") is { } glng) CopyGps(glat, glng);
                break;
            case "OPEN_GOOGLE":
                OpenGoogle(data.Str("kind"), data.Str("id"));
                break;
            case "CREATE_AREA":
            case "CREATE_TL_AREA":
                if (data.Num("lat") is { } alat && data.Num("lng") is { } alng) CreateArea(alat, alng, isTl: action == "CREATE_TL_AREA");
                break;
            case "AREA_MOVED":
                if (data.Num("lat") is { } mlat && data.Num("lng") is { } mlng)
                    MoveArea(data.Str("id"), mlat, mlng, data.TryGetProperty("corners", out var corners) ? corners : default);
                break;
            case "DELETE_AREA":
                if (p.FindArea(data.Str("id")) is { } doomed) DeleteArea(doomed);
                break;
            case "CREATE_PATH":
                if (data.Num("lat") is { } plat && data.Num("lng") is { } plng) CreatePath(plat, plng);
                break;
            case "EXTEND_PATH":
                ExtendPath(data.Str("pathId"), data.Str("nodeId"));
                break;
            case "INSERT_PATH_NODE":
            case "INSERT_ROUTE_NODE":
                if (data.Num("lat") is { } ilat && data.Num("lng") is { } ilng)
                    InsertNode(data.Str("pathId"), ilat, ilng, data.Int("segIndex"), isRoute: action == "INSERT_ROUTE_NODE");
                break;
            case "PASTE_PATH_NODE":
                if (data.Num("lat") is { } xlat && data.Num("lng") is { } xlng) PasteNode(data.Str("pathId"), xlat, xlng, data.Int("segIndex"));
                break;
            case "PATH_NODE_MOVED":
                if (data.Num("lat") is { } nlat && data.Num("lng") is { } nlng) MoveNode(data.Str("pathId"), data.Str("nodeId"), nlat, nlng);
                break;
            case "DELETE_PATH":
                if (p.FindPath(data.Str("pathId")) is { } doomedPath) DeletePath(doomedPath);
                break;
            case "DELETE_PATH_NODE":
                if (p.FindPath(data.Str("pathId")) is { } dp && dp.Nodes.FirstOrDefault(n => n.ID == data.Str("nodeId")) is { } dn) DeleteNode(dp, dn);
                break;
        }
    }

    // ── Selection ───────────────────────────────────────────────────────────

    /// <summary>
    /// Makes <paramref name="next"/> the selection, auto-saving the current item first.
    /// The same object again is a no-op: the page fires SELECT on both mousedown and
    /// click (docs §9 F-47).
    /// </summary>
    public void Select(Selection next, bool recenter)
    {
        if (Selection.IsSame(next)) return;
        AutoSave();
        Selection = next;
        Editor.LoadFrom(next.Item);
        SyncLists();
        OnSelectionPropertiesChanged();
        _map.PushSelection(next, recenter);
        _map.PushSight(next.Item);
        _ = Images.ShowAsync(next, Project);
        SelectionChanged?.Invoke();
    }

    private void OnSelectionPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsPathMode));
        OnPropertyChanged(nameof(SidebarHeader));
        OnPropertyChanged(nameof(CanTakeImages));
        FetchImageCommand.NotifyCanExecuteChanged();
        FetchAllMissingCommand.NotifyCanExecuteChanged();
    }

    private void SyncLists()
    {
        _syncingLists = true;
        try
        {
            if (Selection is Selection.PathNode pn)
            {
                if (PathNodes.Count == 0 || !ReferenceEquals(PathNodes[0].Path, pn.Path) || PathNodes.Count != pn.Path.Nodes.Count)
                {
                    PathNodes.Clear();
                    foreach (var n in pn.Path.Nodes) PathNodes.Add(new PathNodeItemViewModel(pn.Path, n));
                    _ = LoadNodeThumbnailsAsync(PathNodes.ToList());
                }
                SelectedPathNodeItem = PathNodes.FirstOrDefault(r => ReferenceEquals(r.Node, pn.Node));
                SelectedPinItem = null;
            }
            else
            {
                SelectedPathNodeItem = null;
                SelectedPinItem = Selection is Selection.Pin pin ? Pins.FirstOrDefault(r => ReferenceEquals(r.Model, pin.Model)) : null;
            }
        }
        finally
        {
            _syncingLists = false;
        }
    }

    private async Task LoadNodeThumbnailsAsync(List<PathNodeItemViewModel> rows)
    {
        var p = Project;
        if (p is null) return;
        var thumbs = await Task.WhenAll(rows.Select(r => _thumbs.ThumbnailAsync(p.Images.FirstImage(r.Node.ID))));
        for (int i = 0; i < rows.Count; i++) rows[i].Thumbnail = thumbs[i];
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}

internal static class JsonArgs
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? Num(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static int? Int(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : null;
}
