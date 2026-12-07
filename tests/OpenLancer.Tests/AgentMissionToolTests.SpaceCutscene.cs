using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Prefabs;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The tool <c>mission_add_space_cutscene</c> (section E.6 and test H.1 item 10 of the space cutscene design): each
/// end choice, the start line in <c>after</c>, the anchor pose, a call without comm lines, the refusal of a comm line
/// that is not in the voice of its speaker, the warnings and the refusals, and one Undo step with
/// <c>cutscene_create</c> in <c>edit_batch</c>. The data is synthetic.
/// </summary>
public sealed partial class AgentMissionToolTests
{
    private const string SpaceMission = SpaceScenesTests.MissionPath;

    /// <summary>A space script without a MONITOR.</summary>
    private const string NoViewScript = @"DATA\MISSIONS\MX01\noview.thn";

    /// <summary>A space script with a room template.</summary>
    private const string RoomScript = @"DATA\MISSIONS\MX01\room.thn";

    /// <summary>A space script whose INI value has 48 characters, one more than a mission line holds.</summary>
    private const string LongScript = @"DATA\MISSIONS\MX01\zz_flyby_with_a_long_name_abcd.thn";

    /// <summary>A space script outside the DATA folder, so a mission line cannot name it.</summary>
    private const string OutsideScript = @"EXE\zz_outside.thn";

    /// <summary>The id that the tool gives the first instance of a script.</summary>
    private const string FirstId = "spacecutscenedialog_1";

    /// <summary>The voices of the base data. The escort talks with zz_voice_escort, and the player with
    /// trent_voice.</summary>
    private const string SpaceVoices = """
        [Voice]
        nickname = zz_voice_escort
        [Sound]
        msg = zz_hello
        [Sound]
        msg = zz_bye
        [Voice]
        nickname = trent_voice
        [Sound]
        msg = zz_player_line
        """;

