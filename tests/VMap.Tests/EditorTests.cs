using VMap.Models;
using VMap.ViewModels;

namespace VMap.Tests;

/// <summary>M3: the form's parse, apply and dirty rules (docs §6 A-37, A-40, B-19; §9 F-06).</summary>
public sealed class EditorTests
{
    [Theory]
    [InlineData("51.5007, -0.1246", 51.5007, -0.1246)]
    [InlineData("(51.5007, -0.1246)", 51.5007, -0.1246)]
    [InlineData("[51.5, -0.1]", 51.5, -0.1)]
    [InlineData("51.5,-0.1,12", 51.5, -0.1)]          // extra parts ignored, as videoMap
    [InlineData("  51.5 ,  -0.1  ", 51.5, -0.1)]
    public void ParseCoordinates_Accepts(string text, double lat, double lng)
    {
        var (ok, la, ln) = EditorViewModel.ParseCoordinates(text);
        Assert.True(ok);
        Assert.Equal(lat, la);
        Assert.Equal(lng, ln);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("51.5")]
    [InlineData("x, y")]
    [InlineData("95, 10")]      // out of range
    [InlineData("")]
    public void ParseCoordinates_Rejects(string text) => Assert.False(EditorViewModel.ParseCoordinates(text).Ok);

    [Fact]
    public void Load_ShowsInvariantCoordinates_AndBlankSightAtZero()
    {
        var e = new EditorViewModel();
        e.LoadFrom(new LocationData { Title = "T", Latitude = 51.513790426758206, Longitude = -0.0912, SightLat = 0, SightLon = 0 });
        Assert.Equal("51.513790426758206, -0.0912", e.Coordinates);
        Assert.Equal("", e.SightCoordinates);
        Assert.False(e.IsDirty);
        e.Title = "U";
        Assert.True(e.IsDirty);
    }

    [Fact]
    public void Apply_CopiesFields_BadCoordinatesKeepStoredValue()
    {
        var item = new LocationData { Latitude = 1, Longitude = 2, SightLat = 3, SightLon = 4 };
        var e = new EditorViewModel();
        e.LoadFrom(item);
        e.Title = "New";
        e.Coordinates = "not coords";
        e.SightCoordinates = "";
        string? error = e.ApplyTo(item);
        Assert.NotNull(error);
        Assert.Equal("New", item.Title);
        Assert.Equal(1, item.Latitude);
        Assert.Equal("1, 2", e.Coordinates);          // the field shows what is stored
        Assert.Equal(0, item.SightLat);               // no comma clears the sight (videoMap)
        Assert.Equal(0, item.SightLon);
    }

    [Fact]
    public void MoveRebaselinesOnlyCoordinates()
    {
        var e = new EditorViewModel();
        e.LoadFrom(new LocationData { Title = "T", Latitude = 1, Longitude = 2 });
        e.Title = "typed but not saved";
        e.SetCoordinatesFromMove(5, 6);
        Assert.Equal("5, 6", e.Coordinates);
        Assert.True(e.IsDirty);                        // the typed title is still pending
        e.Title = "T";
        Assert.False(e.IsDirty);                       // and the move itself is not an edit
    }
}
