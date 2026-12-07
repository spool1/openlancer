using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The tool <c>cutscene_add_shot</c> (section E.2 of the space cutscene design): each kind in its frames with the
/// result of the shot, each refusal with its code, its detail and its argument, and three shots in one
/// <c>edit_batch</c> as one Undo step. The install is the install of <see cref="PointRefsTests"/>.
/// <see cref="CutsceneShotsTests"/> checks the values of the events of each shot.
/// </summary>
public sealed partial class AgentCutsceneToolTests
{
    /// <summary>A space script without a MONITOR.</summary>
    private const string NoMonitorScript = @"DATA\MISSIONS\MX01\f.thn";

    /// <summary>A space script without an entity with the user property main_object.</summary>
    private const string NoAnchorScript = @"DATA\MISSIONS\MX01\g.thn";

    /// <summary>The install of <see cref="PointRefsTests"/> with a script without a MONITOR and a script without
    /// main_object.</summary>
    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) OpenShots()
    {
        var ws = PointRefsTests.Install();
        ws.WriteBase(NoMonitorScript, """
            duration = 10
            entities = {
                { entity_name = "Cam", type = CAMERA, spatialprops = { pos = { 0, 0, 0 } } },
                { entity_name = "Mk_main_object", type = MARKER, userprops = { main_object = "main_object" }, spatialprops = { pos = { 0, 0, 0 } } }
            }
            events = {}
            """);
        ws.WriteBase(NoAnchorScript, """
            duration = 10
            entities = {
                { entity_name = "Cam", type = CAMERA, spatialprops = { pos = { 0, 0, 0 } } },
                { entity_name = "Monitor", type = MONITOR }
            }
            events = {}
            """);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>The arguments of a shot of a script: the inputs of the shot, with the start 2 and the length 3 when the
    /// inputs do not give them.</summary>
    private static string ShotCall(string script, string shot)
    {
        var arguments = JsonNode.Parse(shot)!.AsObject();
        arguments["cutscene"] = "thn:" + script;
        arguments["start"] ??= 2;
        arguments["length"] ??= 3;
        return arguments.ToJsonString();
    }

    /// <summary>Each kind adds its camera, its other entities and its events in its frame, in one Undo step. The result
    /// selects the camera and gives the shot: the camera, the frame, the times and the new events. The script has a cut
    /// at 0, so the shot at 2 s adds its own cut.</summary>
    [Theory]
    [InlineData("""{ "kind": "follow", "offset": [0, 20, 80] }""", "anchor", "Camera_01",
        "SET_CAMERA ATTACH_ENTITY")]
    [InlineData("""{ "kind": "fixed", "position": { "at": "anchor", "offset": [0, 10, 50] } }""", "anchor", "Camera_01",
        "SET_CAMERA ATTACH_ENTITY")]
    [InlineData("""{ "kind": "fixed", "position": { "at": "obj:zz02_ring_1", "offset": [0, 0, -50] }, "look_at": { "at": "obj:zz02_ring_1" } }""",
        "system", "Camera_01", "SET_CAMERA")]
    [InlineData("""{ "kind": "track", "frame": "anchor", "position": [0, 10, 50], "look_at": [0, 0, -100] }""", "anchor",
        "Camera_01", "SET_CAMERA ATTACH_ENTITY ATTACH_ENTITY")]
    [InlineData("""{ "kind": "track", "position": [0, 0, 500], "look_at": { "at": "obj:zz02_ring_1" } }""", "system",
        "Camera_01 Camera_01_target", "SET_CAMERA ATTACH_ENTITY")]
    [InlineData("""{ "kind": "path", "frame": "anchor", "points": [ { "point": [0, 0, 100] }, { "point": [100, 0, 100], "look_at": [0, 0, 0] } ] }""",
        "anchor", "Camera_01 Camera_01_path", "SET_CAMERA ATTACH_ENTITY START_PATH_ANIMATION")]
    [InlineData("""{ "kind": "path", "points": [ { "point": [0, 0, 500] }, { "point": [500, 0, 500] } ], "look_at": { "at": "anchor" } }""",
        "system", "Camera_01 Camera_01_path", "SET_CAMERA START_PATH_ANIMATION ATTACH_ENTITY")]
    public void EachKindAddsItsShotInItsFrame(string shot, string frame, string entities, string events)
    {
        var (ws, session, host) = OpenShots();
        using var _ = ws;
        var kind = (string)JsonNode.Parse(shot)!["kind"]!;

        var result = Ok(host, "cutscene_add_shot", ShotCall(PointRefsTests.ScriptA, shot));

        var script = session.Cutscene(PointRefsTests.ScriptA)!;
        var names = entities.Split(' ');
        var newEvents = script.Events.Skip(3).ToList();
        string[] eventRefs = [.. newEvents.Select((_, i) => $"{SpaceRef}#event/{i + 3}")];
        var camera = $"{SpaceRef}#entity/Camera_01";
        Assert.Equal(("applied", $"Agent: Add {kind} shot"), ((string?)result["status"], (string?)result["undo_label"]));
        Assert.Equal(names, script.Entities.Skip(3).Select(e => ThnScriptModel.NameOf(e.Table)));
        Assert.Equal(events.Split(' '), newEvents.Select(e => ThnSchema.TypeOf(ThnElementKind.Event, e.Table, session.ThnSymbols)));
        Assert.Equal([.. names.Select(n => $"{SpaceRef}#entity/{n}"), .. eventRefs], AgentEditToolTests.Texts(result["adds"]));
        Assert.Equal(camera, (string?)result["select"]);
        var view = result["shot"]!;
        Assert.Equal((camera, frame, 2.0, 5.0), ((string?)view["camera"], (string?)view["frame"], (double)view["start"]!,
            (double)view["end"]!));
        Assert.Equal(eventRefs, AgentEditToolTests.Texts(view["events"]));
        Assert.Empty(result["new_problems"]!.AsArray());
        Assert.Equal(1, session.Revision);
        session.Undo();
        Assert.Equal(3, session.Cutscene(PointRefsTests.ScriptA)!.Entities.Count);
    }

    /// <summary>A shot at the time of a cut changes that cut to the camera and adds no second cut. The events of the
    /// shot are only its new events, and the changes give the cut. extend_duration makes the script longer.</summary>
    [Fact]
    public void AShotAtTheTimeOfACutChangesTheCutAndCanMakeTheScriptLonger()
    {
        var (ws, session, host) = OpenShots();
        using var _ = ws;

        var result = Ok(host, "cutscene_add_shot", ShotCall(PointRefsTests.ScriptA,
            """{ "kind": "follow", "offset": [0, 20, 80], "start": 0, "length": 12, "extend_duration": true }"""));

        var view = result["shot"]!;
        Assert.Equal([SpaceRef + "#event/3"], AgentEditToolTests.Texts(view["events"]));
        Assert.Contains(SpaceRef + "#event/0", AgentEditToolTests.Texts(result["changes"]));
        Assert.Equal((0.0, 12.0), ((double)view["start"]!, (double)view["end"]!));
        var script = session.Cutscene(PointRefsTests.ScriptA)!;
        Assert.Equal(12f, script.Duration);
        Assert.Equal(["Monitor", "Camera_01"], ((ThnTable)script.Events[0].Table.List[2]).List.Select(t => ((ThnText)t).Value));
    }

    /// <summary>Each refusal of the plan has its code and its detail, and names the argument that it is about. Nothing
    /// changes.</summary>
    [Theory]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "follow", "frame": "system", "offset": [0, 0, 10] }""", "invalid_argument", CutsceneShots.ShotInput, "frame")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "fixed", "position": [0, 0, 10], "offset": [0, 0, 10] }""", "invalid_argument", CutsceneShots.ShotInput, "offset")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "track" }""", "invalid_argument", CutsceneShots.ShotInput, "position")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "path", "points": [ { "point": [0, 0, 1] } ] }""", "invalid_argument", CutsceneShots.ShotInput, "points")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "fixed", "frame": "anchor", "position": { "at": "obj:zz02_ring_1" } }""", "invalid_argument", CutsceneShots.ShotInput, "position")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "follow", "offset": [0, 0, 10], "length": 9 }""", "invalid_value", CutsceneShots.ShotEnd, "length")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "follow", "offset": [0, 0, 10], "start": -1 }""", "invalid_value", MissionErrors.FieldValue, "start")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "fixed", "position": [0, 0, 10], "look_at": [0, 0, 10] }""", "invalid_value", MissionErrors.FieldValue, "look_at")]
    [InlineData(NoMonitorScript, """{ "kind": "follow", "offset": [0, 0, 10] }""", "refused", CutsceneShots.NoMonitor, "cutscene")]
    [InlineData(NoAnchorScript, """{ "kind": "follow", "offset": [0, 0, 10] }""", "refused", CutsceneShots.NoMainObject, "cutscene")]
    [InlineData(PointRefsTests.ScriptD, """{ "kind": "fixed", "frame": "system", "position": { "at": "anchor", "offset": [0, 0, 100] } }""", "refused", PointRefs.NoAnchorPose, "position")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "fixed", "position": { "at": "obj:zz_nobody" } }""", "not_found", PointRefs.PointRef, "position")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "path", "points": [ { "point": [0, 0, 1] }, { "point": { "at": "zone:zz_zone" } } ] }""", "invalid_argument", ItemRefs.BadReference, "points")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "follow", "offset": [0, 0, 10], "camera": "Cam" }""", "name_taken", MissionErrors.NameTaken, "camera")]
    [InlineData(PointRefsTests.ScriptA, """{ "kind": "follow", "offset": [0, 0, 10], "camera": "  " }""", "refused", MissionErrors.NameInvalid, "camera")]
    public void EachRefusalHasItsCodeAndNamesItsArgument(string script, string shot, string code, string detail,
        string field)
    {
        var (ws, session, host) = OpenShots();
        using var _ = ws;

        var result = Call(host, "cutscene_add_shot", ShotCall(script, shot));

        Assert.True(result.IsError, result.Text);
        Assert.Equal((code, detail, field),
            ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>A fixed shot of frame system that looks at the anchor looks at the start pose of the anchor and does
    /// not turn. So the result warns with the rule FixedLook, one time.</summary>
    [Fact]
    public void AFixedShotThatLooksAtTheAnchorWarnsThatItDoesNotTurn()
    {
        var (ws, _, host) = OpenShots();
        using var _ = ws;

        var result = Ok(host, "cutscene_add_shot", ShotCall(PointRefsTests.ScriptA,
            """{ "kind": "fixed", "frame": "system", "position": { "at": "obj:zz02_ring_1", "offset": [0, 0, 50] }, "look_at": { "at": "anchor" } }"""));

        var warning = Assert.Single(result["warnings"]!.AsArray())!;
        Assert.Equal((CutsceneShots.FixedLook, "applied"), ((string?)warning["rule"], (string?)result["status"]));
    }

    /// <summary>The cutscene argument takes only a reference of a script.</summary>
    [Fact]
    public void TheCutsceneArgumentTakesOnlyAScript()
    {
        var (ws, session, host) = OpenShots();
        using var _ = ws;

        var error = Error(host, "cutscene_add_shot", $$"""
            { "cutscene": {{Json(SpaceRef + "#entity/Cam")}}, "kind": "follow", "start": 0, "length": 1, "offset": [0, 0, 10] }
            """);

        Assert.Equal(("invalid_argument", ItemRefs.BadReference), (error.Code, error.Detail));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>Three shots in one edit_batch are one Undo step. Each step selects its camera, and each camera takes the
    /// next free name. One undo puts back the script.</summary>
    [Fact]
    public void ThreeShotsInOneBatchAreOneUndoStep()
    {
        var (ws, session, host) = OpenShots();
        using var _ = ws;
        var before = ThnWriter.Write(session.Cutscene(PointRefsTests.ScriptA)!.ToGlobals());
        var script = Json(SpaceRef);

        var result = Ok(host, "edit_batch", $$"""
            { "label": "Add three shots", "steps": [
                { "tool": "cutscene_add_shot", "arguments": { "cutscene": {{script}}, "kind": "follow", "start": 0, "length": 3, "offset": [0, 20, 80] } },
                { "tool": "cutscene_add_shot", "arguments": { "cutscene": {{script}}, "kind": "track", "frame": "anchor", "start": 3, "length": 3, "position": [50, 0, 0] } },
                { "tool": "cutscene_add_shot", "arguments": { "cutscene": {{script}}, "kind": "path", "frame": "anchor", "start": 6, "length": 4,
                  "points": [ { "point": [0, 0, 100] }, { "point": [100, 0, 100] }, { "point": [100, 0, 0] } ] } }
            ] }
            """);

        Assert.Equal("Agent: Add three shots", (string?)result["undo_label"]);
        Assert.Equal(["Camera_01", "Camera_02", "Camera_03"],
            result["steps"]!.AsArray().Select(s => ((string?)s!["select"])?.Split('/')[^1]));
        Assert.Equal(SpaceRef + "#entity/Camera_03", (string?)result["select"]);
        Assert.Equal(1, session.Revision);
        session.Undo();
        Assert.Equal(before, ThnWriter.Write(session.Cutscene(PointRefsTests.ScriptA)!.ToGlobals()));
        Assert.False(session.CanUndo);
    }
}
