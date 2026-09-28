using ClosedXML.Excel;
using System.Text.Json;
using VMap.Models;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: VMap.MobileExport <source.xlsx> <new-mobile.xlsx>");
    return 2;
}
try
{
    string source = Path.GetFullPath(args[0]), destination = Path.GetFullPath(args[1]);
    if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase) || File.Exists(destination))
        throw new IOException("Choose a new output filename; existing files are never overwritten.");
    string pathsFile = Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileNameWithoutExtension(source) + "_data", "paths.json");
    var paths = File.Exists(pathsFile)
        ? JsonSerializer.Deserialize<List<PathData>>(File.ReadAllBytes(pathsFile)) ?? throw new InvalidDataException("Paths JSON is null.")
        : [];
    using var workbook = new XLWorkbook(source);
    if (workbook.Worksheets.Contains("VMapPaths") && !File.Exists(pathsFile))
        throw new InvalidDataException("This is already a mobile export. Use the original desktop workbook to export again.");
    if (workbook.Worksheets.Count == 0) throw new InvalidDataException("Workbook has no locations worksheet.");
    string[] headers = ["ID", "Title", "Year", "Latitude", "Longitude", "Description", "Info", "Search", "Score", "Sight", "SightLat", "SightLon"];
    for (int c = 0; c < headers.Length; c++)
        if (!string.Equals(workbook.Worksheet(1).Cell(1, c + 1).GetString().Trim(), headers[c], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Expected VMap column: {headers[c]}");
    if (workbook.Worksheets.Contains("VMapPaths")) workbook.Worksheets.Delete("VMapPaths");
    var sheet = workbook.AddWorksheet("VMapPaths");
    string[] pathHeaders = ["PathID", "PathTitle", "Order", "IsRouteNode", .. headers, "SegmentColor"];
    for (int c = 0; c < pathHeaders.Length; c++) sheet.Cell(1, c + 1).Value = pathHeaders[c];
    var ids = new HashSet<string>(StringComparer.Ordinal);
    int row = 2;
    foreach (var path in paths)
    {
        if (string.IsNullOrWhiteSpace(path.ID) || !ids.Add(path.ID)) throw new InvalidDataException("Missing or duplicate path ID.");
        if (path.Nodes is null || path.Nodes.Count == 0) throw new InvalidDataException($"Path {path.ID} has no nodes.");
        for (int order = 0; order < path.Nodes.Count; order++, row++)
        {
            var node = path.Nodes[order];
            if (!double.IsFinite(node.Latitude) || !double.IsFinite(node.Longitude) || Math.Abs(node.Latitude) > 90 || Math.Abs(node.Longitude) > 180)
                throw new InvalidDataException($"Invalid coordinates in path {path.ID}.");
            XLCellValue[] values = [path.ID, path.Title ?? "", order, node.IsRouteNode ? 1 : 0,
                node.ID ?? "", node.Title ?? "", node.Year ?? "", node.Latitude, node.Longitude,
                node.Description ?? "", node.Info ?? "", node.Search ?? "", node.Score ?? "", node.Sight ?? "", node.SightLat, node.SightLon,
                order < path.Nodes.Count - 1 ? SegmentColor(order, path.Nodes.Count - 1) : ""];
            for (int c = 0; c < values.Length; c++) sheet.Cell(row, c + 1).Value = values[c];
        }
    }
    sheet.Row(1).Style.Font.Bold = true;
    // Serialize before creating the destination: source and sidecar remain read-only.
    using var buffer = new MemoryStream();
    workbook.SaveAs(buffer);
    using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
    { buffer.Position = 0; buffer.CopyTo(output); }
    Console.WriteLine($"Exported {paths.Count} paths and {row - 2} path nodes to {destination}");
    return 0;
}

catch (Exception error)
{
    Console.Error.WriteLine($"Export failed: {error.Message}");
    return 1;
}

// Desktop map-layers.js: every consecutive pair, including route nodes, is a
// segment. The first is green, last red; a single segment is yellow.
static string SegmentColor(int index, int count)
{
    double t = count <= 1 ? 0.5 : (double)index / (count - 1);
    int r = t < 0.5 ? (int)Math.Floor(510 * t + 0.5) : 255;
    int g = t < 0.5 ? 255 : (int)Math.Floor(510 * (1 - t) + 0.5);
    return $"#{r:x2}{g:x2}00";
}
