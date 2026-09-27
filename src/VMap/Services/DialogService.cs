using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace VMap.Services;

/// <summary>Every dialog and shell hand-off goes through here, so selftests can answer them.</summary>
public interface IDialogService
{
    string? OpenXlsx(string? initialFolder);
    string? SaveXlsx(string? initialFolder, string defaultName);
    string? OpenCsv(string? initialFolder);
    string? SaveDocx(string? initialFolder, string defaultName);

    /// <summary>
    /// A choice between labelled buttons, with no explanatory body text (docs §2 decision 20).
    /// Returns the chosen option's index, or -1 for Cancel.
    /// </summary>
    int Choose(string caption, params string[] options);

    /// <summary>A Yes/No question; true for Yes.</summary>
    bool Confirm(string text, string caption);

    /// <summary>An OK box stating a fact.</summary>
    void Inform(string text, string caption);

    void OpenUrl(string url);

    /// <summary>
    /// True while a dialog is up. Timers still tick inside a modal loop, so live reload
    /// checks this to leave the items alone until the question has been answered.
    /// </summary>
    bool IsShowing { get; }
}

public sealed class DialogService : IDialogService
{
    private const string XlsxFilter = "Excel files (*.xlsx)|*.xlsx";

    private static Window? Owner => Application.Current?.MainWindow;

    private int _showing;

    public bool IsShowing => _showing > 0;

    private T Show<T>(Func<T> dialog)
    {
        _showing++;
        try
        {
            return dialog();
        }
        finally
        {
            _showing--;
        }
    }

    public string? OpenXlsx(string? initialFolder) => Show(() =>
    {
        var dlg = new OpenFileDialog { Filter = XlsxFilter };
        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder)) dlg.InitialDirectory = initialFolder;
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    });

    public string? SaveXlsx(string? initialFolder, string defaultName) => Show(() =>
    {
        var dlg = new SaveFileDialog { Filter = XlsxFilter, FileName = defaultName };
        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder)) dlg.InitialDirectory = initialFolder;
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    });

    public string? OpenCsv(string? initialFolder) => Show(() =>
    {
        var dlg = new OpenFileDialog { Filter = "CSV files (*.csv)|*.csv" };
        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder)) dlg.InitialDirectory = initialFolder;
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    });

    public string? SaveDocx(string? initialFolder, string defaultName) => Show(() =>
    {
        var dlg = new SaveFileDialog { FileName = defaultName, DefaultExt = ".docx", Filter = "Word documents (*.docx)|*.docx|All files (*.*)|*.*" };
        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder)) dlg.InitialDirectory = initialFolder;
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    });

    public int Choose(string caption, params string[] options) => Show(() => Views.ChoiceDialog.Show(Owner, caption, options));

    public bool Confirm(string text, string caption) => Show(() =>
        (Owner is null ? MessageBox.Show(text, caption, MessageBoxButton.YesNo) : MessageBox.Show(Owner, text, caption, MessageBoxButton.YesNo)) == MessageBoxResult.Yes);

    public void Inform(string text, string caption) => Show(() =>
        Owner is null ? MessageBox.Show(text, caption, MessageBoxButton.OK) : MessageBox.Show(Owner, text, caption, MessageBoxButton.OK));

    public void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}

/// <summary>Clipboard access; the selftests swap in a private one so the user's clipboard is untouched.</summary>
public interface IClipboardService
{
    string? GetText();
    void SetText(string text);

    /// <summary>An image to paste: a PNG, a copied file, a (flattened) bitmap, or a URL in text.</summary>
    Imaging.ImageInput? GetImage();
}

public sealed class ClipboardService : IClipboardService
{
    // Another process can hold the clipboard briefly (CLIPBRD_E_CANT_OPEN): retry a few times.
    private static T Retry<T>(Func<T> f)
    {
        for (int i = 0; ; i++)
        {
            try { return f(); }
            catch (COMException) when (i < 5) { Thread.Sleep(40); }
            catch (ExternalException) when (i < 5) { Thread.Sleep(40); }
        }
    }

    public string? GetText() => Retry(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);

    public void SetText(string text) => Retry(() => { Clipboard.SetDataObject(text, copy: true); return true; });

    public Imaging.ImageInput? GetImage() => Retry(() => Clipboard.GetDataObject() is { } d ? Imaging.ImageInputReader.ReadClipboard(d) : null);
}
