using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using VMap.Domain;
using VMap.Models;
using VMap.Persistence;
using VMap.Services;

namespace VMap.ViewModels;

// Paths, path nodes and route nodes (docs §6 B-36..B-48; videoMap cs:1695-2073).
public sealed partial class MainViewModel
{
    private const double PathStepMetres = 100.0;

    private readonly Random _rng = new();
    private LocationData? _copiedNode;
    private string? _copiedNodeSourceId;

    /// <summary>A copied path pin can be pasted (Copy Pin); cleared on project switch.</summary>
    public bool HasCopiedPin => _copiedNode is not null;

    /// <summary>An unreadable paths.json switches path edits off, so it is never overwritten.</summary>
    private bool PathsLocked(Project p)
    {
        if (!p.PathsStore.IsPoisoned) return false;
        Status.Set("paths.json could not be read; path edits are off.");
        _map.PushPaths(p.Paths);   // undo anything the page already moved
        return true;
    }

    private static string ThisYear() => DateTime.Now.Year.ToString(CultureInfo.InvariantCulture);

    private LocationData NewNode(Project p, string title, double lat, double lng, bool isRoute = false) => new()
    {
        ID = IdAllocator.NextNodeId(p.Paths, p.Images.IdsWithImages()),
        Title = title,
        Latitude = lat,
        Longitude = lng,
        Score = "0",
        Year = ThisYear(),
        IsRouteNode = isRoute
    };

    /// <summary>Saves paths.json, redraws the paths and re-applies the real selection.</summary>
    private SaveFailure? SavePathsAndRedraw(Project p)
    {
        var failure = _projects.Save(Store.Paths);
        _map.PushPaths(p.Paths);
        _map.PushSelection(Selection, recenter: false);
        RefreshPathNodeList();
        return failure;
    }

    private void RefreshPathNodeList()
    {
        _syncingLists = true;
        try
        {
            PathNodes.Clear();
            if (Selection is Selection.PathNode pn)
            {
                foreach (var n in pn.Path.Nodes) PathNodes.Add(new PathNodeItemViewModel(pn.Path, n));
                SelectedPathNodeItem = PathNodes.FirstOrDefault(r => ReferenceEquals(r.Node, pn.Node));
                _ = LoadNodeThumbnailsAsync(PathNodes.ToList());
            }
        }
        finally
        {
            _syncingLists = false;
        }
    }

    /// <summary>
    /// New Path: "Path Start" at the click and "Path Point" 100 m away in a random
    /// direction, so there is always a line to click (cs:1691-1694). Not selected.
    /// </summary>
    private void CreatePath(double lat, double lng)
    {
        var p = Project;
        if (p is null) { Status.Set("No project open."); return; }
        if (PathsLocked(p)) return;
        AutoSave();
        var path = new PathData { ID = IdAllocator.NextPathId(p.Paths), Title = "New Path" };
        path.Nodes.Add(NewNode(p, "Path Start", lat, lng));
        p.Paths.Add(path);   // so the second node's ID counts the first
        var second = PathMath.Offset(lat, lng, PathStepMetres, _rng);
        path.Nodes.Add(NewNode(p, "Path Point", second.Lat, second.Lng));
        var failure = SavePathsAndRedraw(p);
        Status.Set(failure?.Reason ?? $"Added path {path.ID}.");
    }

    /// <summary>Extend Path from an END node: a new "Path Point" 100 m away becomes the new end, selected.</summary>
    private void ExtendPath(string? pathId, string? nodeId)
    {
        var p = Project;
        var path = p?.FindPath(pathId);
        if (p is null || path is null || path.Nodes.Count == 0 || PathsLocked(p)) return;
        int idx = path.Nodes.FindIndex(n => n.ID == nodeId);
        if (idx < 0) return;
        bool first = idx == 0, last = idx == path.Nodes.Count - 1;
        if (!first && !last) { Status.Set("Only the start or end of a path can be extended."); return; }
        AutoSave();
        var at = PathMath.Offset(path.Nodes[idx].Latitude, path.Nodes[idx].Longitude, PathStepMetres, _rng);
        var node = NewNode(p, "Path Point", at.Lat, at.Lng);
        if (last) path.Nodes.Add(node);
        else path.Nodes.Insert(0, node);
        var failure = _projects.Save(Store.Paths);
        _map.PushPaths(p.Paths);
        Select(new Selection.PathNode(path, node), recenter: false);   // highlight in place, no recentre
        RefreshPathNodeList();
        Status.Set(failure?.Reason ?? $"Extended path {path.ID}.");
    }

    /// <summary>
    /// The segment to insert into: the one the user right-clicked (segIndex from the
    /// page), else the nearest to the point (cs:1924-1938). The nearest-segment guess can
    /// pick the wrong one where a path crosses itself (docs §9 F-20).
    /// </summary>
    private static int SegmentFor(PathData path, double lat, double lng, int? segIndex) =>
        segIndex is { } s && s >= 0 && s < path.Nodes.Count - 1 ? s : PathMath.NearestSegment(path.Nodes, lat, lng);

