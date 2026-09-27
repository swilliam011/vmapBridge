using System.Globalization;
using System.Windows;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VMap.Imaging;
using VMap.Map;
using VMap.Persistence;
using VMap.SelfTest;
using VMap.Services;
using VMap.ViewModels;
using VMap.Views;

namespace VMap;

/// <summary>Composition root, global exception handlers and command-line handling.</summary>
public partial class App : Application
{
    private ServiceProvider? _services;
    private LogService? _log;
    private LocalBridgeServer? _localBridge;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = AppOptions.Parse(e.Args);
        ApplyCulture(options.Culture);

        _log = new LogService();
        HookExceptionHandlers(_log);

        var sc = new ServiceCollection();
        sc.AddSingleton(options);
        sc.AddSingleton(_log);
        sc.AddLogging(b => b.ClearProviders().AddProvider(_log));
        sc.AddSingleton<StatusService>();
        // Selftests never touch the user's settings.json: each run gets its own, beside its report.
        sc.AddSingleton(_ => new SettingsStore(options.Settings
            ?? (options.IsSelfTest ? Path.Combine(options.OutDir ?? Path.GetTempPath(), options.OutDir is null ? "vmap-selftest-settings.json" : "settings.json") : null)));
        sc.AddSingleton(_ => new BasemapCatalog(Path.Combine(WebViewFactory.WwwRoot, "config", "basemaps.json")));
        sc.AddSingleton<WebViewFactory>();
        sc.AddSingleton<MapBridge>();
        sc.AddSingleton<MapSync>();
        sc.AddSingleton<BackupService>();
        sc.AddSingleton<ProjectService>();
        sc.AddSingleton<ThumbnailCache>();
        sc.AddSingleton<LiveReloadService>();
        if (options.IsSelfTest)
        {
            // Selftests answer dialogs themselves and never touch the user's clipboard.
            sc.AddSingleton<TestDialogService>();
            sc.AddSingleton<IDialogService>(sp => sp.GetRequiredService<TestDialogService>());
            sc.AddSingleton<TestClipboardService>();
            sc.AddSingleton<IClipboardService>(sp => sp.GetRequiredService<TestClipboardService>());
        }
        else
        {
            sc.AddSingleton<IDialogService, DialogService>();
            sc.AddSingleton<IClipboardService, ClipboardService>();
        }
        sc.AddSingleton<Export.CaptureService>();
        sc.AddSingleton<MainViewModel>();
        sc.AddSingleton<MainWindow>();
        sc.AddSingleton<SelfTestRunner>();
        _services = sc.BuildServiceProvider();

        _log.Log($"VMap {typeof(App).Assembly.GetName().Version} started.");

        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
        if (options.BridgeEndpoint is { } endpoint)
        {
            try
            {
                _localBridge = new LocalBridgeServer(endpoint, window.ViewModel, Dispatcher, _log);
                _log.Log($"Local bridge enabled: {endpoint}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                window.ViewModel.Status.Set("Local bridge unavailable: " + ex.Message);
            }
        }

        if (options.IsSelfTest) SelfTestRunner.Start(this, _services.GetRequiredService<SelfTestRunner>());
        else if (options.Project is not null) _ = window.ViewModel.OpenProjectAsync(options.Project);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _localBridge?.Dispose();
        _services?.Dispose();
        base.OnExit(e);
    }

    private static void ApplyCulture(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var ci = CultureInfo.GetCultureInfo(name);
        CultureInfo.DefaultThreadCurrentCulture = ci;
        CultureInfo.DefaultThreadCurrentUICulture = ci;
        CultureInfo.CurrentCulture = ci;
        CultureInfo.CurrentUICulture = ci;
    }

    private void HookExceptionHandlers(LogService log)
    {
        DispatcherUnhandledException += (_, e) =>
        {
            log.Log($"ERROR unhandled: {e.Exception.GetType().Name}: {e.Exception.Message}");
            TrySetStatus($"Error: {e.Exception.Message}");
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.Log($"ERROR fatal: {(e.ExceptionObject as Exception)?.Message ?? e.ExceptionObject?.ToString()}");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Log($"ERROR unobserved task: {e.Exception.GetBaseException().Message}");
            e.SetObserved();
        };
    }

    private void TrySetStatus(string text)
    {
        try
        {
            _services?.GetService<StatusService>()?.Set(text);
        }
        catch (InvalidOperationException)
        {
            // Status is best-effort inside the crash handler.
        }
    }
}
