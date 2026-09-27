using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using VMap.Imaging;
using Microsoft.Web.WebView2.Core;
using VMap.Map;
using VMap.Services;
using VMap.ViewModels;

namespace VMap.Views;

public partial class MainWindow : Window, IImageHost, Export.IMapCapture
{
    private readonly WebViewFactory _factory;
    private readonly MapBridge _bridge;
    private readonly LogService _log;
    private readonly StatusService _status;
    private readonly IClipboardService _clipboard;
    private readonly AppOptions _options;
    private SearchWindow? _search;
    private PromptBuilderWindow? _prompt;
    private int _logLines;

    public MainViewModel ViewModel { get; }

    /// <summary>Completes once the map WebView2 is initialised and navigating.</summary>
    public Task<CoreWebView2> MapCore => _mapCore.Task;
    private readonly TaskCompletionSource<CoreWebView2> _mapCore = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MainWindow(MainViewModel viewModel, WebViewFactory factory, MapBridge bridge, MapSync sync, LogService log, StatusService status,
                      Export.CaptureService captures, IClipboardService clipboard, AppOptions options)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
        _factory = factory;
        _bridge = bridge;
        _log = log;
        _status = status;
        _clipboard = clipboard;
        _options = options;
        _ = sync; // constructed for its READY subscription

        foreach (string line in log.Snapshot()) AppendLog(line);
        log.LineAdded += line => Dispatcher.BeginInvoke(() => AppendLog(line));

        // Keep the selected row visible whichever gesture selected it (map, list, keys).
        viewModel.SelectionChanged += () =>
        {
            if (PinList.SelectedItem is not null) PinList.ScrollIntoView(PinList.SelectedItem);
            if (PathNodeList.SelectedItem is not null) PathNodeList.ScrollIntoView(PathNodeList.SelectedItem);
        };

