using System.Windows;
using Microsoft.Win32;

namespace VMap.Services;

/// <summary>Every dialog goes through here, so selftests can answer them.</summary>
public interface IDialogService
{
    string? OpenXlsx(string? initialFolder);
}

public sealed class DialogService : IDialogService
{
    public string? OpenXlsx(string? initialFolder)
    {
        var dlg = new OpenFileDialog { Filter = "Excel files (*.xlsx)|*.xlsx" };
        if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder)) dlg.InitialDirectory = initialFolder;
        return dlg.ShowDialog(Application.Current.MainWindow) == true ? dlg.FileName : null;
    }
}
