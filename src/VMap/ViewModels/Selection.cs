using VMap.Models;

namespace VMap.ViewModels;

/// <summary>Exactly one thing is selected at a time (docs §3 MainViewModel).</summary>
public abstract record Selection
{
    public static readonly Selection None = new NoneSelection();

    /// <summary>The item whose fields the editor shows.</summary>
    public virtual LocationData? Item => null;

    public sealed record NoneSelection : Selection;

    public sealed record Pin(LocationData Model) : Selection
    {
        public override LocationData Item => Model;
    }

    public sealed record Area(AreaData Model) : Selection
    {
        public override LocationData Item => Model;
    }

    public sealed record PathNode(PathData Path, LocationData Node) : Selection
    {
        public override LocationData Item => Node;
    }

    /// <summary>Same selected object (reference identity, not field equality).</summary>
    public bool IsSame(Selection other) => (this, other) switch
    {
        (Pin a, Pin b) => ReferenceEquals(a.Model, b.Model),
        (Area a, Area b) => ReferenceEquals(a.Model, b.Model),
        (PathNode a, PathNode b) => ReferenceEquals(a.Node, b.Node),
        (NoneSelection, NoneSelection) => true,
        _ => false
    };
}
