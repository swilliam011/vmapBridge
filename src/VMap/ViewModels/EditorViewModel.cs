using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VMap.Models;

namespace VMap.ViewModels;

/// <summary>
/// The nine form fields (videoMap xaml:325-428). Loading fills them from the selected
/// item (cs:1117-1129): coordinates as "lat, lng" in invariant full precision, and the
/// sight field blank when both of its values are 0. A per-field baseline taken at load
/// (or save) decides whether the form is dirty (cs:1141-1157).
/// </summary>
public sealed partial class EditorViewModel : ObservableObject
{
    private const int CoordinatesField = 6;

    private string[]? _baseline;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Score { get; set; } = "";
    [ObservableProperty] public partial string Year { get; set; } = "";
    [ObservableProperty] public partial string Coordinates { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial string Info { get; set; } = "";
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string SightTitle { get; set; } = "";
    [ObservableProperty] public partial string SightCoordinates { get; set; } = "";

    /// <summary>How many times the form was (re)filled; the selftests use it.</summary>
    public int LoadCount { get; private set; }

    public void LoadFrom(LocationData? item)
    {
        LoadCount++;
        Title = item?.Title ?? "";
        Score = item?.Score ?? "";
        Year = item?.Year ?? "";
        Coordinates = item is null ? "" : FormatCoordinates(item.Latitude, item.Longitude);
        Description = item?.Description ?? "";
        Info = item?.Info ?? "";
        Search = item?.Search ?? "";
        SightTitle = item?.Sight ?? "";
        SightCoordinates = item is null || (item.SightLat == 0 && item.SightLon == 0) ? "" : FormatCoordinates(item.SightLat, item.SightLon);
        _baseline = item is null ? null : Fields();
    }

    /// <summary>Order as videoMap's fingerprint: Title, Score, Year, Desc, Info, Search, Coordinates, Sight, SightGPS.</summary>
    public string[] Fields() => [Title, Score, Year, Description, Info, Search, Coordinates, SightTitle, SightCoordinates];

    public bool IsDirty => _baseline is not null && !_baseline.AsSpan().SequenceEqual(Fields());

    public void Rebaseline() => _baseline = Fields();

    /// <summary>
    /// The item changed on disk (live reload): every field the user has not touched shows
    /// the new value, and every field they have edited keeps their text, still dirty, so
    /// the next save writes it over the new version.
    /// </summary>
    public void Rebase(LocationData item)
    {
        if (_baseline is null)
        {
            LoadFrom(item);
            return;
        }
        string[] fresh = FieldsOf(item);
        string[] now = Fields();
        for (int i = 0; i < fresh.Length; i++)
            if (now[i] == _baseline[i]) SetField(i, fresh[i]);
        _baseline = fresh;
    }

    private static string[] FieldsOf(LocationData item) =>
    [
        item.Title ?? "", item.Score ?? "", item.Year ?? "", item.Description ?? "", item.Info ?? "", item.Search ?? "",
        FormatCoordinates(item.Latitude, item.Longitude), item.Sight ?? "",
        item.SightLat == 0 && item.SightLon == 0 ? "" : FormatCoordinates(item.SightLat, item.SightLon)
    ];

    private void SetField(int index, string value)
    {
        switch (index)
        {
            case 0: Title = value; break;
            case 1: Score = value; break;
            case 2: Year = value; break;
            case 3: Description = value; break;
            case 4: Info = value; break;
            case 5: Search = value; break;
            case 6: Coordinates = value; break;
            case 7: SightTitle = value; break;
            default: SightCoordinates = value; break;
        }
    }

    /// <summary>
    /// A drag moved the item: show and baseline ONLY the new coordinates, so other
    /// fields typed but not yet saved stay dirty. videoMap re-baselined the whole form
    /// here and silently dropped those edits (docs §9 F-06).
    /// </summary>
    public void SetCoordinatesFromMove(double lat, double lng)
    {
        Coordinates = FormatCoordinates(lat, lng);
        if (_baseline is not null) _baseline[CoordinatesField] = Coordinates;
    }

    /// <summary>
    /// Copies the form into <paramref name="item"/> (cs:1429-1435). The text fields always
    /// apply. Coordinates apply only when both parts parse; otherwise the stored values
    /// are kept, the field is reset to them, and the error is returned. A sight field with
    /// no comma (for example empty) clears the sight to 0,0, as videoMap did.
    /// </summary>
    public string? ApplyTo(LocationData item)
    {
        item.Title = Title;
        item.Score = Score;
        item.Year = Year;
        item.Description = Description;
        item.Info = Info;
        item.Search = Search;
        item.Sight = SightTitle;

        string? error = null;
        switch (ParseCoordinates(Coordinates))
        {
            case (true, var lat, var lng):
                item.Latitude = lat;
                item.Longitude = lng;
                break;
            default:
                error = $"Coordinates not understood: '{Coordinates.Trim()}'.";
                Coordinates = FormatCoordinates(item.Latitude, item.Longitude);
                break;
        }

        string sight = StripBrackets(SightCoordinates);
        if (!sight.Contains(','))
        {
            item.SightLat = 0;
            item.SightLon = 0;
        }
        else if (ParseCoordinates(sight) is (true, var slat, var slng))
        {
            item.SightLat = slat;
            item.SightLon = slng;
        }
        else
        {
            error ??= $"Sight GPS not understood: '{SightCoordinates.Trim()}'.";
            SightCoordinates = item.SightLat == 0 && item.SightLon == 0 ? "" : FormatCoordinates(item.SightLat, item.SightLon);
        }
        return error;
    }

    /// <summary>Shortest round-trip text, invariant: the same digits videoMap showed on this UK machine.</summary>
    public static string FormatCoordinates(double lat, double lng) =>
        lat.ToString(CultureInfo.InvariantCulture) + ", " + lng.ToString(CultureInfo.InvariantCulture);

    /// <summary>"lat, lng", optionally wrapped in () or []; each part invariant first, then the current culture.</summary>
    public static (bool Ok, double Lat, double Lng) ParseCoordinates(string text)
    {
        var parts = StripBrackets(text).Split(',');
        if (parts.Length < 2) return (false, 0, 0);   // videoMap used the first two parts
        return Number(parts[0]) is { } lat && Number(parts[1]) is { } lng && Math.Abs(lat) <= 90 && Math.Abs(lng) <= 180
            ? (true, lat, lng)
            : (false, 0, 0);
    }

    private static double? Number(string s)
    {
        s = s.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d)) return d;
        return null;
    }

    private static string StripBrackets(string text)
    {
        string t = text.Trim();
        if (t.Length >= 2 && ((t[0] == '(' && t[^1] == ')') || (t[0] == '[' && t[^1] == ']'))) t = t[1..^1].Trim();
        return t;
    }
}
