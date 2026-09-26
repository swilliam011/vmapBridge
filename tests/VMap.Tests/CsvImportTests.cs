using VMap.Domain;
using VMap.Models;

namespace VMap.Tests;

/// <summary>M7: CSV import ID rules (docs §6 A-13, A-14; §9 F-13).</summary>
public sealed class CsvImportTests
{
    private static List<LocationData> Rows(params string?[] ids) => ids.Select(i => new LocationData { ID = i }).ToList();

    [Fact]
    public void FixIds_KeepsIds_ReplacesBlankAndDuplicatesAfterTheMax()
    {
        var rows = Rows("7", "", "7", "3", "10", null, " 3 ");
        int changed = CsvImport.FixIds(rows, []);
        Assert.Equal(4, changed);
        Assert.Equal(["7", "11", "12", "3", "10", "13", "14"], rows.Select(r => r.ID));
    }

    [Fact]
    public void FixIds_CountsImageIdsInTheTargetSidecar()
    {
        var rows = Rows("1", "");
        CsvImport.FixIds(rows, ["40", "A2", "PN9"]);
        Assert.Equal("41", rows[1].ID);
    }

    [Fact]
    public void Renumber_FollowsTheProjectAndItsImages()
    {
        var rows = Rows("1", "2", "");
        CsvImport.Renumber(rows, Rows("5", "x", "12"), ["20"]);
        Assert.Equal(["21", "22", "23"], rows.Select(r => r.ID));
    }
}
