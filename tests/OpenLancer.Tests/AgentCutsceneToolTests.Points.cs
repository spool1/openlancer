using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The point forms and the look-at rotations of <c>cutscene_add_entity</c> and <c>set_fields</c> (section E.3 of the
/// space cutscene design). The tools write numbers and give the warnings of the forms. The install is the install of
/// <see cref="PointRefsTests"/>.
/// </summary>
public sealed partial class AgentCutsceneToolTests
{
    private const string SpaceRef = "thn:" + PointRefsTests.ScriptA;

    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) OpenSpace()
    {
        var ws = PointRefsTests.Install();
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>The start pose of an entity of the space script in W.</summary>
    private static ThnPoseValue PoseOf(EditSession session, string name) =>
        ThnPose.StartPose(session.Cutscene(PointRefsTests.ScriptA)!.EntityNamed(name)!.Table);

    /// <summary>The direction that a rotation looks in, as the camera of the engine looks along its negative Z
    /// axis.</summary>
    private static Vector3 Forward(Quaternion rotation) => Vector3.Transform(-Vector3.UnitZ, rotation);

    /// <summary>A new entity takes a point form for its position and a look-at form for its orientation. Three numbers
    /// still work for both.</summary>
    [Fact]
    public void ANewEntityTakesAPointFormAndALookAtRotation()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        var result = Ok(host, "cutscene_add_entity", $$"""
            { "cutscene": {{Json(SpaceRef)}}, "type": "CAMERA", "name": "Cam_2",
              "position": { "at": "obj:zz02_ring_1", "offset": [0, 0, -50] },
              "orientation": { "look_at": { "at": "obj:zz02_ring_1" }, "up": [0, 1, 0] } }
            """);
        Ok(host, "cutscene_add_entity", $$"""
            { "cutscene": {{Json(SpaceRef)}}, "type": "MARKER", "name": "Mk_old", "position": [1, 2, 3], "orientation": [0, 90, 0] }
            """);

        Assert.True(result["warnings"] is null or JsonArray { Count: 0 });
        var camera = PoseOf(session, "Cam_2");
        Assert.Equal(new Vector3(100, 200, 250), camera.Position);
        ThnPoseTests.AssertNear(Vector3.UnitZ, Forward(camera.Rotation));
        var marker = PoseOf(session, "Mk_old");
        Assert.Equal(new Vector3(1, 2, 3), marker.Position);
        Assert.Equal(ThnPose.Orient(ThnPose.Orient(ThnPose.Rotation(new Vector3(0, 90, 0)))), marker.Rotation);
    }

    /// <summary>The result gives the warnings of the point forms, each text one time, also when two points name one
    /// ship.</summary>
    [Fact]
    public void TheResultGivesTheWarningsOfThePoints()
    {
        var (ws, _, host) = OpenSpace();
        using var __ = ws;
        var ship = $"sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_escort";

        var result = Ok(host, "cutscene_add_entity", $$"""
            { "cutscene": {{Json("thn:" + PointRefsTests.ScriptB)}}, "type": "CAMERA", "name": "Cam_2",
              "position": { "at": {{Json(ship)}}, "offset": [0, 0, 100] },
              "orientation": { "look_at": { "at": {{Json(ship)}} } } }
            """);
        var moved = Ok(host, "set_fields", $$"""
            { "ref": {{Json("thn:" + PointRefsTests.ScriptB + "#entity/Cam")}}, "fields": { "spatialprops.pos": { "at": "anchor" } } }
            """);

        var warning = Assert.Single(result["warnings"]!.AsArray())!;
        Assert.Equal(("warning", PointRefs.MovingShip, ship),
            ((string?)warning["severity"], (string?)warning["rule"], (string?)warning["ref"]));
        Assert.Equal(PointRefs.MovingAnchor, (string?)Assert.Single(moved["warnings"]!.AsArray())!["rule"]);
    }

    /// <summary>set_fields takes a point form for the position of an entity and a look-at form for its rotation. The
    /// new position of the call applies first, so the rotation looks from it.</summary>
    [Fact]
    public void SetFieldsTakesAPointFormAndALookAtRotationOfAnEntity()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        var result = Ok(host, "set_fields", $$"""
            { "ref": {{Json(SpaceRef + "#entity/Cam")}}, "fields": {
                "spatialprops.orient": { "look_at": { "at": "anchor" } },
                "spatialprops.pos": { "at": "anchor", "offset": [0, 0, 100], "axes": "system" } } }
            """);

        Assert.Equal("applied", (string?)result["status"]);
        Assert.True(result["warnings"] is null or JsonArray { Count: 0 });
        var camera = PoseOf(session, "Cam");
        Assert.Equal(new Vector3(10, 20, 130), camera.Position);
        Assert.Equal(Quaternion.Identity, camera.Rotation);
        session.Undo();
        Assert.Equal(new Vector3(0, 0, 100), PoseOf(session, "Cam").Position);
    }

    /// <summary>The target rotation of a camera move takes a look-at form. It looks from the target position of the
    /// event. An event without a target position gives invalid_value.</summary>
    [Fact]
    public void SetFieldsTakesALookAtTargetRotationOfAnEvent()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        Ok(host, "set_fields", $$"""
            { "ref": {{Json(SpaceRef + "#event/1")}}, "fields": { "props.spatialprops.q_orient": { "look_at": [0, 0, 0] } } }
            """);
        var noPosition = Call(host, "set_fields", $$"""
            { "ref": {{Json(SpaceRef + "#event/2")}}, "fields": { "props.spatialprops.q_orient": { "look_at": [0, 0, 0] } } }
            """);

        var stored = ThnPose.QOrient(ThnPose.EventRotationPath.ValueIn(ThnElementKind.Event,
            session.Cutscene(PointRefsTests.ScriptA)!.Events[1].Table))!.Value;
        ThnPoseTests.AssertNear(-Vector3.UnitX, Forward(stored));
        Assert.True(noPosition.IsError);
        Assert.Equal(("invalid_value", MissionErrors.FieldValue, "fields.props.spatialprops.q_orient"),
            ((string?)noPosition.Content["code"], (string?)noPosition.Content["detail"], (string?)noPosition.Content["field"]));
    }

    /// <summary>The target position of an event takes a point form. A new target position applies before a look-at
    /// target rotation of the same call, so the rotation looks from the new position.</summary>
    [Fact]
    public void SetFieldsTakesATargetPointFormOfAnEventBeforeItsLookAtRotation()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;

        Ok(host, "set_fields", $$"""
            { "ref": {{Json(SpaceRef + "#event/1")}}, "fields": {
                "props.spatialprops.q_orient": { "look_at": { "at": "obj:zz02_ring_1" } },
                "props.spatialprops.pos": { "at": "obj:zz02_ring_1", "offset": [0, 0, -50] } } }
            """);

        var table = session.Cutscene(PointRefsTests.ScriptA)!.Events[1].Table;
        Assert.Equal(new Vector3(100, 200, 250),
            ThnPose.Vector(ThnPose.EventPositionPath.ValueIn(ThnElementKind.Event, table)));
        ThnPoseTests.AssertNear(Vector3.UnitZ,
            Forward(ThnPose.QOrient(ThnPose.EventRotationPath.ValueIn(ThnElementKind.Event, table))!.Value));
    }

    /// <summary>A new entity without a position looks from the position of its fields. The entity and its fields
    /// report their warnings together, so a field position and a look-at at one ship give the text one time.</summary>
    [Fact]
    public void ANewEntityLooksFromThePositionOfItsFieldsAndWarnsOneTime()
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        var ship = $"sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_escort";

        var result = Ok(host, "cutscene_add_entity", $$"""
            { "cutscene": {{Json(SpaceRef)}}, "type": "CAMERA", "name": "Cam_2",
              "orientation": { "look_at": { "at": {{Json(ship)}} } },
              "fields": { "spatialprops.pos": { "at": {{Json(ship)}}, "offset": [0, 0, -50] } } }
            """);

        var warning = Assert.Single(result["warnings"]!.AsArray())!;
        Assert.Equal(PointRefs.MovingShip, (string?)warning["rule"]);
        var camera = PoseOf(session, "Cam_2");
        Assert.Equal(new Vector3(10, 20, -20), camera.Position);
        ThnPoseTests.AssertNear(Vector3.UnitZ, Forward(camera.Rotation));
    }

    /// <summary>Each error of a point form has its code and names its argument, and nothing changes.</summary>
    [Theory]
    [InlineData("cutscene_add_entity", """{ "type": "MARKER", "name": "m", "position": { "at": "obj:zz_nobody" } }""", "not_found", PointRefs.PointRef, "position")]
    [InlineData("cutscene_add_entity", """{ "type": "MARKER", "name": "m", "orientation": { "look_at": { "at": "obj:zz_nobody" } } }""", "not_found", PointRefs.PointRef, "orientation")]
    [InlineData("cutscene_add_entity", """{ "type": "MARKER", "name": "m", "position": [0, 100, 0], "orientation": { "look_at": [0, 0, 0] } }""", "invalid_value", MissionErrors.FieldValue, "orientation")]
    [InlineData("cutscene_add_entity", """{ "type": "MARKER", "name": "m", "position": { "at": "zone:zz_zone" } }""", "invalid_argument", ItemRefs.BadReference, "position")]
    [InlineData("cutscene_add_entity", """{ "type": "MARKER", "name": "m", "position": { "at": 5 } }""", "invalid_argument", ToolInput.BadArgument, "position")]
    [InlineData("cutscene_add_entity", """{ "type": "MARKER", "name": "m", "position": { "at": "anchor", "axes": "world" } }""", "invalid_argument", ToolInput.BadArgument, "position")]
    [InlineData("cutscene_add_entity", """{ "type": "MARKER", "name": "m", "orientation": { "look_at": [0, 0, 0], "up": [0, 1] } }""", "invalid_argument", ToolInput.BadArgument, "orientation")]
    [InlineData("set_fields", """{ "ref": "#entity/Cam", "fields": { "spatialprops.pos": { "x": 1 } } }""", "invalid_value", MissionErrors.FieldValue, "fields.spatialprops.pos")]
    [InlineData("set_fields", """{ "ref": "#entity/Cam", "fields": { "spatialprops.orient": { "at": "anchor" } } }""", "invalid_value", MissionErrors.FieldValue, "fields.spatialprops.orient")]
    [InlineData("set_fields", """{ "ref": "#entity/Cam", "fields": { "spatialprops.pos": { "at": "anchor" } } }""", "refused", PointRefs.NoAnchorPose, "fields.spatialprops.pos")]
    public void EachErrorOfAPointFormHasItsCodeAndChangesNothing(string tool, string arguments, string code,
        string detail, string field)
    {
        var (ws, session, host) = OpenSpace();
        using var _ = ws;
        // The script d has no space line, so its anchor has no pose.
        var script = "thn:" + PointRefsTests.ScriptD;
        var call = tool == "set_fields"
            ? arguments.Replace("\"#entity/", $"\"{script.Replace(@"\", @"\\")}#entity/")
            : $$"""{ "cutscene": {{Json(script)}}, """ + arguments[2..];

        var result = Call(host, tool, call);

        Assert.True(result.IsError, result.Text);
        Assert.Equal((code, detail, field),
            ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>The input schema of the tool takes both forms of a position and of an orientation. The forms use anyOf,
    /// because some clients do not read oneOf.</summary>
    [Fact]
    public void TheSchemaOfTheEntityToolTakesBothFormsOfThePose()
    {
        var schema = AgentTools.All.Single(t => t.Name == "cutscene_add_entity").InputSchema;
        Assert.DoesNotContain("oneOf", schema.ToJsonString());

        Assert.Empty(SchemaCheck.Problems(schema, JsonNode.Parse("""
            { "cutscene": "thn:x", "type": "CAMERA", "name": "c", "position": { "at": "anchor", "offset": [0, 1, 2], "axes": "local" },
              "orientation": { "look_at": { "at": "obj:x" }, "up": [0, 0, 1] } }
            """)));
        Assert.Empty(SchemaCheck.Problems(schema, JsonNode.Parse("""
            { "cutscene": "thn:x", "type": "CAMERA", "name": "c", "position": [1, 2, 3], "orientation": [0, 90, 0] }
            """)));
        Assert.NotEmpty(SchemaCheck.Problems(schema, JsonNode.Parse("""
            { "cutscene": "thn:x", "type": "CAMERA", "name": "c", "position": { "offset": [0, 1, 2] } }
            """)));
    }
}
