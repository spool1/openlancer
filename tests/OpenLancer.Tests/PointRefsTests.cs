using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The point forms of the agent tools (test H.1 item 3 of the space cutscene design): each form, the local axes, the
/// warnings MovingShip and MovingAnchor, the refusals and an object of a new system file of W. The names are synthetic.
/// </summary>
public sealed class PointRefsTests : IDisposable
{
    /// <summary>The script that the trigger t1 plays with zz_escort as the anchor. t1 relocates zz_escort first.</summary>
    internal const string ScriptA = @"DATA\MISSIONS\MX01\a.thn";

    /// <summary>The script that the trigger t2 plays with zz_escort as the anchor, without a relocate.</summary>
    internal const string ScriptB = @"DATA\MISSIONS\MX01\b.thn";

    /// <summary>The script that the trigger t3 plays with the docking ring zz02_ring_1 as the anchor.</summary>
    internal const string ScriptC = @"DATA\MISSIONS\MX01\c.thn";

    /// <summary>A script that no mission line plays.</summary>
    internal const string ScriptD = @"DATA\MISSIONS\MX01\d.thn";

    /// <summary>The mission of <see cref="SpaceScenesTests.MissionPath"/>: a ship, a solar, a formation, a ship without
    /// a start pose and three space lines in Zz02.</summary>
    internal const string Mission =
        "[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
        "[MsnSolar]\nnickname = zz_buoy\nposition = 4, 5, 6\n" +
        "[MsnFormation]\nnickname = zz_group\nposition = 7, 8, 9\nship = zz_pirate\n" +
        "[MsnShip]\nnickname = zz_pirate\n" +
        "[MsnShip]\nnickname = zz_lost\n" +
        "[Trigger]\nnickname = t1\nsystem = Zz02\nAct_RelocateShip = zz_escort, 10, 20, 30\n" +
        "Act_CallThorn = missions\\mx01\\a.thn, zz_escort\n" +
        "[Trigger]\nnickname = t2\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\b.thn, zz_escort\n" +
        "[Trigger]\nnickname = t3\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\c.thn, zz02_ring_1\n";

    /// <summary>A space script: the camera Cam at (0, 0, 100), turned so that its Z axis is the X axis of the system,
    /// the marker of the anchor, the monitor, a cut, a camera move to (100, 0, 0) and a camera move without a
    /// position.</summary>
    internal const string SpaceScript = """
        duration = 10
        entities = {
            { entity_name = "Cam", type = CAMERA, cameraprops = { fovh = 35, hvaspect = 1.333, nearplane = 3, farplane = 250000 }, spatialprops = { pos = { 0, 0, 100 }, orient = { { 0, 0, -1 }, { 0, 1, 0 }, { 1, 0, 0 } } } },
            { entity_name = "Mk_main_object", type = MARKER, userprops = { main_object = "main_object" }, spatialprops = { pos = { 0, 0, 0 } } },
            { entity_name = "Monitor", type = MONITOR }
        }
        events = {
            { 0, SET_CAMERA, { "Monitor", "Cam" } },
            { 1, START_SPATIAL_PROP_ANIM, { "Cam" }, { duration = 2, spatialprops = { pos = { 100, 0, 0 } } } },
            { 4, START_SPATIAL_PROP_ANIM, { "Cam" }, { duration = 1 } }
        }
        """;

    private readonly TestWorkspace ws;
    private readonly EditSession session;

    public PointRefsTests()
    {
        ws = Install();
        session = ws.Session("act");
    }

    public void Dispose() => ws.Dispose();

    /// <summary>The install of <see cref="SpaceScenesTests.Install"/> with <see cref="Mission"/> and the four scripts
    /// of <see cref="SpaceScript"/>.</summary>
    internal static TestWorkspace Install()
    {
        var install = SpaceScenesTests.Install(Mission);
        foreach (var script in new[] { ScriptA, ScriptB, ScriptC, ScriptD })
            install.WriteBase(script, SpaceScript);
        return install;
    }

