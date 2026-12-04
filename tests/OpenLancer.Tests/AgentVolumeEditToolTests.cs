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
/// design). They cut, change and remove holes, and set the sections, the asteroids and the mining loot of a file. They
/// also set the nav map look of an area. Each edit is one Undo step with the edit origin Agent. A change of a file that
/// other items use needs <c>confirm: true</c>.
/// </summary>
/// <remarks>The workspace is the workspace of the section plans (see <see cref="SectionWorkspace"/>), with a buoy at a
/// position in Li01. The cloud file is the file of two nebulae of Li01, so a change of it asks.</remarks>
public sealed class AgentVolumeEditToolTests
{
    /// <summary>The volume tools of part 2. AgentSceneToolTests leaves them out of its preview test.</summary>
    internal static readonly string[] Tools =
    [
        "scene_cut_hole", "scene_set_hole", "scene_set_volume_section", "scene_set_field_asteroids",
        "scene_set_field_loot", "scene_set_map_look",
    ];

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

    /// <summary>Li02 with a nebula that uses the cloud file, so the cloud file has owners in two systems.</summary>
    private static readonly string CloudInLi02 = SceneWorkspace.Li02Text + """

        [zone]
        nickname = Zone_li02_cloud
        pos = 0, 0, 0
        shape = SPHERE
        size = 1000
        [Nebula]
        file = solar\nebula\cloud.ini
        zone = Zone_li02_cloud
        """;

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
            ("scene_set_volume_section", """{ "ref": "nebula:Zone_own_cloud", "section": "clouds", "fields": { "puff_count": 20 }, "shapes": [{ "shape": "puff_a" }] }""",
                [OwnCloudPath]),
            ("scene_set_field_asteroids", """{ "ref": "field:Zone_own_rocks", "cube": [{ "asteroid": "rock_b", "position": [0.5, -0.5, 0] }], "dynamic": [{ "asteroid": "mover", "count": 4 }] }""",
                [OwnRocksPath]),
            ("scene_set_field_loot", """{ "ref": "field:Zone_own_rocks", "loot": [{ "commodity": "ore_a", "container": "crate_a", "count": [1, 3], "difficulty": 5 }] }""",
                [OwnRocksPath]),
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
            var preview = Ok(host, tool, "{ \"preview\": true, \"with_patch\": true, " + arguments[2..]);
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
        Assert.Contains("is also the file of nebula:Zone_twin. This change changes them too. Show this to the user and " +
                        "ask first. Or call scene_make_volume_unique first.", asked.Message);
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
    /// kind of item names the value. A file of two systems refuses, because a hole names a zone of one system. The zone
    /// of an item that uses a file of the hole refuses, also the zone of another user of the file, because such a hole
    /// covers the whole item. A wall that is not in the list zone_shell refuses, because the retail games crash when
    /// they draw it.
    /// </summary>
    [Fact]
    public void EachRefusalOfACutNamesItsArgument()
    {
        var (ws, session, host) = Volumes(CloudInLi02);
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
        Assert.Equal(("invalid_value", "OwnZone", "zone"),
            Refusal(host, "scene_cut_hole", $$"""{ {{own}}, "zone": "zone:Zone_own_cloud" }"""));
        Assert.Equal(("invalid_value", "OwnZone", "zone"),
            Refusal(host, "scene_cut_hole", """{ "refs": ["field:Zone_cloud"], "zone": "zone:Zone_cloud" }"""));
        Assert.Equal(("invalid_value", "OwnZone", "zone"),
            Refusal(host, "scene_cut_hole", """{ "refs": ["nebula:Zone_cloud"], "zone": "zone:Zone_twin", "confirm": true }"""));
        var wall = Call(host, "scene_cut_hole", $$"""{ {{own}}, "around": "obj:Li01_buoy", "wall": "solar\\none_at_all.cmp" }""");
        Assert.True(wall.IsError, wall.Text);
        Assert.Equal(("invalid_value", "FieldValue", "wall"),
            ((string?)wall.Content["code"], (string?)wall.Content["detail"], (string?)wall.Content["field"]));
        Assert.StartsWith("wall: ", (string?)wall.Content["message"]);
        Assert.Contains("The game crashes when it draws the wall of this hole.", (string?)wall.Content["message"]);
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
    /// changes. A set and a remove of a hole of a file of two systems refuse, also with confirm, because a hole names a
    /// zone of one system. A wall that is not in the list zone_shell refuses.</summary>
    [Fact]
    public void EachRefusalOfASetHoleNamesItsArgument()
    {
        var (ws, session, host) = Volumes(CloudInLi02);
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
        Assert.Equal(("refused", "SharedAcrossSystems", "ref"), Refusal(host, "scene_set_hole",
            """{ "ref": "nebula:Zone_cloud", "zone": "zone:Zone_hole", "fog_far": 1, "confirm": true }"""));
        Assert.Equal(("refused", "SharedAcrossSystems", "ref"), Refusal(host, "scene_set_hole",
            """{ "ref": "nebula:Zone_cloud", "zone": "zone:Zone_hole", "action": "remove", "confirm": true }"""));
        Assert.Equal(("invalid_value", "FieldValue", "wall"),
            Refusal(host, "scene_set_hole", $$"""{ {{hole}}, "wall": "solar\\none_at_all.cmp" }"""));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// A change of a hole of the cloud file, which two nebulae use, asks. With confirm, both nebulae are in changes. A
    /// remove that leaves the hole bits on the zone gives no note while another file of the system names the zone as a
    /// hole. The remove of the last hole of the zone gives a note that names scene_set_map_look.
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
        string[] Notes(JsonNode result) => result["notes"]?.AsArray().Select(n => (string)n!).ToArray() ?? [];
        Assert.DoesNotContain(Notes(removed), n => n.Contains("scene_set_map_look"));
        foreach (var other in new[] { "field:Zone_cloud", "nebula:Zone_own_cloud" })
        {
            var next = Ok(host, "scene_set_hole", $$"""{ "ref": "{{other}}", "zone": "zone:Zone_hole", "action": "remove", "confirm": true }""");
            Assert.DoesNotContain(Notes(next), n => n.Contains("scene_set_map_look"));
        }
        var last = Ok(host, "scene_set_hole",
            """{ "ref": "field:Zone_own_rocks", "zone": "zone:Zone_hole", "action": "remove", "confirm": true }""");
        Assert.Contains(Notes(last), n => n.Contains("Use scene_set_map_look to change it."));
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

    /// <summary>
    /// Each tool of part 2 is a step of edit_batch, and the batch is one Undo step. A step that changes a file that
    /// other items use fails without its own confirm: true, and the batch changes nothing. With confirm in the step, the
    /// batch applies.
    /// </summary>
    [Fact]
    public void EachToolIsAStepOfABatchAndAStepAsksForItsOwnConfirm()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string steps = """
            { "tool": "scene_cut_hole", "arguments": { "refs": ["field:Zone_own_rocks"], "around": "obj:Li01_buoy", "nickname": "Zone_gap" } },
            { "tool": "scene_set_hole", "arguments": { "ref": "field:Zone_own_rocks", "zone": "zone:Zone_gap", "billboard_count": 2 } },
            { "tool": "scene_set_volume_section", "arguments": { "ref": "field:Zone_own_rocks", "section": "field", "fields": { "cube_size": 450 } } },
            { "tool": "scene_set_field_asteroids", "arguments": { "ref": "field:Zone_own_rocks", "dynamic": [{ "asteroid": "mover", "count": 3 }] } },
            { "tool": "scene_set_field_loot", "arguments": { "ref": "field:Zone_own_rocks", "loot": [{ "commodity": "ore_a", "container": "crate_a" }] } },
            { "tool": "scene_set_map_look", "arguments": { "ref": "zone:Zone_gap", "look": "hole" } }
            """;
        Assert.Equal(Tools, System.Text.RegularExpressions.Regex.Matches(steps, "\"tool\": \"(\\w+)\"").Select(m => m.Groups[1].Value));
        const string shared = """
            { "tool": "scene_set_volume_section", "arguments": { "ref": "nebula:Zone_cloud", "section": "fog", "fields": { "near": 10 } } }
            """;

        var before = AgentSceneToolTests.W(session, OwnRocksPath);

        var result = Ok(host, "edit_batch", $$"""{ "label": "Mining gap", "steps": [ {{steps}} ] }""");
        var refused = Error(host, "edit_batch", $$"""{ "steps": [ {{shared}} ] }""");
        var revision = session.Revision;
        var confirmed = Ok(host, "edit_batch", $$"""{ "steps": [ {{shared.Replace("} } }", "} , \"confirm\": true } }")}} ] }""");

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal(["exclusion = Zone_gap", "billboard_count = 2"], Holes(session, OwnRocksPath)[^2..]);
        Assert.Contains("cube_size = 450", SectionWorkspace.Lines(session, OwnRocksPath, "Field"));
        Assert.Contains("DynamicAsteroids", SectionWorkspace.Types(session, OwnRocksPath));
        Assert.Contains("LootableZone", SectionWorkspace.Types(session, OwnRocksPath));
        Assert.Equal("131072", Line(session, SceneWorkspace.Zone("Zone_gap"), "property_flags"));
        Assert.Equal(("step_failed", EditTools.ConfirmChanges), (refused.Code, refused.Detail));
        Assert.Equal(("applied", revision + 1), ((string?)confirmed["status"], session.Revision));
        session.Undo();
        session.Undo();
        Assert.False(session.CanUndo);
        Assert.Null(session.Get(SceneWorkspace.Zone("Zone_gap")));
        Assert.Equal(before, AgentSceneToolTests.W(session, OwnRocksPath));
    }

    /// <summary>
    /// A set of a section that the file does not have adds it at its retail place, with each key that OpenLancer Play
    /// needs. The result names these keys in defaults_written. A new fog color also sets the nav map color of the zone
    /// of the item, and the zone is in changes. The values come in the forms of set_fields.
    /// </summary>
    [Fact]
    public void ASetOfASectionAddsItWithTheKeysThatPlayNeedsAndSetsTheMapColor()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var clouds = Ok(host, "scene_set_volume_section", """
            { "ref": "nebula:Zone_own_cloud", "section": "clouds", "fields": { "puff_count": 20, "puff_max_alpha": 0.5 },
              "shapes": [{ "shape": "puff_a", "weight": 2 }, { "shape": "puff_b" }] }
            """);
        var fog = Ok(host, "scene_set_volume_section", """
            { "ref": "nebula:Zone_own_cloud", "section": "fog", "fields": { "color": [90, 80, 70], "near": null } }
            """);

        Assert.Equal(["TexturePanels", "Fog", "Exterior", "NebulaLight", "NebulaLight", "Clouds", "Exclusion Zones"],
            SectionWorkspace.Types(session, OwnCloudPath));
        var lines = SectionWorkspace.Lines(session, OwnCloudPath, "Clouds");
        Assert.Contains("puff_count = 20", lines);
        Assert.Contains("puff_shape = puff_a", lines);
        Assert.Contains("puff_weights = 2, 1", lines);
        Assert.Contains("max_distance = 1500", lines);
        Assert.Contains("max_distance", Texts(clouds["defaults_written"]));
        Assert.DoesNotContain("puff_count", Texts(clouds["defaults_written"]));
        Assert.Equal(("nebula:Zone_own_cloud", OwnCloudPath), ((string?)clouds["volume"], (string?)clouds["file"]));
        Assert.Null(clouds["zone"]);
        Assert.Equal(["nebula:Zone_own_cloud", "zone:Zone_own_cloud"], Texts(fog["changes"]));
        Assert.Empty(Texts(fog["defaults_written"]));
        Assert.Equal("90, 80, 70", Line(session, SceneWorkspace.Zone("Zone_own_cloud"), "property_fog_color"));
        Assert.Contains("color = 90, 80, 70", SectionWorkspace.Lines(session, OwnCloudPath, "Fog"));
        Assert.Equal("Agent: Set [Fog] of the nebula of Zone_own_cloud", (string?)fog["undo_label"]);
    }

