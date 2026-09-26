using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using VMap.Domain;
using VMap.Models;
using VMap.Persistence;
using VMap.Services;

namespace VMap.ViewModels;

// Editing and persistence (docs §6 A-10, A-26, A-38, A-40, B-19..B-21, B-24, B-50).
public sealed partial class MainViewModel
{
    private bool _leaveWarned;

    // ── Save ────────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private void Save() => PersistSelected();

    /// <summary>
    /// Copies the form into the selected item and writes its store (pin → xlsx,
    /// area → areas.json, node → paths.json), then redraws that layer and re-applies
    /// the selection. Returns the write failure, if any; the form stays dirty then.
    /// </summary>
    public SaveFailure? PersistSelected()
    {
        var item = Selection.Item;
        if (item is null || Project is null) return null;

        string? fieldError = Editor.ApplyTo(item);
        var store = Selection switch
        {
            Selection.Area => Store.Areas,
            Selection.PathNode => Store.Paths,
            _ => Store.Pins
        };
        var failure = _projects.Save(store);
        RedrawAfterSave(store);
        if (failure is null)
        {
            Editor.Rebaseline();
            _leaveWarned = false;
        }
        Status.Set(fieldError ?? failure?.Reason ?? "Saved.");
        return failure;
    }

    private void RedrawAfterSave(Store store)
    {
        var p = Project!;
        switch (store)
        {
            case Store.Pins:
                _map.PushPins(p.Pins, IsColorByScore, fit: false);
                foreach (var row in Pins) row.RefreshText();
                break;
            case Store.Areas:
                _map.PushAreas(p.Areas);
                break;
            case Store.Paths:
                _map.PushPaths(p.Paths);
                foreach (var row in PathNodes) row.RefreshText();
                break;
        }
        _map.PushSelection(Selection, recenter: false);
        _map.PushSight(Selection.Item);
    }

    /// <summary>
    /// The silent auto-save before anything replaces the form (videoMap cs:1159-1177):
    /// never a prompt. Also retries any store whose earlier write failed.
    /// </summary>
    private SaveFailure? AutoSave()
    {
        SaveFailure? failure = null;
        if (Editor.IsDirty) failure = PersistSelected();
        if (_projects.HasPending)
        {
            var retry = _projects.RetryPending();
            failure ??= retry;
            if (retry is null) Status.Set("Saved.");
            else Status.Set(retry.Reason);
        }
        return failure;
    }

    /// <summary>
    /// Before closing the window or switching project: auto-save. If that fails, the
    /// first attempt is refused with the fact; a second attempt asks whether to go
    /// without saving (docs §6 A-38).
    /// </summary>
    public bool ConfirmLeave()
    {
        var failure = AutoSave();
        if (failure is null)
        {
            _leaveWarned = false;
            return true;
        }
        if (!_leaveWarned)
        {
            _leaveWarned = true;
            string reason = failure.Reason.StartsWith("Save failed", StringComparison.Ordinal) ? failure.Reason : "Save failed: " + failure.Reason;
            _dialogs.Inform(reason, "VMap");
            return false;
        }
        if (_dialogs.Confirm("Close without saving?", "VMap"))
        {
            _leaveWarned = false;
            return true;
        }
        return false;
    }

    // ── New List / project switch ───────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private async Task NewList()
    {
        if (!ConfirmLeave()) return;
        string? path = _dialogs.SaveXlsx(_settings.Current.LastFolder, "NewMap.xlsx");
        if (path is null) return;
        RememberFolder(path);
        if (ProjectService.CreateEmpty(path) is { } failure)
        {
            Status.Set(failure.Reason);
            return;
        }
        await OpenProjectAsync(path);
    }

    // ── New Item here (B-24) ────────────────────────────────────────────────

