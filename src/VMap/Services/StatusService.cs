using CommunityToolkit.Mvvm.ComponentModel;

namespace VMap.Services;

/// <summary>
/// The single status line above the DEBUG toggle. Facts and errors only: the user's
/// apps carry no usage hints (docs/VMAP-PLAN.md §0).
/// </summary>
public sealed partial class StatusService(LogService log) : ObservableObject
{
    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    public void Set(string fact)
    {
        Text = fact;
        log.Log(fact);
    }
}
