using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VMap.Map;
using VMap.Search;
using VMap.Services;

namespace VMap.Views;

/// <summary>
/// Area Search (docs §5.6, §6 C-32..C-43; videoMap cs:3638-3812): non-modal, owned by the
/// main window, the page at https://vmap.example/search/searchmap.html embedding
/// overpass-turbo. It never touches the open project; its CSV comes back through Import CSV.
/// </summary>
public sealed class SearchWindow : Window
{
    public const string PagePath = "search/searchmap.html";

    private readonly WebView2 _web = new();
    private readonly WebViewFactory _factory;
    private readonly IClipboardService _clipboard;
    private readonly LogService _log;
    private readonly AppOptions _options;
    private readonly TaskCompletionSource<CoreWebView2> _core = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _portal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SearchWindow(WebViewFactory factory, IClipboardService clipboard, LogService log, AppOptions options)
    {
        _factory = factory;
        _clipboard = clipboard;
        _log = log;
        _options = options;

        Title = "Area Search";
        // 1920×1290 as before, capped to the work area (F-43).
        var area = SystemParameters.WorkArea;
        Width = Math.Min(1920, Math.Floor(area.Width * 0.95));
        Height = Math.Min(1290, Math.Floor(area.Height * 0.95));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var bg = new SolidColorBrush(Color.FromRgb(0x2c, 0x3e, 0x50));
        bg.Freeze();
        Background = bg;
        Content = _web;
        Loaded += OnLoaded;
        Closed += (_, _) => _web.Dispose();
    }

    /// <summary>The page's WebView, once initialised and navigating.</summary>
    public Task<CoreWebView2> Core => _core.Task;

    /// <summary>The outcome of the overpass-turbo frame's first navigation.</summary>
    public Task<bool> PortalLoaded => _portal.Task;

    public SearchHost? Host { get; private set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var core = await _factory.InitializeAsync(_web, WebViewKind.Page);
            var host = new SearchHost(core, _clipboard, _log, dryRunMacros: _options.IsSelfTest);
            Host = host;
            core.FrameCreated += (_, f) =>
            {
                f.Frame.NavigationCompleted += (_, n) =>
                {
                    if (!_portal.TrySetResult(n.IsSuccess)) return;
                    string outcome = n.IsSuccess ? $"loaded ({n.HttpStatusCode})" : $"failed: {n.WebErrorStatus}";
                    host.HostLog($"overpass-turbo {outcome}.");
                    if (!n.IsSuccess) _log.Log($"Area Search: overpass-turbo {outcome}.");
                };
            };
            core.Navigate(WebViewFactory.PageUri(PagePath).ToString());
            _core.TrySetResult(core);
        }
        catch (Exception ex)
        {
            _log.Log($"Area Search failed to start: {ex.Message}");
            _core.TrySetException(ex);
        }
    }
}
