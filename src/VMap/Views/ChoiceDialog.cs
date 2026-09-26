using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VMap.Views;

/// <summary>
/// A caption and a row of labelled buttons plus Cancel: the replacement for videoMap's
/// Yes/No/Cancel boxes whose body text explained what Yes and No meant. Esc or closing
/// the window is Cancel. No body text (the user's no-hints rule).
/// </summary>
public static class ChoiceDialog
{
    public static int Show(Window? owner, string caption, IReadOnlyList<string> options)
    {
        int result = -1;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        var window = new Window
        {
            Title = caption,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            Background = Brushes.White,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            Content = panel
        };
        for (int i = 0; i < options.Count; i++)
        {
            int index = i;
            var b = MakeButton(options[i], isDefault: i == 0);
            b.Click += (_, _) => { result = index; window.Close(); };
            panel.Children.Add(b);
        }
        var cancel = MakeButton("Cancel", isDefault: false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => window.Close();
        panel.Children.Add(cancel);
        window.ShowDialog();
        return result;
    }

    private static Button MakeButton(string label, bool isDefault) => new()
    {
        Content = label,
        IsDefault = isDefault,
        MinWidth = 90,
        Height = 32,
        Margin = new Thickness(4, 0, 4, 0),
        Padding = new Thickness(12, 0, 12, 0)
    };
}