    /// <summary>
    /// The install of <see cref="AgentSpaceContextTests.Install"/> with the voices, a script without a MONITOR, a
    /// script with a room template and a script with a long path. The script d.thn has no mission line.
    /// </summary>
    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) OpenSpace()
    {
        var ws = AgentSpaceContextTests.Install();
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n\n" + TestWorkspace.ResourcesSection +
                                            "\n[Data]\nuniverse = universe\\universe.ini\nvoices = audio\\voices.ini\n");
        ws.WriteBase(@"DATA\AUDIO\voices.ini", SpaceVoices);
        ws.WriteBase(NoViewScript, PointRefsTests.SpaceScript.Replace("{ entity_name = \"Monitor\", type = MONITOR }",
            "{ entity_name = \"Mk_other\", type = MARKER }"));
        ws.WriteBase(RoomScript, PointRefsTests.SpaceScript.Replace("type = MONITOR }",
            "type = MONITOR },\n    { entity_name = \"Bar\", type = COMPOUND, template_name = \"zz_bar\" }"));
        ws.WriteBase(LongScript, PointRefsTests.SpaceScript);
        ws.WriteBase(OutsideScript, PointRefsTests.SpaceScript);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>The arguments of a call for the script d.thn on the escort in Zz02, with more arguments.</summary>
    private static string Link(string more = "", string cutscene = PointRefsTests.ScriptD) =>
        $$"""
        { "script": {{Json("msn:" + SpaceMission)}}, "cutscene": {{Json("thn:" + cutscene)}}, "anchor": "zz_escort",
          "system": "Zz02"{{(more.Length > 0 ? ", " + more : "")}} }
        """;

    private const string OneLine = """ "lines": [ { "speaker": "zz_escort", "listener": "Player", "line": "zz_hello" } ] """;

    /// <summary>The lines of a section of the mission as "key = values", without the nickname line.</summary>
    private static string[] SectionLines(EditSession session, string type, string nickname)
    {
        var section = session.Missions.Model(SpaceMission).Document.Sections.Single(s =>
            MissionIndex.Is(s.Type, type) &&
            string.Equals(type == "Trigger" ? TriggerRules.Nickname(s.Section) : s.Nickname, nickname,
                StringComparison.OrdinalIgnoreCase));
        return section.Section.Where(e => !MissionIndex.Is(e.Name, "nickname")).Select(MissionEditor.LineText).ToArray();
    }

    private static bool HasSection(EditSession session, string type, string nickname) =>
        session.Missions.Model(SpaceMission).Document.Sections.Any(s => MissionIndex.Is(s.Type, type) &&
            string.Equals(type == "Trigger" ? TriggerRules.Nickname(s.Section) : s.Nickname, nickname,
                StringComparison.OrdinalIgnoreCase));

    private static LinkedInstance Instance(EditSession session, string id = FirstId) =>
        session.Missions.AnalysisOf(SpaceMission)!.Prefabs!.Instances.Single(i => i.Linked?.Record.Id == id).Linked!;

    private static string Ends(JsonObject result) =>
        $"{(string?)result["ends"]!["key"]} = {string.Join(", ", Texts(result["ends"]!["texts"]))}";

    private static string[] Rules(JsonNode? problems) =>
        problems?.AsArray().Select(p => (string?)p!["rule"] ?? "").ToArray() ?? [];

    /// <summary>
    /// A call with a comm line places "Play space cutscene with lines" with a made id. The play trigger has the system,
    /// the cutscene line and the starts of the line trigger and of the revert trigger. The trigger after gets the start
    /// line of the play trigger, and the output starts its trigger. The default end waits for the end of the script.
    /// One undo removes the instance and the start line.
    /// </summary>
    [Fact]
    public void ALinkPlacesTheInstanceAndStartsItAfterTheTriggerInOneUndoStep()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        var t1 = SectionLines(session, "Trigger", "t1");

        var result = Ok(host, "mission_add_space_cutscene",
            Link($$"""{{OneLine}}, "after": "t1", "outputs": { "cameraBack": [ "t2" ] }"""));

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal("Cnd_Timer = 12", Ends(result));
        Assert.Equal(SpaceCutscenePrefabs.WithLines, Instance(session).Template!.Id);
        Assert.Contains($"inst:{SpaceMission}#{FirstId}", Texts(result["adds"]));
        Assert.Equal(
        [
            "system = Zz02", "Cnd_True = no_params", @"Act_CallThorn = MISSIONS\MX01\d.thn, zz_escort",
            $"Act_ActTrig = {FirstId}_lines", $"Act_ActTrig = {FirstId}_revert",
        ], SectionLines(session, "Trigger", $"{FirstId}_play"));
        Assert.Equal(["Cnd_Timer = 1", $"Act_StartDialog = {FirstId}_dialog"],
            SectionLines(session, "Trigger", $"{FirstId}_lines"));
        Assert.Equal(["system = Zz02", "line = zz_escort, Player, zz_hello"],
            SectionLines(session, "Dialog", $"{FirstId}_dialog"));
        Assert.Equal(["Cnd_Timer = 12", "Act_RevertCam = no_params", "Act_ActTrig = t2"],
            SectionLines(session, "Trigger", $"{FirstId}_revert"));
        Assert.Equal([.. t1, $"Act_ActTrig = {FirstId}_play"], SectionLines(session, "Trigger", "t1"));
        Assert.NotNull(result["inverse"]);

        session.Undo();

        Assert.False(HasSection(session, "Trigger", $"{FirstId}_play"));
        Assert.Equal(t1, SectionLines(session, "Trigger", "t1"));
    }

    /// <summary>
    /// Each end choice writes its condition in the revert trigger, and <c>ends</c> gives it: <c>script_end</c> and
    /// <c>auto</c> the length of the script times 1.15 rounded up, <c>last_line</c> the end of the last comm line with
    /// the warning <c>LastLine</c>, and <c>condition</c> the condition of the call. An early end gives the mission
    /// warning of a camera that comes back too early in <c>new_problems</c>.
    /// </summary>
    [Theory]
    [InlineData("\"ends_when\": \"script_end\"", "Cnd_Timer = 12", null)]
    [InlineData("\"ends_when\": \"last_line\"", "Cnd_CommComplete = zz_bye", MissionEditTools.LastLine)]
    [InlineData("\"ends_when\": \"condition\", \"end_condition\": { \"key\": \"Cnd_Timer\", \"values\": { \"seconds\": 3 } }",
        "Cnd_Timer = 3", null)]
    public void EachEndChoiceWritesItsCondition(string end, string condition, string? warning)
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        var result = Ok(host, "mission_add_space_cutscene", Link(
            """ "lines": [ { "speaker": "zz_escort", "listener": "Player", "line": "zz_hello" },""" +
            """ { "speaker": "zz_escort", "listener": "Player", "line": "zz_bye" } ], """ + end));

        Assert.Equal(condition, Ends(result));
        Assert.Equal(condition, SectionLines(session, "Trigger", $"{FirstId}_revert")[0]);
        Assert.Equal(warning == null ? [] : [warning], Rules(result["warnings"]));
        if (warning != null)
        {
            Assert.Equal("The camera comes back when line 'zz_bye' ends. If the lines end before 10 s, the game cuts " +
                         "the shot. Give ends_when script_end to keep the whole shot.",
                (string?)result["warnings"]![0]!["message"]);
        }
        Assert.Equal(condition != "Cnd_Timer = 12", Rules(result["new_problems"]).Contains("G07"));
    }

    /// <summary>
    /// <c>anchor_pose</c> writes <c>Act_RelocateShip</c> before the cutscene line. The start pose of the line is then
    /// the relocate pose, exact at the cut, and the nose of the anchor points at <c>look_at</c>. Without
    /// <c>look_at</c>, the anchor keeps the rotation of its start pose in the mission. <c>starts_when</c>
    /// <c>condition</c> writes the start condition.
    /// </summary>
    [Fact]
    public void AnAnchorPoseWritesAMoveLineBeforeTheCutsceneLine()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        Ok(host, "mission_add_space_cutscene", Link(
            """ "anchor_pose": { "position": [100, 0, 0], "look_at": { "at": "obj:zz02_ring_1" } },""" +
            """ "starts_when": "condition", "start_condition": { "key": "Cnd_Timer", "values": { "seconds": 2 } } """));

        var play = SectionLines(session, "Trigger", $"{FirstId}_play");
        Assert.Equal("Cnd_Timer = 2", play[1]);
        Assert.StartsWith("Act_RelocateShip = zz_escort, 100, 0, 0, ", play[2]);
        Assert.StartsWith("Act_CallThorn = ", play[3]);
        var use = Assert.Single(session.SpaceScenes.Of(PointRefsTests.ScriptD));
        Assert.Equal((SpaceStartRule.Relocate, true, $"{FirstId}_play"), (use.StartRule, use.StartExact, use.StartSource));
        Assert.Equal(new Vector3(100, 0, 0), use.Start!.Position);
        var nose = Vector3.Transform(-Vector3.UnitZ, use.Start.Orientation);
        Assert.True(Vector3.Distance(Vector3.Normalize(new Vector3(0, 200, 300)), nose) < 1e-3f, nose.ToString());

        Ok(host, "mission_add_space_cutscene", Link(""" "id": "keep", "anchor_pose": { "position": [5, 6, 7] } """));

        var kept = Assert.Single(session.SpaceScenes.Of(PointRefsTests.ScriptD), u => u.Trigger == "keep_play");
        var start = new Quaternion(0, 0.7071068f, 0, 0.7071068f);
        Assert.True(Math.Abs(Quaternion.Dot(start, kept.Start!.Orientation)) > 0.9999f, kept.Start.Orientation.ToString());
    }

    /// <summary>
    /// A point at the anchor reads the start pose of the line. With <c>anchor_pose</c>, the start is exact, so the point
    /// gives no MovingAnchor warning. Without it, the escort can move before the line plays, and the warning names
    /// <c>anchor_pose</c> of this tool.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAnchorPoseRemovesTheWarningOfAMovingAnchor(bool pose)
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        Ok(host, "mission_add_space_cutscene", Link(pose ? """ "anchor_pose": { "position": [100, 0, 0] } """ : ""));
        var (point, warnings) = PointRefs.Resolve(session, new PointForm("anchor", default, PointAxes.System),
            PointRefsTests.ScriptD);

        Assert.Equal(pose ? new Vector3(100, 0, 0) : new Vector3(1, 2, 3), point);
        if (pose)
        {
            Assert.Empty(warnings);
            return;
        }
        var warning = Assert.Single(warnings);
        Assert.Equal(PointRefs.MovingAnchor, warning.Rule);
        Assert.Contains("takes anchor_pose in mission_add_space_cutscene", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Without comm lines, the instance removes its members lines and dialog. Each removed member is an override, so
    /// the instance reads back as "Play space cutscene with lines" with these two overrides and the anchor. It has no
    /// hand edit. The play trigger still has the
    /// system and the move line of the anchor pose, and it starts only the revert trigger.
    /// </summary>
    [Fact]
    public void WithoutCommLinesTheInstanceRemovesItsConversationMembers()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        var result = Ok(host, "mission_add_space_cutscene", Link(""" "anchor_pose": { "position": [1, 2, 3] }, "lines": [] """));

        Assert.Equal("applied", (string?)result["status"]);
        var instance = Instance(session);
        Assert.Equal(["lines", "dialog"], instance.Record.Removed);
        Assert.Equal(["anchor"], instance.Fields.Where(f => f.Override).Select(f => f.Field.Id));
        Assert.Equal((3, false), (instance.OverrideCount, instance.HandEdited));
        Assert.Equal(SpaceCutscenePrefabs.WithLines, instance.Template!.Id);
        Assert.False(HasSection(session, "Trigger", $"{FirstId}_lines"));
        Assert.False(HasSection(session, "Dialog", $"{FirstId}_dialog"));
        var play = SectionLines(session, "Trigger", $"{FirstId}_play");
        Assert.Equal("system = Zz02", play[0]);
        Assert.StartsWith("Act_RelocateShip = zz_escort, 1, 2, 3, ", play[2]);
        Assert.Equal($"Act_ActTrig = {FirstId}_revert", play[^1]);
        Assert.Single(play, l => l.StartsWith("Act_ActTrig", StringComparison.Ordinal));
    }

    /// <summary>
    /// A comm line that is not in the voice of its speaker refuses the call with <c>new_errors</c>. The error names the
    /// row, gives the text of the mission check and tells where to find the voices. Nothing changes.
    /// </summary>
    [Fact]
    public void ALineThatIsNotInTheVoiceOfItsSpeakerRefusesWithItsRow()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        var version = session.Missions.Version(SpaceMission);

        var result = Call(host, "mission_add_space_cutscene", Link(
            """ "lines": [ { "speaker": "zz_escort", "listener": "Player", "line": "zz_hello" },""" +
            """ { "speaker": "zz_escort", "listener": "Player", "line": "zz_player_line" } ] """));

        Assert.True(result.IsError, result.Text);
        Assert.Equal(("new_errors", "lines[1]"), ((string?)result.Content["code"], (string?)result.Content["field"]));
        Assert.Equal("The edit adds 1 error, so the editor did not apply it. zz_escort talks with the voice " +
                     "zz_voice_escort, and that voice has no comm line zz_player_line. The game plays nothing and ends " +
                     "this line only when another comm line plays at that time. Else a trigger that waits for it never " +
                     "starts, and the conversation stops. Each line must be in the voice of its speaker. " +
                     "get_space_context gives the voice of each object. list_values with the list comm_line gives the " +
                     "lines, and the detail of each line gives its voice.", (string?)result.Content["message"]);
        Assert.Equal(version, session.Missions.Version(SpaceMission));
        Assert.False(HasSection(session, "Trigger", $"{FirstId}_play"));
    }

    /// <summary>A script with a room template gives the warning <c>RoomTemplates</c>.</summary>
    [Fact]
    public void AScriptWithARoomTemplateWarns()
    {
        var (ws, _, host) = OpenSpace();
        using var _ = ws;

        var result = Ok(host, "mission_add_space_cutscene", Link(cutscene: RoomScript));

        var warning = Assert.Single(result["warnings"]!.AsArray());
        Assert.Equal((MissionEditTools.RoomTemplates, "Cutscene 'room' has room templates. In space, the game makes " +
                                                      "none of them and shows only the view of the MONITOR."),
            ((string?)warning!["rule"], (string?)warning["message"]));
    }

    /// <summary>
    /// A script without a MONITOR gives <c>refused</c> with the detail <c>NoMonitor</c> and the text of the space check.
    /// A path that a mission line cannot hold gives <c>invalid_value</c> with the detail <c>PathLength</c> and the
    /// length. Neither call changes the mission.
    /// </summary>
    [Fact]
    public void AScriptWithoutAViewAndALongPathRefuse()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        var version = session.Missions.Version(SpaceMission);

        var noView = Error(host, "mission_add_space_cutscene", Link(cutscene: NoViewScript));
        var tooLong = Error(host, "mission_add_space_cutscene", Link(cutscene: LongScript));

        Assert.Equal(("refused", MissionEditTools.NoMonitor), (noView.Code, noView.Detail));
        Assert.Equal("Cutscene 'noview' plays in space, but it has no MONITOR, no CAMERA or no cut at 0 s. In space, the " +
                     "game shows the view of the MONITOR, and a SET_CAMERA moves the MONITOR to a camera. Without them, " +
                     "the retail games show an undefined view, and OpenLancer can stop the cutscene. Add a MONITOR, a " +
                     "CAMERA and a SET_CAMERA at 0 s.", noView.Message);
        Assert.Equal(("invalid_value", "PathLength"), (tooLong.Code, tooLong.Detail));
        Assert.Equal(@"The cutscene path 'MISSIONS\MX01\zz_flyby_with_a_long_name_abcd.thn' has 48 characters. " +
                     "The game reads at most 47 characters, so it does not find the item. Use a shorter cutscene path.",
            tooLong.Message);
        Assert.Equal(version, session.Missions.Version(SpaceMission));
    }

    /// <summary>
    /// The arguments that do not go together give <c>invalid_argument</c> with their field: a condition without its
    /// choice and the reverse, <c>last_line</c> and <c>lines_delay</c> without lines, an anchor pose of the player or
    /// of a solar, more than 20 lines, a trigger after that the script does not have, and a cutscene outside the DATA
    /// folder. Nothing changes.
    /// </summary>
    [Fact]
    public void TheArgumentsThatDoNotGoTogetherRefuseWithTheirField()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        var version = session.Missions.Version(SpaceMission);
        (string? Code, string? Field) Fail(string arguments)
        {
            var result = Call(host, "mission_add_space_cutscene", arguments);
            Assert.True(result.IsError, result.Text);
            return ((string?)result.Content["code"], (string?)result.Content["field"]);
        }
        const string timer = """{ "key": "Cnd_Timer", "values": { "seconds": 2 } }""";
        var many = string.Join(", ", Enumerable.Repeat("""{ "speaker": "zz_escort", "listener": "Player", "line": "zz_hello" }""",
            MissionEditTools.MaxCutsceneLines + 1));

        Assert.Equal(("invalid_argument", "start_condition"), Fail(Link($"\"start_condition\": {timer}")));
        Assert.Equal(("invalid_argument", "start_condition"), Fail(Link("\"starts_when\": \"condition\"")));
        Assert.Equal(("invalid_argument", "end_condition"), Fail(Link($"\"end_condition\": {timer}")));
        Assert.Equal(("invalid_argument", "end_condition"), Fail(Link("\"ends_when\": \"condition\"")));
        Assert.Equal(("invalid_argument", "ends_when"), Fail(Link("\"ends_when\": \"last_line\"")));
        Assert.Equal(("invalid_argument", "lines_delay"), Fail(Link("\"lines_delay\": 3")));
        Assert.Equal(("invalid_argument", "lines"), Fail(Link($"\"lines\": [ {many} ]")));
        Assert.Equal(("invalid_argument", "after"), Fail(Link("\"after\": \"trg:DATA\\\\MISSIONS\\\\MX02\\\\mx02.ini#t1\"")));
        Assert.Equal("after", Fail(Link("\"after\": \"zz_nowhere\"")).Field);
        var player = Error(host, "mission_add_space_cutscene", Link("\"anchor_pose\": { \"position\": [0, 0, 0] }")
            .Replace("\"zz_escort\"", "\"Player\""));
        Assert.Equal("anchor_pose moves a ship of the mission with Act_RelocateShip. To move the player, add " +
                     "Act_MovePlayer to the trigger of after with mission_add_action.", player.Message);
        Assert.Equal(("invalid_argument", "anchor_pose"),
            Fail(Link("\"anchor_pose\": { \"position\": [0, 0, 0] }").Replace("\"zz_escort\"", "\"zz_buoy\"")));
        Assert.Equal(("invalid_argument", "cutscene"), Fail(Link(cutscene: OutsideScript)));
        Assert.Equal($"The cutscene {OutsideScript} is not in the DATA folder, so a mission line cannot name it.",
            Error(host, "mission_add_space_cutscene", Link(cutscene: OutsideScript)).Message);
        Assert.Equal(version, session.Missions.Version(SpaceMission));
    }

    /// <summary>The tool is in the group Missions, so it refuses while the user hides the group. Pause refuses it
    /// too. Nothing changes.</summary>
    [Fact]
    public void AHiddenGroupAndPauseRefuseTheLink()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        host.Hidden.Add(ToolGroup.Missions);
        var hidden = Error(host, "mission_add_space_cutscene", Link());
        host.Hidden.Clear();
        host.TestPaused = true;
        var paused = Error(host, "mission_add_space_cutscene", Link());

        Assert.Equal(("not_available", "GroupHidden"), (hidden.Code, hidden.Detail));
        Assert.Equal(("paused", "Paused"), (paused.Code, paused.Detail));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// One <c>edit_batch</c> makes a space script with <c>cutscene_create</c> and links it with this tool. The batch is
    /// one Undo step: one undo removes the script and the instance, and one redo makes both again.
    /// </summary>
    [Fact]
    public void ABatchMakesTheScriptAndItsLinkInOneUndoStep()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        const string flyby = @"DATA\MODS\act\CUTSCENES\flyby.thn";

        var batch = Ok(host, "edit_batch", $$"""
            { "steps": [
                { "tool": "cutscene_create", "arguments": { "name": "flyby", "kind": "space" } },
                { "tool": "mission_add_space_cutscene", "arguments": {{Link(OneLine + ", \"after\": \"t1\"", flyby)}} }
            ] }
            """);

        Assert.Equal("applied", (string?)batch["status"]);
        Assert.NotNull(session.Cutscene(flyby));
        Assert.Equal(@"Act_CallThorn = MODS\act\CUTSCENES\flyby.thn, zz_escort",
            SectionLines(session, "Trigger", $"{FirstId}_play")[2]);

        session.Undo();

        Assert.Null(session.Cutscene(flyby));
        Assert.False(HasSection(session, "Trigger", $"{FirstId}_play"));

        session.Redo();

        Assert.NotNull(session.Cutscene(flyby));
        Assert.True(HasSection(session, "Trigger", $"{FirstId}_play"));
        Assert.Equal($"Act_ActTrig = {FirstId}_play", SectionLines(session, "Trigger", "t1")[^1]);
    }

    /// <summary>
    /// A delete of the MONITOR of a new space script that a mission line plays gives the error of the space checks
    /// in <c>new_problems</c>: the problem of the script and the problem of the line that plays it, as the save gate
    /// gives them. The edit applies, because the problems are data. A new MONITOR gives both problems in
    /// <c>fixed_problems</c>.
    /// </summary>
    [Fact]
    public void AMonitorDeleteOfALinkedSpaceScriptGivesTheSpaceErrorInTheResult()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        const string flyby = @"DATA\MODS\act\CUTSCENES\flyby.thn";
        Ok(host, "edit_batch", $$"""
            { "steps": [
                { "tool": "cutscene_create", "arguments": { "name": "flyby", "kind": "space" } },
                { "tool": "mission_add_space_cutscene", "arguments": {{Link(OneLine, flyby)}} }
            ] }
            """);
        Assert.Empty(session.SpaceGateProblems(flyby));

        var deleted = Ok(host, "delete_items", $$"""{ "refs": [ {{Json("thn:" + flyby + "#entity/Monitor")}} ], "confirm": true }""");

        Assert.Equal("applied", (string?)deleted["status"]);
        Assert.Equal(["SC01"], session.SpaceGateProblems(flyby).Select(p => p.Rule));
        var added = deleted["new_problems"]!.AsArray();
        Assert.Contains(added, p => (string?)p!["rule"] == "SC01" && ((string?)p["ref"])!.StartsWith("thn:"));
        Assert.Contains(added, p => (string?)p!["rule"] == "SC01" && ((string?)p["ref"])!.StartsWith("line:"));

        var made = Ok(host, "cutscene_add_entity",
            $$"""{ "cutscene": {{Json("thn:" + flyby)}}, "type": "MONITOR", "name": "Monitor" }""");

        Assert.Empty(session.SpaceGateProblems(flyby));
        Assert.Equal(2, made["fixed_problems"]!.AsArray().Count(p => (string?)p!["rule"] == "SC01"));
    }
}
