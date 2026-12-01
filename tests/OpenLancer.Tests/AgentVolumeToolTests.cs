using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;
using static OpenLancer.Tests.AgentEditToolTests;

namespace OpenLancer.Tests;

/// <summary>
/// The tools of the nebulae and the asteroid fields of content phase C7, part 1 (section E of the fields design). The
/// read parts are the volume view of <c>get_item</c>, the volume rows of <c>get_system</c> and the filter
/// <c>contains</c> of <c>list_items</c>. The edit tools are <c>scene_create_volume</c>,
/// <c>scene_make_volume_unique</c> and <c>scene_delete_volume_file</c>. The tests also cover <c>volume_files</c> of
/// <c>duplicate_items</c>, the notes of <c>delete_items</c>, and the volume references of <c>scene_transform</c> and
/// <c>set_text</c>. Each edit is one Undo step with the edit origin Agent.
/// </summary>
public sealed class AgentVolumeToolTests
{
    /// <summary>The volume tools of the group Scene. AgentSceneToolTests leaves them out of its preview test.</summary>
    internal static readonly string[] Tools = ["scene_create_volume", "scene_make_volume_unique", "scene_delete_volume_file"];

    private const string NewMist = @"DATA\MODS\act\SOLAR\NEBULA\li01_li02_mist_1.ini";

