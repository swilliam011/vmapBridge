using VMap.Imaging;
using VMap.Models;
using VMap.Persistence;

namespace VMap.Domain;

/// <summary>An open project: the xlsx pins plus the sidecar's areas, paths and images (docs §4.1).</summary>
public sealed class Project
{
    public required ProjectLocator Files { get; init; }
    public required XlsxStore Xlsx { get; init; }
    public required JsonListStore<AreaData> AreasStore { get; init; }
    public required JsonListStore<PathData> PathsStore { get; init; }
    public required ImageStore Images { get; init; }
    public required LookedAtLog LookedAt { get; init; }
    public required List<LocationData> Pins { get; init; }
    public required List<AreaData> Areas { get; init; }
    public required List<PathData> Paths { get; init; }
    public List<string> Warnings { get; } = [];

    public string Name => Path.GetFileName(Files.XlsxPath);

    /// <summary>
    /// Loads everything, off the UI thread. Throws if the xlsx cannot be read (the caller
    /// keeps the current project). An unreadable areas/paths file does not stop the load:
    /// its store is poisoned, a copy goes to _backups, and a warning is recorded.
    /// </summary>
    public static Project Load(string xlsxPath, IProgress<int>? progress = null)
    {
        var files = new ProjectLocator(xlsxPath);
        var xlsx = new XlsxStore(xlsxPath);
        var warnings = new List<string>();
        var pins = xlsx.Load(warnings, progress);

        var areasStore = new JsonListStore<AreaData>(files.AreasFile);
        var pathsStore = new JsonListStore<PathData>(files.PathsFile);
        var areas = areasStore.Load();
        var paths = pathsStore.Load();
        NotePoisoned(areasStore.IsPoisoned, areasStore.PoisonReason, areasStore.FilePath, files, warnings);
        NotePoisoned(pathsStore.IsPoisoned, pathsStore.PoisonReason, pathsStore.FilePath, files, warnings);

        var project = new Project
        {
            Files = files,
            Xlsx = xlsx,
            AreasStore = areasStore,
            PathsStore = pathsStore,
            Images = new ImageStore(files.ImagesFolder),
            LookedAt = new LookedAtLog(files.LookedAtFile),
            Pins = pins,
            Areas = areas,
            Paths = paths
        };
        project.Warnings.AddRange(warnings);
        return project;
    }

    private static void NotePoisoned(bool poisoned, string? reason, string file, ProjectLocator files, List<string> warnings)
    {
        if (!poisoned) return;
        warnings.Add($"{reason}; edits to it are off.");
        try { BackupService.PreserveUnreadable(files, file, DateTime.Now); }
        catch (IOException) { }
    }

    public PathData? FindPath(string? pathId) => Paths.FirstOrDefault(p => p.ID == pathId);
    public AreaData? FindArea(string? id) => Areas.FirstOrDefault(a => a.ID == id);

    /// <summary>First pin with the ID; duplicate or blank IDs resolve to the first, as videoMap did.</summary>
    public LocationData? FindPin(string? id) => Pins.FirstOrDefault(p => p.ID == id);
}
