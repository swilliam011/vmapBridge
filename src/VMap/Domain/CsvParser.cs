using System.Globalization;
using System.Text;
using VMap.Models;

namespace VMap.Domain;

/// <summary>
/// CSV import (docs §6 A-15). RFC 4180 quoting ("" escapes, quoted commas and line
/// breaks) plus the leniencies videoMap's hand parser had and that real imports rely on.
/// The main source is LLM output from the Prompt Builder, which often has blank lines
/// and spaces after commas.
///  - Records that are empty, or whose fields are all blank after trimming, are skipped.
///  - Every field is trimmed, including whitespace outside a quoted field.
///  - Header names have quotes stripped and are trimmed; matching is case-insensitive
///    and the last duplicate wins.
///  - LF, CRLF and CR line endings are accepted, and a UTF-8 BOM is ignored.
///  - Numbers are parsed invariant, then with the current culture, otherwise 0.
/// </summary>
public static class CsvParser
{
    public static List<List<string>> ParseRecords(string text)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false, fieldQuoted = false;
        int i = 0;
        if (text.Length > 0 && text[0] == '﻿') i = 1;

        void EndField()
        {
            record.Add(field.ToString().Trim());
            field.Clear();
            fieldQuoted = false;
        }

        void EndRecord()
        {
            EndField();
            if (record.Any(f => f.Length > 0)) records.Add(record);
            record = [];
        }

        for (; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
                continue;
            }

            switch (c)
            {
                case '"' when !fieldQuoted && field.ToString().Trim().Length == 0:
                    // Opening quote, possibly after stray spaces: those spaces are not content.
                    field.Clear();
                    inQuotes = true;
                    fieldQuoted = true;
                    break;
                case ',':
                    EndField();
                    break;
                case '\r':
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    EndRecord();
                    break;
                case '\n':
                    EndRecord();
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }
        if (field.Length > 0 || record.Count > 0) EndRecord();
        return records;
    }

    public static List<LocationData> ParseLocations(string text, IProgress<int>? progress = null)
    {
        var records = ParseRecords(text);
        var list = new List<LocationData>();
        if (records.Count < 2) return list;

        var headers = records[0].Select(h => h.Replace("\"", "").Trim()).ToList();
        for (int r = 1; r < records.Count; r++)
        {
            var values = records[r];
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int j = 0; j < headers.Count && j < values.Count; j++) d[headers[j]] = values[j];
            string Get(string name) => d.GetValueOrDefault(name, "");
            list.Add(new LocationData
            {
                ID = Get("ID").Trim(),
                Title = Get("Title"),
                Year = Get("Year"),
                Latitude = Number(Get("Latitude")),
                Longitude = Number(Get("Longitude")),
                Description = Get("Description"),
                Info = Get("Info"),
                Search = Get("Search"),
                Score = Get("Score"),
                Sight = Get("Sight"),
                SightLat = Number(Get("SightLat")),
                SightLon = Number(Get("SightLon"))
            });
            progress?.Report((int)(r * 100.0 / (records.Count - 1)));
        }
        return list;
    }

    public static double Number(string s)
    {
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out d)) return d;
        return 0;
    }
}