    private void NewItem(double lat, double lng)
    {
        var p = Project;
        if (p is null) return;
        AutoSave();
        var pin = new LocationData
        {
            ID = IdAllocator.NextPinId(p.Pins, p.Images.IdsWithImages()),
            Title = "New Item",
            Latitude = lat,
            Longitude = lng,
            Score = "0",
            Year = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture)
        };
        p.Pins.Add(pin);
        Pins.Add(new PinItemViewModel(pin));
        var failure = _projects.Save(Store.Pins);
        _map.PushPins(p.Pins, IsColorByScore, fit: false);
        Select(new Selection.Pin(pin), recenter: false);
        Status.Set(failure?.Reason ?? $"Added pin {pin.ID}.");
    }

    // ── Delete (B-50) ───────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private void Delete() => DeleteSelected();

    /// <summary>The Delete button and the Delete key (window or map): confirm, then remove.</summary>
    public bool DeleteSelected()
    {
        var p = Project;
        if (p is null || IsExporting || Selection is Selection.NoneSelection) return false;
        string what = Selection switch
        {
            Selection.Area => "this area",
            Selection.PathNode { Node.IsRouteNode: true } => "this route node",
            Selection.PathNode => "this path point",
            _ => "this pin"
        };
        if (!_dialogs.Confirm($"Delete {what}?", "Confirm")) return false;

        switch (Selection)
        {
            case Selection.Pin pin:
                DeletePin(p, pin.Model);
                return true;
            case Selection.Area area:
                DeleteArea(area.Model);
                return true;
            case Selection.PathNode node:
                DeleteNode(node.Path, node.Node);
                return true;
            default:
                return false;
        }
    }

    private void DeletePin(Project p, LocationData pin)
    {
        p.Pins.Remove(pin);
        var row = Pins.FirstOrDefault(r => ReferenceEquals(r.Model, pin));
        if (row is not null) Pins.Remove(row);
        // Images move to _deleted\ (never erased) unless another pin still shares the ID.
        if (!p.Pins.Any(o => o.ID == pin.ID)) p.Images.MoveAllToDeleted(pin.ID);
        ClearSelection();
        var failure = _projects.Save(Store.Pins);
        _map.PushPins(p.Pins, IsColorByScore, fit: false);
        Status.Set(failure?.Reason ?? $"Deleted pin {pin.ID}.");
    }

    private void ClearSelection()
    {
        Selection = Selection.None;
        Editor.LoadFrom(null);
        SyncLists();
        OnSelectionPropertiesChanged();
        _map.PushSelection(Selection, recenter: false);
        _map.PushSight(null);
        _ = Images.ShowAsync(Selection, Project);
        SelectionChanged?.Invoke();
    }

    // ── Coordinate paste buttons (B-19, B-20) ───────────────────────────────

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private void PasteCoordinates() => PasteInto(sight: false);

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private void PasteSight() => PasteInto(sight: true);

    /// <summary>
    /// Puts "lat, lng" from the clipboard into the field and saves the whole form, as
    /// videoMap did. Text that is not a coordinate pair changes nothing.
    /// </summary>
    private void PasteInto(bool sight)
    {
        if (Selection.Item is null) { Status.Set("No item selected."); return; }
        string text = _clipboard.GetText()?.Trim() ?? "";
        if (!EditorViewModel.ParseCoordinates(text).Ok)
        {
            Status.Set(text.Length == 0 ? "No coordinates on the clipboard." : $"Coordinates not understood: '{text}'.");
            return;
        }
        if (sight) Editor.SightCoordinates = text;
        else Editor.Coordinates = text;
        PersistSelected();
    }

    // ── Map: Get GPS, Open in Google Maps ───────────────────────────────────

    private void CopyGps(double lat, double lng)
    {
        string coords = string.Format(CultureInfo.InvariantCulture, "{0:0.0000000}, {1:0.0000000}", lat, lng);
        try
        {
            _clipboard.SetText(coords);
            Status.Set("Copied GPS: " + coords);
        }
        catch (Exception ex)
        {
            Status.Set("Clipboard error: " + ex.Message);
        }
    }

    /// <summary>Uses the item's CURRENT coordinates (videoMap's area menu used a stale copy).</summary>
    private void OpenGoogle(string? kind, string? id)
    {
        LocationData? item = kind == "area" ? Project?.FindArea(id) : Project?.FindPin(id);
        if (item is null) return;
        string q = item.Latitude.ToString(CultureInfo.InvariantCulture) + "," + item.Longitude.ToString(CultureInfo.InvariantCulture);
        _dialogs.OpenUrl("https://www.google.com/maps/search/?api=1&query=" + q);
    }
}
