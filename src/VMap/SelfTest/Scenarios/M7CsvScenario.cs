using System.Text.Json;
using VMap.Models;
using VMap.Persistence;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M7 acceptance (docs §8 M7): Import CSV from a file (a new project, IDs fixed, map
/// fitted), a bad file changing nothing, clipboard imports appended with fresh IDs
/// (searchmap's CSV and LLM-style CSV with blank lines and spaces), and nothing done
/// without an open project. Uses a sandbox folder; starts with no project open.
/// </summary>
public sealed class M7CsvScenario : ISelfTestScenario
{
    private const string Header = "ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon";

    public string Name => "m7-csv";

    public async Task RunAsync(SelfTestContext ctx)
    {
        string root = ctx.Options.Project is { } seed ? Path.GetDirectoryName(seed)! : Path.Combine(ctx.OutDir, "csv-sandbox");
        Directory.CreateDirectory(root);
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;

        // 4. Clipboard import with no project open: a status fact, nothing else.
        ctx.Clipboard.Text = Header + "\n,A,2000,51.5,-0.1,,,,0,,0,0";
        ctx.Dialogs.ChoiceAnswers.Enqueue(1);
        await vm.ImportCsvCommand.ExecuteAsync(null);
        ctx.Check("no project: clipboard import does nothing and says so", vm.Project is null && vm.Status.Text == "No project open.", vm.Status.Text);
        ctx.Check("the choice offers File / Clipboard (+Cancel) with no body text", ctx.Dialogs.Asked.LastOrDefault() == "Import CSV: File|Clipboard", ctx.Dialogs.Asked.LastOrDefault() ?? "");

        // 1. File import: a new project, CSV IDs kept, blank and duplicate IDs replaced, map fitted.
        string csv = Path.Combine(root, "towns.csv");
        await File.WriteAllTextAsync(csv,
            "﻿" + Header + "\r\n" +
            "7,Cambridge Guildhall,1939,52.2053,0.1192,,,Cambridge Guildhall,5,,0,0\r\n" +
            ",Oxford Town Hall,1897,51.7518,-1.2577,,,,6,,0,0\r\n" +
            "7,Duplicate Seven,1900,52.4862,-1.8904,,,,4,,0,0\r\n" +
            "3,York Guildhall,1459,53.9599,-1.0845,,,,8,,0,0\r\n" +
            "10,Bath Guildhall,1778,51.3813,-2.3590,,,,7,,0,0\r\n");
        string xlsx = Path.Combine(root, "imported", "data.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(xlsx)!);
        ctx.Dialogs.ChoiceAnswers.Enqueue(0);
        ctx.Dialogs.CsvAnswers.Enqueue(csv);
        ctx.Dialogs.SaveAnswers.Enqueue(xlsx);
        await vm.ImportCsvCommand.ExecuteAsync(null);
        var rows = File.Exists(xlsx) ? new XlsxStore(xlsx).Load([]) : [];
        string ids = string.Join(",", rows.Select(r => r.ID));
        ctx.Check("file import: new xlsx, IDs kept, blank and duplicate get max+1",
            ids == "7,11,12,3,10" && rows[1].Title == "Oxford Town Hall" && rows[2].Title == "Duplicate Seven"
            && vm.Project?.Files.XlsxPath == xlsx && Directory.Exists(Path.Combine(root, "imported", "data_data", "images")), $"{ids} / {vm.Status.Text}");
        await ctx.Bridge.RequestAsync("whenIdle", new { timeoutMs = 15000 }, TimeSpan.FromSeconds(20));
        var st = await State(ctx);
        var b = st.GetProperty("bounds");
        bool fits = rows.All(r => r.Latitude >= b.GetProperty("s").GetDouble() && r.Latitude <= b.GetProperty("n").GetDouble()
                                  && r.Longitude >= b.GetProperty("w").GetDouble() && r.Longitude <= b.GetProperty("e").GetDouble());
        ctx.Check("the map fits the imported pins", fits && st.GetProperty("pins").GetInt32() == 5, b.ToString());

        // 5. A CSV with no data rows changes nothing, and no save dialog is shown.
        string bad = Path.Combine(root, "bad.csv");
        await File.WriteAllTextAsync(bad, "this is not,a csv of pins\n");
        int saveAsks = ctx.Dialogs.Asked.Count(a => a.StartsWith("save:", StringComparison.Ordinal));
        ctx.Dialogs.ChoiceAnswers.Enqueue(0);
        ctx.Dialogs.CsvAnswers.Enqueue(bad);
        byte[] before = await File.ReadAllBytesAsync(xlsx);
        await vm.ImportCsvCommand.ExecuteAsync(null);
        byte[] afterBad = await File.ReadAllBytesAsync(xlsx);
        ctx.Check("a CSV with no rows: project, xlsx and dialogs untouched",
            vm.Project?.Files.XlsxPath == xlsx && before.AsSpan().SequenceEqual(afterBad)
            && ctx.Dialogs.Asked.Count(a => a.StartsWith("save:", StringComparison.Ordinal)) == saveAsks && vm.Status.Text == "No data rows in bad.csv.", vm.Status.Text);

        // 2 + 3. Clipboard: searchmap's CSV (blank IDs, quoting, 7 dp) appended with fresh IDs, exactly.
        ctx.Clipboard.Text = Header + "\n" +
            ",\"Hall, \"\"Old\"\"\",1890,51.5000000,-0.1000000,Civic,\"1 High St, Luton, LU1\",Luton Hall,0,,0,0\n" +
            ",Chapel,,52.0000000,0.5000000,,,Chapel,0,,0,0";
        ctx.Dialogs.ChoiceAnswers.Enqueue(1);
        await vm.ImportCsvCommand.ExecuteAsync(null);
        rows = new XlsxStore(xlsx).Load([]);
        ctx.Check("clipboard (searchmap CSV): appended with IDs 13,14, fields exact",
            rows.Count == 7 && rows[5].ID == "13" && rows[6].ID == "14" && rows[5].Title == "Hall, \"Old\"" && rows[5].Info == "1 High St, Luton, LU1"
            && rows[5].Latitude == 51.5 && rows[6].Longitude == 0.5 && vm.Status.Text == "Added 2 item(s) from clipboard." && vm.Pins.Count == 7,
            $"{rows.Count} rows, last IDs {string.Join(",", rows.Skip(5).Select(r => r.ID))} '{vm.Status.Text}'");

        // 6. LLM-style CSV from the Prompt Builder: blank lines, spaces after commas, quoted fields.
        ctx.Clipboard.Text =
            Header + "\n\n" +
            "1, \"St Paul's Cathedral\", \"1710\", 51.5138, -0.0984, \"Wren's masterpiece, with a dome\", \"Great Fire rebuild\", \"St Paul's Cathedral London\", 0, \"Dome view\", 51.5139, -0.0985\n\n" +
            "2, \"Tower of London\", \"1078\", 51.5081, -0.0759, \"Norman fortress\", \"Crown Jewels\", \"Tower of London\", 0, \"White Tower\", 51.508, -0.076\n   \n";
        ctx.Dialogs.ChoiceAnswers.Enqueue(1);
        await vm.ImportCsvCommand.ExecuteAsync(null);
        rows = new XlsxStore(xlsx).Load([]);
        var sp = rows.FirstOrDefault(r => r.Title == "St Paul's Cathedral");
        ctx.Check("clipboard (LLM CSV): 2 rows, trimmed, quotes and commas kept",
            rows.Count == 9 && sp is { ID: "15", Year: "1710", Description: "Wren's masterpiece, with a dome", Search: "St Paul's Cathedral London", Sight: "Dome view", SightLat: 51.5139 }
            && sp.Latitude == 51.5138 && rows[^1].Title == "Tower of London" && rows[^1].ID == "16",
            $"{rows.Count} rows; {sp?.ID} '{sp?.Description}' '{sp?.Year}'");

        // Cancel does nothing.
        byte[] beforeCancel = await File.ReadAllBytesAsync(xlsx);
        await vm.ImportCsvCommand.ExecuteAsync(null);   // no answer queued = Cancel
        byte[] afterCancel = await File.ReadAllBytesAsync(xlsx);
        ctx.Check("Cancel changes nothing", beforeCancel.AsSpan().SequenceEqual(afterCancel));
    }

    private static async Task<JsonElement> State(SelfTestContext ctx) => await ctx.Bridge.RequestAsync("mapState");
}
