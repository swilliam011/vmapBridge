using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using VMap.Map;
using VMap.Services;
using VMap.ViewModels;

namespace VMap.Views;

public partial class MainWindow : Window
{
    private readonly WebViewFactory _factory;
    private readonly MapBridge _bridge;
    private readonly LogService _log;
    private readonly StatusService _status;
    private int _logLines;

    public MainViewModel ViewModel { get; }

    /// <summary>Completes once the map WebView2 is initialised and navigating.</summary>
    public Task<CoreWebView2> MapCore => _mapCore.Task;
    private readonly TaskCompletionSource<CoreWebView2> _mapCore = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MainWindow(MainViewModel viewModel, WebViewFactory factory, MapBridge bridge, MapSync sync, LogService log, StatusService status)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
        _factory = factory;
        _bridge = bridge;
        _log = log;
        _status = status;
        _ = sync; // constructed for its READY subscription

        foreach (string line in log.Snapshot()) AppendLog(line);
        log.LineAdded += line => Dispatcher.BeginInvoke(() => AppendLog(line));

        // Keep the selected row visible whichever gesture selected it (map, list, keys).
        viewModel.SelectionChanged += () =>
        {
            if (PinList.SelectedItem is not null) PinList.ScrollIntoView(PinList.SelectedItem);
            if (PathNodeList.SelectedItem is not null) PathNodeList.ScrollIntoView(PathNodeList.SelectedItem);
        };

        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var core = await _factory.InitializeAsync(MapControl, WebViewKind.Map);
            _bridge.Attach(core);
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
