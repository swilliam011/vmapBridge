using System.Collections.ObjectModel;
using System.Windows.Interop;
using System.Windows.Threading;
using VMap.Domain;
using VMap.Models;
using VMap.Services;

namespace VMap.ViewModels;

// Live reload: an agent (or anything else) edits the xlsx, areas.json or paths.json while
// VMap has the project open, and the app shows it within about a second.
public sealed partial class MainViewModel
{
    public static readonly TimeSpan LiveReloadInterval = TimeSpan.FromSeconds(1);

    private DispatcherTimer? _liveTimer;
    private bool _liveChecking;

    /// <summary>On by default; the selftests switch it off to stage a race.</summary>
    public bool LiveReloadEnabled { get; set; } = true;

    /// <summary>How many times changes on disk were applied (selftests).</summary>
    public int LiveReloads { get; private set; }

    /// <summary>A store has an edit that is not on disk yet (a refused or failed save).</summary>
    public bool HasPendingSaves => _projects.HasPending;

    private void StartLiveReload()
    {
        _liveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = LiveReloadInterval };
        _liveTimer.Tick += async (_, _) => await LiveTickAsync();
        _liveTimer.Start();
    }

    /// <summary>
    /// Nothing is reloaded while a project loads, an export or fetch runs, or a dialog is
    /// open: those hold on to the items. The next tick after they finish picks it up.
    /// </summary>
    private bool LiveBusy => IsLoading || IsExporting || IsFetching || IsFetchingAll || _dialogs.IsShowing || ComponentDispatcher.IsThreadModal;

    /// <summary>One check; public for the selftests, which call it to avoid waiting on the timer.</summary>
    public async Task LiveTickAsync()
    {
        var p = Project;
        if (!LiveReloadEnabled || _liveChecking || _bridgeExecuting || p is null || LiveBusy) return;
        _liveChecking = true;
        try
        {
            var check = await _live.CheckAsync(p);
            // A switch or a long operation started meanwhile: forget this check; the next reads again.
            if (!ReferenceEquals(p, Project) || LiveBusy) return;
            foreach (string m in check.Messages) Status.Set(m);   // Set also logs
            if (check.Changes.Count > 0) ApplyExternalChanges(p, check.Changes);
            _live.Commit(check);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Log($"Live reload: {ex.Message}");
        }
        finally
        {
            _liveChecking = false;
        }
    }

    private void ApplyExternalChanges(Project p, List<ExternalChange> changes)
    {
        int added = 0, changed = 0, removed = 0;
        bool keptLocal = false;
        var names = new List<string>();
        foreach (var c in changes)
        {
            names.Add(Path.GetFileName(c.File));
            switch (c)
            {
                case PinsChange pc:
                {
                    var theirs = StoreSnapshot.Of(pc.Items);
                    var m = LiveMerge.Merge(p.Pins, p.Xlsx.Base, pc.Items, LiveMerge.AdoptPin);
                    Replace(p.Pins, m.Items);
                    p.Xlsx.Accept(pc.Fingerprint, theirs);
                    foreach (string w in pc.Warnings) _log.Log(w);
                    Tally(m, Store.Pins);
                    break;
                }
                case AreasChange ac:
                {
                    var theirs = StoreSnapshot.Of(ac.Items);
                    var m = LiveMerge.Merge(p.Areas, p.AreasStore.Base, ac.Items, LiveMerge.AdoptArea);
                    Replace(p.Areas, m.Items);
                    p.AreasStore.Accept(ac.Fingerprint, theirs);
                    Tally(m, Store.Areas);
                    break;
                }
                case PathsChange xc:
                {
                    var theirs = StoreSnapshot.Of(xc.Items);
                    var m = LiveMerge.Merge(p.Paths, p.PathsStore.Base, xc.Items, LiveMerge.AdoptPath);
                    Replace(p.Paths, m.Items);
                    p.PathsStore.Accept(xc.Fingerprint, theirs);
                    Tally(m, Store.Paths);
                    break;
                }
            }
        }

        void Tally<T>(MergeResult<T> m, Store store)
        {
            added += m.Added;
            changed += m.Changed;
            removed += m.Removed;
            keptLocal |= m.KeptLocal;
            if (!m.KeptLocal)
            {
                _projects.MarkInSync(store);
                return;
            }
            // The user's unsaved edits were merged onto the new version: write the result.
            if (_projects.Save(store) is { } failure) Status.Set(failure.Reason);
        }

        string what = string.Join(", ", names);
        if (added == 0 && changed == 0 && removed == 0 && !keptLocal)
        {
            _log.Log($"Reloaded {what}: no changes.");
            return;
        }

        bool selectionGone = RefreshAfterReload(p);
        LiveReloads++;
        string text = $"Reloaded {what} from disk: {added} added, {changed} changed, {removed} removed."
                      + (keptLocal || Editor.IsDirty ? " Unsaved edits kept." : "")
                      + (selectionGone ? " The selected item was removed." : "");
        Status.Set(text);   // Set also logs
    }

    private static void Replace<T>(List<T> list, List<T> items)
    {
        list.Clear();
        list.AddRange(items);
    }

    /// <summary>Selection, form, lists, map and image panel after the items changed in place. True when the selection went.</summary>
    private bool RefreshAfterReload(Project p)
    {
        bool present = Selection switch
        {
            Selection.Pin s => p.Pins.Contains(s.Model),
            Selection.Area s => p.Areas.Contains(s.Model),
            Selection.PathNode s => p.Paths.Contains(s.Path) && s.Path.Nodes.Contains(s.Node),
            _ => true
        };
        if (!present)
        {
            // Removed on disk: no auto-save (there is nothing left to save it into).
            Selection = Selection.None;
            Editor.LoadFrom(null);
        }
        else if (Selection.Item is { } item)
        {
            Editor.Rebase(item);
        }

        var newRows = new List<PinItemViewModel>();
        var newNodes = new List<PathNodeItemViewModel>();
        _syncingLists = true;
        try
        {
            SyncRows(Pins, p.Pins, r => r.Model, m => new PinItemViewModel(m), r => r.RefreshText(), newRows);
            if (Selection is Selection.PathNode pn)
                SyncRows(PathNodes, pn.Path.Nodes, r => r.Node, n => new PathNodeItemViewModel(pn.Path, n), r => r.RefreshText(), newNodes);
            else
                PathNodes.Clear();
        }
        finally
        {
            _syncingLists = false;
        }
        SyncLists();
        OnSelectionPropertiesChanged();
        PushAll();
        _ = Images.ShowAsync(Selection, p);
        _ = LoadRowThumbnailsAsync(p, newRows);
        _ = LoadNodeThumbnailsAsync(newNodes);
        if (!present) SelectionChanged?.Invoke();
        return !present;
    }

    /// <summary>
    /// Makes <paramref name="rows"/> show <paramref name="target"/> in order with the fewest
    /// changes: existing rows are moved (keeping their thumbnails and the list's scroll
    /// position), new ones inserted, and rows for removed items dropped.
    /// </summary>
    private static void SyncRows<TRow, TModel>(ObservableCollection<TRow> rows, IReadOnlyList<TModel> target, Func<TRow, TModel> modelOf,
                                               Func<TModel, TRow> create, Action<TRow> refresh, List<TRow> created) where TModel : class
    {
        for (int i = 0; i < target.Count; i++)
        {
            var m = target[i];
            if (i < rows.Count && ReferenceEquals(modelOf(rows[i]), m))
            {
                refresh(rows[i]);
                continue;
            }
            int j = -1;
            for (int k = i + 1; k < rows.Count; k++)
                if (ReferenceEquals(modelOf(rows[k]), m)) { j = k; break; }
            if (j >= 0)
            {
                rows.Move(j, i);
                refresh(rows[i]);
            }
            else
            {
                var r = create(m);
                rows.Insert(i, r);
                created.Add(r);
            }
        }
        while (rows.Count > target.Count) rows.RemoveAt(rows.Count - 1);
    }

    private async Task LoadRowThumbnailsAsync(Project p, List<PinItemViewModel> rows)
    {
        if (rows.Count == 0) return;
        var thumbs = await Task.WhenAll(rows.Select(r => _thumbs.ThumbnailAsync(p.Images.FirstImage(r.Model.ID))));
        for (int i = 0; i < rows.Count; i++) rows[i].Thumbnail = thumbs[i];
    }
}
