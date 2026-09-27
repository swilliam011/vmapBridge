using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClosedXML.Excel;
using VMap.Domain;
using VMap.Imaging;
using VMap.Models;
using VMap.Persistence;
using VMap.ViewModels;

namespace VMap.SelfTest.Scenarios;

/// <summary>
/// M3 acceptance (docs §8 M3) on a fresh TH sandbox: save and silent auto-save, New Item,
/// Delete, the paste buttons, Get GPS, Open in Google Maps, a locked file, leaving with
/// unsaved edits, backups, keys, New List and sidecar creation. Every expectation is
/// read back from disk.
/// </summary>
public sealed class M3EditScenario : ISelfTestScenario
{
    public string Name => "m3-edit";

    public async Task RunAsync(SelfTestContext ctx)
    {
        string xlsx = ctx.Options.Project ?? throw new InvalidOperationException("--project is required.");
        var files = new ProjectLocator(xlsx);
        if (!await ctx.WaitMapReadyAsync(TimeSpan.FromSeconds(15))) { ctx.Check("READY", false); return; }
        var vm = ctx.Window.ViewModel;
        if (!await vm.OpenProjectAsync(xlsx)) { ctx.Check("project opens", false, vm.Status.Text); return; }
        var p = vm.Project!;
        ctx.Fact("culture", CultureInfo.CurrentCulture.Name);
        if (p.Pins.Count < 5) { ctx.Check("fixture has at least 5 pins", false); return; }
        var a = p.Pins[0];
        var b = p.Pins[1];
        var c = p.Pins[2];

        // 11. SELECT fired twice for one pin loads the form once.
        int loads = vm.Editor.LoadCount;
        await Post(ctx, "SELECT", new { id = a.ID });
        await Post(ctx, "SELECT", new { id = a.ID });
        ctx.Check("double SELECT loads the form once", vm.Editor.LoadCount == loads + 1, $"{vm.Editor.LoadCount - loads} loads");

        // 1. Edit, then switch: auto-saved to disk; the status says so.
        vm.Editor.Title = "Edited by selftest";
        await Post(ctx, "SELECT", new { id = b.ID });
        ctx.Check("switching auto-saves the edited title", Row(xlsx, a.ID)?.Title == "Edited by selftest" && vm.Status.Text == "Saved.", $"{Row(xlsx, a.ID)?.Title} / {vm.Status.Text}");

        // 9. Exactly one backup set, holding the pre-edit workbook.
        var sets = Directory.Exists(files.BackupsFolder) ? Directory.GetDirectories(files.BackupsFolder) : [];
        bool backupOk = sets.Length == 1 && File.Exists(Path.Combine(sets[0], Path.GetFileName(xlsx)))
                        && new XlsxStore(Path.Combine(sets[0], Path.GetFileName(xlsx))).Load([]).First(r => r.ID == a.ID).Title != "Edited by selftest";
        ctx.Check("first save made one backup set with the old workbook", backupOk, $"{sets.Length} set(s)");

        // 8. The saved workbook keeps videoMap's layout.
        ctx.Check("saved xlsx keeps the layout", LayoutOk(xlsx, out string why), why);

        // 6. Coordinates display invariant and survive a save exactly (run also under --culture de-DE).
        vm.SelectedPinItem = vm.Pins.First(r => ReferenceEquals(r.Model, c));
        string shown = vm.Editor.Coordinates;
        double lat0 = c.Latitude, lng0 = c.Longitude;
        vm.SaveCommand.Execute(null);
        var cRow = Row(xlsx, c.ID);
        ctx.Check("coordinates shown invariant and round-trip exactly",
            shown == EditorViewModel.FormatCoordinates(lat0, lng0) && cRow is not null && cRow.Latitude == lat0 && cRow.Longitude == lng0,
            $"shown '{shown}', saved {cRow?.Latitude.ToString("R", CultureInfo.InvariantCulture)}, {cRow?.Longitude.ToString("R", CultureInfo.InvariantCulture)}");

        // 4. Paste coordinates: a good pair moves the pin and is saved; junk changes nothing.
        ctx.Clipboard.Text = "51.5007, -0.1246";
        vm.PasteCoordinatesCommand.Execute(null);
        var moved = await PinOnMap(ctx, c.ID);
        cRow = Row(xlsx, c.ID);
        ctx.Check("pasted coordinates move the pin and are saved",
            moved is { } m && Math.Abs(m.Lat - 51.5007) < 1e-12 && Math.Abs(m.Lng + 0.1246) < 1e-12 && cRow?.Latitude == 51.5007 && cRow.Longitude == -0.1246,
            $"map {moved}, xlsx {cRow?.Latitude}, {cRow?.Longitude}");
        byte[] before = await File.ReadAllBytesAsync(xlsx);
        ctx.Clipboard.Text = "abc";
        vm.PasteCoordinatesCommand.Execute(null);
        byte[] afterJunk = await File.ReadAllBytesAsync(xlsx);
        ctx.Check("pasting 'abc' changes nothing and says so",
            before.AsSpan().SequenceEqual(afterJunk) && vm.Status.Text.Contains("not understood", StringComparison.Ordinal), vm.Status.Text);

        // Get GPS and Open in Google Maps (current coordinates).
        await Post(ctx, "GET_GPS", new { lat = 51.5, lng = -0.12 });
        ctx.Check("Get GPS copies 7 dp invariant", ctx.Clipboard.Text == "51.5000000, -0.1200000", ctx.Clipboard.Text ?? "");
        await Post(ctx, "OPEN_GOOGLE", new { kind = "pin", id = c.ID });
        ctx.Check("Open in Google Maps uses the current coordinates",
            ctx.Dialogs.Urls.LastOrDefault() == "https://www.google.com/maps/search/?api=1&query=51.5007,-0.1246", ctx.Dialogs.Urls.LastOrDefault() ?? "");

        // 2. New Item here: max+1 counting image names, defaults, last row, selected with a ring.
        string expectedId = (Math.Max(p.Pins.Max(x => int.TryParse(x.ID, out int v) ? v : 0),
                                      p.Images.IdsWithImages().Select(i => int.TryParse(i, out int v) ? v : 0).DefaultIfEmpty(0).Max()) + 1).ToString(CultureInfo.InvariantCulture);
        await Post(ctx, "NEW_ITEM", new { lat = 51.5, lng = -0.12 });
        var rows = new XlsxStore(xlsx).Load([]);
        var last = rows[^1];
        var sel = (await State(ctx)).GetProperty("selection");
        ctx.Check("New Item here: next ID, defaults, last row, selected",
            last.ID == expectedId && last.Title == "New Item" && last.Score == "0" && last.Year == DateTime.Now.Year.ToString(CultureInfo.InvariantCulture)
            && last.Latitude == 51.5 && last.Longitude == -0.12 && sel.GetProperty("pin").GetString() == expectedId && vm.Editor.Title == "New Item",
            $"id {last.ID} (expected {expectedId}), '{last.Title}', ring {sel}");

        // 3. Delete (confirm Yes): row gone, its images moved to _deleted\.
        var d = p.Pins.FirstOrDefault(x => p.Images.FilesFor(x.ID).Count > 0 && p.Pins.Count(y => y.ID == x.ID) == 1 && x != a && x != b && x != c);
        if (d is null) ctx.Check("fixture has a pin with images to delete", false);
        else
        {
            var dFiles = p.Images.FilesFor(d.ID).Select(Path.GetFileName).ToList();
            await Post(ctx, "SELECT", new { id = d.ID });
            int asked = ctx.Dialogs.Asked.Count;
            vm.DeleteCommand.Execute(null);
            bool gone = Row(xlsx, d.ID) is null;
            bool moved2 = dFiles.All(f => File.Exists(Path.Combine(files.DeletedImagesFolder, f!))) && p.Images.FilesFor(d.ID).Count == 0;
            ctx.Check("Delete: confirmed, row removed, images in _deleted",
                gone && moved2 && ctx.Dialogs.Asked.Skip(asked).FirstOrDefault() == "Confirm: Delete this pin?" && vm.Selection is Selection.NoneSelection,
                $"gone={gone} moved={moved2} asked={ctx.Dialogs.Asked.Skip(asked).FirstOrDefault()}");
        }

        // 5. A locked xlsx: the save fails with the fact, the edit waits, and the next switch saves it.
        await Post(ctx, "SELECT", new { id = a.ID });
        vm.Editor.Title = "Locked edit";
        using (new FileStream(xlsx, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Post(ctx, "SELECT", new { id = b.ID });
            ctx.Check("locked xlsx: save fails with the fact", vm.Status.Text == $"Save failed: {Path.GetFileName(xlsx)} is locked.", vm.Status.Text);
        }
        await Post(ctx, "SELECT", new { id = c.ID });
        ctx.Check("after the lock is gone the next switch saves it", Row(xlsx, a.ID)?.Title == "Locked edit" && vm.Status.Text == "Saved.", $"{Row(xlsx, a.ID)?.Title} / {vm.Status.Text}");

        // 7. Leaving (window close / project switch) with unsaved edits.
        await Post(ctx, "SELECT", new { id = a.ID });
        vm.Editor.Title = "Close edit";
        ctx.Check("leaving saves unsaved edits", vm.ConfirmLeave() && Row(xlsx, a.ID)?.Title == "Close edit", Row(xlsx, a.ID)?.Title ?? "");
        vm.Editor.Title = "Close while locked";
        using (new FileStream(xlsx, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            bool first = vm.ConfirmLeave();
            string informed = ctx.Dialogs.Informed.LastOrDefault() ?? "";
            ctx.Dialogs.ConfirmAnswers.Enqueue(false);
            bool second = vm.ConfirmLeave();
            string asked = ctx.Dialogs.Asked.LastOrDefault() ?? "";
            ctx.Check("locked on leave: first refused with the fact, second asks",
                !first && informed.StartsWith("VMap: Save failed", StringComparison.Ordinal) && !second && asked == "VMap: Close without saving?",
                $"first={first} informed='{informed}' second={second} asked='{asked}'");
        }
        ctx.Check("after the lock, leaving saves", vm.ConfirmLeave() && Row(xlsx, a.ID)?.Title == "Close while locked", Row(xlsx, a.ID)?.Title ?? "");

        // 10. Keys: Down in the pin list auto-saves and selects the next row; Delete in the DEBUG log does nothing.
        vm.SelectedPinItem = vm.Pins.First(r => ReferenceEquals(r.Model, a));
        vm.Editor.Title = "Arrow edit";
        int idxA = vm.Pins.IndexOf(vm.SelectedPinItem!);
        PressDownInPinList(ctx.Window);
        // The list can finish the key's navigation a moment later (it may wait for layout);
        // wait for the selection to move rather than a fixed 100 ms, which failed once under load.
        for (int i = 0; i < 40 && vm.Selection is Selection.Pin moving && ReferenceEquals(moving.Model, a); i++) await Task.Delay(50);
        ctx.Check("Down arrow saves and selects the next row",
            vm.Selection is Selection.Pin np && ReferenceEquals(np.Model, vm.Pins[idxA + 1].Model) && Row(xlsx, a.ID)?.Title == "Arrow edit",
            $"{vm.Selection.Item?.ID} / {Row(xlsx, a.ID)?.Title}");
        vm.IsDebugVisible = true;
        await Task.Delay(50);
        ctx.Window.DebugLog.Focus();
        int askedBefore = ctx.Dialogs.Asked.Count;
        var sel0 = vm.Selection;
        ctx.Window.Window_PreviewKeyDown(ctx.Window, KeyArgs(ctx.Window.DebugLog, Key.Delete, Keyboard.PreviewKeyDownEvent));
        ctx.Check("Delete with focus in the DEBUG log does nothing", ctx.Dialogs.Asked.Count == askedBefore && vm.Selection.IsSame(sel0));
        vm.IsDebugVisible = false;

        // 12. New List at a fresh path creates X.xlsx and X_data\images\ at once.
        string sandbox = Path.GetDirectoryName(xlsx)!;
        string fresh = Path.Combine(sandbox, "fresh", "Fresh.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(fresh)!);
        ctx.Dialogs.SaveAnswers.Enqueue(fresh);
        await vm.NewListCommand.ExecuteAsync(null);
        ctx.Check("New List creates the xlsx and its _data\\images at once",
            File.Exists(fresh) && Directory.Exists(Path.Combine(sandbox, "fresh", "Fresh_data", "images")) && vm.Project?.Files.XlsxPath == fresh && vm.Pins.Count == 0,
            vm.Status.Text);

        // ... and an xlsx without a sidecar opens without creating one.
        string bare = Path.Combine(sandbox, "bare", "Bare.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
        File.Copy(xlsx, bare, overwrite: true);
        bool opened = await vm.OpenProjectAsync(bare);
        ctx.Check("an xlsx without a sidecar opens and creates nothing",
            opened && vm.Pins.Count > 0 && !Directory.Exists(Path.Combine(sandbox, "bare", "Bare_data")), vm.Status.Text);
    }

    private static LocationData? Row(string xlsx, string? id) => new XlsxStore(xlsx).Load([]).FirstOrDefault(r => r.ID == id);

    private static async Task<JsonElement> State(SelfTestContext ctx) => await ctx.Bridge.RequestAsync("mapState");

    private static async Task<LatLng?> PinOnMap(SelfTestContext ctx, string? id)
    {
        foreach (var pc in (await State(ctx)).GetProperty("pinColors").EnumerateArray())
            if (pc.GetProperty("id").GetString() == id) return new LatLng(pc.GetProperty("lat").GetDouble(), pc.GetProperty("lng").GetDouble());
        return null;
    }

    private static async Task Post(SelfTestContext ctx, string action, object data)
    {
        await ctx.Bridge.RequestAsync("test.post", new { action, data });
        await Task.Delay(50);
    }

    private static void PressDownInPinList(Views.MainWindow w)
    {
        var list = w.PinList;
        if (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) is not ListBoxItem item) return;
        item.Focus();
        item.RaiseEvent(KeyArgs(item, Key.Down, Keyboard.KeyDownEvent));
    }

    private static KeyEventArgs KeyArgs(Visual target, Key key, RoutedEvent evt) =>
        new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = evt };

    private static bool LayoutOk(string path, out string why)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet(1);
        why = $"sheets={wb.Worksheets.Count} name={ws.Name}";
        if (wb.Worksheets.Count != 1 || ws.Name != XlsxStore.SheetName) return false;
        for (int col = 1; col <= 12; col++)
        {
            var h = ws.Cell(1, col);
            if (h.GetString() != XlsxStore.Headers[col - 1] || !h.Style.Font.Bold || h.Style.Fill.BackgroundColor.Color.ToArgb() != unchecked((int)0xFFE8FF47))
            {
                why = $"header {col} wrong";
                return false;
            }
        }
        int rows = ws.RangeUsed()!.RowsUsed().Count();
        for (int r = 2; r <= rows; r++)
            foreach (int col in new[] { 4, 5, 11, 12 })
                if (!ws.Cell(r, col).Value.IsNumber) { why = $"R{r}C{col} not a number"; return false; }
        return true;
    }
}
