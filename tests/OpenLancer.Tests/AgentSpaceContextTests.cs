using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The tool <c>get_space_context</c> (test H.1 item 13 of the space cutscene design): the uses with their start rules,
/// the exact starts and the ends, the anchor, the mission objects with their voices, the nav points, the system objects
/// in the radius, the entities, the form with script, system and anchor, and the refusals. The host has no loaded game
/// data, so the tool reads W. The names are synthetic.
/// </summary>
public sealed class AgentSpaceContextTests
{
    private const string MissionRef = "msn:" + SpaceScenesTests.MissionPath;

    /// <summary>
    /// The mission of the tests in Zz02: a ship with a label, a ship build and a voice, a solar, a ship of a formation
    /// and the formation, a ship in Zz01, two objectives with nav markers and the triggers of three space lines. The
    /// triggers t1, t2 and t3 start active. The trigger t1 relocates zz_escort and plays a.thn. A timer then ends the
    /// cutscene. t2 plays b.thn, and a comm line ends it. t3 spawns the formation and plays c.thn with the docking ring
    /// as the anchor.
    /// </summary>
    private const string Mission =
        "[NPC]\nnickname = escort_npc\nnpc_ship_arch = zz_escort_build\nvoice = zz_voice_escort\n" +
        "[MsnShip]\nnickname = zz_escort\nsystem = Zz02\nnpc = escort_npc\nposition = 1, 2, 3\n" +
        "orientation = 0.7071068, 0, 0.7071068, 0\nlabel = escorts\n" +
        "[MsnSolar]\nnickname = zz_buoy\nsystem = Zz02\narchetype = zz_buoy_arch\nposition = 4, 5, 6\n" +
        "orientation = 2, 0, 0, 0\nvoice = zz_voice_buoy\n" +
        "[MsnShip]\nnickname = zz_pirate\nnpc = escort_npc\n" +
        "[MsnFormation]\nnickname = zz_group\nposition = 7, 8, 9\nship = zz_pirate\n" +
        "[MsnShip]\nnickname = zz_far\nsystem = Zz01\nposition = 0, 0, 0\n" +
        "[NNObjective]\nnickname = obj_nav\ntype = navmarker, Zz02, 1, 2, 100, 200, 300\n" +
        "[NNObjective]\nnickname = obj_away\ntype = navmarker, Zz01, 1, 2, 5, 5, 5\n" +
        "[Trigger]\nnickname = t1\nInitState = ACTIVE\nsystem = Zz02\nAct_RelocateShip = zz_escort, 10, 20, 30\n" +
        "Act_CallThorn = missions\\mx01\\a.thn, zz_escort\nAct_ActTrig = t1_end\nAct_GiveObjList = escorts, ol_go\n" +
        "[Trigger]\nnickname = t1_end\nCnd_Timer = 12.5\nAct_RevertCam = no_params\n" +
        "[Trigger]\nnickname = t2\nInitState = ACTIVE\nsystem = Zz02\n" +
        "Act_CallThorn = missions\\mx01\\b.thn, zz_escort\nAct_ActTrig = t2_end\n" +
        "[Trigger]\nnickname = t2_end\nCnd_CommComplete = zz_line\nAct_RevertCam = no_params\n" +
        "[Trigger]\nnickname = t3\nInitState = ACTIVE\nsystem = Zz02\nAct_SpawnFormation = zz_group\n" +
        "Act_CallThorn = missions\\mx01\\c.thn, zz02_ring_1\n";

    /// <summary>The objects of Zz02: the docking ring with a voice, an object 10 m from the relocate of zz_escort, an
    /// object without a position, and an object 50 km away.</summary>
    private const string Objects =
        "[Object]\nnickname = zz02_ring_1\narchetype = zz_ring\npos = 100, 200, 300\nrotate = 0, 90, 0\nvoice = zz_voice_ring\n" +
        "[Object]\nnickname = zz02_near\narchetype = zz_rock\npos = 10, 20, 40\n" +
        "[Object]\nnickname = zz02_origin\narchetype = zz_rock\n" +
        "[Object]\nnickname = zz02_away\narchetype = zz_rock\npos = 10, 20, 50030\n";

