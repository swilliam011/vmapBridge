using System.Collections.Concurrent;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VMap.Services;

namespace VMap.Map;

public enum WebViewKind { Map, Page, Popup, Fetch }

/// <summary>
/// One shared WebView2 environment (user data in %LOCALAPPDATA%\VMap\WebView2) and the
/// virtual host https://vmap.example/ mapped onto wwwroot. Pages get a real https origin:
/// local libraries, relative URLs, an honest Referer for tile servers (docs §2 decision 6).
/// </summary>
public sealed class WebViewFactory(AppOptions options, LogService log)
{
    public const string VirtualHost = "vmap.example";

    private Task<CoreWebView2Environment>? _env;

    /// <summary>The browser's own user agent (before VMap's suffix), for image downloads.</summary>
    public string? BrowserUserAgent { get; private set; }

    /// <summary>Hosts seen by the selftest request filter (selftest only).</summary>
    public ConcurrentDictionary<string, int> RequestedHosts { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static string WwwRoot => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    public static Uri PageUri(string relative) => new($"https://{VirtualHost}/{relative}");

    public Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        return _env ??= CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VMap", "WebView2"),
            options: new CoreWebView2EnvironmentOptions());
    }

    public async Task<CoreWebView2> InitializeAsync(WebView2 view, WebViewKind kind)
    {
        var env = await GetEnvironmentAsync();
        await view.EnsureCoreWebView2Async(env);
        var core = view.CoreWebView2;

        core.SetVirtualHostNameToFolderMapping(VirtualHost, WwwRoot, CoreWebView2HostResourceAccessKind.DenyCors);

        var s = core.Settings;
#if DEBUG
        s.AreDevToolsEnabled = true;
#else
        s.AreDevToolsEnabled = options.DevTools;
#endif
        if (kind == WebViewKind.Map)
        {
            // No F5/Ctrl+R (a reload used to wipe the map), no browser context menu (the
            // page draws its own), no Ctrl+wheel page zoom.
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            s.IsZoomControlEnabled = false;
            BrowserUserAgent ??= s.UserAgent;
            s.UserAgent = s.UserAgent + " VMap/1.0";
        }

        core.ProcessFailed += (_, e) => log.Log($"WebView2 process failed ({kind}): {e.ProcessFailedKind}, {e.Reason}");

        if (options.IsSelfTest)
        {
            await core.AddScriptToExecuteOnDocumentCreatedAsync("window.__vmapTest = true;");
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var u))
                    RequestedHosts.AddOrUpdate(u.Host, 1, (_, n) => n + 1);
            };
        }
        return core;
    }
}