        viewModel.ImageHost = this;
        captures.Window = this;
        viewModel.Captures = captures;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var core = await _factory.InitializeAsync(MapControl, WebViewKind.Map);
            _bridge.Attach(core);
            if (_factory.BrowserUserAgent is { } ua) ImageDownloader.UseUserAgent(ua);
            core.Navigate(WebViewFactory.PageUri("map.html").ToString());
            _mapCore.TrySetResult(core);
        }
        catch (Exception ex)
        {
            _status.Set($"Map failed to start: {ex.Message}");
            _mapCore.TrySetException(ex);
        }
    }

    /// <summary>
    /// Delete removes the selection (with the confirm), except while typing in any text
    /// box, including the read-only DEBUG log. When the map has focus the page relays the
    /// key itself (DELETE_SELECTED), so it is ignored here to avoid asking twice (cs:2228-2244).
    /// </summary>
    internal void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        if (Keyboard.FocusedElement is TextBox) return;
        if (MapControl.IsKeyboardFocusWithin) return;
        if (ViewModel.DeleteSelected()) e.Handled = true;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ViewModel.ConfirmLeave()) e.Cancel = true;
        else _bridge.CancelSnip("the window is closing");   // docs §5.5
    }

    protected override void OnClosed(EventArgs e)
    {
        // Release the browser controller before process shutdown. Otherwise a rapid
        // restart can leave the shared WebView2 profile held by an orphaned browser.
        MapControl.Dispose();
        base.OnClosed(e);
    }

    // ── Area Search and Prompt Builder (cs:3556-3586) ──────────────────────────

    private void Search_Click(object sender, RoutedEventArgs e) => OpenSearch();

    private void BuildPrompt_Click(object sender, RoutedEventArgs e) => OpenPromptBuilder();

    /// <summary>Opens Area Search, or brings the open one forward (one at a time).</summary>
    internal SearchWindow OpenSearch() =>
        ShowOne(ref _search, () => new SearchWindow(_factory, _clipboard, _log, _options), "Area Search opened.");

    /// <summary>Opens the Prompt Builder, or brings the open one forward (one at a time).</summary>
    internal PromptBuilderWindow OpenPromptBuilder() =>
        ShowOne(ref _prompt, () => new PromptBuilderWindow(_factory, _clipboard, _log), "Prompt Builder opened.");

    private T ShowOne<T>(ref T? slot, Func<T> create, string opened) where T : Window
    {
        if (slot is not null)
        {
            if (slot.WindowState == WindowState.Minimized) slot.WindowState = WindowState.Normal;
            slot.Activate();
            return slot;
        }
        var win = create();
        win.Owner = this;
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_search, win)) _search = null;
            if (ReferenceEquals(_prompt, win)) _prompt = null;
        };
        slot = win;
        win.Show();
        _log.Log(opened);
        return win;
    }

    // ── Images: drop zone, Delete Image, fetch capture slot, search popup ─────

    private static readonly Brush DropBorder = Frozen(new SolidColorBrush(Color.FromRgb(39, 174, 96)));
    private static readonly Brush DropFill = Frozen(new SolidColorBrush(Color.FromArgb(20, 39, 174, 96)));

    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }

    private void ImageDropZone_DragOver(object sender, DragEventArgs e)
    {
        bool ok = ViewModel.CanTakeImages && ImageInputReader.ReadDrop(e.Data) is not null;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        ImageDropZone.BorderBrush = ok ? DropBorder : Brushes.Transparent;
        ImageDropZone.Background = ok ? DropFill : Brushes.Transparent;
    }

    private void ImageDropZone_DragLeave(object sender, DragEventArgs e)
    {
        ImageDropZone.BorderBrush = Brushes.Transparent;
        ImageDropZone.Background = Brushes.Transparent;
    }

    private async void ImageDropZone_Drop(object sender, DragEventArgs e)
    {
        ImageDropZone_DragLeave(sender, e);
        try
        {
            await ViewModel.DropImageAsync(e.Data);
        }
        catch (Exception ex)
        {
            _status.Set($"Image not saved: {ex.Message}");
        }
    }

    private async void DeleteImage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.DeleteImageAsync();
        }
        catch (Exception ex)
        {
            _status.Set($"Image not deleted: {ex.Message}");
        }
    }

    /// <summary>
    /// The Fetch Image capture (videoMap cs:952-1016). A WebView2 goes into the drop-zone
    /// slot at a FIXED 544x740 device pixels (the size every one of the user's fetched
    /// images was cut from), loads the search, waits the old 2 s (plus up to 10 s more if
    /// the navigation has not completed), and is screenshotted. The slot is always restored.
    /// </summary>
    public async Task<byte[]?> CaptureSearchPageAsync(string url)
    {
        var toDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var view = new WebView2
        {
            Width = FetchCrop.CaptureWidth / toDevice.M11,
            Height = FetchCrop.CaptureHeight / toDevice.M22,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        var previous = ImageDropZone.Child;
        ImageDropZone.Child = view;
        try
        {
            var core = await _factory.InitializeAsync(view, WebViewKind.Fetch);
            var navigated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, _) => navigated.TrySetResult();
            core.Navigate(url);
            await Task.Delay(2000);
            if (!navigated.Task.IsCompleted) await Task.WhenAny(navigated.Task, Task.Delay(10000));
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            return ms.ToArray();
        }
        finally
        {
            ImageDropZone.Child = previous;
            view.Dispose();
        }
    }

    /// <summary>
    /// The search popup (videoMap cs:546-576): a separate, non-modal window titled
    /// "Search: {term}", 90% of the map width and of the window height, centred on the
    /// map. Sized in DIPs from the map control itself (videoMap mixed pixels and DIPs).
    /// Images are dragged out of it by the browser's own drag, which the drop zone reads.
    /// </summary>
    public void ShowSearchPopup(string term, string url)
    {
        var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        Point mapTopLeft = fromDevice.Transform(MapControl.PointToScreen(new Point(0, 0)));
        double w = MapControl.ActualWidth * 0.9, h = ActualHeight * 0.9;
        var view = new WebView2();
        var popup = new Window
        {
            Title = "Search: " + term,
            Width = w,
            Height = h,
            Left = mapTopLeft.X + MapControl.ActualWidth / 2 - w / 2,
            Top = mapTopLeft.Y + MapControl.ActualHeight / 2 - h / 2,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = view
        };
        popup.Closed += (_, _) => view.Dispose();
        popup.Show();
        _ = OpenPopupAsync(view, url);
    }

    private async Task OpenPopupAsync(WebView2 view, string url)
    {
        try
        {
            var core = await _factory.InitializeAsync(view, WebViewKind.Popup);
            core.Navigate(url);
        }
        catch (Exception ex)
        {
            _status.Set($"Search window failed: {ex.Message}");
        }
    }

    // ── Export captures (IMapCapture) ─────────────────────────────────────

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Maximized;
        Activate();
    }

    public async Task<byte[]> CaptureMapPngAsync()
    {
        var core = await MapCore;
        using var ms = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
        return ms.ToArray();
    }

    private void AppendLog(string line)
    {
        if (++_logLines > LogService.MaxLines + 200)
        {
            // Trim back to the service's bounded buffer rather than growing forever.
            var lines = _log.Snapshot();
            DebugLog.Text = string.Join("\n", lines) + "\n";
            _logLines = lines.Count;
        }
        else
        {
            DebugLog.AppendText(line + "\n");
        }
        DebugLog.ScrollToEnd();
    }

    /// <summary>Actual widths of the three layout columns (list, map, editor).</summary>
    public (double List, double Map, double Editor) ColumnWidths() =>
        (RootGrid.ColumnDefinitions[0].ActualWidth, RootGrid.ColumnDefinitions[1].ActualWidth, RootGrid.ColumnDefinitions[2].ActualWidth);
}
