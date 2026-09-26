namespace VMap.Persistence;

/// <summary>
/// Once per project per session, before the first write, copies the xlsx, areas.json
/// and paths.json into &lt;name&gt;_data\_backups\&lt;yyyyMMdd-HHmmss&gt;\ and keeps the newest
/// <see cref="KeepSets"/> sets. Backups travel with the project (docs §2 decision 17).
/// </summary>
public sealed class BackupService
{
    public const int KeepSets = 20;

    private readonly HashSet<string> _done = new(StringComparer.OrdinalIgnoreCase);

    public string? EnsureSessionBackup(ProjectLocator project, DateTime now)
    {
        if (!_done.Add(project.XlsxPath)) return null;
        var sources = new[] { project.XlsxPath, project.AreasFile, project.PathsFile }.Where(File.Exists).ToList();
        if (sources.Count == 0) return null;
        string dir = Path.Combine(project.BackupsFolder, now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        foreach (string f in sources) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), overwrite: true);
        Prune(project.BackupsFolder);
        return dir;
    }

    /// <summary>Keeps a copy of a data file that could not be read, before anything else happens.</summary>
    public static string PreserveUnreadable(ProjectLocator project, string file, DateTime now)
    {
        string dir = Path.Combine(project.BackupsFolder, now.ToString("yyyyMMdd-HHmmss") + "-unreadable");
        Directory.CreateDirectory(dir);
        string dest = Path.Combine(dir, Path.GetFileName(file));
        File.Copy(file, dest, overwrite: true);
        return dest;
    }

    private static void Prune(string backupsFolder)
    {
        var sets = Directory.GetDirectories(backupsFolder)
            .Where(d => !d.EndsWith("-unreadable", StringComparison.Ordinal))
            .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
            .Skip(KeepSets);
        foreach (string old in sets) Directory.Delete(old, recursive: true);
    }
}
