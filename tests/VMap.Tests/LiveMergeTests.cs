using VMap.Domain;
using VMap.Models;
using VMap.ViewModels;

namespace VMap.Tests;

/// <summary>Live reload: the three-way merge and the editor's field-level rebase.</summary>
public sealed class LiveMergeTests
{
    private static LocationData Pin(string id, string title, string? desc = "d") => new() { ID = id, Title = title, Description = desc, Latitude = 51, Longitude = -0.1 };

    private static List<LocationData> Clone(IEnumerable<LocationData> pins) => pins.Select(p => { var c = new LocationData { ID = p.ID }; c.CopyFieldsFrom(p); return c; }).ToList();

    [Fact]
    public void NothingPending_TheFileWins_AndObjectsStayTheSame()
    {
        var mine = new List<LocationData> { Pin("1", "One"), Pin("2", "Two"), Pin("3", "Three") };
        var baseSnap = StoreSnapshot.Of(mine);
        var theirs = Clone(mine);
        theirs[1].Title = "Two (agent)";
        theirs.RemoveAt(2);
        theirs.Add(Pin("4", "Four"));
        var keep1 = mine[0];
        var keep2 = mine[1];

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPin);

        Assert.Equal(["One", "Two (agent)", "Four"], m.Items.Select(p => p.Title));
        Assert.Same(keep1, m.Items[0]);            // same objects: the selection survives
        Assert.Same(keep2, m.Items[1]);
        Assert.False(m.KeptLocal);
        Assert.Equal((1, 1, 1), (m.Added, m.Changed, m.Removed));
    }

    [Fact]
    public void APendingEdit_IsKept_NextToTheAgentsEdit()
    {
        var saved = new List<LocationData> { Pin("1", "One"), Pin("2", "Two") };
        var baseSnap = StoreSnapshot.Of(saved);
        var mine = Clone(saved);
        mine[0].Title = "One (user)";              // not written: the save was refused
        var theirs = Clone(saved);
        theirs[1].Title = "Two (agent)";

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPin);

        Assert.Equal(["One (user)", "Two (agent)"], m.Items.Select(p => p.Title));
        Assert.True(m.KeptLocal);
    }

    [Fact]
    public void BothChangedOneItem_TheUserWins()
    {
        var saved = new List<LocationData> { Pin("1", "One") };
        var baseSnap = StoreSnapshot.Of(saved);
        var mine = Clone(saved);
        mine[0].Title = "user";
        var theirs = Clone(saved);
        theirs[0].Title = "agent";

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPin);

        Assert.Equal("user", Assert.Single(m.Items).Title);
        Assert.True(m.KeptLocal);
    }

    [Fact]
    public void Deletions_TheAgentsGo_UnlessTheUserChangedIt_AndTheUsersStayGone()
    {
        var saved = new List<LocationData> { Pin("1", "One"), Pin("2", "Two"), Pin("3", "Three") };
        var baseSnap = StoreSnapshot.Of(saved);
        var mine = Clone(saved);
        mine[1].Title = "Two (user)";              // the agent deletes 2 and 3; the user edited 2
        mine.RemoveAt(0);                          // the user deleted 1 (not saved yet)
        var theirs = Clone(saved).Take(1).ToList();

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPin);

        Assert.Equal(["Two (user)"], m.Items.Select(p => p.Title));
        Assert.True(m.KeptLocal);
        Assert.Equal(1, m.Removed);                // 3
    }

    [Fact]
    public void BothAdd_BothKept()
    {
        var saved = new List<LocationData> { Pin("1", "One") };
        var baseSnap = StoreSnapshot.Of(saved);
        var mine = Clone(saved);
        mine.Add(Pin("2", "user's new"));
        var theirs = Clone(saved);
        theirs.Add(Pin("3", "agent's new"));

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPin);

        Assert.Equal(["One", "agent's new", "user's new"], m.Items.Select(p => p.Title));
        Assert.True(m.KeptLocal);
        Assert.Equal(1, m.Added);
    }

    [Fact]
    public void DuplicateAndBlankIds_AreMatchedByOccurrence()
    {
        var mine = new List<LocationData> { Pin("7", "first"), Pin("7", "second"), Pin("", "blank") };
        var baseSnap = StoreSnapshot.Of(mine);
        var theirs = Clone(mine);
        theirs[1].Title = "second (agent)";
        var second = mine[1];

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPin);

        Assert.Equal(["first", "second (agent)", "blank"], m.Items.Select(p => p.Title));
        Assert.Same(second, m.Items[1]);
        Assert.Equal(1, m.Changed);
    }

    [Fact]
    public void NullAndEmptyText_CountAsTheSame()
    {
        // VMap writes a null field as a blank cell, which reads back as "".
        var mine = new List<LocationData> { Pin("1", "One", desc: null) };
        var baseSnap = StoreSnapshot.Of(mine);
        var theirs = new List<LocationData> { Pin("1", "One", desc: "") };

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPin);

        Assert.Equal((0, 0, 0, false), (m.Added, m.Changed, m.Removed, m.KeptLocal));
    }

    [Fact]
    public void PathAdopt_KeepsNodeObjects_AndTakesNewOrder()
    {
        var a = Pin("PN1", "a");
        var b = Pin("PN2", "b");
        var mine = new List<PathData> { new() { ID = "P1", Title = "Path", Nodes = [a, b] } };
        var baseSnap = StoreSnapshot.Of(mine);
        var theirs = new List<PathData> { new() { ID = "P1", Title = "Path (agent)", Nodes = [Pin("PN2", "b"), Pin("PN3", "c"), Pin("PN1", "a moved")] } };

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptPath);

        var path = Assert.Single(m.Items);
        Assert.Equal("Path (agent)", path.Title);
        Assert.Equal(["b", "c", "a moved"], path.Nodes.Select(n => n.Title));
        Assert.Same(b, path.Nodes[0]);
        Assert.Same(a, path.Nodes[2]);
    }

    [Fact]
    public void AreaAdopt_TakesTheShape()
    {
        var mine = new List<AreaData> { new() { ID = "A1", Title = "Area", SizeMeters = 200 } };
        var baseSnap = StoreSnapshot.Of(mine);
        var theirs = new List<AreaData> { new() { ID = "A1", Title = "Area", SizeMeters = 500, IsTL = true } };
        var area = mine[0];

        var m = LiveMerge.Merge(mine, baseSnap, theirs, LiveMerge.AdoptArea);

        Assert.Same(area, Assert.Single(m.Items));
        Assert.Equal((500d, true), (area.SizeMeters, area.IsTL));
    }

    [Fact]
    public void EditorRebase_KeepsTypedFields_ShowsTheRest()
    {
        var item = Pin("1", "One");
        var ed = new EditorViewModel();
        ed.LoadFrom(item);
        ed.Title = "typed by the user";
        item.Title = "agent title";
        item.Description = "agent description";

        ed.Rebase(item);

        Assert.Equal("typed by the user", ed.Title);          // the user's field stays, still dirty
        Assert.Equal("agent description", ed.Description);   // untouched fields follow the file
        Assert.True(ed.IsDirty);
        ed.Title = "agent title";
        Assert.False(ed.IsDirty);                            // the baseline is the file's version now
    }
}
