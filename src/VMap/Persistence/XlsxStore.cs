using System.Globalization;
using ClosedXML.Excel;
using VMap.Domain;
using VMap.Models;

namespace VMap.Persistence;

/// <summary>
/// The pins spreadsheet, in videoMap's exact layout (cs:1045-1115, docs §4.2):
/// one sheet "Locations", header A1:L1 bold with fill #E8FF47, columns read BY POSITION.
/// Text columns A B C F G H I J; number columns D E K L.
/// </summary>
public sealed class XlsxStore(string path)
{
    public static readonly string[] Headers =
        ["ID", "Title", "Year", "Latitude", "Longitude", "Description", "Info", "Search", "Score", "Sight", "SightLat", "SightLon"];

    public const string SheetName = "Locations";
    public const string HeaderFill = "#E8FF47";

    private FileFingerprint? _known;

    public string FilePath { get; } = path;

    /// <summary>The file's content as VMap last read or wrote it.</summary>
    public FileFingerprint? Known => _known;

    /// <summary>The pins as VMap last read or wrote them: the base of a live-reload merge.</summary>
    public StoreSnapshot Base { get; private set; } = StoreSnapshot.Empty;

    /// <summary>Live reload took the file's version <paramref name="fingerprint"/> (whose pins are <paramref name="theirs"/>).</summary>
    public void Accept(FileFingerprint fingerprint, StoreSnapshot theirs)
    {
        _known = fingerprint;
        Base = theirs;
    }

    /// <summary>Reads the pins. Opens shared-read, so a copy open in Excel still loads.</summary>
    public List<LocationData> Load(List<string> warnings, IProgress<int>? progress = null)
    {
        byte[] bytes;
        using (var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var ms = new MemoryStream())
        {
            fs.CopyTo(ms);
            bytes = ms.ToArray();
        }
        var pins = Parse(bytes, warnings, progress);
        _known = FileFingerprint.Of(bytes);
        Base = StoreSnapshot.Of(pins);
        return pins;
    }

    public static List<LocationData> Parse(byte[] bytes, List<string> warnings, IProgress<int>? progress = null)
    {
        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        var used = ws.RangeUsed();
        if (used is null) return [];   // an empty sheet (videoMap threw here)

        // As videoMap: rows after the first USED row; cells relative to the used range.
        var rows = used.RowsUsed().Skip(1).ToList();
        var list = new List<LocationData>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            int rowNo = r.RowNumber();
            list.Add(new LocationData
            {
                ID = Text(r.Cell(1)).Trim(),
                Title = Text(r.Cell(2)),
                Year = Text(r.Cell(3)),
                Latitude = Number(r.Cell(4), rowNo, "Latitude", warnings),
                Longitude = Number(r.Cell(5), rowNo, "Longitude", warnings),
                Description = Text(r.Cell(6)),
                Info = Text(r.Cell(7)),
                Search = Text(r.Cell(8)),
                Score = Text(r.Cell(9)),
                Sight = Text(r.Cell(10)),
                SightLat = Number(r.Cell(11), rowNo, "SightLat", warnings),
                SightLon = Number(r.Cell(12), rowNo, "SightLon", warnings)
            });
            progress?.Report((int)((i + 1.0) / rows.Count * 100));
        }
        return list;
    }

    private static string Text(IXLCell c) => c.GetValue<string>();

    // A null text field is written as a blank cell, as videoMap's writes came out.
    private static XLCellValue Cell(string? text) => text is null ? Blank.Value : text;

    /// <summary>
    /// Tolerant numbers: blank is 0, and text is parsed invariant, then with the current
    /// culture, otherwise 0 plus a warning. videoMap's GetValue&lt;double&gt; failed the
    /// whole load on one bad cell.
    /// </summary>
    private static double Number(IXLCell c, int row, string column, List<string> warnings)
    {
        var v = c.Value;
        if (v.IsBlank) return 0;
        if (v.IsNumber) return v.GetNumber();
        string s = v.ToString(CultureInfo.InvariantCulture).Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d)) return d;
        warnings.Add($"Row {row} {column}: '{s}' is not a number; read as 0.");
        return 0;
    }

    public static byte[] Serialize(IReadOnlyList<LocationData> pins)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(SheetName);
        for (int i = 0; i < Headers.Length; i++)
        {
            var h = ws.Cell(1, i + 1);
            h.Value = Headers[i];
            h.Style.Font.Bold = true;
            h.Style.Fill.BackgroundColor = XLColor.FromHtml(HeaderFill);
        }
        for (int i = 0; i < pins.Count; i++)
        {
            var l = pins[i];
            int r = i + 2;
            ws.Cell(r, 1).Value = Cell(l.ID);
            ws.Cell(r, 2).Value = Cell(l.Title);
            ws.Cell(r, 3).Value = Cell(l.Year);
            ws.Cell(r, 4).Value = l.Latitude;
            ws.Cell(r, 5).Value = l.Longitude;
            ws.Cell(r, 6).Value = Cell(l.Description);
            ws.Cell(r, 7).Value = Cell(l.Info);
            ws.Cell(r, 8).Value = Cell(l.Search);
            ws.Cell(r, 9).Value = Cell(l.Score);
            ws.Cell(r, 10).Value = Cell(l.Sight);
            ws.Cell(r, 11).Value = l.SightLat;
            ws.Cell(r, 12).Value = l.SightLon;
        }
        ws.Columns().AdjustToContents();
        // SaveAs(Stream): SaveAs(path) derives the package type from the extension and
        // throws for anything but .xlsx/.xlsm/.xltx/.xltm, so a temp name can't be used there.
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Rewrites the whole workbook atomically. Refused if the file changed on disk.</summary>
    public SaveFailure? Save(IReadOnlyList<LocationData> pins)
    {
        string name = Path.GetFileName(FilePath);
        try
        {
            if (FileFingerprint.OfFile(FilePath) != _known) return new SaveFailure($"{name} changed on disk; not saved.");
            byte[] bytes = Serialize(pins);
            AtomicFile.WriteAllBytes(FilePath, bytes);
            _known = FileFingerprint.Of(bytes);
            Base = StoreSnapshot.Of(pins);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SaveFailure(IsLocked(ex) ? $"Save failed: {name} is locked." : $"Save failed: {name}: {ex.Message}");
        }
    }

    private static bool IsLocked(Exception ex) => ex is IOException io && (io.HResult & 0xFFFF) is 32 or 33;
}
