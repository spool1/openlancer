using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using LibreLancer.Data.GameData.World;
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
    /// Each volume tool previews without a change and gives the adds and the changes of the real call. With with_patch,
    /// the patch of the preview has the text of the system file and of the new file. A deleted file has no patch text,
    /// so file and files name it. The real call is one entry with the edit origin Agent, and one undo puts back the
    /// files. The delete of a file runs on a file that the first calls of the test make unused.
    /// </summary>
    [Fact]
    public void EachVolumeToolPreviewsAndIsOneAgentEntryThatOneUndoReverses()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;
        Ok(host, "scene_create_volume", $$"""{ {{Create}}, "file_name": "spare" }""");
        Ok(host, "delete_items", """{ "refs": ["nebula:Zone_Li01_blue"] }""");
        (string Tool, string Arguments, string? System)[] calls =
        [
            ("scene_create_volume", """{ "system": "Li02", "kind": "nebula", "template": "nebula:Zone_cloud", "position": [9000, 0, 0] }""",
                SceneWorkspace.Li02Path),
            ("scene_make_volume_unique", """{ "ref": "field:Zone_cloud" }""", SceneWorkspace.Li01Path),
            ("scene_delete_volume_file", """{ "file": "DATA\\MODS\\act\\SOLAR\\NEBULA\\spare.ini" }""", null),
        ];
        Assert.Equal(Tools, calls.Select(c => c.Tool));
        Assert.All(Tools, t => Assert.Equal(ToolGroup.Scene, AgentTools.Find(t)!.Group));

        foreach (var (tool, arguments, system) in calls)
        {
            var before = session.Revision;
            var label = session.UndoLabel;
            var preview = Ok(host, tool, arguments.Replace("{ ", "{ \"preview\": true, \"with_patch\": true, "));
            Assert.Equal(before, session.Revision);
            var file = (string)preview["file"]!;
            var patch = preview["patch"]!.AsObject().Select(p => p.Key).ToList();
            if (system == null)
            {
                Assert.Empty(patch);
                Assert.Contains(file, Texts(preview["files"]));
            }
            else
            {
                Assert.Contains(system, patch, StringComparer.OrdinalIgnoreCase);
                Assert.Contains(file, patch, StringComparer.OrdinalIgnoreCase);
            }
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

    /// <summary>
    /// map_look gives the new zone another look than the zone of the template, and fields gives it more keys. The rock
    /// field becomes a lava field, and the other keys of the template zone stay. get_system then gives the new field with
    /// its own file.
    /// </summary>
    [Fact]
    public void ACreateSetsTheMapLookAndTheFieldsOfTheNewZone()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var result = Ok(host, "scene_create_volume", """
            { "system": "Li01", "kind": "asteroid_field", "template": "field:Zone_Li02_stones", "position": [0, 0, 30000],
              "nickname": "Zone_Li01_lava", "map_look": "lava", "fields": { "sort": 42 } }
            """);
        var row = Ok(host, "get_system", """{ "system": "Li01" }""")["volumes"]!.AsArray()
            .Single(r => (string?)r!["ref"] == "field:Zone_Li01_lava")!;

        var zone = SceneWorkspace.Zone("Zone_Li01_lava");
        Assert.Equal(((int)ZonePropFlags.Lava).ToString(CultureInfo.InvariantCulture), Line(session, zone, "property_flags"));
        Assert.Equal("42", Line(session, zone, "sort"));
        Assert.Equal("3000, 1000, 3000", Line(session, zone, "size"));
        Assert.Equal(((string?)result["file"], "zone:Zone_Li01_lava", false, true),
            ((string?)row["file"], (string?)row["zone"], (bool)row["shared"]!, (bool)row["own_file"]!));
        Assert.True((bool?)result["new_file"]);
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

    /// <summary>
    /// scene_transform and set_text change the zone of a nebula or a field. A volume whose system has no such zone
    /// refuses with the detail VolumeNoZone. Such a volume has no nebula: reference, because the reference finds the
    /// volume through its zone. So the error, get_system and get_item name it by its sec: reference. The fields of the
    /// view show its zone line.
    /// </summary>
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
        var noText = Error(host, "set_text", $$"""{ "ref": {{Json(section)}}, "field": "ids_name", "text": "Lost" }""");
        var row = Ok(host, "get_system", """{ "system": "Li01" }""")["volumes"]!.AsArray().Last()!;
        var view = Ok(host, "get_item", $$"""{ "ref": {{Json((string)row["ref"]!)}} }""")["volume"]!;

        Assert.Equal(["zone:Zone_Li02_stones"], Texts(moved["changes"]));
        Assert.Equal("-6000, 0, 0", Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_stones"), "pos"));
        Assert.Equal(["zone:Zone_Li02_mist"], Texts(named["changes"]));
        Assert.Equal(("invalid_value", VolumeTools.VolumeNoZone), (gone.Code, gone.Detail));
        Assert.Equal($"The system of {section} has no zone Zone_gone. Give the item a zone of its system with " +
                     "set_fields first.", gone.Message, ignoreCase: true);
        Assert.Equal(("invalid_value", VolumeTools.VolumeNoZone), (noText.Code, noText.Detail));
        Assert.Equal(section, (string?)row["ref"], ignoreCase: true);
        Assert.Null(row["zone"]);
        Assert.Equal(section, (string?)view["ref"], ignoreCase: true);
        Assert.Null(view["zone"]);
        Assert.Equal("[\"Zone_gone\"]",
            view["fields"]!.AsArray().Single(f => (string?)f!["key"] == "zone")!["lines"]![0]!.ToJsonString());
        Assert.Empty(session.Get(SceneWorkspace.Li01("Nebula", "Zone_gone"))!.Lines("ids_name"));
    }

    /// <summary>A [Nebula] or an [Asteroids] section has no text key. So set_text with each text key of a nebula: or
    /// field: reference sets the text of the zone, also with the INI key ids_name or ids_info.</summary>
    [Fact]
    public void EachTextKeyOfAVolumeIsATextOfItsZone()
    {
        var (ws, session, host) = Volumes();
        using var _ = ws;

        var name = Ok(host, "set_text", """{ "ref": "nebula:Zone_Li02_mist", "field": "ids_name", "text": "Grey Mist" }""");
        var info = Ok(host, "set_text", """{ "ref": "field:Zone_Li02_stones", "field": "ids_info", "text": "Small rocks." }""");

        Assert.Equal(["zone:Zone_Li02_mist"], Texts(name["changes"]));
        Assert.Equal(["zone:Zone_Li02_stones"], Texts(info["changes"]));
        Assert.Empty(name["warnings"]!.AsArray());
        Assert.Empty(info["warnings"]!.AsArray());
        Assert.NotEqual("261001", Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_mist"), "ids_name"));
        Assert.NotNull(Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_stones"), "ids_info"));
        Assert.Empty(session.Get(VolumePlanWorkspace.MistNebula)!.Lines("ids_name"));
        Assert.Empty(session.Get(VolumePlanWorkspace.StonesField)!.Lines("ids_info"));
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
        var taken = Call(host, "scene_make_volume_unique", """{ "ref": "nebula:Zone_cloud", "file_name": "grey_mist" }""");

        const string own = @"DATA\MODS\act\SOLAR\NEBULA\grey_mist.ini";
        Assert.Equal(("nebula:Zone_Li02_mist", own, true),
            ((string?)result["volume"], (string?)result["file"], (bool?)result["new_file"]));
        Assert.Equal(["nebula:Zone_Li02_mist"], Texts(result["changes"]));
        Assert.Equal(@"MODS\act\SOLAR\NEBULA\grey_mist.ini", Line(session, VolumePlanWorkspace.MistNebula, "file"));
        Assert.Equal("no_change", (string?)again["status"]);
        Assert.Equal([$"The file {own} is already a separate file of the active mod."], Texts(again["notes"]));
        Assert.Equal((own, false), ((string?)again["file"], (bool?)again["new_file"]));
        Assert.Equal(("invalid_value", VolumePlans.NotAVolume), (notVolume.Code, notVolume.Detail));
        // The active mod has the file of the first call, so the same name refuses.
        Assert.True(taken.IsError, taken.Text);
        Assert.Equal(("name_taken", "file_name"), ((string?)taken.Content["code"], (string?)taken.Content["field"]));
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

    /// <summary>A zone that still holds the other volume of its pair gets no look note. The delete of the last volume
    /// of the zone names the look. A zone with only a hole bit has the look hole.</summary>
    [Theory]
    [InlineData((int)ZonePropFlags.Cloud, "nebula")]
    [InlineData((int)ZonePropFlags.Exclusion1, "hole")]
    public void TheLookNoteWaitsForTheLastVolumeOfTheZone(int flags, string look)
    {
        using var ws = VolumePlanWorkspace.Create(SceneWorkspace.Li01Text.Replace("size = 5000", $"size = 5000\nproperty_flags = {flags}"));
        var session = ws.Session("act");
        var host = new TestAgentHost(session);

        var first = Ok(host, "delete_items", """{ "refs": ["nebula:Zone_cloud"] }""");
        var last = Ok(host, "delete_items", """{ "refs": ["field:Zone_cloud"] }""");

        Assert.Empty(first["notes"]!.AsArray());
        Assert.Equal([$"The zone zone:Zone_cloud stays, and the nav map still shows its look {look}. Use " +
                      "scene_set_map_look to change the look, or delete the zone too."], Texts(last["notes"]));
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
    /// duplicate_items without volume_files gives the copy of a field the file of its original. The plan warns about the
    /// shared file, and a note names the ways to a separate file. get_item of each of the two names the other in
    /// shared_by.
    /// </summary>
    [Fact]
    public void DuplicateWithASharedFileNamesTheWaysToASeparateFile()
    {
        var (ws, _, host) = Volumes();
        using var _ = ws;

        var copied = Ok(host, "duplicate_items", """{ "refs": ["field:Zone_Li02_stones"], "offset": [0, 0, 5000] }""");
        var copy = Ok(host, "get_item", """{ "ref": "field:Zone_Li02_stones_1" }""")["volume"]!;
        var original = Ok(host, "get_item", """{ "ref": "field:Zone_Li02_stones" }""")["volume"]!;

        Assert.Contains(copied["warnings"]!.AsArray(), w => ((string?)w!["message"])!.EndsWith("A change of the file changes both."));
        Assert.Equal(["The copies of the nebulae and the asteroid fields use the files of their originals. For a separate " +
                      "file, use volume_files: copy, or call scene_make_volume_unique on the copy."], Texts(copied["notes"]));
        Assert.Equal(VolumePlanWorkspace.StonesPath, (string?)copy["file"]);
        Assert.Equal([("field:Zone_Li02_stones", "Li02")],
            copy["shared_by"]!.AsArray().Select(u => ((string?)u!["ref"], (string?)u["system"])));
        Assert.Equal([("field:Zone_Li02_stones_1", "Li02")],
            original["shared_by"]!.AsArray().Select(u => ((string?)u!["ref"], (string?)u["system"])));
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
        Assert.Equal([("file", "base"), ("zone", "base")],
            view["fields"]!.AsArray().Select(f => ((string?)f!["key"], (string?)f["origin"]!["layer"])));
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

    /// <summary>
    /// get_item gives the shapes of the shape files with their textures. A nebula with outer puff shapes in a sphere
    /// draws three rings of max_bits outer puffs. A hole whose center is in the fade band of the nebula zone is in the
    /// fade band. A field with a moving asteroid of the lists drops its loot.
    /// </summary>
    [Fact]
    public void GetItemGivesTheShapesTheOuterPuffsTheFadeBandAndTheLootDrop()
    {
        var li01 = VolumeWorkspace.Li01Volumes.Replace("size = 10000", "size = 10000\nedge_fraction = 0.2")
            .Replace("pos = 1000, 0, 0", "pos = 9500, 0, 0");
        using var ws = VolumeWorkspace.Create(li01: li01);
        var host = new TestAgentHost(ws.Session("act"));

        var nebula = Ok(host, "get_item", """{ "ref": "nebula:Zone_neb" }""")["volume"]!;
        var field = Ok(host, "get_item", """{ "ref": "field:Zone_rocks" }""")["volume"]!;

        Assert.Equal([("puff_a", "texture_name = puffs"), ("puff_b", "texture_name = puffs")],
            nebula["shapes"]!.AsArray().Select(s => ((string?)s!["shape"], (string?)s["texture"])));
        Assert.Equal(3 * 6, (int?)nebula["render"]!["outer_puffs"]);
        Assert.Equal("fade_band", (string?)nebula["holes"]![0]!["inside"]);
        Assert.Equal(["puff_a", "puff_b"], field["shapes"]!.AsArray().Select(s => (string?)s!["shape"]));
        Assert.True((bool?)field["loot"]!["drops_loot"]);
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
