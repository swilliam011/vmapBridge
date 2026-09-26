using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VMap.Services;

namespace VMap.ViewModels;

public sealed partial class MainViewModel(StatusService status) : ObservableObject
{
    public StatusService Status { get; } = status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DebugToggleText))]
    public partial bool IsDebugVisible { get; set; }

    public string DebugToggleText => IsDebugVisible ? "▼ DEBUG" : "▲ DEBUG";

    public string SidebarHeader => "PINS";

    [RelayCommand]
    private void ToggleDebug() => IsDebugVisible = !IsDebugVisible;
}
