using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using VMap.Domain;
using VMap.Imaging;

namespace VMap.ViewModels;

public enum ImagePanelMode
{
    /// <summary>A pin or a normal area: one editable 160x160 slot.</summary>
    Single,
    /// <summary>A path node or a TL area: a read-only grid of square crops, two per row.</summary>
    Grid
}

/// <summary>
/// The image area of the sidebar, derived purely from the selection (videoMap cs:1210-1351):
///  - pin / normal area: the first (oldest) image of that ID;
///  - path node: the first image of every spreadsheet pin inside the first area containing
///    the node (TL areas included, uncapped, spreadsheet order); a route node shows nothing;
///  - TL area: the first image of every pin inside it — a preview of its export page;
///  - nothing selected: the empty single slot.
/// The empty states carry no hint text (docs Appendix A).
/// </summary>
public sealed partial class ImagePanelViewModel(ThumbnailCache cache) : ObservableObject
{
    private int _generation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSingle), nameof(IsGrid))]
    public partial ImagePanelMode Mode { get; private set; } = ImagePanelMode.Single;

    public bool IsSingle => Mode == ImagePanelMode.Single;
    public bool IsGrid => Mode == ImagePanelMode.Grid;

    public ObservableCollection<BitmapSource> SingleImages { get; } = [];
    public ObservableCollection<BitmapSource> GridImages { get; } = [];

    /// <summary>Completes when the latest <see cref="ShowAsync"/> has filled the panel.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    public Task ShowAsync(Selection selection, Project? project)
    {
        int gen = ++_generation;
        SingleImages.Clear();
        GridImages.Clear();
        Mode = selection switch
        {
            Selection.PathNode => ImagePanelMode.Grid,
            Selection.Area { Model.IsTL: true } => ImagePanelMode.Grid,
            _ => ImagePanelMode.Single
        };
        return Loaded = FillAsync(gen, selection, project);
    }

    private async Task FillAsync(int gen, Selection selection, Project? project)
    {
        if (project is null) return;
        switch (selection)
        {
            case Selection.Pin or Selection.Area { Model.IsTL: false }:
                var img = await cache.PanelImageAsync(project.Images.FirstImage(selection.Item!.ID));
                if (gen == _generation && img is not null) SingleImages.Add(img);
                break;

            case Selection.PathNode pn when !pn.Node.IsRouteNode:
                var area = AreaGeometry.FirstContaining(project.Areas, pn.Node.Latitude, pn.Node.Longitude, includeTl: true);
                if (area is not null) await FillGridAsync(gen, area, project);
                break;

            case Selection.Area { Model.IsTL: true } tl:
                await FillGridAsync(gen, tl.Model, project);
                break;
        }
    }

    private async Task FillGridAsync(int gen, Models.AreaData area, Project project)
    {
        var files = project.Pins
            .Where(p => AreaGeometry.Contains(area, p.Latitude, p.Longitude))
            .Select(p => project.Images.FirstImage(p.ID))
            .Where(f => f is not null)
            .ToList();
        var crops = await Task.WhenAll(files.Select(f => cache.SquareCropAsync(f)));
        if (gen != _generation) return;
        foreach (var c in crops)
            if (c is not null) GridImages.Add(c);
    }
}
