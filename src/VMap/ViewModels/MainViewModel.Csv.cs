using CommunityToolkit.Mvvm.Input;
using VMap.Domain;
using VMap.Imaging;
using VMap.Persistence;
using VMap.Services;

namespace VMap.ViewModels;

// Import CSV (docs §6 A-12..A-15; videoMap cs:2081-2141).
public sealed partial class MainViewModel
{
    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private async Task ImportCsv()
    {
        switch (_dialogs.Choose("Import CSV", "File", "Clipboard"))
        {
            case 0: await ImportCsvFileAsync(); break;
            case 1: await ImportCsvClipboardAsync(); break;
        }
    }

    /// <summary>
    /// A CSV file becomes a new project at a chosen xlsx ("data.xlsx"). The CSV is read and
    /// parsed BEFORE anything switches, so a bad file leaves the current project untouched
    /// (videoMap switched first, docs §9 F-46). An existing xlsx path keeps its sidecar
    /// (areas, paths, images), as videoMap's hash folder did.
    /// </summary>
    private async Task ImportCsvFileAsync()
    {
        string? csv = _dialogs.OpenCsv(_settings.Current.LastFolder);
        if (csv is null) return;
        List<Models.LocationData> rows;
        try
        {
            rows = await Task.Run(() => CsvParser.ParseLocations(CsvImport.ReadText(csv)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Set($"CSV read error: {ex.Message}");
            return;
        }
        if (rows.Count == 0) { Status.Set($"No data rows in {Path.GetFileName(csv)}."); return; }
        RememberFolder(csv);

        if (!ConfirmLeave()) return;
        string? xlsx = _dialogs.SaveXlsx(Path.GetDirectoryName(csv), "data.xlsx");
        if (xlsx is null) return;

        var target = new ProjectLocator(xlsx);
        int fixedIds = CsvImport.FixIds(rows, new ImageStore(target.ImagesFolder).IdsWithImages());
        try
        {
            AtomicFile.WriteAllBytes(xlsx, XlsxStore.Serialize(rows));
            target.EnsureCreated();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Set($"Save failed: {Path.GetFileName(xlsx)}: {ex.Message}");
            return;
        }
        if (await OpenProjectAsync(xlsx))
            Status.Set($"Imported {rows.Count} row(s) into {Path.GetFileName(xlsx)}" + (fixedIds > 0 ? $"; {fixedIds} new ID(s)." : "."));
    }

    /// <summary>
    /// Clipboard rows are appended to the open project with fresh IDs after its largest,
    /// then saved. This is how Area Search and Prompt Builder results come in.
    /// </summary>
    private async Task ImportCsvClipboardAsync()
    {
        var p = Project;
        if (p is null) { Status.Set("No project open."); return; }
        string? text = _clipboard.GetText();
        if (text is null) { Status.Set("No text on the clipboard."); return; }
        if (string.IsNullOrWhiteSpace(text)) { Status.Set("The clipboard text is empty."); return; }
        var rows = await Task.Run(() => CsvParser.ParseLocations(text));
        if (rows.Count == 0) { Status.Set("No data rows on the clipboard."); return; }
        if (!ReferenceEquals(p, Project)) return;

        AutoSave();
        CsvImport.Renumber(rows, p.Pins, p.Images.IdsWithImages());
        p.Pins.AddRange(rows);
        foreach (var r in rows) Pins.Add(new PinItemViewModel(r));
        var failure = _projects.Save(Store.Pins);
        _map.PushPins(p.Pins, IsColorByScore, fit: false);
        _map.PushSelection(Selection, recenter: false);
        Status.Set(failure?.Reason ?? $"Added {rows.Count} item(s) from clipboard.");
    }
}
