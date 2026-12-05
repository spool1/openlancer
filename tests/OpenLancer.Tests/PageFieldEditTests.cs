using OpenLancer.Data.Editing;
using OpenLancer.Editor.Editing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The open edit of a field of an Inspector page that the grid does not bind, for example the Name field of a comm line
/// (see <see cref="PageFieldEdit{T}"/>). Each test replays, frame by frame, what the page tells the edit. An edit of one
/// item never goes to another item.
/// </summary>
public sealed class PageFieldEditTests
{
    private const string VoicesPath = @"DATA\AUDIO\voices.ini";

    private static readonly SectionRef LineA = new(VoicesPath, new SectionIdentity("Sound", "act_vane_01"));
    private static readonly SectionRef LineB = new(VoicesPath, new SectionIdentity("Sound", "act_vane_02"));

    /// <summary>The user types a new name in the field of line A, and the selection moves to line B before the field
    /// ends. The field of B shows the name of B and does not end the edit of A. One frame later, the edit of A comes
    /// back with the name of A before the edit, so that the page renames A and not B.</summary>
    [Fact]
    public void AnEditOfOneLineStaysWithThatLineWhenTheSelectionMoves()
    {
        var edit = new PageFieldEdit<string>();

        Assert.Equal("act_vane_01", edit.ValueOr(LineA, "act_vane_01"));
        edit.Active(LineA, "act_vane_01", "act_vane_0", 1);
        Assert.Null(edit.TakeLost(2));
        edit.Active(LineA, "act_vane_0", "act_vane_go", 2);
        Assert.Equal("act_vane_go", edit.ValueOr(LineA, "act_vane_01"));

        // Frame 3: the page shows line B. Its field is not active.
        Assert.Null(edit.TakeLost(3));
        Assert.Equal("act_vane_02", edit.ValueOr(LineB, "act_vane_02"));
        edit.End(LineB);

        // Frame 4: the field of line A did not draw in frame 3.
        Assert.Equal<(SectionRef, string, string)?>((LineA, "act_vane_01", "act_vane_go"), edit.TakeLost(4));
        Assert.Null(edit.TakeLost(5));
        Assert.Equal("act_vane_01", edit.ValueOr(LineA, "act_vane_01"));
    }

    /// <summary>A field that ends on its own page ends its edit, so no lost edit comes back. The section compares
    /// without letter case, as the paths of the game do.</summary>
    [Fact]
    public void AFieldThatEndsOnItsOwnPageLeavesNoLostEdit()
    {
        var edit = new PageFieldEdit<int>();

        edit.Active(LineA, 0, -6, 7);
        var sameLine = new SectionRef(VoicesPath.ToLowerInvariant(), new SectionIdentity("SOUND", "ACT_VANE_01"));
        Assert.Equal(-6, edit.ValueOr(sameLine, 0));
        edit.End(sameLine);

        Assert.Null(edit.TakeLost(20));
        Assert.Equal(0, edit.ValueOr(LineA, 0));
    }

    /// <summary>A profile that closes clears the edit without a change.</summary>
    [Fact]
    public void ClearEndsTheEditWithoutAChange()
    {
        var edit = new PageFieldEdit<string>();

        edit.Active(LineA, "Dock now.", "Dock at the ring.", 1);
        edit.Clear();

        Assert.Null(edit.TakeLost(10));
        Assert.Equal("Dock now.", edit.ValueOr(LineA, "Dock now."));
    }
}