    /// <summary>A blue nebula in Li01 from the mist of Li02, with a new zone.</summary>
    private const string Create = """
        "system": "Li01", "kind": "nebula", "template": "nebula:Zone_Li02_mist", "position": [20000, 0, 0],
        "nickname": "Zone_Li01_blue", "name": "Blue Cloud", "map_look": "nebula"
        """;

    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) Volumes()
    {
        var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>
    /// A new nebula with a copy of the file of the template is one Undo step. The step also holds a new zone, a
    /// nickname, a name and a nav map look. The result gives the item, its zone, the new file and new_file, and selects the item. A preview gives
    /// the same adds and changes nothing. One undo takes it all back.
    /// </summary>
    [Fact]
    public void ACreateWithAFileCopyIsOneAgentEntry()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var preview = Ok(host, "scene_create_volume", $$"""{ {{Create}}, "preview": true }""");
        Assert.False(session.CanUndo);
        var result = Ok(host, "scene_create_volume", $$"""{ {{Create}} }""");

        Assert.Equal("previewed", (string?)preview["status"]);
        Assert.Equal(["zone:Zone_Li01_blue", "nebula:Zone_Li01_blue"], Texts(preview["adds"]));
        Assert.Equal(Texts(preview["adds"]), Texts(result["adds"]));
        Assert.Equal(("nebula:Zone_Li01_blue", "zone:Zone_Li01_blue", NewMist, true),
            ((string?)result["volume"], (string?)result["zone"], (string?)result["file"], (bool?)result["new_file"]));
        Assert.Equal("nebula:Zone_Li01_blue", (string?)result["select"]);
        Assert.Equal("Agent: Create nebula Zone_Li01_blue", (string?)result["undo_label"]);
        Assert.Equal(EditOrigin.Agent, session.UndoOrigin);
        // The template has holes, and the new file starts without them.
        Assert.Contains(result["warnings"]!.AsArray(), w => ((string?)w!["message"])!.Contains("starts without holes"));
        var zone = SceneWorkspace.Zone("Zone_Li01_blue");
        Assert.Equal(("20000, 0, 0", "ELLIPSOID", "4000, 2000, 3000", "32800"),
            (Line(session, zone, "pos"), Line(session, zone, "shape"), Line(session, zone, "size"),
                Line(session, zone, "property_flags")));
        Assert.Equal(["Fog", "Exclusion Zones", "Exterior"], VolumePlanWorkspace.Types(session, NewMist));
        Assert.Equal([("scene_create_volume", "Agent: Create nebula Zone_Li01_blue")],
            host.Edits.Select(e => (e.Tool, e.Result.UndoLabel)));

        session.Undo();
        Assert.False(session.CanUndo);
        Assert.Null(session.Get(zone));
        Assert.Null(session.WorkingSections(NewMist));
    }

    /// <summary>
    /// Each volume tool previews without a change and gives the adds and the changes of the real call. The real call is
    /// one entry with the edit origin Agent, and one undo puts back the files. The delete of a file runs on a file that
    /// the first calls of the test make unused.
    /// </summary>
    [Fact]
    public void EachVolumeToolPreviewsAndIsOneAgentEntryThatOneUndoReverses()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        Ok(host, "scene_create_volume", $$"""{ {{Create}}, "file_name": "spare" }""");
        Ok(host, "delete_items", """{ "refs": ["nebula:Zone_Li01_blue"] }""");
        (string Tool, string Arguments)[] calls =
        [
            ("scene_create_volume", """{ "system": "Li02", "kind": "nebula", "template": "nebula:Zone_cloud", "position": [9000, 0, 0] }"""),
            ("scene_make_volume_unique", """{ "ref": "field:Zone_cloud" }"""),
            ("scene_delete_volume_file", """{ "file": "DATA\\MODS\\act\\SOLAR\\NEBULA\\spare.ini" }"""),
        ];
        Assert.Equal(Tools, calls.Select(c => c.Tool));
        Assert.All(Tools, t => Assert.Equal(ToolGroup.Scene, AgentTools.Find(t)!.Group));

        foreach (var (tool, arguments) in calls)
        {
            var before = session.Revision;
            var label = session.UndoLabel;
            var preview = Ok(host, tool, arguments.Replace("{ ", "{ \"preview\": true, "));
            Assert.Equal(before, session.Revision);
            var result = Ok(host, tool, arguments);
            Assert.Equal(("previewed", "applied"), ((string?)preview["status"], (string?)result["status"]));
            Assert.Equal(Texts(preview["adds"]), Texts(result["adds"]));
            Assert.Equal(Texts(preview["changes"]), Texts(result["changes"]));
            Assert.Equal(EditOrigin.Agent, session.UndoOrigin);
            Assert.StartsWith("Agent: ", (string?)result["undo_label"]);
            session.Undo();
            Assert.Equal(label, session.UndoLabel);
        }
    }

    /// <summary>A new field that shares the file of its template in a zone of the system makes no file and no zone.
    /// The file stays the file of the template, and new_file is false.</summary>
    [Fact]
    public void ACreateWithASharedFileInAZoneOfTheSystemMakesNoFile()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var result = Ok(host, "scene_create_volume", """
            { "system": "Li02", "kind": "asteroid_field", "template": "field:Zone_Li02_stones", "file": "share",
              "zone": "zone:Zone_li02", "info": "A small field." }
            """);

        Assert.Equal(["field:Zone_li02"], Texts(result["adds"]));
        Assert.Equal(["zone:Zone_li02"], Texts(result["changes"]));
        Assert.Equal((VolumePlanWorkspace.StonesPath, false), ((string?)result["file"], (bool?)result["new_file"]));
        Assert.Equal(2, session.FieldFiles.UsersOf(VolumePlanWorkspace.StonesPath).Count);
        Assert.NotNull(Line(session, SceneWorkspace.Li02("zone", "Zone_li02"), "ids_info"));
    }

    /// <summary>
    /// Each refusal of a create has its error kind, its detail and its argument, and nothing changes. The template can
    /// be no volume or of the other kind. The zone can hold a nebula, or the shape can be one that a nebula does not
    /// take. The request can give a file name with a shared file, a new zone without a position, or a part of a new zone
    /// with a zone of the system. It can also give a key that the tool writes, a nickname of another item, or a name of
    /// spaces only.
    /// </summary>
    [Fact]
    public void EachRefusalOfACreateNamesItsArgument()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        const string li01 = "\"system\": \"Li01\", \"kind\": \"nebula\"";

        (string? Code, string? Detail, string? Field) Refusal(string arguments)
        {
            var call = Call(host, "scene_create_volume", "{ " + li01 + ", " + arguments + " }");
            Assert.True(call.IsError, call.Text);
            return ((string?)call.Content["code"], (string?)call.Content["detail"], (string?)call.Content["field"]);
        }

        Assert.Equal(("invalid_value", VolumePlans.NotAVolume, "template"),
            Refusal("\"template\": \"obj:Li01_01\", \"position\": [0, 0, 0]"));
        Assert.Equal(("invalid_value", VolumePlans.KindMismatch, "template"),
            Refusal("\"template\": \"field:Zone_Li02_stones\", \"position\": [0, 0, 0]"));
        Assert.Equal(("invalid_value", VolumePlans.ZoneHolds, "zone"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"zone\": \"zone:Zone_cloud\""));
        Assert.Equal(("invalid_value", VolumePlans.ShapeNotAllowed, "zone"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"zone\": \"zone:Zone_ring\""));
        Assert.Equal(("invalid_value", VolumePlans.ShapeNotAllowed, "shape"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"shape\": \"box\""));
        Assert.Equal(("invalid_argument", VolumePlans.NoFileName, "file_name"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"file\": \"share\", \"file_name\": \"x\""));
        Assert.Equal(("invalid_argument", VolumePlans.NeedsPosition, "position"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\""));
        Assert.Equal(("invalid_argument", VolumeTools.NewZoneOnly, "position"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"zone\": \"zone:Zone_hole\", \"position\": [0, 0, 0]"));
        Assert.Equal(("invalid_argument", ToolInput.BadArgument, "fields.pos"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"fields\": { \"pos\": [1, 2, 3] }"));
        Assert.Equal(("name_taken", "NameTaken", "nickname"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"nickname\": \"Zone_hole\""));
        Assert.Equal(("invalid_value", "FieldValue", "name"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"name\": \"  \""));
        Assert.Equal(("invalid_value", "FieldValue", "size"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"shape\": \"sphere\", \"size\": [1, 2]"));
        // The input schema refuses a file name that is not a name of a file.
        Assert.Equal(("invalid_argument", ToolInput.BadArgument, "file_name"),
            Refusal("\"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"file_name\": \"a/b\""));
        var message = Error(host, "scene_create_volume",
            "{ " + li01 + ", \"template\": \"nebula:Zone_Li02_mist\", \"position\": [0, 0, 0], \"fields\": { \"size\": [1] } }");
        Assert.Equal("The tool writes the key size of the new zone. Remove the key from fields, and use the argument size.",
            message.Message);
        Assert.Equal(0, session.Revision);
    }

    /// <summary>A batch makes a nebula with a nickname, then names it in later steps. set_text sets the infocard of its
    /// zone, and scene_transform sizes its zone. The batch is one Undo step.</summary>
    [Fact]
    public void ABatchNamesTheNewItemByTheNicknameOfItsZone()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var result = Ok(host, "edit_batch", $$"""
            { "label": "Blue cloud", "steps": [
              { "tool": "scene_create_volume", "arguments": { {{Create}} } },
              { "tool": "set_text", "arguments": { "ref": "nebula:Zone_Li01_blue", "field": "info", "text": "Thick fog." } },
              { "tool": "scene_transform", "arguments": { "moves": [ { "ref": "nebula:Zone_Li01_blue", "size": [9000, 2000, 3000] } ] } }
            ] }
            """);

        Assert.Equal("applied", (string?)result["status"]);
        var zone = SceneWorkspace.Zone("Zone_Li01_blue");
        Assert.Equal("9000, 2000, 3000", Line(session, zone, "size"));
        Assert.NotNull(Line(session, zone, "ids_info"));
        Assert.Null(session.Get(SceneWorkspace.Li01("Nebula", "Zone_Li01_blue"))!.Lines("ids_info").FirstOrDefault());
        session.Undo();
        Assert.False(session.CanUndo);
        Assert.Null(session.Get(zone));
    }

    /// <summary>scene_transform and set_text change the zone of a nebula or a field. A volume whose system has no such
    /// zone refuses with the detail VolumeNoZone.</summary>
    [Fact]
    public void TransformAndTextOfAVolumeChangeItsZone()
    {
        var li01 = SceneWorkspace.Li01Text + """

            [Nebula]
            file = solar\nebula\cloud.ini
            zone = Zone_gone
            """;
        using var ws = VolumePlanWorkspace.Create(li01);
        var session = ws.Session("act");
        var host = new TestAgentHost(session);

        var moved = Ok(host, "scene_transform", """{ "moves": [ { "ref": "field:Zone_Li02_stones", "position": [-6000, 0, 0] } ] }""");
        var named = Ok(host, "set_text", """{ "ref": "nebula:Zone_Li02_mist", "field": "name", "text": "Grey Mist" }""");
        // A nebula without its zone has no nebula: reference, so the call names its section.
        var section = ItemRefs.Of(SceneWorkspace.Li01("Nebula", "Zone_gone"));
        var gone = Error(host, "scene_transform", $$"""{ "moves": [ { "ref": {{Json(section)}}, "position": [0, 0, 0] } ] }""");

        Assert.Equal(["zone:Zone_Li02_stones"], Texts(moved["changes"]));
        Assert.Equal("-6000, 0, 0", Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_stones"), "pos"));
        Assert.Equal(["zone:Zone_Li02_mist"], Texts(named["changes"]));
        Assert.Equal(("invalid_value", VolumeTools.VolumeNoZone), (gone.Code, gone.Detail));
        Assert.Equal("The system of nebula:Zone_gone has no zone Zone_gone. Give the item a zone of its system with " +
                     "set_fields first.", gone.Message);
    }

    /// <summary>
    /// scene_make_volume_unique gives a nebula of a retail file its own file, and the nebula names the copy. A second call
    /// gives no_change with a note, because the file is already a separate file of the active mod. A reference that is
    /// not a volume gives invalid_value.
    /// </summary>
    [Fact]
    public void MakeUniqueGivesTheItemItsOwnFileOnce()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var result = Ok(host, "scene_make_volume_unique", """{ "ref": "nebula:Zone_Li02_mist", "file_name": "grey_mist" }""");
        var again = Ok(host, "scene_make_volume_unique", """{ "ref": "nebula:Zone_Li02_mist" }""");
        var notVolume = Error(host, "scene_make_volume_unique", """{ "ref": "zone:Zone_Li02_mist" }""");

        const string own = @"DATA\MODS\act\SOLAR\NEBULA\grey_mist.ini";
        Assert.Equal(("nebula:Zone_Li02_mist", own, true),
            ((string?)result["volume"], (string?)result["file"], (bool?)result["new_file"]));
        Assert.Equal(["nebula:Zone_Li02_mist"], Texts(result["changes"]));
        Assert.Equal(@"MODS\act\SOLAR\NEBULA\grey_mist.ini", Line(session, VolumePlanWorkspace.MistNebula, "file"));
        Assert.Equal("no_change", (string?)again["status"]);
        Assert.Equal([$"The file {own} is already a separate file of the active mod."], Texts(again["notes"]));
        Assert.Equal((own, false), ((string?)again["file"], (bool?)again["new_file"]));
        Assert.Equal(("invalid_value", VolumePlans.NotAVolume), (notVolume.Code, notVolume.Detail));
        Assert.Equal(1, session.Revision);
    }

    /// <summary>
    /// A delete of a new nebula keeps its zone. The notes name the nav map look of the zone and the file that no item
    /// uses now. scene_delete_volume_file then deletes the file as one Undo step, and the undo gives it back. A file that
    /// an item uses refuses with FileInUse, and a file of the game refuses with NotOwnFile.
    /// </summary>
    [Fact]
    public void ADeleteNamesTheUnusedFileAndTheToolDeletesIt()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        Ok(host, "scene_create_volume", $$"""{ {{Create}} }""");
        var inUse = Error(host, "scene_delete_volume_file", $$"""{ "file": {{Json(NewMist)}} }""");

        var deleted = Ok(host, "delete_items", """{ "refs": ["nebula:Zone_Li01_blue"] }""");
        var removed = Ok(host, "scene_delete_volume_file", $$"""{ "file": {{Json(NewMist)}} }""");
        var game = Error(host, "scene_delete_volume_file", $$"""{ "file": {{Json(VolumePlanWorkspace.MistPath)}} }""");

        Assert.Equal(("refused", VolumePlans.FileInUse), (inUse.Code, inUse.Detail));
        Assert.Equal([
            "The zone zone:Zone_Li01_blue stays, and the nav map still shows its look nebula. Use scene_set_map_look to " +
            "change the look, or delete the zone too.",
            $"No nebula or asteroid field uses the file {NewMist} of the active mod now. The export still copies it. " +
            "Delete it with scene_delete_volume_file.",
        ], Texts(deleted["notes"]));
        Assert.NotNull(session.Get(SceneWorkspace.Zone("Zone_Li01_blue")));
        Assert.Equal(("applied", NewMist), ((string?)removed["status"], (string?)removed["file"]));
        Assert.Contains(NewMist, Texts(removed["files"]));
        Assert.Null(session.WorkingSections(NewMist));
        Assert.Equal(("invalid_value", VolumePlans.NotOwnFile), (game.Code, game.Detail));
        session.Undo();
        Assert.NotNull(session.WorkingSections(NewMist));
    }

    /// <summary>A delete of a field of a retail file names only the look of its zone. The file is not a file of the
    /// active mod. A delete of the zone too gives no note, and neither does a zone without a nav map look.</summary>
    [Fact]
    public void ADeleteOfAVolumeOfAGameFileNamesOnlyTheLookOfItsZone()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var deleted = Ok(host, "delete_items", """{ "refs": ["field:Zone_Li02_stones"] }""");
        session.Undo();
        var both = Ok(host, "delete_items", """{ "refs": ["field:Zone_Li02_stones", "zone:Zone_Li02_stones"] }""");
        var plain = Ok(host, "delete_items", """{ "refs": ["nebula:Zone_cloud"] }""");

        Assert.Equal(["The zone zone:Zone_Li02_stones stays, and the nav map still shows its look rock. Use " +
                      "scene_set_map_look to change the look, or delete the zone too."], Texts(deleted["notes"]));
        Assert.Empty(both["notes"]!.AsArray());
        // The zone of the cloud has no look, and it still holds the field of Li01.
        Assert.Empty(plain["notes"]!.AsArray());
    }

    /// <summary>
    /// duplicate_items with volume_files copy gives the copy of a field its own file, and copies the plain hole zone of
    /// the file. A note names the new file. With share, the copy keeps the file. volume_files without a nebula or a field
    /// to copy gives invalid_argument.
    /// </summary>
    [Fact]
    public void DuplicateWithVolumeFilesCopyGivesTheCopyItsOwnFile()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var copied = Ok(host, "duplicate_items", """{ "refs": ["field:Zone_Li02_stones"], "volume_files": "copy", "offset": [0, 0, 5000] }""");
        var objects = Error(host, "duplicate_items", """{ "refs": ["obj:Li01_01"], "volume_files": "copy" }""");

        const string file = @"DATA\MODS\act\SOLAR\ASTEROIDS\li02_stones_1.ini";
        Assert.Equal([$"The copies of the nebulae and the asteroid fields have the new files {file} in the active mod."],
            Texts(copied["notes"]));
        var adds = Texts(copied["adds"]);
        Assert.Contains("field:Zone_Li02_stones_1", adds);
        Assert.Contains("zone:Zone_Li02_mist_hole_02", adds);
        Assert.Equal(@"MODS\act\SOLAR\ASTEROIDS\li02_stones_1.ini",
            Line(session, SceneWorkspace.Li02("Asteroids", "Zone_Li02_stones_1"), "file"));
        Assert.Equal(("invalid_argument", ToolInput.BadArgument), (objects.Code, objects.Detail));
        Assert.Equal(1, session.Revision);
    }

    /// <summary>
    /// get_item of a nebula gives the volume view. The zone has its shape, its extent, its look and its color. The view
    /// also gives the file and its origin, the sections with plain labels, and the holes with their depth and their
    /// roles.
    /// include_raw gives the text of the section and of the file.
    /// </summary>
    [Fact]
    public void GetItemOfANebulaGivesTheVolumeView()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        host.Names[261001] = "Mist";

        var item = Ok(host, "get_item", """{ "ref": "nebula:Zone_Li02_mist", "include_raw": true }""");

        Assert.Equal("volume", (string?)item["kind"]);
        var view = item["volume"]!;
        Assert.Equal(("nebula:Zone_Li02_mist", "nebula", "Mist"),
            ((string?)view["ref"], (string?)view["kind"], (string?)view["name"]));
        var zone = view["zone"]!;
        Assert.Equal(("zone:Zone_Li02_mist", "ellipsoid", "[8000,4000,6000]", "nebula", "[40,50,60]", 0.2f),
            ((string?)zone["ref"], (string?)zone["shape"], zone["extent"]!.ToJsonString(),
                (string?)zone["map_look"], zone["map_color"]!.ToJsonString(), (float?)zone["edge_fraction"]));
        Assert.Equal((VolumePlanWorkspace.MistPath, "base"), ((string?)view["file"], (string?)view["file_origin"]));
        Assert.Empty(view["shared_by"]!.AsArray());
        var sections = view["sections"]!.AsArray();
        Assert.Equal([("fog", "Fog"), ("exterior", "Outer cloud")],
            sections.Select(s => ((string?)s!["id"], (string?)s["label"])));
        var fogOn = sections[0]!["keys"]!.AsArray().First(k => (string?)k!["key"] == "fog_enabled")!;
        Assert.Equal(("Fog on", false, true), ((string?)fogOn["label"], (bool?)fogOn["retail_reads"], (bool?)fogOn["play_reads"]));
        var holes = view["holes"]!.AsArray();
        Assert.Equal([("Zone_Li02_mist_hole_01", "inside", "[]"), ("Zone_Li02_lane", "inside", "[\"trade_lane\"]")],
            holes.Select(h => ((string?)h!["zone"], (string?)h["inside"], h["roles"]!.ToJsonString())));
        Assert.Equal(("fog_far", "fog_far", "[800]"),
            ((string?)holes[0]!["values"]![0]!["name"], (string?)holes[0]!["values"]![0]!["key"],
                holes[0]!["values"]![0]!["values"]!.ToJsonString()));
        Assert.Null(view["asteroids"]);
        Assert.Null(view["loot"]);
        Assert.Equal(0, (int?)view["render"]!["outer_puffs"]);
        Assert.StartsWith("[Nebula]", (string?)view["raw"]!["section"]);
        Assert.Contains("[Exclusion Zones]", (string?)view["raw"]!["file"]);
    }

    /// <summary>
    /// get_item of a field gives its loot rows, and drops_loot is false without moving asteroids. A cube asteroid and a
    /// moving asteroid give their rows. The render counts give the far asteroids, and no cube places without a counter of
    /// the host.
    /// </summary>
    [Fact]
    public void GetItemOfAFieldGivesItsAsteroidsAndItsLoot()
    {
        using var ws = VolumePlanWorkspace.Create();
        ws.WriteBase(VolumePlanWorkspace.StonesPath, VolumePlanWorkspace.Stones + """

            [Cube]
            asteroid = rock_a, 0.5, -1, 0, 0, 90, 0
            asteroid = mine_a, 0, 0, 1, 0, 0, 0, mine
            [AsteroidBillboards]
            count = 300
            [DynamicAsteroids]
            asteroid = small_rock
            count = 12
            placement_radius = 500
            """);
        var session = ws.Session("act");
        var host = new TestAgentHost(session);

        var view = Ok(host, "get_item", """{ "ref": "field:Zone_Li02_stones" }""")["volume"]!;

        Assert.Equal("asteroid_field", (string?)view["kind"]);
        var cube = view["asteroids"]!["cube"]!.AsArray();
        Assert.Equal([("rock_a", "[0.5,-1,0]", "rock"), ("mine_a", "[0,0,1]", "mine")],
            cube.Select(c => ((string?)c!["asteroid"], c["position"]!.ToJsonString(), (string?)c["kind"])));
        var moving = view["asteroids"]!["dynamic"]![0]!;
        Assert.Equal(("small_rock", 12f, 500f), ((string?)moving["asteroid"], (float?)moving["count"], (float?)moving["placement_radius"]));
        var loot = view["loot"]!;
        Assert.Equal([("Zone_Li02_mist_hole_01", "[1,2]"), (null, "[3,4]")],
            loot["rows"]!.AsArray().Select(r => ((string?)r!["zone"], r["count"]!.ToJsonString())));
        // The lists of the workspace have no moving asteroid small_rock, so no asteroid drops the loot.
        Assert.False((bool?)loot["drops_loot"]);
        Assert.Equal((300, null), ((int?)view["render"]!["billboards"], (int?)view["render"]!["cube_places"]));
        // The hole zone is at the nebula of Li02, far from the field.
        Assert.Equal("outside", (string?)view["holes"]![0]!["inside"]);
    }

    /// <summary>get_system gives the volume rows with their zones, their files and their file states. A field that uses
    /// the file of another item is shared.</summary>
    [Fact]
    public void GetSystemGivesTheVolumeRows()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        Ok(host, "scene_create_volume", """
            { "system": "Li02", "kind": "asteroid_field", "template": "field:Zone_Li02_stones", "file": "share",
              "zone": "zone:Zone_li02" }
            """);

        var rows = Ok(host, "get_system", """{ "system": "Li02" }""")["volumes"]!.AsArray();

        Assert.Equal([
            ("nebula:Zone_Li02_mist", "nebula", "zone:Zone_Li02_mist", VolumePlanWorkspace.MistPath, false, false),
            ("field:Zone_Li02_stones", "asteroid_field", "zone:Zone_Li02_stones", VolumePlanWorkspace.StonesPath, true, false),
            ("field:Zone_li02", "asteroid_field", "zone:Zone_li02", VolumePlanWorkspace.StonesPath, true, false),
        ], rows.Select(r => ((string?)r!["ref"], (string?)r["kind"], (string?)r["zone"], (string?)r["file"],
            (bool)r["shared"]!, (bool)r["own_file"]!)));
    }

    /// <summary>list_items with contains gives the zones, nebulae and fields whose zone holds the point, and no object.
    /// The row of a hole zone names the items whose files name it as a hole.</summary>
    [Fact]
    public void ListItemsContainsFindsTheVolumesAtAPointAndMarksTheHoles()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var rows = Ok(host, "list_items", """{ "system": "Li02", "contains": [5050, 0, 0] }""")["rows"]!.AsArray();
        var all = Ok(host, "list_items", """{ "system": "Li02", "kinds": ["zone"] }""")["rows"]!.AsArray();

        Assert.Equal(["zone:Zone_Li02_mist", "zone:Zone_Li02_mist_hole_01", "nebula:Zone_Li02_mist"],
            rows.Select(r => (string?)r!["ref"]));
        Assert.Equal("[\"nebula:Zone_Li02_mist\",\"field:Zone_Li02_stones\"]", rows[1]!["hole_of"]!.ToJsonString());
        Assert.Null(rows[0]!["hole_of"]);
        Assert.Equal("[\"nebula:Zone_Li02_mist\"]",
            all.First(r => (string?)r!["ref"] == "zone:Zone_Li02_lane")!["hole_of"]!.ToJsonString());
    }

    /// <summary>The resource of the template volumes gives the 12 rows of the rule data with the size line of each
    /// extent. With a profile, exists tells if the edit view has the item. The synthetic data has none of them.</summary>
    [Fact]
    public void TheTemplateResourceTellsIfTheProfileHasEachItem()
    {
        var (ws, _, host) = Volumes();
        using var _ = ws;

        var templates = JsonNode.Parse(AgentResources.Find("openlancer://catalog/volume-templates")!.Read(host))!["templates"]!
            .AsArray();

        Assert.Equal(12, templates.Count);
        Assert.All(templates, t => Assert.False((bool?)t!["exists"]));
        var lava = templates.First(t => (string?)t!["id"] == "lava_field")!;
        Assert.Equal(("asteroid_field", "ellipsoid", "[18000,1000,18000]"),
            ((string?)lava["kind"], (string?)lava["shape"], lava["size"]!.ToJsonString()));
    }
}
