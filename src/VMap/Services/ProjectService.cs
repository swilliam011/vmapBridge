using VMap.Domain;

namespace VMap.Services;

/// <summary>Owns the open project. Opening builds a new Project and swaps it in only on success.</summary>
public sealed class ProjectService
{
    public Project? Current { get; private set; }

    public event Action? ProjectChanged;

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
        ProjectChanged?.Invoke();
        return null;
    }
}
