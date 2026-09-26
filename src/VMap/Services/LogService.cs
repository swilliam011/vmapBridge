using System.Text;
using Microsoft.Extensions.Logging;

namespace VMap.Services;

/// <summary>
/// The app log: the DEBUG panel (last <see cref="MaxLines"/> lines, "[HH:mm:ss] msg")
/// plus a daily file under %LOCALAPPDATA%\VMap\logs kept for 14 days.
/// Thread-safe; UI consumers marshal <see cref="LineAdded"/> themselves.
/// </summary>
public sealed class LogService : ILoggerProvider
{
    public const int MaxLines = 2000;
    private const int KeepDays = 14;

    private readonly object _gate = new();
    private readonly LinkedList<string> _lines = new();
    private readonly string _logDir;

    public event Action<string>? LineAdded;

    public LogService(string? logDir = null)
    {
        _logDir = logDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VMap", "logs");
        try
        {
            Directory.CreateDirectory(_logDir);
            PruneOldFiles();
        }
        catch (Exception)
        {
            // The file sink is best-effort; the DEBUG panel still works.
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_gate) return _lines.ToList();
    }

    public void Log(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (_gate)
        {
            _lines.AddLast(line);
            while (_lines.Count > MaxLines) _lines.RemoveFirst();
            TryAppendFile(line);
        }
        LineAdded?.Invoke(line);
    }

    private void TryAppendFile(string line)
    {
        try
        {
            string file = Path.Combine(_logDir, $"vmap-{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
        }
        catch (Exception)
        {
            // Never let logging take the app down.
        }
    }

    private void PruneOldFiles()
    {
        DateTime cutoff = DateTime.Now.Date.AddDays(-KeepDays);
        foreach (string f in Directory.EnumerateFiles(_logDir, "vmap-*.log"))
        {
            if (File.GetLastWriteTime(f) < cutoff) File.Delete(f);
        }
    }

    // ── ILoggerProvider: Microsoft.Extensions.Logging callers land in the same log ──

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose() { }

    private sealed class Logger(LogService owner, string category) : ILogger
    {
        private readonly string _short = category[(category.LastIndexOf('.') + 1)..];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            string text = formatter(state, exception);
            if (exception is not null) text += $" ({exception.GetType().Name}: {exception.Message})";
            string prefix = logLevel switch
            {
                LogLevel.Warning => "WARN ",
                LogLevel.Error or LogLevel.Critical => "ERROR ",
                _ => ""
            };
            owner.Log($"{prefix}{_short}: {text}");
        }
    }
}
