using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using VMap.Models;

namespace VMap.ViewModels;

/// <summary>A PinList row: ID, title and the 34 px thumbnail of the first image.</summary>
public sealed partial class PinItemViewModel(LocationData model) : ObservableObject
{
    public LocationData Model { get; } = model;
    public string? ID => Model.ID;
    public string? Title => Model.Title;

    [ObservableProperty]
    public partial BitmapSource? Thumbnail { get; set; }

    public void RefreshText()
    {
        OnPropertyChanged(nameof(ID));
        OnPropertyChanged(nameof(Title));
    }
}

/// <summary>A PathNodeList row: title and thumbnail, in path order.</summary>
public sealed partial class PathNodeItemViewModel(PathData path, LocationData node) : ObservableObject
{
    public PathData Path { get; } = path;
    public LocationData Node { get; } = node;
    public string? Title => Node.Title;

    [ObservableProperty]
    public partial BitmapSource? Thumbnail { get; set; }

    public void RefreshText() => OnPropertyChanged(nameof(Title));
}
