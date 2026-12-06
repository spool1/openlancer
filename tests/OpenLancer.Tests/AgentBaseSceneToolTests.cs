using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Editor.Agent;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The agent tools of the base scenes (sections C.11, E.2, E.3 and E.4 of the dialogue design): the tool
/// <c>base_scene_create</c> with each refusal, the spots of the rooms in <c>get_base</c>, and the generic tools on a
/// <c>list:base_scene/</c> reference. The data is made up (see <see cref="BaseSceneWorkspace"/>).
/// </summary>
public sealed class AgentBaseSceneToolTests
{
    private const string Scene = @"DATA\MISSIONS\act\SCENES\ol_bar_meet.ini";
    private const string SceneRef = @"list:base_scene/MISSIONS\act\SCENES\ol_bar_meet.ini";
    private const string Fidget = @"DATA\SCRIPTS\EXTRAS\ol_fidget.thn";

    /// <summary>A room cutscene whose path relative to the data folder has 64 characters, one more than the games
    /// read.</summary>
    private const string LongCutscene = @"DATA\MISSIONS\OL\ol_bar_talk_with_a_very_long_name_for_the_test_01.thn";

    private static readonly string Trigger = $"trg:{BaseSceneWorkspace.MissionPath}#tr_space";

    private static readonly SectionRef Encounter = new(Scene, new SectionIdentity("CharacterEncounter", null));

    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) Host()
    {
        var ws = BaseSceneWorkspace.Create(scene: null);
        ws.WriteBase(Fidget, "duration = 1\nentities = {}\nevents = {}\n");
        ws.WriteBase(LongCutscene, """
            duration = 5
            entities = {
                { entity_name = "Juni", type = DEFORMABLE, template_name = "ol_costume", userprops = { Actor = "juni" } }
            }
            events = {}
            """);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>The arguments of a new scene: a character of the base game on its own spot, and a new character with a
    /// costume and a fidget on the spot of the reserve. The base, the room and the spots are in another letter case
    /// than the game data. More arguments come after <paramref name="extra"/>, which starts with a comma.</summary>
    private static string Request(string name = "ol_bar_meet", string extra = "") => $$"""
        {
            "name": {{Json(name)}}, "base": "ol01_01_base", "room": "bar",
            "cutscene": {{Json("thn:" + BaseSceneWorkspace.CutscenePath)}},
            "characters": [
                { "actor": "juni", "npc": "ol_juni", "spot": "zs/npc/bar/01/a/stand" },
                { "actor": "trent", "costume": "OL_COSTUME", "fidget": {{Json("thn:" + Fidget)}} }
            ],
            "spots": ["zs/npc/bar/02/a/stand"]{{extra}}
        }
        """;

    /// <summary>The lines of the sections of a file, one text for each section, or null when W has no such
    /// file.</summary>
    private static List<string>? Sections(EditSession session, string path) =>
        session.WorkingSections(path)?.Select(s => $"[{s.Name}] " + string.Join("; ",
            s.Select(e => $"{e.Name} = {string.Join(", ", e.Select(v => v.ToString()))}"))).ToList();

    private static List<string> TriggerLines(EditSession session) =>
        Sections(session, BaseSceneWorkspace.MissionPath)!.Single(s => s.Contains("nickname = tr_space")).Split("; ").ToList();

    private static (string? Code, string? Detail, string? Field) Refusal(AgentHost host, string tool, string arguments)
    {
        var result = Call(host, tool, arguments);
        Assert.True(result.IsError, result.Text);
        Assert.Empty(SchemaCheck.Problems(AgentTools.Find(tool)!.OutputSchema, result.Content));
        return ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]);
    }

    private static List<string?> Texts(JsonNode? array) => array!.AsArray().Select(n => (string?)n).ToList();

    /// <summary>
    /// A new scene makes its file, its new character in specific_npc.ini and the Act_AddRTC line with repeatable, as
    /// one undo step with the label of the agent. The adds start with the list:base_scene/ reference, then the
    /// [CharacterEncounter], the [NPC] and the line. The line ran as a mission command, so the result gives its inverse
    /// and the version of the script.
    /// </summary>
    [Fact]
    public void ACreateMakesTheSceneAndItsAddLineInOneUndoStepWithAnInverse()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        var before = TriggerLines(session);

        var result = Ok(host, "base_scene_create", Request(extra: $$""", "add_to": {{Json(Trigger)}}, "repeatable": true"""));

        var adds = Texts(result["adds"]);
        Assert.Equal([SceneRef, ItemRefs.Of(Encounter),
            ItemRefs.Of(new SectionRef(BaseSceneWorkspace.SpecificNpcPath, new SectionIdentity("NPC", "ol_bar_meet_trent")))],
            adds.Take(3));
        Assert.StartsWith($"line:{BaseSceneWorkspace.MissionPath}#", adds[3]);
        Assert.Equal(4, adds.Count);
        Assert.NotNull(result["inverse"]);
        Assert.NotNull(result["versions"]![BaseSceneWorkspace.MissionPath]);
        Assert.Equal("Agent: Create base scene ol_bar_meet", session.UndoLabel);
        Assert.Equal(
        [
            @"[CharacterEncounter] Location = Ol01_01_Base, Bar; action = MISSIONS\OL\ol_bar_talk.thn; autoplay = True",
            "[Reserve] spot = Zs/NPC/Bar/02/A/Stand",
            "[Char] npc = ol_juni; actor = juni; spot = Zs/NPC/Bar/01/A/Stand",
            @"[Char] npc = ol_bar_meet_trent; actor = trent; fidget = SCRIPTS\EXTRAS\ol_fidget.thn",
        ], Sections(session, Scene)!.Select(s => s.Replace(@"missions\ol", @"MISSIONS\OL")));
        Assert.Equal([.. before, @"Act_AddRTC = MISSIONS\act\SCENES\ol_bar_meet.ini, repeatable"], TriggerLines(session));

        Ok(host, "undo");

        Assert.Null(Sections(session, Scene));
        Assert.Equal(before, TriggerLines(session));
        Assert.DoesNotContain(Sections(session, BaseSceneWorkspace.SpecificNpcPath)!, s => s.Contains("ol_bar_meet_trent"));
    }

    /// <summary>A preview gives the result and changes nothing. A scene without a trigger has no line and no inverse,
    /// and autoplay false writes no autoplay line.</summary>
    [Fact]
    public void APreviewChangesNothingAndASceneWithoutATriggerHasNoLine()
    {
        var (ws, session, host) = Host();
        using var _ = ws;

        var preview = Ok(host, "base_scene_create", Request(extra: """, "preview": true"""));
        Assert.Equal("previewed", (string?)preview["status"]);
        Assert.Null(Sections(session, Scene));

        var result = Ok(host, "base_scene_create", Request(extra: """, "autoplay": false"""));

        Assert.Equal(SceneRef, Texts(result["adds"])[0]);
        Assert.Null(result["inverse"]);
        Assert.Equal(@"[CharacterEncounter] Location = Ol01_01_Base, Bar; action = MISSIONS\OL\ol_bar_talk.thn",
            Sections(session, Scene)![0].Replace(@"missions\ol", @"MISSIONS\OL"));
    }

    /// <summary>Each refusal of the plan gives its error kind, its detail code and the argument that it names. Nothing
    /// changes.</summary>
    [Theory]
    [InlineData("""{ "base": "ol99_01_base" }""", "not_found", "BaseNotFound", "base")]
    [InlineData("""{ "room": "Cargo_Hold" }""", "not_found", "RoomNotFound", "room")]
    [InlineData("""{ "spots": ["Zs/NPC/Bar/09/A/Stand"] }""", "not_found", "SpotNotFound", "spots")]
    [InlineData("""{ "spots": null }""", "invalid_argument", "TooFewSpots", "spots")]
    [InlineData("""{ "cutscene": "space" }""", "refused", "SpaceCutscene", "cutscene")]
    [InlineData("""{ "cutscene": "long" }""", "invalid_value", "PathTooLong", "cutscene")]
    [InlineData("""{ "actor": "bartender" }""", "not_found", "ActorNotFound", "characters[0].actor")]
    [InlineData("""{ "actor": "a_32_character_actor_name_for_ol" }""", "invalid_argument", "BadArgument", "characters[0].actor")]
    [InlineData("""{ "npc": "ol_nobody" }""", "not_found", "NpcNotFound", "characters[0].npc")]
    [InlineData("""{ "costume": "ol_costume" }""", "invalid_argument", "CostumeAndNpc", "characters[0].npc")]
    [InlineData("""{ "costume2": "ol_no_costume" }""", "not_found", "CostumeNotFound", "characters[1].costume")]
    [InlineData("""{ "actor2": "JUNI" }""", "invalid_argument", "ActorRepeated", "characters[1].actor")]
    [InlineData("""{ "spot2": "Zs/NPC/Bar/09/A/Stand" }""", "not_found", "SpotNotFound", "characters[1].spot")]
    [InlineData("""{ "name": "CON" }""", "invalid_value", "NameInvalid", "name")]
    [InlineData("""{ "repeatable": true }""", "invalid_argument", "FieldValue", "repeatable")]
    public void EachRefusalGivesItsDetailAndItsArgument(string change, string code, string detail, string field)
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        var parts = JsonNode.Parse(change)!.AsObject();
        var request = JsonNode.Parse(Request())!.AsObject();
        var first = request["characters"]![0]!.AsObject();
        var second = request["characters"]![1]!.AsObject();
        foreach (var (key, value) in parts)
        {
            switch (key)
            {
                case "actor" or "npc" or "costume":
                    first[key] = value!.DeepClone();
                    break;
                case "actor2" or "costume2" or "spot2":
                    second[key[..^1]] = value!.DeepClone();
                    break;
                case "cutscene":
                    request[key] = "thn:" + ((string?)value == "space" ? BaseSceneWorkspace.SpaceCutscenePath : LongCutscene);
                    break;
                default:
                    if (value == null)
                        request.Remove(key);
                    else
                        request[key] = value.DeepClone();
                    break;
            }
        }
        var revision = session.Revision;

        Assert.Equal((code, detail, field), Refusal(host, "base_scene_create", request.ToJsonString()));
        Assert.Equal(revision, session.Revision);
        Assert.Null(Sections(session, Scene));
    }

    /// <summary>A name that a file has gives name_taken with PathInUse. A trigger that the script does not have gives
    /// the error of the mission commands with the argument add_to, and the batch takes back the new file.</summary>
    [Fact]
    public void ATakenNameAndAnUnknownTriggerRefuseAndChangeNothing()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        Ok(host, "base_scene_create", Request());
        var revision = session.Revision;

        Assert.Equal(("name_taken", "PathInUse", "name"), Refusal(host, "base_scene_create", Request()));
        var trigger = Refusal(host, "base_scene_create",
            Request("ol_bar_other", $$""", "add_to": {{Json($"trg:{BaseSceneWorkspace.MissionPath}#tr_none")}}"""));

        Assert.Equal(("not_found", "add_to"), (trigger.Code, trigger.Field));
        Assert.Equal(revision, session.Revision);
        Assert.Null(Sections(session, @"DATA\MISSIONS\act\SCENES\ol_bar_other.ini"));
    }

    /// <summary>get_base gives the spots of each room: the zs and zg markers and cameras of its set script, in file
    /// order. Each spot has its place, and the place of a camera 2.5 m in front of it and 1.5 m above it. The rotations
    /// are in degrees, as cutscene_add_entity takes them. A character at the spot faces -Z of its rotation, and a camera
    /// looks along its -Z. So the camera has the rotation of the spot after a half turn about Y.</summary>
    [Fact]
    public void GetBaseGivesTheSpotsOfEachRoomWithTheirPlaces()
    {
        var (ws, _, host) = Host();
        using var __ = ws;

        var detail = Ok(host, "get_base", """{ "base": "Ol01_01_Base" }""");

        var bar = detail["rooms"]!.AsArray().Single(r => (string?)r!["nickname"] == "Bar")!;
        var spots = bar["spots"]!.AsArray();
        Assert.Equal(BaseSceneWorkspace.BarSpots, spots.Select(s => (string?)s!["name"]));
        Assert.Equal([0f, 0, 0], Numbers(spots[0]!["position"]));
        Assert.Equal([0f, 0, 0], Numbers(spots[0]!["orientation"]));
        Assert.Equal([0f, 1.5f, -2.5f], Numbers(spots[0]!["camera_position"]), new NearFloat());
        Assert.Equal([0f, 180, 0], Numbers(spots[0]!["camera_orientation"]).Select(MathF.Abs), new NearFloat());
        Assert.Equal([1f, 0, -2], Numbers(spots[1]!["position"]));
        Assert.Equal([0f, 90, 0], Numbers(spots[1]!["orientation"]));
        Assert.Equal([-1.5f, 1.5f, -2], Numbers(spots[1]!["camera_position"]), new NearFloat());
        Assert.Equal([0f, -90, 0], Numbers(spots[1]!["camera_orientation"]), new NearFloat());
    }

    private static float[] Numbers(JsonNode? array) => array!.AsArray().Select(n => (float)n!).ToArray();

    private sealed class NearFloat : IEqualityComparer<float>
    {
        public bool Equals(float x, float y) => MathF.Abs(x - y) < 1e-4f;

        public int GetHashCode(float value) => 0;
    }

    /// <summary>
    /// get_item with a list:base_scene/ reference gives the base, the room, the cutscene, the characters with their
    /// NPC, costume and name, the spots of the reserve and of the room, and the mission lines that name the scene. The
    /// list of the base scenes gives the same reference, and find_references gives the same lines, also for the sec:
    /// reference of the [CharacterEncounter].
    /// </summary>
    [Fact]
    public void GetItemGivesTheSceneAndFindReferencesGivesItsMissionLines()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        Ok(host, "base_scene_create", Request(extra: $$""", "add_to": {{Json(Trigger)}}"""));
        Ok(host, "set_text", """{ "ref": "sec:DATA\\MISSIONS\\specific_npc.ini#NPC/ol_bar_meet_trent", "field": "individual_name", "text": "Trent's friend" }""");

        var item = Ok(host, "get_item", $$"""{ "ref": {{Json(SceneRef)}} }""");
        var references = Ok(host, "find_references", $$"""{ "ref": {{Json(SceneRef)}} }""");
        var bySection = Ok(host, "find_references", $$"""{ "ref": {{Json(ItemRefs.Of(Encounter))}} }""");
        var values = Ok(host, "list_values", """{ "list": "base_scene", "text": "ol_bar_meet" }""");

        Assert.Equal("base_scene", (string?)item["kind"]);
        var scene = item["base_scene"]!;
        Assert.Equal((SceneRef, Scene, ItemRefs.Of(Encounter), "Ol01_01_Base", "Bar", "thn:" + BaseSceneWorkspace.CutscenePath, true),
            ((string?)scene["ref"], (string?)scene["file"], (string?)scene["encounter"], (string?)scene["base"],
                (string?)scene["room"], (string?)scene["cutscene"], (bool)scene["autoplay"]!));
        Assert.Equal(["Zs/NPC/Bar/02/A/Stand"], Texts(scene["spots"]));
        Assert.Equal(BaseSceneWorkspace.BarSpots, Texts(scene["room_spots"]));
        var characters = scene["characters"]!.AsArray();
        Assert.Equal(("juni", "ol_juni", "Zs/NPC/Bar/01/A/Stand", "ol_costume"),
            ((string?)characters[0]!["actor"], (string?)characters[0]!["npc"], (string?)characters[0]!["spot"],
                (string?)characters[0]!["costume"]));
        Assert.Equal(("ol_bar_meet_trent", "Trent's friend", "thn:" + Fidget),
            ((string?)characters[1]!["npc"], (string?)characters[1]!["name"], (string?)characters[1]!["fidget"]));
        Assert.Equal(("active_mod", true), ((string?)scene["origin"]!["layer"], (bool)scene["origin"]!["unsaved"]!));
        var line = scene["mission_lines"]!.AsArray().Single()!;
        Assert.Equal("Act_AddRTC", (string?)line["key"]);
        Assert.Equal([(string?)line["line"]], references["mission_lines"]!.AsArray().Select(l => (string?)l!["line"]));
        Assert.Equal([(string?)line["line"]], bySection["mission_lines"]!.AsArray().Select(l => (string?)l!["line"]));
        Assert.Null(references["mentions"]);
        Assert.Equal([SceneRef], values["rows"]!.AsArray().Select(r => (string?)r!["ref"]));
    }

    /// <summary>select_items selects the [CharacterEncounter] of a scene, and open_view shows it in the Inspector. Both
    /// results give the reference of the scene, also for the sec: reference of the [CharacterEncounter].</summary>
    [Fact]
    public void SelectItemsAndOpenViewShowAScene()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");
        var editor = new FakeAgentEditor { Edits = session };
        var host = new EditorAgentHost(editor);
        var views = (FakeAgentViews)editor.Views;
        var reference = $"list:base_scene/{BaseSceneWorkspace.SceneValue}";
        var encounter = new SectionRef(BaseSceneWorkspace.ScenePath, new SectionIdentity("CharacterEncounter", null));

        var selected = Ok(host, "select_items", $$"""{ "refs": [{{Json(reference)}}] }""");
        var bySection = Ok(host, "select_items", $$"""{ "refs": [{{Json(ItemRefs.Of(encounter))}}] }""");
        var opened = Ok(host, "open_view", $$"""{ "item": {{Json(reference)}} }""");

        Assert.Equal([encounter, encounter], views.Selected.Select(s => s.Target.Section));
        Assert.Equal((reference, reference), ((string?)selected["ref"], (string?)bySection["ref"]));
        Assert.Equal(("item", reference), ((string?)opened["kind"], (string?)opened["ref"]));
        Assert.Equal([encounter], views.OpenedItems);
    }

    /// <summary>set_fields changes autoplay through the reference of the scene, and set_text gives the character of the
    /// scene its name. Each call is one Undo step. The retail games read only the key of autoplay, so a false value
    /// keeps the scene on, and null removes the line.</summary>
    [Fact]
    public void SetFieldsChangesTheSceneAndSetTextNamesItsCharacter()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        Ok(host, "base_scene_create", Request());

        Ok(host, "set_fields", $$"""{ "ref": {{Json(SceneRef)}}, "fields": { "autoplay": false } }""");
        Assert.Contains("autoplay = False", Sections(session, Scene)![0]);
        Assert.True((bool)Ok(host, "get_item", $$"""{ "ref": {{Json(SceneRef)}} }""")["base_scene"]!["autoplay"]!);
        Ok(host, "set_fields", $$"""{ "ref": {{Json(SceneRef)}}, "fields": { "autoplay": null } }""");
        var trent = (string)Ok(host, "get_item", $$"""{ "ref": {{Json(SceneRef)}} }""")["base_scene"]!["characters"]![1]!["ref"]!;
        Ok(host, "set_fields", $$"""{ "ref": {{Json(trent)}}, "fields": { "spot": "Zs/NPC/Bar/03/A/Sit" } }""");
        Ok(host, "set_text", """{ "ref": "sec:DATA\\MISSIONS\\specific_npc.ini#NPC/ol_bar_meet_trent", "field": "individual_name", "text": "Mira" }""");

        Assert.DoesNotContain("autoplay", Sections(session, Scene)![0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("spot = Zs/NPC/Bar/03/A/Sit", Sections(session, Scene)![3]);
        var item = Ok(host, "get_item", $$"""{ "ref": {{Json(SceneRef)}} }""");
        Assert.False((bool)item["base_scene"]!["autoplay"]!);
        Assert.Equal("Mira", (string?)item["base_scene"]!["characters"]![1]!["name"]);
        Ok(host, "undo");
        Assert.Equal("", (string?)Ok(host, "get_item", $$"""{ "ref": {{Json(SceneRef)}} }""")["base_scene"]!["characters"]![1]!["name"]);
    }

    /// <summary>
    /// A spot of a [Char] that the room does not have is an error of the base scene checks. The game reads it as no
    /// spot, so the reserve has no free spot for the other character, and that [Char] gets a warning. set_fields gives
    /// both in new_problems. check with the scope item gives the problems of the whole scene for the reference of the
    /// scene, and only the error for the reference of the [Char]. get_item gives them with the scene and gives the
    /// error at the field of the [Char]. undo takes the problems back.
    /// </summary>
    [Fact]
    public void ABadSpotIsAProblemOfTheItemInCheckSetFieldsAndGetItem()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        Ok(host, "base_scene_create", Request());
        var characters = Ok(host, "get_item", $$"""{ "ref": {{Json(SceneRef)}} }""")["base_scene"]!["characters"]!;
        var (juni, trent) = ((string)characters[0]!["ref"]!, (string)characters[1]!["ref"]!);
        const string spotError = "The room Bar of the base Ol01_01_Base has no spot Zs/NPC/Bar/09/A/Stand.";
        (int, int) Counts(string reference)
        {
            var check = Ok(host, "check", $$"""{ "scope": "item", "ref": {{Json(reference)}} }""");
            Assert.All(check["problems"]!.AsArray().Where(p => (string?)p!["severity"] == "error"),
                p => Assert.StartsWith(spotError, (string?)p!["message"]));
            return ((int)check["errors"]!, (int)check["warnings"]!);
        }
        Assert.Equal((0, 0), Counts(SceneRef));

        var set = Ok(host, "set_fields", $$"""{ "ref": {{Json(juni)}}, "fields": { "spot": "Zs/NPC/Bar/09/A/Stand" } }""");

        var added = set["new_problems"]!.AsArray();
        Assert.Equal([(juni, "error"), (trent, "warning")],
            added.Select(p => ((string?)p!["ref"], (string?)p!["severity"])));
        Assert.StartsWith(spotError, (string?)added[0]!["message"]);
        Assert.Contains("2 characters without a spot", (string?)added[1]!["message"]);
        Assert.Equal([(1, 1), (1, 1), (1, 0)], new[] { SceneRef, ItemRefs.Of(Encounter), juni }.Select(Counts));
        Assert.Equal(2, Ok(host, "get_item", $$"""{ "ref": {{Json(SceneRef)}} }""")["base_scene"]!["problems"]!.AsArray().Count);
        Assert.Contains(spotError, Ok(host, "get_item", $$"""{ "ref": {{Json(juni)}} }""").ToJsonString(),
            System.StringComparison.Ordinal);

        Ok(host, "undo");

        Assert.Equal((0, 0), Counts(SceneRef));
    }

    /// <summary>A call with more rows in characters or in spots than the item limit gives the limit error with the
    /// argument, and changes nothing.</summary>
    [Theory]
    [InlineData("characters")]
    [InlineData("spots")]
    public void MoreRowsThanTheItemLimitRefuse(string field)
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        var request = JsonNode.Parse(Request())!.AsObject();
        if (field == "spots")
        {
            request["characters"]!.AsArray().RemoveAt(1);
            request["spots"]!.AsArray().Add("zs/npc/bar/03/a/sit");
        }
        host.TestLimits = new AgentLimits { EditItems = 1 };
        var revision = session.Revision;

        Assert.Equal(("limit", "EditItems", field), Refusal(host, "base_scene_create", request.ToJsonString()));
        Assert.Equal(revision, session.Revision);
        Assert.Null(Sections(session, Scene));
    }

    /// <summary>
    /// rename_item moves the scene file and changes the Act_AddRTC line, so it needs confirm: true. The result gives the
    /// old and the new list:base_scene/ reference. delete_items then removes the file and its new [NPC], and the line
    /// shows "Missing", so it needs confirm: true too.
    /// </summary>
    [Fact]
    public void RenameAndDeleteOfASceneChangeTheMissionLinesWithAConfirmation()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        Ok(host, "base_scene_create", Request(extra: $$""", "add_to": {{Json(Trigger)}}"""));
        const string renamedRef = @"list:base_scene/MISSIONS\act\SCENES\ol_bar_chat.ini";

        var ask = Error(host, "rename_item", $$"""{ "ref": {{Json(SceneRef)}}, "new_name": "ol_bar_chat" }""");
        var rename = Ok(host, "rename_item", $$"""{ "ref": {{Json(SceneRef)}}, "new_name": "ol_bar_chat", "confirm": true }""");

        Assert.Equal("needs_confirmation", ask.Code);
        var renamed = rename["renames"]!.AsArray().Single()!;
        Assert.Equal((SceneRef, renamedRef), ((string?)renamed["from"], (string?)renamed["to"]));
        Assert.Null(Sections(session, Scene));
        Assert.Contains(@"Act_AddRTC = MISSIONS\act\SCENES\ol_bar_chat.ini", TriggerLines(session));

        var askDelete = Error(host, "delete_items", $$"""{ "refs": [{{Json(renamedRef)}}] }""");
        var delete = Ok(host, "delete_items", $$"""{ "refs": [{{Json(renamedRef)}}], "confirm": true }""");

        Assert.Equal("needs_confirmation", askDelete.Code);
        Assert.Contains(renamedRef, delete["deletes"]!.AsArray().Select(d => (string?)d!["ref"]));
        Assert.Null(Sections(session, @"DATA\MISSIONS\act\SCENES\ol_bar_chat.ini"));
        Assert.DoesNotContain(Sections(session, BaseSceneWorkspace.SpecificNpcPath)!, s => s.Contains("ol_bar_meet_trent"));
        Assert.Single(delete["missing"]!.AsArray());
    }

    /// <summary>A base scene of the base game keeps its name and stays: rename_item and delete_items refuse with
    /// NotOwnFile and name its reference. duplicate_items refuses each base scene.</summary>
    [Fact]
    public void ABaseGameSceneRefusesARenameADeleteAndACopy()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        var baseGame = @"list:base_scene/MISSIONS\OL\ol_bar_offer.ini";
        var revision = session.Revision;

        Assert.Equal(("refused", "NotOwnFile", "ref"),
            Refusal(host, "rename_item", $$"""{ "ref": {{Json(baseGame)}}, "new_name": "ol_bar_other" }"""));
        Assert.Equal(("refused", "NotOwnFile", "refs[0]"),
            Refusal(host, "delete_items", $$"""{ "refs": [{{Json(baseGame)}}] }"""));
        Assert.Equal(("refused", "BaseSceneCopy", "refs"),
            Refusal(host, "duplicate_items", $$"""{ "refs": [{{Json(baseGame)}}] }"""));
        Assert.Equal(revision, session.Revision);
    }

    /// <summary>base_scene_create is a step of edit_batch. A later step names the new scene by its list:base_scene/
    /// reference, and the batch is one Undo step.</summary>
    [Fact]
    public void ALaterStepOfABatchChangesTheNewScene()
    {
        var (ws, session, host) = Host();
        using var _ = ws;
        var create = JsonNode.Parse(Request(extra: $$""", "add_to": {{Json(Trigger)}}"""))!;

        var result = Ok(host, "edit_batch", new JsonObject
        {
            ["label"] = "Add the bar talk",
            ["steps"] = new JsonArray(
                new JsonObject { ["tool"] = "base_scene_create", ["arguments"] = create },
                new JsonObject
                {
                    ["tool"] = "set_fields",
                    ["arguments"] = new JsonObject { ["ref"] = SceneRef, ["fields"] = new JsonObject { ["autoplay"] = null } },
                }),
        }.ToJsonString());

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal(SceneRef, Texts(result["steps"]![0]!["adds"])[0]);
        Assert.DoesNotContain("autoplay", Sections(session, Scene)![0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"Act_AddRTC = MISSIONS\act\SCENES\ol_bar_meet.ini", TriggerLines(session));
        Ok(host, "undo");
        Assert.Null(Sections(session, Scene));
    }
}