    private (Vector3 Point, IReadOnlyList<Problem> Warnings) Resolve(string? at, Vector3 offset = default,
        PointAxes axes = PointAxes.System, string script = ScriptA) =>
        PointRefs.Resolve(session, new PointForm(at, offset, axes), script);

    private EditError Refusal(string at, string script = ScriptA) =>
        Assert.Throws<EditException>(() => Resolve(at, script: script)).Error;

    private static string Sec(string section) => $"sec:{SpaceScenesTests.MissionPath}#{section}";

    /// <summary>A fixed point is its numbers, and a system object is its position in W plus the offset.</summary>
    [Fact]
    public void AFixedPointAndASystemObjectGiveTheirPositions()
    {
        Assert.Equal((new Vector3(1, 2, 3), 0), Count(Resolve(null, new Vector3(1, 2, 3))));
        Assert.Equal((new Vector3(100, 200, 310), 0), Count(Resolve("obj:ZZ02_RING_1", new Vector3(0, 0, 10))));
    }

    /// <summary>The local axes turn the offset with the rotation of the item: the rotate line of a system object and
    /// the start rotation of a cutscene entity.</summary>
    [Fact]
    public void TheLocalAxesTurnTheOffsetWithTheItem()
    {
        var turn = MathHelper.MatrixFromEulerDegrees(new Vector3(0, 90, 0)).ExtractRotation();

        var (atRing, _) = Resolve(" obj:zz02_ring_1 ", new Vector3(0, 0, 10), PointAxes.Local);
        var (atCam, camWarnings) = Resolve($"thn:{ScriptA}#entity/cam", new Vector3(0, 0, 10), PointAxes.Local);

        ThnPoseTests.AssertNear(new Vector3(100, 200, 300) + Vector3.Transform(new Vector3(0, 0, 10), turn), atRing);
        ThnPoseTests.AssertNear(new Vector3(10, 0, 100), atCam);
        Assert.Empty(camWarnings);
        Assert.Equal(new Vector3(0, 0, 105), Resolve($"thn:{ScriptA}#entity/Cam", new Vector3(0, 0, 5)).Point);
    }

    /// <summary>A mission ship and a formation give their start pose and the warning MovingShip. The trigger that plays
    /// the script gives the relocate. A solar does not move, so it gives no warning.</summary>
    [Fact]
    public void AMissionObjectGivesItsStartPoseAndAShipWarns()
    {
        var (relocated, warnings) = Resolve(Sec("MsnShip/zz_escort"));
        var warning = Assert.Single(warnings);

        Assert.Equal(new Vector3(10, 20, 30), relocated);
        Assert.Equal((DiagnosticSeverity.Warning, PointRefs.MovingShip, Sec("MsnShip/zz_escort")),
            (warning.Severity, warning.Rule, warning.Ref));
        Assert.Equal("Ship 'zz_escort' moves in the game. The point is at its start position at the start of the " +
                     "mission. Only the anchor moves with the cutscene.", warning.Message);
        Assert.Equal(new Vector3(1, 2, 3), Resolve(Sec("MsnShip/zz_escort"), script: ScriptB).Point);
        Assert.Equal(new Vector3(1, 2, 3), Resolve(Sec("MsnShip/zz_escort"), script: ScriptD).Point);
        Assert.Equal((new Vector3(4, 5, 7), 0), Count(Resolve(Sec("MsnSolar/zz_buoy"), Vector3.UnitZ)));
        var formation = Resolve(Sec("MsnFormation/zz_group"));
        Assert.Equal(new Vector3(7, 8, 9), formation.Point);
        Assert.Equal(PointRefs.MovingShip, Assert.Single(formation.Warnings).Rule);
    }