    /// <summary>Insert Pin / Add Route Node at the clicked point, between the segment's two nodes; selected.</summary>
    private void InsertNode(string? pathId, double lat, double lng, int? segIndex, bool isRoute)
    {
        var p = Project;
        var path = p?.FindPath(pathId);
        if (p is null || path is null || path.Nodes.Count < 2 || PathsLocked(p)) return;
        AutoSave();
        int seg = SegmentFor(path, lat, lng, segIndex);
        var node = NewNode(p, isRoute ? "Route Node" : "Path Point", lat, lng, isRoute);
        path.Nodes.Insert(seg + 1, node);
        var failure = _projects.Save(Store.Paths);
        _map.PushPaths(p.Paths);
        Select(new Selection.PathNode(path, node), recenter: false);
        RefreshPathNodeList();
        Status.Set(failure?.Reason ?? $"Inserted {(isRoute ? "route node" : "node")} {node.ID} into {path.ID}.");
    }

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private void CopyPin()
    {
        if (Selection is not Selection.PathNode pn) { Status.Set("No path pin selected."); return; }
        AutoSave();   // the copy reflects what is on screen
        _copiedNode = new LocationData();
        _copiedNode.CopyFieldsFrom(pn.Node);   // includes IsRouteNode, which videoMap dropped (F-19)
        _copiedNodeSourceId = pn.Node.ID;
        _map.PushPastePinAvailable(true);
        Status.Set($"Copied path pin {pn.Node.ID}.");
    }

    /// <summary>
    /// Paste Pin: a copy of the copied pin at the clicked point (its position is the click,
    /// not the original's), with a new ID and copies of its images. Selected.
    /// </summary>
    private void PasteNode(string? pathId, double lat, double lng, int? segIndex)
    {
        var p = Project;
        var path = p?.FindPath(pathId);
        if (_copiedNode is null) { Status.Set("No pin copied."); return; }
        if (p is null || path is null || path.Nodes.Count < 2 || PathsLocked(p)) return;
        AutoSave();
        int seg = SegmentFor(path, lat, lng, segIndex);
        var node = NewNode(p, _copiedNode.Title ?? "", lat, lng);
        node.CopyFieldsFrom(_copiedNode);
        node.Latitude = lat;
        node.Longitude = lng;
        path.Nodes.Insert(seg + 1, node);
        int copied = _copiedNodeSourceId is null ? 0 : p.Images.CopyImages(_copiedNodeSourceId, node.ID!, DateTime.Now);
        var failure = _projects.Save(Store.Paths);
        _map.PushPaths(p.Paths);
        Select(new Selection.PathNode(path, node), recenter: false);
        RefreshPathNodeList();
        Status.Set(failure?.Reason ?? $"Pasted {node.ID} into {path.ID}" + (copied > 0 ? $" with {copied} image(s)." : "."));
    }

    /// <summary>
    /// A node was dragged. A node can be pressed and dragged in one motion while something
    /// else is selected: that item is auto-saved first and the node becomes the selection
    /// (cs:271-297); then only the coordinates field is re-baselined (docs §9 F-06).
    /// </summary>
    private void MoveNode(string? pathId, string? nodeId, double lat, double lng)
    {
        var p = Project;
        var path = p?.FindPath(pathId);
        var node = path?.Nodes.FirstOrDefault(n => n.ID == nodeId);
        if (p is null || path is null || node is null || PathsLocked(p)) return;
        Select(new Selection.PathNode(path, node), recenter: false);   // no-op when already selected
        node.Latitude = lat;
        node.Longitude = lng;
        var failure = SavePathsAndRedraw(p);
        Editor.SetCoordinatesFromMove(lat, lng);
        Status.Set(failure?.Reason ?? $"Moved {node.ID}.");
    }

    private void DeletePath(PathData path)
    {
        var p = Project;
        if (p is null || PathsLocked(p)) return;
        p.Paths.Remove(path);
        foreach (var n in path.Nodes) MoveImagesIfUnused(p, n.ID);
        if (Selection is Selection.PathNode pn && ReferenceEquals(pn.Path, path)) ClearSelection();
        var failure = SavePathsAndRedraw(p);
        Status.Set(failure?.Reason ?? $"Deleted path {path.ID}.");
    }

    /// <summary>
    /// Removes one node; a path left with fewer than two nodes is removed entirely, since
    /// it would have no line to click (cs:1833-1838). If the node was selected, the
    /// selection moves to the node now in its place; otherwise the selection is kept —
    /// videoMap moved the highlight to this path regardless (docs §9 F-21).
    /// </summary>
    private void DeleteNode(PathData path, LocationData node)
    {
        var p = Project;
        if (p is null || PathsLocked(p)) return;
        if (path.Nodes.Count <= 2)
        {
            DeletePath(path);
            return;
        }
        int idx = path.Nodes.IndexOf(node);
        if (idx < 0) return;
        bool wasSelected = Selection is Selection.PathNode pn && ReferenceEquals(pn.Node, node);
        path.Nodes.RemoveAt(idx);
        MoveImagesIfUnused(p, node.ID);
        if (wasSelected)
        {
            // The deleted node's form is discarded, not auto-saved into its neighbour.
            Selection = Selection.None;
            Editor.LoadFrom(null);
            Select(new Selection.PathNode(path, path.Nodes[Math.Min(idx, path.Nodes.Count - 1)]), recenter: false);
        }
        var failure = SavePathsAndRedraw(p);
        Status.Set(failure?.Reason ?? $"Deleted {node.ID} from {path.ID}.");
    }

    private static void MoveImagesIfUnused(Project p, string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        bool stillUsed = p.Pins.Any(o => o.ID == id) || p.Areas.Any(o => o.ID == id) || p.Paths.Any(pa => pa.Nodes.Any(n => n.ID == id));
        if (!stillUsed) p.Images.MoveAllToDeleted(id);
    }
}
