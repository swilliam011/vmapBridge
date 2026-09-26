namespace VMap.Persistence;

/// <summary>
/// Where a project's files live (docs §4.1): the xlsx holds the pins, and everything
/// else sits in a sidecar folder beside it, "&lt;name&gt;_data".
/// </summary>
public sealed record ProjectLocator(string XlsxPath)
{
    public const string DataSuffix = "_data";

    public string DataFolder { get; } = DataFolderFor(XlsxPath);
    public string ImagesFolder => Path.Combine(DataFolder, "images");
    public string DeletedImagesFolder => Path.Combine(ImagesFolder, "_deleted");
    public string BackupsFolder => Path.Combine(DataFolder, "_backups");
    public string AreasFile => Path.Combine(DataFolder, "areas.json");
    public string PathsFile => Path.Combine(DataFolder, "paths.json");
    public string LookedAtFile => Path.Combine(DataFolder, "lookedat.txt");

    public static string DataFolderFor(string xlsxPath) =>
        Path.Combine(Path.GetDirectoryName(xlsxPath) ?? "", Path.GetFileNameWithoutExtension(xlsxPath) + DataSuffix);

    /// <summary>Creates the sidecar and its images folder (New List / CSV-new do this at once).</summary>
    public void EnsureCreated() => Directory.CreateDirectory(ImagesFolder);
}
