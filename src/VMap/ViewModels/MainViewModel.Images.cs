using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VMap.Domain;
using VMap.Imaging;
using VMap.Models;

namespace VMap.ViewModels;

/// <summary>The view side of image work: the fetch capture slot and the search popup.</summary>
public interface IImageHost
{
    /// <summary>
    /// Puts a capture view of <see cref="FetchCrop.CaptureWidth"/> x <see cref="FetchCrop.CaptureHeight"/>
    /// device pixels into the drop-zone slot (where videoMap put it), loads the page, waits,
    /// and returns a PNG screenshot of it. The slot is always restored.
    /// </summary>
    Task<byte[]?> CaptureSearchPageAsync(string url);

    void ShowSearchPopup(string term, string url);
}

/// <summary>The outcome of the last fetch, for the status line and the selftests.</summary>
public sealed record FetchRecord(string? PinId, string Outcome, int CaptureWidth = 0, int CaptureHeight = 0,
                                 Int32Rect Crop = default, string? SavedFile = null, byte[]? Capture = null);

// Images (docs §6 B-01..B-12).
public sealed partial class MainViewModel
{
    private CancellationTokenSource? _fetchAllCts;

    public IImageHost? ImageHost { get; set; }

    /// <summary>Selftests point fetches elsewhere (for example a blank page).</summary>
    internal Func<string, string> FetchUrl { get; set; } = SearchUrl;

    public FetchRecord? LastFetch { get; private set; }