    /// <summary>
    /// A new [TexturePanels] in a patch of a lower file goes at the end of the file. The far asteroids name a shape, so
    /// they move after the panels, and fixes tells the move. A remove of the panels then refuses, because a section names
    /// a shape.
    /// </summary>
    [Fact]
    public void NewPanelsInAPatchMoveTheSectionThatNamesAShape()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var result = Ok(host, "scene_set_volume_section", """
            { "ref": "field:Zone_cloud", "section": "texture_panels", "files": ["solar\\shapes.ini"] }
            """);

        Assert.Equal(["Field", "Cube", "Exclusion Zones", "DynamicAsteroids", "LootableZone", "LootableZone",
            "TexturePanels", "AsteroidBillboards"], SectionWorkspace.Types(session, RocksPath));
        var fix = Assert.Single(result["fixes"]!.AsArray())!;
        Assert.Contains("moved [AsteroidBillboards] after the new [TexturePanels]", (string?)fix["text"]);
        Assert.Equal(("invalid_value", "PanelsRequired", "section"), Refusal(host, "scene_set_volume_section",
            """{ "ref": "field:Zone_cloud", "section": "texture_panels", "action": "remove" }"""));
    }

    /// <summary>
    /// A change of the cloud file, which two nebulae use, asks. A preview gives the question and the other user, and
    /// confirm applies the change. set_fields on a section of the file asks in the same way.
    /// </summary>
    [Fact]
    public void AChangeOfASharedFileNeedsConfirmInTheSectionToolAndInSetFields()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string fog = """ "ref": "nebula:Zone_cloud", "section": "fog", "fields": { "distance": 2500 } """;
        var section = (string)Ok(host, "get_item", """{ "ref": "nebula:Zone_cloud" }""")["volume"]!["sections"]!.AsArray()
            .First(r => (string?)r!["id"] == "fog")!["ref"]!;

        var asked = Error(host, "scene_set_volume_section", $$"""{ {{fog}} }""");
        var preview = Ok(host, "scene_set_volume_section", $$"""{ {{fog}}, "preview": true }""");
        var result = Ok(host, "scene_set_volume_section", $$"""{ {{fog}}, "confirm": true }""");
        var fieldsAsked = Error(host, "set_fields", $$"""{ "ref": {{Json(section)}}, "fields": { "near": 50 } }""");
        var fields = Ok(host, "set_fields", $$"""{ "ref": {{Json(section)}}, "fields": { "near": 50 }, "confirm": true }""");

        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asked.Code, asked.Detail));
        Assert.Contains("nebula:Zone_twin", asked.Message);
        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Equal("""[{"ref":"nebula:Zone_twin","system":"Li01"}]""", preview["shared_by"]!.ToJsonString());
        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal(["nebula:Zone_cloud", "nebula:Zone_twin"], Texts(result["changes"]));
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (fieldsAsked.Code, fieldsAsked.Detail));
        Assert.Contains("nebula:Zone_twin", fieldsAsked.Message);
        Assert.Equal("applied", (string?)fields["status"]);
        Assert.Contains("distance = 2500", SectionWorkspace.Lines(session, CloudPath, "Fog"));
        Assert.Contains("near = 50", SectionWorkspace.Lines(session, CloudPath, "Fog"));
    }

    /// <summary>Each refusal of a section change has its error kind, its detail and its argument, and nothing changes.
    /// The schema of a key checks its value, as set_fields does.</summary>
    [Fact]
    public void EachRefusalOfASectionChangeNamesItsArgument()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string own = """ "ref": "nebula:Zone_own_cloud" """;
        var nine = string.Join(", ", Enumerable.Repeat("""{ "shape": "puff_a" }""", 9));

        Assert.Equal(("invalid_value", "SectionOfOtherKind", "section"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "field", "fields": { "cube_size": 100 } }"""));
        Assert.Equal(("invalid_value", "FogRequired", "section"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "fog", "action": "remove" }"""));
        Assert.Equal(("invalid_argument", "KeyUnknown", "fields"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "fog", "fields": { "nope": 1 } }"""));
        Assert.Equal(("invalid_argument", "UseRows", "fields"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "exterior", "fields": { "shape": "puff_a" } }"""));
        Assert.Equal(("invalid_value", "NoSuchIndex", "index"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "nebula_light", "index": 2, "fields": { "ambient": [1, 1, 1] } }"""));
        Assert.Equal(("limit", "Shapes", "shapes"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "exterior", "shapes": [{{nine}}] }"""));
        Assert.Equal(("invalid_value", "FieldValue", "shapes"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "fog", "shapes": [{ "shape": "puff_a" }] }"""));
        Assert.Equal(("refused", "NotPatchable", "ref"),
            Refusal(host, "scene_set_volume_section", """{ "ref": "nebula:Zone_cloud", "section": "nebula_light", "fields": { "ambient": [3, 3, 3] }, "confirm": true }"""));
        Assert.Equal(("invalid_argument", "ValueKind", "action"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "exterior", "action": "remove", "fields": { "opacity": 1 } }"""));
        Assert.Equal(("invalid_value", "FieldValue", "distance"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "fog", "fields": { "distance": "far" } }"""));
        Assert.Equal(("invalid_value", "FieldValue", "distance"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "fog", "fields": { "distance": [[1], [2]] } }"""));
        Assert.Equal(("invalid_value", "FieldValue", "color"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "section": "fog", "fields": { "color": [1, "a,b", 3] } }"""));
        Assert.Equal(("invalid_value", "NotAVolume", "ref"),
            Refusal(host, "scene_set_volume_section", """{ "ref": "zone:Zone_hole", "section": "fog", "fields": { "near": 1 } }"""));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// The engine has no schema for [Lightning], so the tool checks the values that the retail games read: one number
    /// for gap, size and duration, and three numbers for color. Each key takes one line. Each refusal names the key, and
    /// nothing changes. Values of these kinds add the section, and the result has the note about the bolts. Then
    /// set_fields changes a key of the section with the same check.
    /// </summary>
    [Fact]
    public void TheLightningKeysTakeTheValuesThatTheRetailGamesRead()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string own = """ "ref": "nebula:Zone_own_cloud", "section": "lightning" """;

        Assert.Equal(("invalid_value", "FieldValue", "gap"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "fields": { "gap": "far" } }"""));
        Assert.Equal(("invalid_value", "FieldValue", "color"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "fields": { "color": "red" } }"""));
        Assert.Equal(("invalid_value", "FieldValue", "color"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "fields": { "color": [1, 2] } }"""));
        Assert.Equal(("invalid_value", "FieldValue", "size"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "fields": { "size": true } }"""));
        Assert.Equal(("invalid_value", "FieldValue", "duration"),
            Refusal(host, "scene_set_volume_section", $$"""{ {{own}}, "fields": { "duration": [1, 2] } }"""));
        var lines = Error(host, "scene_set_volume_section", $$"""{ {{own}}, "fields": { "gap": [[1], [2]] } }""");
        Assert.Equal(("invalid_value", AgentTexts.Error("volume_key_one_line", ("key", "gap"))), (lines.Code, lines.Message));
        Assert.Equal(0, session.Revision);

        var result = Ok(host, "scene_set_volume_section", $$"""
            { {{own}}, "fields": { "gap": 0, "color": [200, 100, 50], "size": 5, "duration": 1.5 } }
            """);

        Assert.Equal(["gap = 0", "color = 200, 100, 50", "size = 5", "duration = 1.5"],
            SectionWorkspace.Lines(session, OwnCloudPath, "Lightning"));
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).StartsWith("With a gap above 0"));

        const string section = """ "ref": "sec:DATA\\MODS\\act\\SOLAR\\NEBULA\\own_cloud.ini#Lightning" """;
        Assert.Equal(("invalid_value", "FieldValue", "gap"),
            Refusal(host, "set_fields", $$"""{ {{section}}, "fields": { "gap": "far" } }"""));
        Ok(host, "set_fields", $$"""{ {{section}}, "fields": { "gap": 2 } }""");
        Assert.Equal("gap = 2", SectionWorkspace.Lines(session, OwnCloudPath, "Lightning")[0]);
    }

    /// <summary>
    /// No retail nebula file has [Lightning]. The retail games read one such section of a file. So a set of the lightning
    /// bolts of a lower file adds the section in a patch. The preview gives the patch text. After the change, the save
    /// checks give no error, and the save writes the patch.
    /// </summary>
    [Fact]
    public void TheLightningBoltsOfALowerFileGoIntoAPatch()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string bolts = """
            "ref": "nebula:Zone_cloud", "section": "lightning", "fields": { "gap": 1, "color": [200, 100, 50] }, "confirm": true
            """;

        var preview = Ok(host, "scene_set_volume_section", $$"""{ {{bolts}}, "preview": true, "with_patch": true }""");
        Ok(host, "scene_set_volume_section", $$"""{ {{bolts}} }""");
        var saved = Ok(host, "save");

        var patch = (string?)preview["patch"]!.AsObject()
            .Single(p => p.Key.Equals(CloudPath, StringComparison.OrdinalIgnoreCase)).Value;
        Assert.Contains("[Lightning]", patch);
        Assert.Contains("color = 200, 100, 50", patch);
        Assert.Equal(["gap = 1", "color = 200, 100, 50"], SectionWorkspace.Lines(session, CloudPath, "Lightning"));
        Assert.True((bool)saved["saved"]!, saved.ToJsonString());
        var written = ws.ReadModPatch(CloudPath);
        Assert.Contains("[Lightning]", written);
        Assert.Contains("gap = 1", written);
    }

    /// <summary>
    /// The cube rows replace the asteroids of each cube and keep the rotations of the cubes. The moving rows replace the
    /// moving asteroids. A mine with the kind rock gives a warning. Moving rows without a moving asteroid on a field with
    /// loot give the warning that no asteroid drops the loot.
    /// </summary>
    [Fact]
    public void TheAsteroidRowsReplaceTheAsteroidsOfAField()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var own = Ok(host, "scene_set_field_asteroids", """
            { "ref": "field:Zone_own_rocks", "cube": [
                { "asteroid": "rock_b", "position": [0.5, -0.5, 1], "rotation": [0, 90, 0] },
                { "asteroid": "mine_a", "position": [0, 0, 0], "kind": "mine" },
                { "asteroid": "mine_a", "position": [0.1, 0, 0] } ] }
            """);
        var rocks = Ok(host, "scene_set_field_asteroids", """{ "ref": "field:Zone_cloud", "dynamic": [] }""");

        Assert.Equal(["xaxis_rotation = 0, 90, 180, 270", "asteroid = rock_b, 0.5, -0.5, 1, 0, 90, 0",
            "asteroid = mine_a, 0, 0, 0, 0, 0, 0, mine", "asteroid = mine_a, 0.1, 0, 0, 0, 0, 0"],
            SectionWorkspace.Lines(session, OwnRocksPath, "Cube"));
        Assert.Contains(own["warnings"]!.AsArray(), w => ((string)w!["message"]!).StartsWith("cube[2]: mine_a is a mine"));
        Assert.Equal(("field:Zone_own_rocks", OwnRocksPath), ((string?)own["volume"], (string?)own["file"]));
        Assert.DoesNotContain("DynamicAsteroids", SectionWorkspace.Types(session, RocksPath));
        Assert.Contains(rocks["warnings"]!.AsArray(), w => ((string)w!["message"]!).Contains("scene_set_field_asteroids"));
    }

    /// <summary>Each refusal of the asteroid tool has its error kind, its detail and its argument, and nothing changes. A
    /// name that its list does not have names the member of its row.</summary>
    [Fact]
    public void EachRefusalOfTheAsteroidToolNamesItsArgument()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string own = """ "ref": "field:Zone_own_rocks" """;

        Assert.Equal(("invalid_value", "FieldValue", "cube[1].asteroid"), Refusal(host, "scene_set_field_asteroids",
            $$"""{ {{own}}, "cube": [{ "asteroid": "rock_a", "position": [0, 0, 0] }, { "asteroid": "rock_x", "position": [0, 0, 0] }] }"""));
        Assert.Equal(("invalid_value", "FieldValue", "dynamic[0].asteroid"), Refusal(host, "scene_set_field_asteroids",
            $$"""{ {{own}}, "dynamic": [{ "asteroid": "rock_a", "count": 2 }] }"""));
        Assert.Equal(("invalid_value", "RepeatedNickname", "dynamic[1]"), Refusal(host, "scene_set_field_asteroids",
            $$"""{ {{own}}, "dynamic": [{ "asteroid": "mover", "count": 2 }, { "asteroid": "mover", "count": 3 }] }"""));
        Assert.Equal(("invalid_argument", "ValueMissing", "cube"), Refusal(host, "scene_set_field_asteroids", $$"""{ {{own}} }"""));
        Assert.Equal(("invalid_value", "KindMismatch", "ref"), Refusal(host, "scene_set_field_asteroids",
            """{ "ref": "nebula:Zone_own_cloud", "dynamic": [] }"""));
        Assert.Equal(("invalid_argument", "BadArgument", "cube[0].position"), Refusal(host, "scene_set_field_asteroids",
            $$"""{ {{own}}, "cube": [{ "asteroid": "rock_a", "position": [2, 0, 0] }] }"""));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// The loot rows replace the loot of the field, the zone loot first. Each result has the note that OpenLancer Play
    /// drops no loot. A field without moving asteroids gives the warning that no asteroid drops the loot.
    /// </summary>
    [Fact]
    public void TheLootRowsReplaceTheLootOfAField()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var result = Ok(host, "scene_set_field_loot", """
            { "ref": "field:Zone_own_rocks", "loot": [
                { "zone": "zone:Zone_hole", "commodity": "ore_b", "container": "crate_b", "count": [2, 4], "difficulty": 10 },
                { "commodity": "ore_a", "container": "crate_a" } ] }
            """);

        Assert.Equal(["zone = Zone_hole", "dynamic_loot_container = crate_b", "dynamic_loot_commodity = ore_b",
            "dynamic_loot_count = 2, 4", "dynamic_loot_difficulty = 10"], SectionWorkspace.Lines(session, OwnRocksPath, "LootableZone"));
        Assert.Equal(["dynamic_loot_container = crate_a", "dynamic_loot_commodity = ore_a", "dynamic_loot_count = 1, 1",
            "dynamic_loot_difficulty = 1"], SectionWorkspace.Lines(session, OwnRocksPath, "LootableZone", 1));
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).StartsWith("OpenLancer Play drops no loot"));
        Assert.Contains(result["warnings"]!.AsArray(), w => ((string)w!["message"]!).Contains("scene_set_field_asteroids"));
        var removed = Ok(host, "scene_set_field_loot", """{ "ref": "field:Zone_own_rocks", "loot": [] }""");
        Assert.DoesNotContain("LootableZone", SectionWorkspace.Types(session, OwnRocksPath));
        Assert.Contains(removed["notes"]!.AsArray(), n => ((string)n!).StartsWith("OpenLancer Play drops no loot"));
    }

    /// <summary>Each refusal of the loot tool has its error kind, its detail and its argument, and nothing changes. A loot
    /// zone in a file of two systems refuses, because a zone is a zone of one system.</summary>
    [Fact]
    public void EachRefusalOfTheLootToolNamesItsArgument()
    {
        var (ws, session, host) = Volumes(SceneWorkspace.Li02Text + """

            [zone]
            nickname = Zone_li02_rocks
            pos = 0, 0, 0
            shape = SPHERE
            size = 1000
            [Asteroids]
            file = solar\asteroids\rocks.ini
            zone = Zone_li02_rocks
            """);
        using var _ = ws;
        const string own = """ "ref": "field:Zone_own_rocks" """;
        const string row = """ "commodity": "ore_a", "container": "crate_a" """;

        Assert.Equal(("invalid_value", "TwoFieldRows", "loot"), Refusal(host, "scene_set_field_loot",
            $$"""{ {{own}}, "loot": [{ {{row}} }, { {{row}} }] }"""));
        Assert.Equal(("invalid_value", "FieldValue", "loot[0].commodity"), Refusal(host, "scene_set_field_loot",
            $$"""{ {{own}}, "loot": [{ "commodity": "ore_x", "container": "crate_a" }] }"""));
        Assert.Equal(("invalid_value", "FieldValue", "loot[0].container"), Refusal(host, "scene_set_field_loot",
            $$"""{ {{own}}, "loot": [{ "commodity": "ore_a", "container": "ore_a" }] }"""));
        Assert.Equal(("not_found", "ItemNotFound", "loot[0]"), Refusal(host, "scene_set_field_loot",
            $$"""{ {{own}}, "loot": [{ "zone": "zone:Zone_li02", {{row}} }] }"""));
        Assert.Equal(("invalid_value", "RepeatedNickname", "loot[1]"), Refusal(host, "scene_set_field_loot",
            $$"""{ {{own}}, "loot": [{ "zone": "zone:Zone_hole", {{row}} }, { "zone": "zone:Zone_hole", {{row}} }] }"""));
        Assert.Equal(("refused", "SharedAcrossSystems", "ref"), Refusal(host, "scene_set_field_loot",
            """{ "ref": "field:Zone_cloud", "loot": [{ "zone": "zone:Zone_hole", "commodity": "ore_a", "container": "crate_a" }], "confirm": true }"""));
        Assert.Equal(("invalid_argument", "BadArgument", "loot[0].difficulty"), Refusal(host, "scene_set_field_loot",
            $$"""{ {{own}}, "loot": [{ {{row}}, "difficulty": 101 }] }"""));
        Assert.Equal(("invalid_value", "KindMismatch", "ref"), Refusal(host, "scene_set_field_loot",
            """{ "ref": "nebula:Zone_own_cloud", "loot": [] }"""));
        Assert.Equal(0, session.Revision);
    }
}
