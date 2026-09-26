using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VMap.Models;

namespace VMap.ViewModels;

/// <summary>
/// The nine form fields (videoMap xaml:325-428). Loading fills them from the selected
/// item (cs:1117-1129). Coordinates show "lat, lng" in invariant full precision, and the
/// sight field is blank when both of its values are 0.
/// </summary>
public sealed partial class EditorViewModel : ObservableObject
{
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Score { get; set; } = "";
    [ObservableProperty] public partial string Year { get; set; } = "";
    [ObservableProperty] public partial string Coordinates { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial string Info { get; set; } = "";
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string SightTitle { get; set; } = "";
    [ObservableProperty] public partial string SightCoordinates { get; set; } = "";

    public void LoadFrom(LocationData? item)
    {
        Title = item?.Title ?? "";
        Score = item?.Score ?? "";
        Year = item?.Year ?? "";
        Coordinates = item is null ? "" : FormatCoordinates(item.Latitude, item.Longitude);
        Description = item?.Description ?? "";
        Info = item?.Info ?? "";
        Search = item?.Search ?? "";
        SightTitle = item?.Sight ?? "";
        SightCoordinates = item is null || (item.SightLat == 0 && item.SightLon == 0) ? "" : FormatCoordinates(item.SightLat, item.SightLon);
    }

    /// <summary>Shortest round-trip text, invariant: the same digits videoMap showed on this UK machine.</summary>
    public static string FormatCoordinates(double lat, double lng) =>
        lat.ToString(CultureInfo.InvariantCulture) + ", " + lng.ToString(CultureInfo.InvariantCulture);

    public string[] Fields() => [Title, Score, Year, Description, Info, Search, Coordinates, SightTitle, SightCoordinates];
}
