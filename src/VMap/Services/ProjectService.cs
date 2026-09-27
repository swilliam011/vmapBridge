using VMap.Domain;
using VMap.Persistence;

namespace VMap.Services;

public enum Store { Pins, Areas, Paths }

/// <summary>
/// Owns the open project and every write to it (docs §3 ProjectService). Saves are routed
/// per store (pins → xlsx, areas → areas.json, paths → paths.json). A write that fails
/// (a locked file, a changed-on-disk refusal) leaves that store <b>pending</b>: the edit is
/// kept in memory and retried by <see cref="RetryPending"/>, so nothing typed is lost.
/// </summary>
public sealed class ProjectService(BackupService backups, LogService log)
{
    private readonly HashSet<Store> _pending = [];

    public Project? Current { get; private set; }

    public event Action? ProjectChanged;

    public bool HasPending => _pending.Count > 0;

    public bool IsPending(Store store) => _pending.Contains(store);

    /// <summary>Live reload made the store match the file: nothing is left to write.</summary>
    public void MarkInSync(Store store) => _pending.Remove(store);

    /// <summary>
    /// Loads <paramref name="xlsxPath"/> off the UI thread. On failure the current project
    /// stays loaded and drawn, and the error is returned. videoMap half-switched: an empty
    /// list with the old markers still drawn (docs §9 F-45).
    /// </summary>
    public async Task<string?> OpenAsync(string xlsxPath, IProgress<int>? progress = null)
    {
        Project loaded;
        try
        {
            loaded = await Task.Run(() => Project.Load(xlsxPath, progress));
        }
        catch (Exception ex)
        {
            return $"{Path.GetFileName(xlsxPath)}: {ex.Message}";
        }
        Current = loaded;
        _pending.Clear();
        ProjectChanged?.Invoke();
        return null;
    }

    /// <summary>
    /// New List: writes a header-only workbook (replacing any file the user chose to
    /// overwrite in the save dialog) and creates the sidecar with images\ at once.
    /// </summary>
    public static SaveFailure? CreateEmpty(string xlsxPath)
    {
        try
        {
            AtomicFile.WriteAllBytes(xlsxPath, XlsxStore.Serialize([]));
            new ProjectLocator(xlsxPath).EnsureCreated();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SaveFailure($"Save failed: {Path.GetFileName(xlsxPath)}: {ex.Message}");
        }
    }

    /// <summary>Writes one store. Backs the project up first, once per session.</summary>
    public SaveFailure? Save(Store store)
    {
        var p = Current;
        if (p is null) return new SaveFailure("No project open.");
        try
        {
            backups.EnsureSessionBackup(p.Files, DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Log($"Backup failed: {ex.Message}");
        }
        var failure = store switch
        {
            Store.Pins => p.Xlsx.Save(p.Pins),
            Store.Areas => p.AreasStore.Save(p.Areas),
            _ => p.PathsStore.Save(p.Paths)
        };
        bool poisoned = store switch
        {
            Store.Areas => p.AreasStore.IsPoisoned,
            Store.Paths => p.PathsStore.IsPoisoned,
            _ => false
        };
        if (failure is null || poisoned) _pending.Remove(store);
        else _pending.Add(store);
        return failure;
    }

    /// <summary>Retries every store whose last write failed; returns the first failure left.</summary>
    public SaveFailure? RetryPending()
    {
        SaveFailure? first = null;
        foreach (var s in _pending.ToList())
            first ??= Save(s);
        return first;
    }
}