    /// <summary>The exact-phrase DuckDuckGo image search videoMap used (cs:550, 943).</summary>
    public static string SearchUrl(string term) =>
        $"https://duckduckgo.com/?q={Uri.EscapeDataString("\"" + term + "\"")}&iar=images&iax=images&ia=images";

    /// <summary>Pins and normal areas hold one image; TL areas and path nodes own none.</summary>
    public bool CanTakeImages => Project is not null && Selection is Selection.Pin or Selection.Area { Model.IsTL: false };

    /// <summary>The item an image will belong to, fixed when the gesture happens (docs §9 F-16).</summary>
    private sealed record ImageTarget(Project Project, LocationData Item);

    private ImageTarget? CurrentImageTarget() => CanTakeImages ? new ImageTarget(Project!, Selection.Item!) : null;

    // ── Drop, paste, delete ─────────────────────────────────────────────────

    public async Task<bool> DropImageAsync(IDataObject data)
    {
        var target = CurrentImageTarget();
        if (target is null) { Status.Set("No item selected."); return false; }
        var input = ImageInputReader.ReadDrop(data);
        if (input is null) { Status.Set("No image in the drop."); return false; }
        return await SaveInputAsync(target, input);
    }

    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private async Task PasteImage()
    {
        var target = CurrentImageTarget();
        if (target is null) { Status.Set("No item selected."); return; }
        var input = _clipboard.GetImage();
        if (input is null) { Status.Set("No image in clipboard."); return; }
        await SaveInputAsync(target, input);
    }

    private sealed record ImageSaveResult(string? SavedFile, bool Refreshed, string? Error);

    private async Task<bool> SaveInputAsync(ImageTarget target, ImageInput input) =>
        (await SaveImageInputAsync(target, input)).Error is null;

    // Bridge and UI share decode, crop, persistence and refresh. The optional guard runs
    // after asynchronous loading, immediately before writing to the captured target.
    private async Task<ImageSaveResult> SaveImageInputAsync(ImageTarget target, ImageInput input, Func<string?>? beforeSave = null, bool replaceExisting = true)
    {
        string? file = null;
        try
        {
            BitmapSource bmp = input.Bitmap
                               ?? (input.File is { } f
                                   ? await Task.Run(() => ImageCodec.DecodeFile(f))
                                   : ImageCodec.Decode(await ImageDownloader.GetBytesAsync(input.Url!)));
            if (beforeSave?.Invoke() is { } refusal) return new(null, false, refusal);
            file = target.Project.Images.SaveSquare(target.Item.ID!, bmp, DateTime.Now, replaceExisting);
            _thumbs.Forget(file);
            await AfterImageSavedAsync(target);
            Status.Set("Image saved.");
            return new(file, true, null);
        }
        catch (Exception ex)
        {
            Status.Set(file is null ? $"Image not saved: {ex.Message}" : $"Image saved; refresh failed: {ex.Message}");
            return new(file, false, ex.Message);
        }
    }

    /// <summary>Refreshes the target's list thumbnail, and the panel if it is still selected.</summary>
    private async Task AfterImageSavedAsync(ImageTarget target)
    {
        if (!ReferenceEquals(target.Project, Project)) return;
        var row = Pins.FirstOrDefault(r => ReferenceEquals(r.Model, target.Item));
        if (row is not null) row.Thumbnail = await _thumbs.ThumbnailAsync(target.Project.Images.FirstImage(target.Item.ID));
        if (ReferenceEquals(Selection.Item, target.Item)) await Images.ShowAsync(Selection, Project);
    }

    /// <summary>Delete Image: the displayed (first) file moves to _deleted\. No confirm (videoMap parity).</summary>
    public async Task DeleteImageAsync()
    {
        var target = CurrentImageTarget();
        if (target?.Project.Images.FirstImage(target.Item.ID) is not { } file) return;
        try
        {
            target.Project.Images.MoveToDeleted(file);
            _thumbs.Forget(file);
            await AfterImageSavedAsync(target);
            Status.Set("Image deleted.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Set($"Image not deleted: {ex.Message}");
        }
    }

    /// <summary>The 🔍 button: the typed Search term only (no Title fallback, cs:548-549).</summary>
    [RelayCommand(CanExecute = nameof(IsNotExporting))]
    private void SearchImages()
    {
        string term = Editor.Search.Trim();
        if (term.Length == 0) return;
        ImageHost?.ShowSearchPopup(term, SearchUrl(term));
    }

    // ── Fetch Image / Fetch All Missing ─────────────────────────────────────

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FetchImageCommand), nameof(FetchAllMissingCommand))]
    public partial bool IsFetching { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FetchAllText))]
    [NotifyCanExecuteChangedFor(nameof(FetchAllMissingCommand))]
    public partial bool IsFetchingAll { get; private set; }

    public string FetchAllText => IsFetchingAll ? "Stop" : "Fetch All Missing";

    private bool CanFetchImage() => Selection is Selection.Pin && !IsFetching && !IsExporting;

    private bool CanFetchAll() => IsFetchingAll || (Project is not null && !IsFetching && !IsExporting && Selection is Selection.NoneSelection or Selection.Pin);

    [RelayCommand(CanExecute = nameof(CanFetchImage))]
    private async Task FetchImage()
    {
        if (Selection is not Selection.Pin pin || Project is null) return;
        AutoSave();   // so a Search term just typed is the one used
        IsFetching = true;
        try
        {
            await FetchForAsync(new ImageTarget(Project, pin.Model));
        }
        finally
        {
            IsFetching = false;
        }
    }

    /// <summary>
    /// Fetches for every spreadsheet pin without an image, in order. Each becomes the
    /// selection (ring, no recentre, list row, form) so progress is visible. While running,
    /// the button reads "Stop" and stops after the current pin.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFetchAll), AllowConcurrentExecutions = true)]
    private async Task FetchAllMissing()
    {
        if (IsFetchingAll)
        {
            _fetchAllCts?.Cancel();
            return;
        }
        var p = Project;
        if (p is null) return;
        AutoSave();
        var missing = p.Pins.Where(x => !string.IsNullOrEmpty(x.ID) && p.Images.FirstImage(x.ID) is null).ToList();
        if (missing.Count == 0) { Status.Set("All pins already have an image."); return; }

        _fetchAllCts = new CancellationTokenSource();
        IsFetchingAll = true;
        IsFetching = true;
        int added = 0;
        try
        {
            foreach (var pin in missing)
            {
                if (_fetchAllCts.IsCancellationRequested || !ReferenceEquals(p, Project)) break;
                if (p.Images.FirstImage(pin.ID) is not null) continue;
                Select(new Selection.Pin(pin), recenter: false);
                if (await FetchForAsync(new ImageTarget(p, pin))) added++;
            }
        }
        finally
        {
            IsFetching = false;
            IsFetchingAll = false;
            _fetchAllCts = null;
        }
        Status.Set($"Fetch complete: {added} added.");
    }

    /// <summary>
    /// videoMap's fetch (cs:930-1043), kept on purpose: screenshot a DuckDuckGo image
    /// search at 544x740 and keep the fixed square that frames several thumbnails. The term
    /// is Search, else Title; with neither the pin is skipped. lookedat.txt is written on
    /// every attempt. A capture that is blank (a failed or empty page) is not saved, so it
    /// can never replace a good image.
    /// </summary>
    private async Task<bool> FetchForAsync(ImageTarget target)
    {
        var pin = target.Item;
        LastFetch = null;
        string term = (pin.Search ?? "").Trim();
        if (term.Length == 0) term = (pin.Title ?? "").Trim();
        if (term.Length == 0)
        {
            target.Project.LookedAt.Mark(pin.ID);
            LastFetch = new FetchRecord(pin.ID, "skipped");
            Status.Set($"Fetch skipped for '{pin.Title}': no search term.");
            return false;
        }
        if (ImageHost is null) return false;

        Status.Set($"Fetching image for '{pin.Title}'…");
        byte[]? png = null;
        try
        {
            png = await ImageHost.CaptureSearchPageAsync(FetchUrl(term));
            if (png is null) return Failed("no capture");
            var frame = ImageCodec.Decode(png);
            var rect = FetchCrop.For(frame.PixelWidth, frame.PixelHeight);
            var crop = new CroppedBitmap(frame, rect);
            crop.Freeze();
            if (!ImageCheck.Analyse(crop).IsNonBlank)
            {
                LastFetch = new FetchRecord(pin.ID, "blank", frame.PixelWidth, frame.PixelHeight, rect, Capture: png);
                return Failed("no result");
            }
            string file = target.Project.Images.SaveSquare(pin.ID!, crop, DateTime.Now);
            _thumbs.Forget(file);
            target.Project.LookedAt.Mark(pin.ID);
            LastFetch = new FetchRecord(pin.ID, "saved", frame.PixelWidth, frame.PixelHeight, rect, file, png);
            await AfterImageSavedAsync(target);
            Status.Set($"Image fetched for '{pin.Title}'.");
            return true;
        }
        catch (Exception ex)
        {
            return Failed(ex.Message);
        }

        bool Failed(string why)
        {
            target.Project.LookedAt.Mark(pin.ID);
            LastFetch ??= new FetchRecord(pin.ID, "failed", Capture: png);   // a blank capture already recorded itself
            Status.Set($"Fetch failed: {why}");
            return false;
        }
    }
}
