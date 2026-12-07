using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.IO;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Inspector;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The picker of a value of the kind space cutscene (section F of the space cutscene design): the space scripts first,
/// then the other scripts.
/// </summary>
public sealed class SpaceCutscenePickerTests
{
    private static ListEntry Entry(string value) => new(value, null, ValueOrigin.Base, null, "");

    /// <summary>
    /// The picker of a space cutscene shows the space scripts first, then the other scripts, each group in name order.
    /// Without a space script, the rows have no groups.
    /// </summary>
    [Fact]
    public void ThePickerOfASpaceCutsceneShowsTheSpaceScriptsFirst()
    {
        (ListEntry, string)[] entries =
        [
            (Entry(@"scripts\bases\b_bar.thn"), ""),
            (Entry(@"missions\m01\z_fly.thn"), ""),
            (Entry(@"missions\m01\a_room.thn"), ""),
            (Entry(@"mods\act\cutscenes\c_fly.thn"), ""),
        ];
        var space = new HashSet<string>(VfsPath.Comparer)
            { @"DATA\MISSIONS\M01\z_fly.thn", @"DATA\MODS\act\CUTSCENES\c_fly.thn" };

        var rows = SpaceCutscenePicker.Rows(entries, space.Contains);
        var none = SpaceCutscenePicker.Rows(entries, _ => false);

        Assert.Equal([@"missions\m01\z_fly.thn", @"mods\act\cutscenes\c_fly.thn", @"missions\m01\a_room.thn",
            @"scripts\bases\b_bar.thn"], rows.Select(r => r.Value));
        Assert.Equal([SpaceCutscenePicker.SpaceGroup, SpaceCutscenePicker.SpaceGroup, SpaceCutscenePicker.OtherGroup,
            SpaceCutscenePicker.OtherGroup], rows.Select(r => r.Group));
        Assert.Equal([@"missions\m01\a_room.thn", @"missions\m01\z_fly.thn", @"mods\act\cutscenes\c_fly.thn",
            @"scripts\bases\b_bar.thn"], none.Select(r => r.Value));
        Assert.All(none, r => Assert.Null(r.Group));
    }

    /// <summary>
    /// A space script for the picker is a script that an <c>Act_CallThorn</c> line of W names, or a script of the
    /// active mod with the marker of the anchor. A new room script and a base script without such a line are not.
    /// </summary>
    [Fact]
    public void TheSpaceTestOfThePickerReadsTheLinesAndTheScriptsOfTheActiveMod()
    {
        using var ws = SpaceScenesTests.Install("[Trigger]\nnickname = t1\nAct_CallThorn = missions\\mx01\\fly.thn\n");
        const string script = "duration = 1\nentities = {}\nevents = {}\n";
        ws.WriteBase(@"DATA\MISSIONS\MX01\fly.thn", script);
        ws.WriteBase(@"DATA\MISSIONS\MX01\room.thn", script);
        var session = ws.Session("act");
        var space = session.NewCutscenePath("c_fly")!;
        var room = session.NewCutscenePath("c_room")!;
        session.Execute(ThnEdits.NewCutscene(space, ThnTemplates.NewSpaceScript()));
        session.Execute(ThnEdits.NewCutscene(room, ThnTemplates.NewScript()));

        var inSpace = SpaceCutscenePicker.SpaceTest(session);

        Assert.True(inSpace(@"DATA\MISSIONS\MX01\fly.thn"));
        Assert.True(inSpace(space));
        Assert.False(inSpace(room));
        Assert.False(inSpace(@"DATA\MISSIONS\MX01\room.thn"));
    }
}
