using VMap.Domain;
using VMap.Models;
using VMap.Persistence;

namespace VMap.Services;

/// <summary>A file changed on disk and parsed cleanly: its fingerprint and its items.</summary>
public abstract record ExternalChange(Store Store, string File, FileFingerprint Fingerprint);
public sealed record PinsChange(string File, FileFingerprint Fingerprint, List<LocationData> Items, List<string> Warnings) : ExternalChange(Store.Pins, File, Fingerprint);
public sealed record AreasChange(string File, FileFingerprint Fingerprint, List<AreaData> Items) : ExternalChange(Store.Areas, File, Fingerprint);
public sealed record PathsChange(string File, FileFingerprint Fingerprint, List<PathData> Items) : ExternalChange(Store.Paths, File, Fingerprint);

/// <summary>One check: the changes found, the file states to remember once they are applied, and unreadable files.</summary>
public sealed record LiveCheck(List<ExternalChange> Changes, Dictionary<string, FileStat?> Seen, Dictionary<string, FileFingerprint> Unreadable, List<string> Messages);

public readonly record struct FileStat(long Length, DateTime WriteUtc);

/// <summary>
/// Watches the open project's xlsx, areas.json and paths.json for writes by someone else (an
/// agent editing the list while VMap shows it). A check stats each file; only a new size or
/// time leads to a read, and only content that differs from what VMap last read or wrote
/// (the store's fingerprint) is parsed. VMap's own saves therefore cost one hash and nothing
/// more. A file caught half-written fails to parse and is read again on the next check; one
/// that stays unreadable is reported once and skipped until it changes.
/// </summary>
public sealed class LiveReloadService
{
    private readonly Dictionary<string, FileStat?> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileFingerprint> _unreadable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A project was opened: every file is read once on the next check.</summary>
    public void Reset()
    {
        _seen.Clear();
        _unreadable.Clear();
    }

    /// <summary>Checks the files off the UI thread. The stores' fingerprints are read here, on the caller's thread.</summary>
    public Task<LiveCheck> CheckAsync(Project p)
    {
        var files = new (string Path, Store Store, FileFingerprint? Known)[]
        {
            (p.Xlsx.FilePath, Store.Pins, p.Xlsx.Known),
            (p.AreasStore.FilePath, Store.Areas, p.AreasStore.Known),
            (p.PathsStore.FilePath, Store.Paths, p.PathsStore.Known)
        };
        var seen = new Dictionary<string, FileStat?>(_seen, StringComparer.OrdinalIgnoreCase);
        var unreadable = new Dictionary<string, FileFingerprint>(_unreadable, StringComparer.OrdinalIgnoreCase);
        return Task.Run(() => Check(files, seen, unreadable));
    }

    /// <summary>Remembers the file states of a check whose changes were applied (or that found none).</summary>
    public void Commit(LiveCheck check)
    {
        foreach (var kv in check.Seen) _seen[kv.Key] = kv.Value;
        foreach (var kv in check.Unreadable) _unreadable[kv.Key] = kv.Value;
    }

    private static LiveCheck Check((string Path, Store Store, FileFingerprint? Known)[] files,
                                   Dictionary<string, FileStat?> lastSeen, Dictionary<string, FileFingerprint> lastUnreadable)
    {
        var result = new LiveCheck([], new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), []);
        foreach (var (path, store, known) in files)
        {
            FileStat? stat = Stat(path);
            if (lastSeen.TryGetValue(path, out var last) && last == stat) continue;
            if (stat is null)
            {
                // Missing (or mid-replace): nothing to read; the file's return is a change.
                result.Seen[path] = null;
                continue;
            }
            byte[] bytes;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var ms = new MemoryStream();
                fs.CopyTo(ms);
                bytes = ms.ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;   // held by its writer: try again next time
            }
            var fp = FileFingerprint.Of(bytes);
            if (fp == known || (lastUnreadable.TryGetValue(path, out var bad) && bad == fp))
            {
                result.Seen[path] = stat;
                continue;
            }
            string name = Path.GetFileName(path);
            string? error = null;
            switch (store)
            {
                case Store.Pins:
                    try
                    {
                        var warnings = new List<string>();
                        var pins = XlsxStore.Parse(bytes, warnings);
                        result.Changes.Add(new PinsChange(path, fp, pins, warnings));
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        error = ex.Message;
                    }
                    break;
                case Store.Areas:
                    if (JsonListStore<AreaData>.TryParse(bytes, out var areas, out error)) result.Changes.Add(new AreasChange(path, fp, areas));
                    break;
                default:
                    if (JsonListStore<PathData>.TryParse(bytes, out var paths, out error)) result.Changes.Add(new PathsChange(path, fp, paths));
                    break;
            }
            if (error is not null)
            {
                // Possibly still being written: remember this content as unreadable, so it is
                // not parsed again, but a later write (new size or time) is.
                result.Unreadable[path] = fp;
                result.Messages.Add($"{name} changed on disk but could not be read; not reloaded ({error}).");
            }
            result.Seen[path] = stat;
        }
        return result;
    }

    private static FileStat? Stat(string path)
    {
        var fi = new FileInfo(path);
        return fi.Exists ? new FileStat(fi.Length, fi.LastWriteTimeUtc) : null;
    }
}