    /// <summary>The install of <see cref="SpaceScenesTests.Install"/> with <see cref="Mission"/>, the ship build, the
    /// objects of Zz02 and the scripts a, b, c and d of <see cref="PointRefsTests.SpaceScript"/>.</summary>
    /// <param name="moreObjects">More sections of the system file of Zz02.</param>
    internal static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) Open(string moreObjects = "")
    {
        var ws = Install(moreObjects);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <inheritdoc cref="Open"/>
    internal static TestWorkspace Install(string moreObjects = "")
    {
        var ws = SpaceScenesTests.Install(Mission);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\ZZ02\zz02.ini", Objects + moreObjects);
        ws.WriteBase(@"DATA\MISSIONS\MX01\npcships.ini",
            "[NPCShipArch]\nnickname = zz_escort_build\nship_archetype = zz_fighter\n");
        foreach (var script in new[] { PointRefsTests.ScriptA, PointRefsTests.ScriptB, PointRefsTests.ScriptC, PointRefsTests.ScriptD })
            ws.WriteBase(script, PointRefsTests.SpaceScript);
        return ws;
    }

    private static string Thn(string path) => Json("thn:" + path);

    private static string Trg(string trigger) => $"trg:{SpaceScenesTests.MissionPath}#{trigger}";

    private static JsonObject Context(TestAgentHost host, string arguments) => Ok(host, "get_space_context", arguments);

    private static float[] Numbers(JsonNode? node) => node!.AsArray().Select(n => (float)n!).ToArray();

    private static string Pose(JsonNode? pose) => pose == null
        ? "-"
        : $"{string.Join(",", Numbers(pose["position"]))}/{string.Join(",", Numbers(pose["orientation"]))}";

    private static string Row(JsonNode? row, params string[] keys) =>
        string.Join("|", keys.Select(k => row![k] switch
        {
            null => "-",
            JsonObject pose => Pose(pose),
            JsonArray numbers => string.Join(",", Numbers(numbers)),
            var value => value.ToString(),
        }));

    /// <summary>
    /// The uses of a script give the trigger, the system and its rule, the anchor, the start pose with its rule and
    /// <c>start_exact</c>, and the trigger that ends the cutscene with its wait. A relocate in the trigger of the line is
    /// exact. A ship at its mission position is not. The context of the first use gives its anchor and its mission.
    /// </summary>
    [Fact]
    public void TheUsesGiveTheStartRulesTheExactStartsAndTheEnds()
    {
        var (ws, _, host) = Open();
        using var _ = ws;
        string[] keys = ["trigger", "system", "system_rule", "main_object", "start", "start_rule", "start_exact", "problem"];

        var a = Context(host, $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}} }""");
        var b = Context(host, $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptB)}} }""");
        var c = Context(host, $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptC)}} }""");

        Assert.Equal($"{Trg("t1")}|Zz02|trigger_key|zz_escort|10,20,30/0,0,0|relocate|true|-",
            Row(Assert.Single(a["uses"]!.AsArray()), keys));
        Assert.Equal($"{Trg("t2")}|Zz02|trigger_key|zz_escort|1,2,3/0,90,0|mission_object|false|-",
            Row(Assert.Single(b["uses"]!.AsArray()), keys));
        Assert.Equal($"{Trg("t3")}|Zz02|trigger_key|zz02_ring_1|100,200,300/0,90,0|system_object|true|-",
            Row(Assert.Single(c["uses"]!.AsArray()), keys));
        Assert.Equal($"{Trg("t1_end")}|Cnd_Timer|12.5", Row(a["uses"]![0]!["ends"], "trigger", "condition", "wait"));
        Assert.Equal($"{Trg("t2_end")}|Cnd_CommComplete|-", Row(b["uses"]![0]!["ends"], "trigger", "condition", "wait"));
        Assert.Null(c["uses"]![0]!["ends"]);
        Assert.Equal(("thn:" + PointRefsTests.ScriptA, 0, MissionRef, "Zz02"),
            ((string?)a["cutscene"], (int?)a["use"], (string?)a["script"], (string?)a["system"]));
        Assert.Equal([10f, 20f, 30f], Numbers(a["center"]));
    }

    /// <summary>
    /// The anchor gives its kind, its start pose, its voice and <c>moves</c>. A ship that a line gives an order list by
    /// its label moves. A ship of a formation is a formation member. A system object gives its <c>obj:</c> reference and
    /// the voice of its section. The player talks with the fallback voice and always moves. A mission line whose anchor
    /// the mission and the systems do not have gives an anchor without a kind.
    /// </summary>
    [Fact]
    public void TheAnchorGivesItsKindItsStartItsVoiceAndIfItMoves()
    {
        var (ws, session, host) = Open();
        using var _ = ws;
        string Anchor(string arguments) => Row(Context(host, arguments)["anchor"],
            "name", "ref", "kind", "start", "start_rule", "voice", "moves");
        var cutscene = $"\"cutscene\": {Thn(PointRefsTests.ScriptB)}";

        Assert.Equal($"zz_escort|sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_escort|ship|10,20,30/0,0,0|relocate|" +
                     "zz_voice_escort|true", Anchor($$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}} }"""));
        Assert.Equal($"zz_pirate|sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_pirate|formation_member|7,8,9/0,0,0|" +
                     "formation|zz_voice_escort|false", Anchor($$"""{ {{cutscene}}, "anchor": "zz_pirate" }"""));
        Assert.Equal($"zz_group|sec:{SpaceScenesTests.MissionPath}#MsnFormation/zz_group|formation|7,8,9/0,0,0|" +
                     "formation|zz_voice_escort|false", Anchor($$"""{ {{cutscene}}, "anchor": "zz_group" }"""));
        Assert.Equal("zz02_ring_1|obj:zz02_ring_1|object|100,200,300/0,90,0|system_object|zz_voice_ring|false",
            Anchor($$"""{ "cutscene": {{Thn(PointRefsTests.ScriptC)}} }"""));
        Assert.Equal($"Player|-|player|-|-|{VoiceIndex.PlayerFallbackVoice}|true",
            Anchor($$"""{ {{cutscene}}, "anchor": "player" }"""));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t2")), "Act_CallThorn",
            [@"missions\mx01\b.thn, zz_escort", @"missions\mx01\d.thn, zz_nobody"])));

        Assert.Equal("zz_nobody|-|-|-|-|-|false", Anchor($$"""{ "cutscene": {{Thn(PointRefsTests.ScriptD)}} }"""));
    }

    /// <summary>
    /// The trigger that ends a use is the trigger with an "End camera" line that the trigger of the line starts, also
    /// when the trigger first starts another trigger. Here t3 first starts a trigger with a comm line, and then a
    /// trigger with a timer and the "End camera" line.
    /// </summary>
    [Fact]
    public void EndsIsTheTriggerThatEndsTheCamera()
    {
        var (ws, session, host) = Open();
        using var _ = ws;
        session.Execute(MissionTestData.Raw(EditCommand.Group("Ends",
        [
            EditCommand.AddSection(SpaceScenesTests.MissionPath, "Trigger",
                [ListWorkspace.Line("nickname", "t3_comm"), ListWorkspace.Line("Act_SendComm", "zz_escort", "Player", "zz_line")]),
            EditCommand.AddSection(SpaceScenesTests.MissionPath, "Trigger",
                [ListWorkspace.Line("nickname", "t3_end"), ListWorkspace.Line("Cnd_Timer", "4"),
                    ListWorkspace.Line("Act_RevertCam", "no_params")]),
            EditCommand.SetLinesFromText(new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t3")),
                "Act_ActTrig", ["t3_comm", "t3_end"]),
        ])));

        var c = Context(host, $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptC)}} }""");

        Assert.Equal($"{Trg("t3_end")}|Cnd_Timer|4", Row(c["uses"]![0]!["ends"], "trigger", "condition", "wait"));
    }

    /// <summary>
    /// The mission objects are the ships, solars and formations of the mission in the system, in file order, each with
    /// its archetype, start pose, <c>moves</c> and voice. A ship of a formation without a system has the system of the
    /// formation. A ship of another system is not in the list. The start of a ship uses the relocate of the trigger of
    /// the line. A mission orientation with a length other than 1 gives its unit rotation. The nav points are the
    /// objectives with a nav marker in the system.
    /// </summary>
    [Fact]
    public void TheMissionObjectsGiveTheirVoicesAndTheNavPointsAreInTheSystem()
    {
        var (ws, _, host) = Open();
        using var _ = ws;

        var context = Context(host, $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}} }""");

        Assert.Equal(
        [
            $"sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_escort|ship|zz_fighter|10,20,30/0,0,0|relocate|true|zz_voice_escort",
            $"sec:{SpaceScenesTests.MissionPath}#MsnSolar/zz_buoy|solar|zz_buoy_arch|4,5,6/0,0,0|mission_object|false|zz_voice_buoy",
            $"sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_pirate|formation_member|zz_fighter|7,8,9/0,0,0|formation|false|zz_voice_escort",
            $"sec:{SpaceScenesTests.MissionPath}#MsnFormation/zz_group|formation|-|7,8,9/0,0,0|formation|false|zz_voice_escort",
        ], context["mission_objects"]!.AsArray()
            .Select(o => Row(o, "ref", "kind", "archetype", "start", "start_rule", "moves", "voice")));
        Assert.Equal([$"sec:{SpaceScenesTests.MissionPath}#NNObjective/obj_nav|100,200,300"],
            context["nav_points"]!.AsArray().Select(n => Row(n, "ref", "position")));
    }

    /// <summary>
    /// The system objects are the objects of the system within the radius of the anchor start, nearest first. An object
    /// without a position is at the origin. The default radius is 20 km. A smaller radius gives fewer objects. A large
    /// system gives at most 100 objects, the nearest ones.
    /// </summary>
    [Fact]
    public void TheSystemObjectsAreInTheRadiusNearestFirstAndAtMostAHundred()
    {
        var rocks = new StringBuilder();
        for (var i = 0; i < 105; i++)
            rocks.Append($"[Object]\nnickname = zz02_rock_{i:000}\npos = 10, 20, {1000 + i}\n");
        var (ws, _, host) = Open(rocks.ToString());
        using var _ = ws;
        string[] Names(string arguments) => Context(host, arguments)["system_objects"]!.AsArray()
            .Select(o => ((string)o!["ref"]!)[4..]).ToArray();
        var a = $"\"cutscene\": {Thn(PointRefsTests.ScriptA)}";

        var all = Context(host, $$"""{ {{a}}, "radius": 500 }""")["system_objects"]!.AsArray();
        Assert.Equal(["obj:zz02_near|zz_rock|10,20,40|10", "obj:zz02_origin|zz_rock|0,0,0|37.416573",
            "obj:zz02_ring_1|zz_ring|100,200,300|336.74918"], all.Select(o => Row(o, "ref", "archetype", "position", "distance")));
        Assert.Equal(["zz02_near"], Names($$"""{ {{a}}, "radius": 20 }"""));
        var many = Names($$"""{ {{a}} }""");
        Assert.Equal(SpaceContextQueries.MaxSystemObjects, many.Length);
        Assert.Equal(["zz02_near", "zz02_origin", "zz02_ring_1", "zz02_rock_000"], many[..4]);
        Assert.Equal("zz02_rock_096", many[^1]);
        Assert.DoesNotContain("zz02_away", many);
    }

    /// <summary>The entities of the cutscene come with their start poses, and <c>main_object</c> names the entity that
    /// takes the pose of the anchor. Each context gives the rules of the game in space.</summary>
    [Fact]
    public void TheEntitiesGiveTheirStartPosesAndTheMainObject()
    {
        var (ws, _, host) = Open();
        using var _ = ws;

        var context = Context(host, $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}} }""");

        var entities = context["entities"]!.AsArray();
        Assert.Equal(["Cam|CAMERA|0,0,100", "Mk_main_object|MARKER|0,0,0", "Monitor|MONITOR|0,0,0"],
            entities.Select(e => $"{e!["name"]}|{e["type"]}|{string.Join(",", Numbers(e["start"]!["position"]))}"));
        Assert.Equal($"thn:{PointRefsTests.ScriptA}#entity/Cam", (string?)entities[0]!["ref"]);
        Assert.Equal("Mk_main_object", (string?)context["main_object"]);
        Assert.Equal(SpaceContextQueries.Notes, context["notes"]!.AsArray().Select(n => (string)n!));
    }

    /// <summary>
    /// Without a space use, script, system and anchor give the context. The anchor Player has no start pose without a
    /// trigger, so the center is the origin. An object of a new system file of W counts at once: it is the anchor, and
    /// it is a system object. The inputs also replace the parts of a use.
    /// </summary>
    [Fact]
    public void ScriptSystemAndAnchorGiveTheContextAlsoOfANewSystemOfW()
    {
        var (ws, session, host) = Open();
        using var _ = ws;

        var player = Context(host, $$"""{ "script": {{Json(MissionRef)}}, "system": "zz02" }""");
        Assert.Empty(player["uses"]!.AsArray());
        Assert.Null(player["use"]);
        Assert.Equal(("Player", "Zz02"), ((string?)player["anchor"]!["name"], (string?)player["system"]));
        Assert.Equal([0f, 0f, 0f], Numbers(player["center"]));
        Assert.Equal(4, player["mission_objects"]!.AsArray().Count);
        Assert.Empty(player["entities"]!.AsArray());

        SpaceScenesTests.AddSystemZz03(session);

        var context = Context(host, $$"""
            { "cutscene": {{Thn(PointRefsTests.ScriptD)}}, "script": {{Json(MissionRef)}}, "system": "system:Zz03", "anchor": "zz03_buoy" }
            """);
        Assert.Equal("zz03_buoy|obj:zz03_buoy|object|5,6,7/90,0,0|system_object",
            Row(context["anchor"], "name", "ref", "kind", "start", "start_rule"));
        Assert.Equal(["obj:zz03_buoy|0"], context["system_objects"]!.AsArray().Select(o => Row(o, "ref", "distance")));
        Assert.Empty(context["mission_objects"]!.AsArray());
        Assert.Equal(3, context["entities"]!.AsArray().Count);

        var moved = Context(host, $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}}, "system": "Zz01", "anchor": "zz_far" }""");
        Assert.Equal(("Zz01", "zz_far", 0), ((string?)moved["system"], (string?)moved["anchor"]!["name"], (int?)moved["use"]));
        Assert.Equal([$"sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_far"],
            moved["mission_objects"]!.AsArray().Select(o => (string)o!["ref"]!));
    }

    /// <summary>An unsaved mission line gives a use of its script at once, and its undo removes it. Then the script
    /// has no space use.</summary>
    [Fact]
    public void AnUnsavedLineGivesAUseAtOnce()
    {
        var (ws, session, host) = Open();
        using var _ = ws;
        var arguments = $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptD)}} }""";

        Assert.Equal(("refused", SpaceContextQueries.NoSpaceUse), Code(Error(host, "get_space_context", arguments)));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t2")), "Act_CallThorn",
            [@"missions\mx01\b.thn, zz_escort", @"missions\mx01\d.thn, zz_buoy"])));

        var context = Context(host, arguments);
        Assert.Equal($"{Trg("t2")}|zz_buoy|4,5,6/0,0,0|mission_object",
            Row(Assert.Single(context["uses"]!.AsArray()), "trigger", "main_object", "start", "start_rule"));
        Assert.Equal(("solar", "zz_voice_buoy"), ((string?)context["anchor"]!["kind"], (string?)context["anchor"]!["voice"]));

        session.Undo();

        Assert.Equal(("refused", SpaceContextQueries.NoSpaceUse), Code(Error(host, "get_space_context", arguments)));
    }

    /// <summary>
    /// The refusals: <c>NoSpaceUse</c> with the text of the design, <c>invalid_argument</c> without cutscene and
    /// without script and system, <c>not_found</c> for each reference, and <c>invalid_value</c> for a use that the
    /// cutscene does not have. Each error names its argument.
    /// </summary>
    [Fact]
    public void EachRefusalNamesItsArgument()
    {
        var (ws, _, host) = Open();
        using var _ = ws;
        (string? Code, string? Field) Fail(string arguments)
        {
            var result = Call(host, "get_space_context", arguments);
            Assert.True(result.IsError, result.Text);
            return ((string?)result.Content["code"], (string?)result.Content["field"]);
        }

        var noUse = Error(host, "get_space_context", $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptD)}} }""");
        Assert.Equal("No mission line plays this cutscene in space. Give script, system and anchor, or add the line " +
                     "with mission_add_space_cutscene.", noUse.Message);
        AssertNamesOnlyTools(noUse.Message);
        Assert.Equal(("invalid_argument", "script"), Fail("{}"));
        Assert.Equal(("invalid_argument", "system"), Fail($$"""{ "script": {{Json(MissionRef)}} }"""));
        Assert.Equal(("invalid_argument", "script"), Fail("""{ "system": "Zz02" }"""));
        Assert.Equal(("not_found", "cutscene"), Fail("""{ "cutscene": "thn:DATA\\MISSIONS\\MX01\\none.thn" }"""));
        Assert.Equal(("not_found", "script"), Fail("""{ "script": "msn:DATA\\MISSIONS\\MX01\\none.ini", "system": "Zz02" }"""));
        Assert.Equal(("not_found", "system"), Fail($$"""{ "script": {{Json(MissionRef)}}, "system": "Qq99" }"""));
        Assert.Equal(("invalid_value", "use"), Fail($$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}}, "use": 1 }"""));
        Assert.Equal(("invalid_value", "use"),
            Fail($$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}}, "use": 4294967296 }"""));
        var noAnchor = Error(host, "get_space_context",
            $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptB)}}, "anchor": "zz_nobody" }""");
        Assert.Equal(("not_found", SpaceContextQueries.AnchorNotFound), Code(noAnchor));
        Assert.Equal("The mission and the systems have no object zz_nobody. Give a mission object, a system object or " +
                     "Player.", noAnchor.Message);
        Assert.Equal(("not_found", "anchor"),
            Fail($$"""{ "script": {{Json(MissionRef)}}, "system": "Zz02", "anchor": "zz_nobody" }"""));
        Assert.Equal("The cutscene has no row 3 in uses. Give a value from 0 to 0.",
            Error(host, "get_space_context", $$"""{ "cutscene": {{Thn(PointRefsTests.ScriptA)}}, "use": 3 }""").Message);
    }

    private static (string? Code, string? Detail) Code((string? Code, string? Detail, string? Message) error) =>
        (error.Code, error.Detail);

    /// <summary>Each word of a text in the form of a tool name, for example <c>mission_add_space_cutscene</c>, is a
    /// tool of this build, or an argument of a tool that the text names, for example <c>anchor_pose</c>. A text must not
    /// send the agent to a tool or an argument that comes in a later phase. A name in quotes is a name of the data, for
    /// example a nickname, so it does not count.</summary>
    internal static void AssertNamesOnlyTools(string text)
    {
        var words = Regex.Matches(Regex.Replace(text, "'[^']*'", ""), @"\b[a-z]+(?:_[a-z]+)+\b").Select(m => m.Value)
            .ToList();
        var named = AgentTools.All.Where(t => words.Contains(t.Name)).ToList();
        var known = named.Select(t => t.Name).Concat(named.SelectMany(t => t.Input.Parameters.Select(p => p.Name)))
            .ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(named);
        Assert.All(words, word => Assert.True(known.Contains(word), $"{word} in: {text}"));
    }
}