    /// <summary>The anchor is the start pose of the main object of the space line. A relocate in the play trigger
    /// gives no warning, a mission ship without one gives MovingAnchor, and a system object and a solar do not
    /// move.</summary>
    [Fact]
    public void TheAnchorWarnsOnlyWhenItCanMoveBeforeTheLinePlays()
    {
        var (relocated, exact) = Resolve("anchor", new Vector3(0, 0, 5));
        var (placed, moving) = Resolve("Anchor", script: ScriptB);
        var (ring, still) = Resolve("anchor", script: ScriptC);

        Assert.Equal((new Vector3(10, 20, 35), 0), (relocated, exact.Count));
        Assert.True(Assert.Single(session.SpaceScenes.Of(ScriptA)).StartExact);
        Assert.Equal(new Vector3(1, 2, 3), placed);
        var warning = Assert.Single(moving);
        Assert.Equal((PointRefs.MovingAnchor, PointRefs.Anchor), (warning.Rule, warning.Ref));
        Assert.Equal("The pose of 'zz_escort' is its place at the start of the mission. When the trigger runs, the ship " +
                     "can be far from it. Use frame anchor, or give anchor_pose in mission_add_space_cutscene. For a line " +
                     "that exists, add an Act_RelocateShip line for the ship to the trigger of the line with " +
                     "mission_add_action.", warning.Message);
        AgentSpaceContextTests.AssertNamesOnlyTools(warning.Message);
        Assert.Equal((new Vector3(100, 200, 300), 0), (ring, still.Count));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t3")), "Act_CallThorn",
            [@"missions\mx01\c.thn, zz02_ring_1", @"missions\mx01\d.thn, zz_buoy"])));
        var (buoy, solar) = Resolve("anchor", script: ScriptD);

        Assert.Equal((new Vector3(4, 5, 6), 0), (buoy, solar.Count));
    }

    /// <summary>
    /// A relocate counts only in the play trigger or in a trigger that starts it, as the start rule Relocate reads it.
    /// Then the start is exact, so the anchor gives no warning. A relocate in another trigger does not count: the anchor
    /// takes its mission position and warns. The start position of the player is not exact either. The player gets
    /// the fix of its own move line, because anchor_pose moves only a ship.
    /// </summary>
    [Fact]
    public void ARelocateCountsOnlyInThePlayTriggerOrATriggerThatStartsIt()
    {
        using var install = SpaceScenesTests.Install(
            "[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
            "[Trigger]\nnickname = t0\nAct_RelocateShip = zz_escort, 10, 20, 30\nAct_ActTrig = t2\n" +
            "[Trigger]\nnickname = t2\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\b.thn, zz_escort\n" +
            "[Trigger]\nnickname = t4\nAct_RelocateShip = zz_escort, 40, 50, 60\n" +
            "[Trigger]\nnickname = t5\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\c.thn, zz_escort\n" +
            "[Trigger]\nnickname = t6\nsystem = Zz02\nAct_SetInitialPlayerPos = 7, 8, 9\n" +
            "Act_CallThorn = missions\\mx01\\d.thn\n");
        foreach (var script in new[] { ScriptB, ScriptC, ScriptD })
            install.WriteBase(script, SpaceScript);
        var own = install.Session("act");
        (Vector3 Point, IReadOnlyList<Problem> Warnings) Anchor(string script) =>
            PointRefs.Resolve(own, new PointForm("anchor", default, PointAxes.System), script);

        var (started, exact) = Anchor(ScriptB);
        var (other, moving) = Anchor(ScriptC);
        var (player, playerMoves) = Anchor(ScriptD);

        Assert.Equal((new Vector3(10, 20, 30), 0), (started, exact.Count));
        Assert.Equal((SpaceStartRule.Relocate, "t0"),
            (own.SpaceScenes.Of(ScriptB).Single().StartRule, own.SpaceScenes.Of(ScriptB).Single().StartSource));
        Assert.Equal(new Vector3(1, 2, 3), other);
        Assert.Equal(PointRefs.MovingAnchor, Assert.Single(moving).Rule);
        Assert.Equal(new Vector3(7, 8, 9), player);
        var playerWarning = Assert.Single(playerMoves);
        Assert.Equal("The pose of 'Player' is its place at the start of the mission. When the trigger runs, the ship " +
                     "can be far from it. Use frame anchor, or add an Act_MovePlayer line to the trigger of the line " +
                     "with mission_add_action.", playerWarning.Message);
        AgentSpaceContextTests.AssertNamesOnlyTools(playerWarning.Message);
    }

    /// <summary>An item that W does not have gives not_found with the detail PointRef. Another reference and an entity
    /// of another cutscene give invalid_argument. The anchor of a script without a space line, and a mission object
    /// without a start pose, refuse.</summary>
    [Fact]
    public void EachRefusalHasItsCodeAndItsText()
    {
        foreach (var missing in new[] { "obj:zz_nobody", Sec("MsnShip/zz_nobody"), $"thn:{ScriptA}#entity/Nobody" })
        {
            var error = Refusal(missing);
            Assert.Equal((EditErrorKind.NotFound, PointRefs.PointRef, missing), (error.Kind, error.Detail, error.Target));
            Assert.Equal($"No item has the reference {missing}. get_space_context gives the objects near the anchor.",
                error.Message);
        }
        foreach (var other in new[] { "zone:zz_zone", "nothing", $"thn:{ScriptB}#entity/Cam", Sec("Trigger/t1"), $"thn:{ScriptA}" })
            Assert.Equal((EditErrorKind.InvalidArgument, ItemRefs.BadReference), (Refusal(other).Kind, Refusal(other).Detail));

        var noLine = Refusal("anchor", ScriptD);
        Assert.Equal((EditErrorKind.Refused, PointRefs.NoAnchorPose), (noLine.Kind, noLine.Detail));
        Assert.Equal("Cutscene 'd' has no mission line yet, so the anchor has no pose. Use frame anchor, or add the line " +
                     "with mission_add_space_cutscene first.", noLine.Message);
        AgentSpaceContextTests.AssertNamesOnlyTools(noLine.Message);
        var noStart = Refusal(Sec("MsnShip/zz_lost"));
        Assert.Equal((EditErrorKind.Refused, PointRefs.NoStartPose), (noStart.Kind, noStart.Detail));
    }

    /// <summary>A system object of a new system file of W counts at once, and its undo removes it.</summary>
    [Fact]
    public void AnObjectOfANewSystemFileOfWCounts()
    {
        Assert.Equal(PointRefs.PointRef, Refusal("obj:zz03_buoy").Detail);

        SpaceScenesTests.AddSystemZz03(session);

        Assert.Equal(new Vector3(5, 6, 8), Resolve("obj:zz03_buoy", Vector3.UnitZ).Point);
        session.Undo();
        Assert.Equal(PointRefs.PointRef, Refusal("obj:zz03_buoy").Detail);
    }

    /// <summary>A look-at rotation looks from the position at the point, with the warnings of the point. Angles give
    /// the rotation of the Inspector. A parallel up vector gives invalid_value.</summary>
    [Fact]
    public void ARotationLooksAtItsPointOrUsesTheAngles()
    {
        var lookAt = new RotationForm { LookAt = new PointForm(Sec("MsnShip/zz_escort"), Vector3.Zero) };

        var (rotation, warnings) = PointRefs.Rotation(session, lookAt, new Vector3(10, 20, 130), ScriptA);
        var (angles, none) = PointRefs.Rotation(session, new RotationForm { Degrees = new Vector3(0, 90, 0) },
            Vector3.Zero, ScriptA);
        var error = Assert.Throws<EditException>(() => PointRefs.Rotation(session,
            lookAt with { Up = new Vector3(0, 0, 3) }, new Vector3(10, 20, 130), ScriptA)).Error;

        Assert.Equal(Matrix4x4.Identity, rotation);
        Assert.Equal(PointRefs.MovingShip, Assert.Single(warnings).Rule);
        Assert.Equal((ThnPose.Rotation(new Vector3(0, 90, 0)), 0), (angles, none.Count));
        Assert.Equal((EditErrorKind.InvalidValue, MissionErrors.FieldValue, ThnPose.ParallelUpProblem),
            (error.Kind, error.Detail, error.Message));
    }

    private static (Vector3, int) Count((Vector3 Point, IReadOnlyList<Problem> Warnings) resolved) =>
        (resolved.Point, resolved.Warnings.Count);
}
