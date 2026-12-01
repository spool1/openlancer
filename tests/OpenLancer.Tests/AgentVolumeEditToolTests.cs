using System;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;
using static OpenLancer.Tests.AgentEditToolTests;

namespace OpenLancer.Tests;

/// <summary>
/// The tools of the nebulae and the asteroid fields of content phase C7, part 2 (sections E.5 to E.10 of the fields
/// design). They cut, change and remove holes and set the nav map look of an area. Each edit is one Undo step with the
/// edit origin Agent. A change of a file that other items use needs <c>confirm: true</c>.
/// </summary>
/// <remarks>The workspace is the workspace of the section plans (see <see cref="SectionWorkspace"/>), with a buoy at a
/// position in Li01. The cloud file is the file of two nebulae of Li01, so a change of it asks.</remarks>
public sealed class AgentVolumeEditToolTests
{
    /// <summary>The volume tools of part 2. AgentSceneToolTests leaves them out of its preview test.</summary>
    internal static readonly string[] Tools = ["scene_cut_hole", "scene_set_hole", "scene_set_map_look"];

    private const string CloudPath = SectionWorkspace.CloudPath;
    private const string RocksPath = SectionWorkspace.RocksPath;
    private const string OwnCloudPath = SectionWorkspace.OwnCloudPath;
    private const string OwnRocksPath = SectionWorkspace.OwnRocksPath;

    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) Volumes(string? li02 = null)
    {
        var ws = SectionWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li01Path, SectionWorkspace.Li01Text + """

            [Object]
            nickname = Li01_buoy
            pos = 1500, 0, 0
            archetype = buoy
            """);
        if (li02 != null)
            ws.WriteBase(SceneWorkspace.Li02Path, li02);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>The lines of the first <c>[Exclusion Zones]</c> of a file in W as "key = values".</summary>
    private static string[] Holes(EditSession session, string path) =>
        [.. VolumePlanWorkspace.FileLines(session, path, "Exclusion Zones")];

    /// <summary>The error of a call: its code, its detail and its argument.</summary>
    private static (string? Code, string? Detail, string? Field) Refusal(TestAgentHost host, string tool, string arguments)
    {
        var call = Call(host, tool, arguments);
        Assert.True(call.IsError, call.Text);
        return ((string?)call.Content["code"], (string?)call.Content["detail"], (string?)call.Content["field"]);
    }

    /// <summary>
    /// Each tool previews without a change and gives the adds, the changes and the patch of the real call. The real
    /// call is one entry with the edit origin Agent, and one undo puts back each file. The calls change files that only
    /// one item uses, so no call asks.
    /// </summary>
    [Fact]
    public void EachToolPreviewsWithAPatchAndIsOneAgentEntryThatOneUndoReverses()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        (string Tool, string Arguments, string[] Files)[] calls =
        [
            ("scene_cut_hole", """{ "refs": ["nebula:Zone_own_cloud", "field:Zone_own_rocks"], "around": "obj:Li01_buoy" }""",
                [SceneWorkspace.Li01Path, OwnCloudPath, OwnRocksPath]),
            ("scene_set_hole", """{ "ref": "nebula:Zone_own_cloud", "zone": "zone:Zone_hole", "fog_far": 500 }""",
                [OwnCloudPath]),
            ("scene_set_map_look", """{ "ref": "zone:Zone_hole", "look": "hole" }""", [SceneWorkspace.Li01Path]),
        ];
        Assert.Equal(Tools, calls.Select(c => c.Tool));
        Assert.All(Tools, t => Assert.Equal(ToolGroup.Scene, AgentTools.Find(t)!.Group));

        string[][] Files() => [.. new[] { SceneWorkspace.Li01Path, OwnCloudPath, OwnRocksPath }
            .Select(p => AgentSceneToolTests.W(session, p))];
        var start = Files();

        foreach (var (tool, arguments, files) in calls)
        {
            var before = session.Revision;
            var label = session.UndoLabel;
            var preview = Ok(host, tool, arguments.Replace("{ ", "{ \"preview\": true, \"with_patch\": true, "));
            Assert.Equal(before, session.Revision);
            var patch = preview["patch"]!.AsObject().Select(p => p.Key).ToList();
            Assert.All(files, f => Assert.Contains(f, patch, StringComparer.OrdinalIgnoreCase));
            Assert.False((bool)preview["needs_confirmation"]!);
            var result = Ok(host, tool, arguments);
            Assert.Equal(("previewed", "applied"), ((string?)preview["status"], (string?)result["status"]));
            Assert.Equal(Texts(preview["adds"]), Texts(result["adds"]));
            Assert.Equal(Texts(preview["changes"]), Texts(result["changes"]));
            Assert.Equal(EditOrigin.Agent, session.UndoOrigin);
            Assert.StartsWith("Agent: ", (string?)result["undo_label"]);
            Assert.Equal((tool, (string?)result["undo_label"]), (host.Edits.Last().Tool, host.Edits.Last().Result.UndoLabel));
            session.Undo();
            Assert.Equal(label, session.UndoLabel);
            Assert.Equal(start, Files());
        }
    }

    /// <summary>
    /// A hole around a buoy in the nebula and the field of one zone is a new sphere of 3000 m. It has the hole bits of
    /// both kinds and the nav map color of the nebula. The cloud file is also the file of another nebula, so the call
    /// asks. Without confirm, nothing changes. A preview gives the question and the other user in shared_by. With
    /// confirm, each file gets one hole. changes names each nebula and field of the files, also the other user. One undo
    /// takes it all back.
    /// </summary>
    [Fact]
    public void ACutInASharedFileAsksAndThenCutsTheHoleInEachFile()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string cut = """ "refs": ["nebula:Zone_cloud", "field:Zone_cloud"], "around": "obj:Li01_buoy" """;

        var asked = Error(host, "scene_cut_hole", $$"""{ {{cut}} }""");
        var preview = Ok(host, "scene_cut_hole", $$"""{ {{cut}}, "preview": true }""");
        Assert.False(session.CanUndo);
        var result = Ok(host, "scene_cut_hole", $$"""{ {{cut}}, "confirm": true }""");

        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asked.Code, asked.Detail));
        Assert.Contains("is also the file of nebula:Zone_twin. This change changes them too.", asked.Message);
        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Contains(preview["warnings"]!.AsArray(), w => ((string)w!["message"]!).Contains("nebula:Zone_twin"));
        Assert.Equal("""[{"ref":"nebula:Zone_twin","system":"Li01"}]""", preview["shared_by"]!.ToJsonString());
        Assert.Equal(preview["shared_by"]!.ToJsonString(), result["shared_by"]!.ToJsonString());
        Assert.Equal(("zone:Zone_Li01_hole_1", "zone:Zone_Li01_hole_1"), ((string?)result["zone"], (string?)result["select"]));
        Assert.Null(result["volume"]);
        Assert.Equal(["zone:Zone_Li01_hole_1"], Texts(result["adds"]));
        Assert.Equal(["nebula:Zone_cloud", "field:Zone_cloud", "nebula:Zone_twin"], Texts(result["changes"]));
        Assert.Contains(CloudPath, Texts(result["files"]), StringComparer.OrdinalIgnoreCase);
        Assert.Contains(RocksPath, Texts(result["files"]), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Agent: Cut hole Zone_Li01_hole_1", (string?)result["undo_label"]);
        Assert.Equal(["nickname = Zone_Li01_hole_1", "pos = 1500, 0, 0", "shape = SPHERE", "size = 3000",
            "property_flags = 196608", "property_fog_color = 10, 20, 30", "edge_fraction = 0.2", "visit = 128", "sort = 99.5"],
            VolumePlanWorkspace.Lines(session, SceneWorkspace.Zone("Zone_Li01_hole_1")));
        Assert.Equal("exclusion = Zone_Li01_hole_1", Holes(session, CloudPath)[^1]);
        Assert.Equal("exclusion = Zone_Li01_hole_1", Holes(session, RocksPath)[^1]);

        session.Undo();
        Assert.False(session.CanUndo);
        Assert.Null(session.Get(SceneWorkspace.Zone("Zone_Li01_hole_1")));
        Assert.Equal(["exclusion = Zone_hole", "fog_far = 100", @"zone_shell = solar\x.cmp"], Holes(session, CloudPath));
    }

    /// <summary>
    /// A cut with the values of a hole writes them after the exclusion line in the retail order. A zone of the system
    /// without a look gets the hole bit of the field and stays in changes. A zone that is a hole of the field already
    /// gives no_change and a note that names scene_set_hole.
    /// </summary>
    [Fact]
    public void ACutWithAZoneOfTheSystemGivesTheZoneTheHoleBitAndSkipsAHoleThatExists()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var nebula = Ok(host, "scene_cut_hole", """
            { "refs": ["nebula:Zone_own_cloud"], "position": [30000, 0, 0], "size": [800], "nickname": "Zone_clear",
              "wall_tint": [200, 100, 50], "wall": "solar\\x.cmp", "fog_far": 4000, "wall_opacity": 0.5 }
            """);
        var field = Ok(host, "scene_cut_hole", """
            { "refs": ["field:Zone_own_rocks"], "zone": "zone:Zone_Tradelane_a", "remove_billboards": true,
              "empty_cubes": 0.5, "billboard_count": 3 }
            """);
        var again = Ok(host, "scene_cut_hole", """{ "refs": ["field:Zone_own_rocks"], "zone": "zone:Zone_hole" }""");

        Assert.Equal(["exclusion = Zone_clear", "fog_far = 4000", @"zone_shell = solar\x.cmp", "max_alpha = 0.5",
            "exclusion_tint = 200, 100, 50"], Holes(session, OwnCloudPath)[^5..]);
        Assert.Equal([], nebula["shared_by"]!.AsArray());
        Assert.Equal(["exclusion = Zone_Tradelane_a", "exclude_billboards = 1", "empty_cube_frequency = 0.5",
            "billboard_count = 3"], Holes(session, OwnRocksPath)[^4..]);
        Assert.Equal(["zone:Zone_Tradelane_a", "field:Zone_own_rocks"], Texts(field["changes"]));
        Assert.Empty(Texts(field["adds"]));
        Assert.Equal("131072", Line(session, SceneWorkspace.Zone("Zone_Tradelane_a"), "property_flags"));
        Assert.Equal("no_change", (string?)again["status"]);
        Assert.Contains(again["notes"]!.AsArray(), n => ((string)n!).Contains("Use scene_set_hole to change the hole."));
    }

    /// <summary>
    /// Each refusal of a cut has its error kind, its detail and its argument, and nothing changes. A value of the other
    /// kind of item names the value. A file of two systems refuses, because a hole names a zone of one system.
    /// </summary>
    [Fact]
    public void EachRefusalOfACutNamesItsArgument()
    {
        var (ws, session, host) = Volumes(SceneWorkspace.Li02Text + """

            [zone]
            nickname = Zone_li02_cloud
            pos = 0, 0, 0
            shape = SPHERE
            size = 1000
            [Nebula]
            file = solar\nebula\cloud.ini
            zone = Zone_li02_cloud
            """);
        using var _ = ws;
        const string own = """ "refs": ["nebula:Zone_own_cloud"] """;

        Assert.Equal(("invalid_value", "NebulaHoleShape", "shape"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "position": [0, 0, 0], "size": [1, 1, 1], "shape": "box" }"""));
        Assert.Equal(("invalid_value", "NebulaHoleShape", "zone"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "zone": "zone:Zone_Tradelane_a" }"""));
        Assert.Equal(("invalid_value", "OtherSystem", "refs"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "zone": "zone:Zone_li02" }"""));
        Assert.Equal(("invalid_argument", "WrongKindValue", "empty_cubes"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "around": "obj:Li01_buoy", "fog_far": 1, "empty_cubes": 0.5 }"""));
        Assert.Equal(("invalid_argument", "WrongKindValue", "fog_far"),
            Refusal(host, "scene_cut_hole", """{ "refs": ["field:Zone_own_rocks"], "around": "obj:Li01_buoy", "fog_far": 1 }"""));
        Assert.Equal(("invalid_argument", "NeedsPlace", "position"), Refusal(host, "scene_cut_hole", $$"""{ {{own}} }"""));
        Assert.Equal(("invalid_argument", "NeedsPlace", "position"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "position": [0, 0, 0] }"""));
        Assert.Equal(("invalid_argument", "WallValueNeedsWall", "wall"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "around": "obj:Li01_buoy", "wall_opacity": 0.5 }"""));
        Assert.Equal(("refused", "SharedAcrossSystems", "refs"),
            Refusal(host, "scene_cut_hole", """{ "refs": ["nebula:Zone_cloud"], "around": "obj:Li01_buoy", "confirm": true }"""));
        Assert.Equal(("not_found", "ItemNotFound", "around"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "around": "obj:Li01_01" }"""));
        Assert.Equal(("name_taken", "NameTaken", "nickname"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "around": "obj:Li01_buoy", "nickname": "Zone_hole" }"""));
        Assert.Equal(("invalid_value", "FieldValue", "size"),
            Refusal(host, "scene_cut_hole", """{ "refs": ["field:Zone_own_rocks"], "around": "obj:Li01_buoy", "shape": "box", "size": [5] }"""));
        Assert.Equal(("invalid_value", "NotAVolume", "refs"),
            Refusal(host, "scene_cut_hole", """{ "refs": ["obj:Li01_buoy"], "around": "obj:Li01_buoy" }"""));
        Assert.Equal(("invalid_argument", "BadArgument", "wall_tint"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "around": "obj:Li01_buoy", "wall_tint": [0, 0, 256] }"""));
        Assert.Equal(0, session.Revision);
        Assert.False(session.CanUndo);
    }

    /// <summary>
    /// A set writes the given values to their retail places, and a clear removes lines. A clear of the wall needs a clear
    /// of each wall value. A remove takes the hole line of the item and keeps the zone. The result gives the item, the
    /// zone and the file.
    /// </summary>
    [Fact]
    public void ASetChangesTheValuesOfAHoleAndARemoveKeepsTheZone()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string hole = """ "ref": "nebula:Zone_own_cloud", "zone": "zone:Zone_hole" """;

        var set = Ok(host, "scene_set_hole", $$"""{ {{hole}}, "wall_opacity": 0.4, "wall": "solar\\x.cmp", "fog_far": 900 }""");
        Assert.Equal(["exclusion = Zone_hole", "fog_far = 900", @"zone_shell = solar\x.cmp", "max_alpha = 0.4"],
            Holes(session, OwnCloudPath));
        Assert.Equal(("nebula:Zone_own_cloud", "zone:Zone_hole", OwnCloudPath),
            ((string?)set["volume"], (string?)set["zone"], (string?)set["file"]));
        Assert.Equal(["nebula:Zone_own_cloud"], Texts(set["changes"]));

        Assert.Equal(("invalid_argument", "WallValueNeedsWall", "clear"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "clear": ["wall"] }"""));
        Ok(host, "scene_set_hole", $$"""{ {{hole}}, "clear": ["wall", "wall_opacity"] }""");
        Assert.Equal(["exclusion = Zone_hole", "fog_far = 900"], Holes(session, OwnCloudPath));

        var removed = Ok(host, "scene_set_hole", $$"""{ {{hole}}, "action": "remove" }""");
        Assert.Empty(Holes(session, OwnCloudPath));
        Assert.NotNull(session.Get(SceneWorkspace.Zone("Zone_hole")));
        Assert.Equal("Agent: Remove hole Zone_hole", (string?)removed["undo_label"]);
        session.Undo();
        Assert.Equal(["exclusion = Zone_hole", "fog_far = 900"], Holes(session, OwnCloudPath));
    }

    /// <summary>Each refusal of a set or a remove of a hole has its error kind, its detail and its argument, and nothing
    /// changes.</summary>
    [Fact]
    public void EachRefusalOfASetHoleNamesItsArgument()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string hole = """ "ref": "nebula:Zone_own_cloud", "zone": "zone:Zone_hole" """;

        Assert.Equal(("invalid_value", "NotAHole", "zone"),
            Refusal(host, "scene_set_hole", """{ "ref": "nebula:Zone_own_cloud", "zone": "zone:Zone_ring", "fog_far": 1 }"""));
        Assert.Equal(("invalid_argument", "SetAndClear", "clear"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "fog_far": 1, "clear": ["fog_far"] }"""));
        Assert.Equal(("invalid_argument", "WrongKindValue", "empty_cubes"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "empty_cubes": 0.5 }"""));
        Assert.Equal(("invalid_argument", "WrongKindValue", "clear"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "clear": ["billboard_count"] }"""));
        Assert.Equal(("invalid_argument", "WallValueNeedsWall", "wall"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "wall_scale": 2 }"""));
        Assert.Equal(("invalid_argument", "BadArgument", "fog_far"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "action": "remove", "fog_far": 1 }"""));
        Assert.Equal(("invalid_argument", "BadArgument", "clear"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "action": "remove", "clear": [] }"""));
        Assert.Equal(("invalid_argument", "ValueMissing", "action"), Refusal(host, "scene_set_hole", $$"""{ {{hole}} }"""));
        Assert.Equal(("invalid_value", "NotAVolume", "ref"),
            Refusal(host, "scene_set_hole", """{ "ref": "zone:Zone_hole", "zone": "zone:Zone_hole", "fog_far": 1 }"""));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// A change of a hole of the cloud file, which two nebulae use, asks. With confirm, both nebulae are in changes. A
    /// remove that leaves the hole bits on the zone gives a note that names scene_set_map_look.
    /// </summary>
    [Fact]
    public void ASetOfASharedFileAsksAndARemoveNamesTheMapLook()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        Ok(host, "scene_set_map_look", """{ "ref": "zone:Zone_hole", "look": "hole" }""");
        const string hole = """ "ref": "nebula:Zone_cloud", "zone": "zone:Zone_hole" """;

        var asked = Error(host, "scene_set_hole", $$"""{ {{hole}}, "fog_far": 50 }""");
        var set = Ok(host, "scene_set_hole", $$"""{ {{hole}}, "fog_far": 50, "confirm": true }""");
        var removed = Ok(host, "scene_set_hole", $$"""{ {{hole}}, "action": "remove", "confirm": true }""");

        Assert.Equal("needs_confirmation", asked.Code);
        Assert.Equal(["nebula:Zone_cloud", "nebula:Zone_twin"], Texts(set["changes"]));
        Assert.Equal("""[{"ref":"nebula:Zone_twin","system":"Li01"}]""", set["shared_by"]!.ToJsonString());
        Assert.Contains(removed["notes"]!.AsArray(), n => ((string)n!).Contains("Use scene_set_map_look to change it."));
    }

    /// <summary>
    /// The look hole gives a zone the hole bits of the holes that name it. A nebula: reference gives its zone, and the
    /// nebula look takes a color. The tool changes only the system file, so it does not ask, also for a nebula whose
    /// file two items use. A color without the nebula look, a call without look and color, and a reference of an object
    /// refuse.
    /// </summary>
    [Fact]
    public void TheMapLookSetsTheBitsAndTheColorOfAZone()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var hole = Ok(host, "scene_set_map_look", """{ "ref": "zone:Zone_hole", "look": "hole" }""");
        var nebula = Ok(host, "scene_set_map_look", """{ "ref": "nebula:Zone_cloud", "look": "nebula", "color": [1, 2, 3] }""");

        Assert.Equal("196608", Line(session, SceneWorkspace.Zone("Zone_hole"), "property_flags"));
        Assert.Equal(["zone:Zone_hole"], Texts(hole["changes"]));
        Assert.Equal("zone:Zone_hole", (string?)hole["select"]);
        Assert.Equal(["zone:Zone_cloud"], Texts(nebula["changes"]));
        Assert.Equal("1, 2, 3", Line(session, SceneWorkspace.Zone("Zone_cloud"), "property_fog_color"));
        Assert.Null(AgentTools.Find("scene_set_map_look")!.Input.Parameters.FirstOrDefault(p => p.Name == "confirm"));
        Assert.Equal(("invalid_argument", "ColorNeedsNebula", "color"),
            Refusal(host, "scene_set_map_look", """{ "ref": "zone:Zone_hole", "look": "rock", "color": [1, 2, 3] }"""));
        Assert.Equal(("invalid_argument", "ValueMissing", "look"),
            Refusal(host, "scene_set_map_look", """{ "ref": "zone:Zone_hole" }"""));
        Assert.Equal(("invalid_value", "NotAVolume", "ref"),
            Refusal(host, "scene_set_map_look", """{ "ref": "obj:Li01_buoy", "look": "rock" }"""));
        Assert.Equal(2, session.Revision);
    }

    /// <summary>
    /// A batch makes a nebula with a copy of a file and a nickname, then cuts two holes in it by that nickname. The
    /// batch is one Undo step: one undo takes the nebula, its zone, its file and both holes back.
    /// </summary>
    [Fact]
    public void ABatchWithACreateAndTwoHolesIsOneUndoStep()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var result = Ok(host, "edit_batch", """
            { "label": "Nebula with holes", "steps": [
              { "tool": "scene_create_volume", "arguments": { "system": "Li01", "kind": "nebula",
                "template": "nebula:Zone_own_cloud", "position": [50000, 0, 0], "nickname": "Zone_Li01_mist",
                "file_name": "li01_mist" } },
              { "tool": "scene_cut_hole", "arguments": { "refs": ["nebula:Zone_Li01_mist"], "position": [50000, 0, 0],
                "size": [500], "fog_far": 3000 } },
              { "tool": "scene_cut_hole", "arguments": { "refs": ["nebula:Zone_Li01_mist"], "position": [51000, 0, 0],
                "size": [400], "nickname": "Zone_mist_gap" } }
            ] }
            """);

        const string file = @"DATA\MODS\act\SOLAR\NEBULA\li01_mist.ini";
        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal("Agent: Nebula with holes", (string?)result["undo_label"]);
        Assert.Equal(["exclusion = Zone_Li01_hole_1", "fog_far = 3000", "exclusion = Zone_mist_gap"], Holes(session, file));
        Assert.NotNull(session.Get(SceneWorkspace.Zone("Zone_mist_gap")));
        session.Undo();
        Assert.False(session.CanUndo);
        Assert.Null(session.WorkingSections(file));
        Assert.Null(session.Get(SceneWorkspace.Zone("Zone_Li01_mist")));
        Assert.Null(session.Get(SceneWorkspace.Zone("Zone_Li01_hole_1")));
        Assert.Null(session.Get(SceneWorkspace.Zone("Zone_mist_gap")));
    }
}
