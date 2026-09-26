using System.Globalization;
using System.Text;
using VMap.Models;

namespace VMap.Domain;

/// <summary>ID rules for CSV imports (docs §6 A-13, A-14).</summary>
public static class CsvImport
{
    /// <summary>
    /// File import (a new project): the CSV's IDs are kept, but a blank or repeated ID gets
    /// the next number after the largest in use, counting IDs that still have images in
    /// the target's sidecar. videoMap kept blank and duplicate IDs, and those pins then
    /// shared image files and selected ambiguously (docs §9 F-13).
    /// </summary>
    public static int FixIds(List<LocationData> rows, IEnumerable<string> imageIds)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var needs = new List<LocationData>();
        foreach (var r in rows)
        {
            string id = (r.ID ?? "").Trim();
            if (id.Length == 0 || !seen.Add(id)) needs.Add(r);
            else r.ID = id;
        }
        int max = rows.Except(needs).Select(r => AsInt(r.ID)).Concat(imageIds.Select(AsInt)).DefaultIfEmpty(0).Max();
        foreach (var r in needs) r.ID = (++max).ToString(CultureInfo.InvariantCulture);
        return needs.Count;
    }

    /// <summary>Clipboard import (append): every row gets a fresh ID after the project's largest (cs:2131-2132).</summary>
    public static void Renumber(List<LocationData> rows, IEnumerable<LocationData> existing, IEnumerable<string> imageIds)
    {
        int max = existing.Select(p => AsInt(p.ID)).Concat(imageIds.Select(AsInt)).DefaultIfEmpty(0).Max();
        foreach (var r in rows) r.ID = (++max).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Reads a CSV even while Excel has it open; BOM-aware, UTF-8 by default.</summary>
    public static string ReadText(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static int AsInt(string? s) => int.TryParse(s, out int v) && v > 0 ? v : 0;
}
