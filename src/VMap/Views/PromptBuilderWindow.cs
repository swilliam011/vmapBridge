using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VMap.Map;
using VMap.Services;

namespace VMap.Views;

/// <summary>
/// Prompt Builder (docs §5.6, §6 C-45/C-46; videoMap cs:3589-3636): non-modal, owned by the
/// main window, the List Builder page at https://vmap.example/prompt/generator.html with local
/// fonts. Its one message, COPY {text} (posted as an object), goes to the clipboard.
/// </summary>
public sealed class PromptBuilderWindow : Window
{
    public const string PagePath = "prompt/generator.html";

    private readonly WebView2 _web = new();
    private readonly WebViewFactory _factory;
    private readonly IClipboardService _clipboard;
    private readonly LogService _log;
    private readonly TaskCompletionSource<CoreWebView2> _core = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PromptBuilderWindow(WebViewFactory factory, IClipboardService clipboard, LogService log)
    {
        _factory = factory;
        _clipboard = clipboard;
        _log = log;

        Title = "Prompt Builder";
        // 900×1200 as before, capped to the work area (F-43).
        var area = SystemParameters.WorkArea;
        Width = Math.Min(900, Math.Floor(area.Width * 0.95));
        Height = Math.Min(1200, Math.Floor(area.Height * 0.95));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var bg = new SolidColorBrush(Color.FromRgb(0x6b, 0x63, 0x54));
        bg.Freeze();
        Background = bg;
        Content = _web;
        Loaded += OnLoaded;
        Closed += (_, _) => _web.Dispose();
    }

    /// <summary>The page's WebView, once initialised and navigating.</summary>
    public Task<CoreWebView2> Core => _core.Task;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var core = await _factory.InitializeAsync(_web, WebViewKind.Page);
            core.WebMessageReceived += OnWebMessage;
            core.Navigate(WebViewFactory.PageUri(PagePath).ToString());
            _core.TrySetResult(core);
        }
        catch (Exception ex)
        {
            _log.Log($"Prompt Builder failed to start: {ex.Message}");
            _core.TrySetException(ex);
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!PageMessage.TryRead(e, out string action, out var root) || action != "COPY" || !root.TryGetProperty("text", out var t)) return;
        try
        {
            _clipboard.SetText(t.ValueKind == System.Text.Json.JsonValueKind.String ? t.GetString() ?? "" : t.ToString());
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            _log.Log($"Prompt Builder: clipboard write failed: {ex.Message}");
        }
    }
}
