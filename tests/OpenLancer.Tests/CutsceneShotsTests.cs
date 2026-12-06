using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The shot builder of space cutscenes (test H.1 item 5 of the space cutscene design): each kind in each frame with the
/// exact events, targets, flags, offsets and times, the cut, the path keys, the duration, the refusals and the warnings.
/// Each shot is one Undo step and gives no error of the cutscene checks. The names are synthetic.
/// </summary>
public sealed class CutsceneShotsTests : IDisposable
{
    private const string ScriptA = PointRefsTests.ScriptA;
    private const string ScriptB = PointRefsTests.ScriptB;
    private const string ScriptD = PointRefsTests.ScriptD;

    /// <summary>A script without a mission line: two monitors, a marker of the anchor at (1000, 0, 0) turned so that its
    /// Z axis is the X axis of the system, and the names Camera_01 and Camera_02_path in use.</summary>
    private const string ScriptE = @"DATA\MISSIONS\MX01\e.thn";

    /// <summary>A script without a MONITOR.</summary>
    private const string ScriptF = @"DATA\MISSIONS\MX01\f.thn";

    /// <summary>A script without an entity with the user property main_object.</summary>
    private const string ScriptG = @"DATA\MISSIONS\MX01\g.thn";

    /// <summary>A script with a cut at 5 s to the free name Camera_01_target.</summary>
    private const string ScriptH = @"DATA\MISSIONS\MX01\h.thn";

    private const string TurnedMarker =
        "spatialprops = { pos = { 1000, 0, 0 }, orient = { { 0, 0, -1 }, { 0, 1, 0 }, { 1, 0, 0 } } }";

    private const string Lens = "cameraprops = { fovh = 35, hvaspect = 1.333, nearplane = 3, farplane = 250000 }";

    private static readonly ThnKeyRow AttachFlags =
        ThnSchema.Find(ThnElementKind.Event, "ATTACH_ENTITY", new ThnPath("props.flags"))!;

    private readonly TestWorkspace ws;
    private readonly EditSession session;

    public CutsceneShotsTests()
    {
        ws = PointRefsTests.Install();
        ws.WriteBase(ScriptE, $$"""
            duration = 10
            entities = {
                { entity_name = "Monitor_A", type = MONITOR },
                { entity_name = "Mk_main_object", type = MARKER, userprops = { main_object = "main_object" }, {{TurnedMarker}} },
                { entity_name = "Camera_01", type = CAMERA, {{Lens}}, spatialprops = { pos = { 0, 0, 0 } } },
                { entity_name = "Camera_02_path", type = MARKER, spatialprops = { pos = { 0, 0, 0 } } },
                { entity_name = "Monitor_B", type = MONITOR }
            }
            events = {
                { 0, SET_CAMERA, { "Monitor_B", "Camera_01" } }
            }
            """);
        ws.WriteBase(ScriptF, $$"""
            duration = 10
            entities = {
                { entity_name = "Cam", type = CAMERA, {{Lens}}, spatialprops = { pos = { 0, 0, 0 } } },
                { entity_name = "Mk_main_object", type = MARKER, userprops = { main_object = "main_object" }, spatialprops = { pos = { 0, 0, 0 } } }
            }
            events = {}
            """);
        ws.WriteBase(ScriptG, $$"""
            duration = 10
            entities = {
                { entity_name = "Cam", type = CAMERA, {{Lens}}, spatialprops = { pos = { 0, 0, 0 } } },
                { entity_name = "Monitor", type = MONITOR }
            }
            events = {}
            """);
        ws.WriteBase(ScriptH, $$"""
            duration = 10
            entities = {
                { entity_name = "Monitor", type = MONITOR },
                { entity_name = "Mk_main_object", type = MARKER, userprops = { main_object = "main_object" }, spatialprops = { pos = { 0, 0, 0 } } }
            }
            events = {
                { 5, SET_CAMERA, { "Monitor", "Camera_01_target" } }
            }
            """);
        session = ws.Session("act");
    }

    public void Dispose() => ws.Dispose();

    /// <summary>A follow shot adds a camera with the space lens at the offset, a cut from the monitor and an attach to
    /// the main_object entity with POSITION, ORIENTATION and ENTITY_RELATIVE for the length of the shot. One Undo
    /// restores the script.</summary>
    [Fact]
    public void AFollowShotAttachesTheCameraToTheMainObjectEntity()
    {
        var before = Text(ScriptA);

        var plan = Run(new ShotSpec(ShotKind.Follow, 2, 3) { Offset = new Vector3(0, 20, 80) });
        var (entities, events) = Added(plan);

        Assert.Equal("Add follow shot", plan.Label);
        var camera = Assert.Single(entities);
        Assert.Equal("Camera_01", ThnScriptModel.NameOf(camera));
        Assert.Equal((35f, 3f, 250000f),
            (Number(camera, "cameraprops.fovh"), Number(camera, "cameraprops.nearplane"), Number(camera, "cameraprops.farplane")));
        Assert.Equal(new ThnPoseValue(new Vector3(0, 20, 80), Quaternion.Identity), ThnPose.StartPose(camera));
        Assert.Equal(["2 SET_CAMERA Monitor Camera_01", "2 ATTACH_ENTITY Camera_01 Mk_main_object"], events.Select(Head));
        Assert.Equal((3f, new Vector3(0, 20, 80), "POSITION ORIENTATION ENTITY_RELATIVE"), Attach(events[1]));
        Assert.Equal("Y_AXIS NEG_Z_AXIS ROOT", string.Join(" ", new[] { "props.up", "props.front", "props.target_type" }
            .Select(p => ((ThnSymbol)Value(events[1], p)!).Name)));
        Assert.Empty(plan.Warnings);

        session.Undo();

        Assert.Equal(before, Text(ScriptA));
        Assert.False(session.CanUndo);
    }

    /// <summary>The anchor frame places the camera in the axes of the start pose of the main_object entity. The cut goes
    /// from the last MONITOR, and the camera takes the first free name.</summary>
    [Fact]
    public void TheAnchorFrameUsesTheAxesOfTheMainObjectEntityAndTheLastMonitor()
    {
        var plan = Run(new ShotSpec(ShotKind.Follow, 1, 2) { Offset = new Vector3(0, 20, 80) }, ScriptE);
        var (entities, events) = Added(plan);

        var pose = ThnPose.StartPose(Assert.Single(entities));
        Assert.Equal("Camera_02", ThnScriptModel.NameOf(entities[0]));
        ThnPoseTests.AssertNear(new Vector3(1080, 20, 0), pose.Position);
        ThnPoseTests.AssertNear(-Vector3.UnitX, Forward(pose.Rotation));
        Assert.Equal(["1 SET_CAMERA Monitor_B Camera_02", "1 ATTACH_ENTITY Camera_02 Mk_main_object"], events.Select(Head));
    }

    /// <summary>A fixed shot of the anchor frame rides with the anchor. Without a look point it turns with the anchor.
    /// With a look point of the anchor it has a second attach with LOOK_AT, because the game copies the rotation of the
    /// anchor with ORIENTATION. A look point of the system refuses.</summary>
    [Fact]
    public void AFixedShotInTheAnchorFrameRidesWithTheAnchor()
    {
        var position = new PointForm(PointRefs.Anchor, new Vector3(0, 10, 50));
        var turning = Added(Run(new ShotSpec(ShotKind.Fixed, 1, 2) { Position = position }));
        var looking = Added(Run(new ShotSpec(ShotKind.Fixed, 3, 2)
        {
            Position = position, LookAt = new PointForm(PointRefs.Anchor, new Vector3(0, 10, 0)),
        }));

        Assert.Equal((2f, new Vector3(0, 10, 50), "POSITION ORIENTATION ENTITY_RELATIVE"), Attach(turning.Events[1]));
        Assert.Equal(["3 SET_CAMERA Monitor Camera_02", "3 ATTACH_ENTITY Camera_02 Mk_main_object",
            "3 ATTACH_ENTITY Camera_02 Mk_main_object"], looking.Events.Select(Head));
        Assert.Equal((2f, new Vector3(0, 10, 50), "POSITION ENTITY_RELATIVE"), Attach(looking.Events[1]));
        Assert.Equal((2f, new Vector3(0, 10, 0), "LOOK_AT ENTITY_RELATIVE"), Attach(looking.Events[2]));
        ThnPoseTests.AssertNear(-Vector3.UnitZ, Forward(ThnPose.StartPose(looking.Entities[0]).Rotation));

        var refused = Plan(new ShotSpec(ShotKind.Fixed, 5, 1)
        {
            Position = position, LookAt = new PointForm("obj:zz02_ring_1", Vector3.Zero),
        });
        AssertRefused(refused, CutsceneShots.ShotInput, "In frame anchor, a fixed shot can look only at a point that " +
                                                       "moves with the anchor. Use track to keep obj:zz02_ring_1 in the " +
                                                       "frame.", "look_at");
    }

    /// <summary>A fixed shot of the system frame stands at its point with the rotation of its look point, with no attach.
    /// A look at the anchor gives FixedLook, and MovingAnchor when the anchor can move before the line plays. The shot
    /// needs no main_object entity.</summary>
    [Fact]
    public void AFixedShotInTheSystemFrameStandsAtItsPoint()
    {
        var plan = Run(new ShotSpec(ShotKind.Fixed, 1, 2)
        {
            Position = PointForm.Fixed(new Vector3(100, 200, 800)), LookAt = new PointForm("obj:zz02_ring_1", Vector3.Zero),
        });
        var (entities, events) = Added(plan);
        var atAnchor = new ShotSpec(ShotKind.Fixed, 1, 2)
        {
            Position = PointForm.Fixed(new Vector3(1, 2, 300)), LookAt = new PointForm(PointRefs.Anchor, Vector3.Zero),
        };
        var exact = Run(atAnchor);
        var moving = Run(atAnchor, ScriptB);
        var noMainObject = Run(atAnchor with { LookAt = null }, ScriptG);

        var pose = ThnPose.StartPose(Assert.Single(entities));
        ThnPoseTests.AssertNear(new Vector3(100, 200, 800), pose.Position);
        ThnPoseTests.AssertNear(-Vector3.UnitZ, Forward(pose.Rotation));
        Assert.Equal(["1 SET_CAMERA Monitor Camera_01"], events.Select(Head));
        Assert.Equal([CutsceneShots.FixedLook], exact.Warnings.Select(w => w.Rule));
        Assert.Equal("A fixed camera does not turn. It looks at the start pose of the anchor. Use track to keep the " +
                     "anchor in the frame.", exact.Warnings[0].Message);
        Assert.Equal([CutsceneShots.FixedLook, PointRefs.MovingAnchor], moving.Warnings.Select(w => w.Rule).Order());
        Assert.Equal(1, noMainObject.NewEvents);
    }

    /// <summary>A track shot keeps the live anchor in the frame with an attach with LOOK_AT. In the anchor frame its
    /// position attaches too. A look point of the system gets a MARKER, and the attach looks at the marker.</summary>
    [Fact]
    public void ATrackShotKeepsItsPointInTheFrame()
    {
        var anchorFrame = Added(Run(new ShotSpec(ShotKind.Track, 1, 2)
        {
            Position = new PointForm(PointRefs.Anchor, new Vector3(0, 10, 50)),
        }));
        var systemFrame = Run(new ShotSpec(ShotKind.Track, 3, 2)
        {
            Position = new PointForm("obj:zz02_ring_1", new Vector3(0, 0, 500)),
        });
        var system = Added(systemFrame);
        var marker = Added(Run(new ShotSpec(ShotKind.Track, 5, 2)
        {
            Position = PointForm.Fixed(new Vector3(0, 0, 500)), LookAt = PointForm.Fixed(new Vector3(100, 0, 0)),
        }));

        Assert.Equal((2f, new Vector3(0, 10, 50), "POSITION ENTITY_RELATIVE"), Attach(anchorFrame.Events[1]));
        Assert.Equal((2f, Vector3.Zero, "LOOK_AT ENTITY_RELATIVE"), Attach(anchorFrame.Events[2]));
        Assert.Equal(["3 SET_CAMERA Monitor Camera_02", "3 ATTACH_ENTITY Camera_02 Mk_main_object"],
            system.Events.Select(Head));
        Assert.Equal((2f, Vector3.Zero, "LOOK_AT ENTITY_RELATIVE"), Attach(system.Events[1]));
        ThnPoseTests.AssertNear(new Vector3(100, 200, 800), ThnPose.StartPose(system.Entities[0]).Position);
        Assert.Empty(systemFrame.Warnings);
        Assert.Equal(["Camera_03", "Camera_03_target"], marker.Entities.Select(e => ThnScriptModel.NameOf(e)));
        Assert.Equal(new Vector3(100, 0, 0), ThnPose.StartPose(marker.Entities[1]).Position);
        Assert.Equal(["5 SET_CAMERA Monitor Camera_03", "5 ATTACH_ENTITY Camera_03 Camera_03_target"],
            marker.Events.Select(Head));
        Assert.Equal((2f, Vector3.Zero, "LOOK_AT"), Attach(marker.Events[1]));
    }

    /// <summary>The offset of a live look at the anchor is in the axes of the system in the system frame, so its attach
    /// has no ENTITY_RELATIVE. With axes local and in the anchor frame, the offset is in the axes of the anchor, and the
    /// attach has ENTITY_RELATIVE. The camera starts with the rotation toward the same point.</summary>
    [Fact]
    public void TheOffsetOfALookAtTheAnchorUsesTheAxesOfItsPointForm()
    {
        var position = new Vector3(1000, 500, 0);
        var offset = new Vector3(0, 0, 100);
        var spec = new ShotSpec(ShotKind.Track, 1, 2) { Position = PointForm.Fixed(position) };
        var system = Added(Run(spec with { LookAt = new PointForm(PointRefs.Anchor, offset) }, ScriptE));
        var local = Added(Run(spec with
        {
            Start = 3, LookAt = new PointForm(PointRefs.Anchor, offset, PointAxes.Local),
        }, ScriptE));
        var anchorFrame = Added(Run(new ShotSpec(ShotKind.Track, 5, 2)
        {
            Frame = ShotFrame.Anchor, Position = PointForm.Fixed(new Vector3(0, 10, 50)),
            LookAt = new PointForm(PointRefs.Anchor, offset),
        }, ScriptE));

        Assert.Equal((2f, offset, "LOOK_AT"), Attach(system.Events[1]));
        ThnPoseTests.AssertNear(Vector3.Normalize(new Vector3(1000, 0, 100) - position),
            Forward(ThnPose.StartPose(system.Entities[0]).Rotation));
        Assert.Equal((2f, offset, "LOOK_AT ENTITY_RELATIVE"), Attach(local.Events[1]));
        ThnPoseTests.AssertNear(Vector3.Normalize(new Vector3(1100, 0, 0) - position),
            Forward(ThnPose.StartPose(local.Entities[0]).Rotation));
        Assert.Equal((2f, offset, "LOOK_AT ENTITY_RELATIVE"), Attach(anchorFrame.Events[2]));
    }

    /// <summary>A path shot of the anchor frame adds a MOTION_PATH with the keys in the axes of the anchor, attached to
    /// the main_object entity, a path animation for the length, and the camera at the first key. Each key looks along
    /// the path.</summary>
    [Fact]
    public void APathShotMovesTheCameraAlongItsKeys()
    {
        Vector3[] keys = [new(0, 0, 100), new(100, 0, 0), new(0, 50, -100)];
        var plan = Run(new ShotSpec(ShotKind.Path, 1, 4)
        {
            Points = [new ShotKey(new PointForm(PointRefs.Anchor, keys[0])), new ShotKey(PointForm.Fixed(keys[1])),
                new ShotKey(PointForm.Fixed(keys[2]))],
        }, ScriptE);
        var (entities, events) = Added(plan);

        Assert.Equal(["Camera_03", "Camera_03_path"], entities.Select(e => ThnScriptModel.NameOf(e)));
        Assert.Equal(CutsceneShots.PathType, ((ThnText)Value(entities[1], "pathprops.path_type")!).Value);
        var path = ThnMotionPath.Parse(((ThnText)ThnMotionPath.DataOf(entities[1])!).Value, ThnScripts.Evaluator);
        Assert.False(path.Closed);
        Assert.Equal(keys, path.Keys.Select(k => k.Point));
        ThnPoseTests.AssertNear(Vector3.Normalize(keys[1] - keys[0]), Forward(path.Keys[0].Orientation!.Value));
        ThnPoseTests.AssertNear(Vector3.Normalize(keys[2] - keys[0]), Forward(path.Keys[1].Orientation!.Value));
        ThnPoseTests.AssertNear(Vector3.Normalize(keys[2] - keys[1]), Forward(path.Keys[2].Orientation!.Value));
        var pathPose = ThnPose.StartPose(entities[1]);
        ThnPoseTests.AssertNear(new Vector3(1000, 0, 0), pathPose.Position);
        var camera = ThnPose.StartPose(entities[0]);
        ThnPoseTests.AssertNear(new Vector3(1100, 0, 0), camera.Position);
        ThnPoseTests.AssertNear(Vector3.Transform(Vector3.Normalize(keys[1] - keys[0]), pathPose.Rotation),
            Forward(camera.Rotation));
        Assert.Equal(["1 SET_CAMERA Monitor_B Camera_03", "1 ATTACH_ENTITY Camera_03_path Mk_main_object",
            "1 START_PATH_ANIMATION Camera_03 Camera_03_path"], events.Select(Head));
        Assert.Equal((4f, Vector3.Zero, "POSITION ORIENTATION ENTITY_RELATIVE"), Attach(events[1]));
        Assert.Equal((4f, 6f), (Number(events[2], "props.duration"), Number(events[2], "props.flags")));
    }

    /// <summary>A key looks at the look point of its row, else at the look point of the shot. A path of the system frame
    /// has no attach of its path, and its look point of the system gets a MARKER and an attach with LOOK_AT.</summary>
    [Fact]
    public void PathKeysLookAtTheLookPointOfTheirRowOrOfTheShot()
    {
        Vector3[] keys = [new(0, 0, 0), new(100, 0, 0), new(200, 0, 0)];
        var row = new Vector3(100, 0, 100);
        var shot = new Vector3(100, 0, -100);
        var plan = Run(new ShotSpec(ShotKind.Path, 1, 4)
        {
            Points = [new ShotKey(PointForm.Fixed(keys[0])), new ShotKey(PointForm.Fixed(keys[1]), PointForm.Fixed(row)),
                new ShotKey(PointForm.Fixed(keys[2]))],
            LookAt = PointForm.Fixed(shot),
        });
        var (entities, events) = Added(plan);

        Assert.Equal(["Camera_01", "Camera_01_target", "Camera_01_path"], entities.Select(e => ThnScriptModel.NameOf(e)));
        var path = ThnMotionPath.Parse(((ThnText)ThnMotionPath.DataOf(entities[2])!).Value, ThnScripts.Evaluator);
        ThnPoseTests.AssertNear(Vector3.Normalize(shot - keys[0]), Forward(path.Keys[0].Orientation!.Value));
        ThnPoseTests.AssertNear(Vector3.Normalize(row - keys[1]), Forward(path.Keys[1].Orientation!.Value));
        ThnPoseTests.AssertNear(Vector3.Normalize(shot - keys[2]), Forward(path.Keys[2].Orientation!.Value));
        Assert.Equal(["1 SET_CAMERA Monitor Camera_01", "1 START_PATH_ANIMATION Camera_01 Camera_01_path",
            "1 ATTACH_ENTITY Camera_01 Camera_01_target"], events.Select(Head));
        Assert.Equal((4f, Vector3.Zero, "LOOK_AT"), Attach(events[2]));
    }

    /// <summary>A key that looks straight up or down along the path keeps the top of the view toward the Z axis of the
    /// system.</summary>
    [Fact]
    public void AVerticalPathKeyKeepsTheTopOfTheViewTowardZ()
    {
        var (entities, _) = Added(Run(new ShotSpec(ShotKind.Path, 1, 4)
        {
            Points = [new ShotKey(PointForm.Fixed(Vector3.Zero)), new ShotKey(PointForm.Fixed(new Vector3(0, 100, 0)))],
        }));

        var path = ThnMotionPath.Parse(((ThnText)ThnMotionPath.DataOf(entities[1])!).Value, ThnScripts.Evaluator);
        foreach (var key in path.Keys)
        {
            ThnPoseTests.AssertNear(Vector3.UnitY, Forward(key.Orientation!.Value));
            ThnPoseTests.AssertNear(Vector3.UnitZ, Vector3.Transform(Vector3.UnitY, key.Orientation!.Value));
        }
    }

    /// <summary>A path takes at most 64 points, and two points in a row at one place refuse. A look point at the place
    /// of the camera refuses and names the input, and a key of a path also names its point.</summary>
    [Fact]
    public void PointsAndLookPointsThatGiveNoDirectionRefuse()
    {
        var keys = Enumerable.Range(0, ShotSpec.MaxPoints + 1)
            .Select(i => new ShotKey(PointForm.Fixed(new Vector3(10 * i, 0, 0)))).ToArray();
        var path = new ShotSpec(ShotKind.Path, 1, 1) { Points = keys[..ShotSpec.MaxPoints] };
        var at = new Vector3(1, 2, 3);
        var noDirection = ThnPose.LookAtProblem(at, at, Vector3.UnitY);

        Assert.True(Plan(path).CanRun);
        AssertRefused(Plan(path with { Points = keys }), CutsceneShots.ShotInput,
            "A path shot takes 2 to 64 points. The shot has 65.", "points");
        AssertRefused(Plan(path with { Points = [keys[0], keys[1], keys[1]] }), MissionErrors.FieldValue,
            "Point 3 of the path is at the place of point 2. Give each point a new place.", "points");
        AssertRefused(Plan(new ShotSpec(ShotKind.Fixed, 1, 1)
        {
            Position = PointForm.Fixed(at), LookAt = PointForm.Fixed(at),
        }), MissionErrors.FieldValue, noDirection!, "look_at");
        AssertRefused(Plan(path with { Points = [keys[0], new ShotKey(PointForm.Fixed(at), PointForm.Fixed(at))] }),
            MissionErrors.FieldValue, $"Point 2 of the path: {noDirection}", "points");
    }

    /// <summary>A shot that gives the script a new error of the cutscene checks refuses, so a shot cannot make the game
    /// crash. Here the look marker of a track shot takes the name of the camera of an earlier cut.</summary>
    [Fact]
    public void AShotThatGivesTheScriptANewErrorRefuses()
    {
        var plan = Plan(new ShotSpec(ShotKind.Track, 1, 1)
        {
            Position = PointForm.Fixed(new Vector3(0, 0, 500)), LookAt = PointForm.Fixed(new Vector3(100, 0, 0)),
        }, ScriptH);

        Assert.False(plan.CanRun);
        var refusal = Assert.Single(plan.Refusals);
        Assert.Equal((MissionErrors.FieldValue, null), (refusal.Rule, refusal.Key));
        Assert.StartsWith(EditSession.CutsceneCrash, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("SET_CAMERA needs a CAMERA there.", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(session.CutsceneErrors(ScriptH));
    }

    /// <summary>A shot at the time of a SET_CAMERA changes the camera of that cut and adds no second cut.</summary>
    [Fact]
    public void AShotAtTheTimeOfACutChangesThatCut()
    {
        var cut = W(ScriptA).Events[0];

        var plan = Run(new ShotSpec(ShotKind.Follow, 0, 1) { Offset = new Vector3(0, 0, 50) });
        var (_, events) = Added(plan);

        Assert.Equal(new ThnRef(ScriptA, ThnElementKind.Event, cut.Id), Assert.Single(plan.Changed));
        Assert.Equal("0 SET_CAMERA Monitor Camera_01", Head(W(ScriptA).Element(ThnElementKind.Event, cut.Id)!.Table));
        Assert.Equal(["0 ATTACH_ENTITY Camera_01 Mk_main_object"], events.Select(Head));
        Assert.Single(W(ScriptA).Events, e => Type(e.Table) == "SET_CAMERA");
    }

    /// <summary>The times round to the 1 ms grid. A shot that ends after the script refuses, unless it makes the script
    /// longer. A time or a length out of range refuses.</summary>
    [Fact]
    public void AShotAfterTheEndRefusesUnlessItMakesTheScriptLonger()
    {
        var spec = new ShotSpec(ShotKind.Follow, 8.0004, 4) { Offset = new Vector3(0, 0, 50) };

        AssertRefused(Plan(spec), CutsceneShots.ShotEnd, "The shot ends at 12 s, after the end of the cutscene at 10 s. " +
                                                        "Give extend_duration: true, or a shorter length.", "length");
        var plan = Run(spec with { ExtendDuration = true });

        Assert.Equal(12f, W(ScriptA).Duration);
        Assert.Equal("8 SET_CAMERA Monitor Camera_01", Head(Added(plan).Events[0]));
        AssertRefused(Plan(spec with { Start = -1 }), MissionErrors.FieldValue, ThnEdits.StartsBeforeZero, "start");
        AssertRefused(Plan(spec with { Length = 0.0004 }), MissionErrors.FieldValue,
            "A shot must have a length of 1 ms or more.", "length");
        AssertRefused(Plan(spec with { Start = double.NaN }), MissionErrors.FieldValue, ThnNumber.NotFiniteMessage, "start");
        AssertRefused(Plan(spec with { Offset = new Vector3(float.NaN, 0, 0) }), MissionErrors.FieldValue,
            ThnNumber.NotFiniteMessage, "offset");
    }

    /// <summary>Each input that the kind and the frame do not take refuses with ShotInput and names the input. So does
    /// a missing required input, a path with too few keys, and a point of the anchor frame that is not an offset from
    /// the anchor.</summary>
    [Fact]
    public void EachInputThatDoesNotFitTheKindAndTheFrameRefuses()
    {
        var position = PointForm.Fixed(new Vector3(0, 0, 500));
        AssertRefused(Plan(new ShotSpec(ShotKind.Follow, 1, 1) { Frame = ShotFrame.System, Offset = Vector3.One }),
            CutsceneShots.ShotInput, "Shot kind follow takes only frame anchor. It cannot use frame system.", "frame");
        AssertRefused(Plan(new ShotSpec(ShotKind.Fixed, 1, 1) { Position = position, Offset = Vector3.One }),
            CutsceneShots.ShotInput,
            "Shot kind fixed with frame system takes position and look_at. It cannot use offset.", "offset");
        AssertRefused(Plan(new ShotSpec(ShotKind.Follow, 1, 1) { Position = position, Offset = Vector3.One }),
            CutsceneShots.ShotInput, "Shot kind follow with frame anchor takes offset. It cannot use position.",
            "position");
        AssertRefused(Plan(new ShotSpec(ShotKind.Track, 1, 1)), CutsceneShots.ShotInput,
            "Shot kind track with frame system needs position.", "position");
        AssertRefused(Plan(new ShotSpec(ShotKind.Path, 1, 1) { Points = [new ShotKey(position)] }),
            CutsceneShots.ShotInput, "A path shot takes 2 to 64 points. The shot has 1.", "points");
        AssertRefused(Plan(new ShotSpec(ShotKind.Track, 1, 1)
            {
                Frame = ShotFrame.Anchor, Position = new PointForm("obj:zz02_ring_1", Vector3.Zero),
            }),
            CutsceneShots.ShotInput, "In frame anchor, each point is an offset from the anchor: [x, y, z] or { \"at\": " +
                                     "\"anchor\", \"offset\": [x, y, z] }. Use frame system for the point obj:zz02_ring_1.",
            "position");
        Assert.Equal(ShotFrame.Anchor, new ShotSpec(ShotKind.Path, 1, 1)
        {
            Points = [new ShotKey(position), new ShotKey(new PointForm(" Anchor ", Vector3.Zero))],
        }.FrameOrDefault);
    }

    /// <summary>A script without a MONITOR refuses. A script without a main_object entity refuses a shot of the anchor
    /// frame and a live look at the anchor. A point of the system frame at the anchor of a script without a mission
    /// line refuses, but the anchor frame needs no line.</summary>
    [Fact]
    public void AShotNeedsAMonitorAMainObjectAndAnAnchorPose()
    {
        var follow = new ShotSpec(ShotKind.Follow, 1, 1) { Offset = new Vector3(0, 0, 50) };
        var track = new ShotSpec(ShotKind.Track, 1, 1) { Position = PointForm.Fixed(new Vector3(0, 0, 500)) };

        AssertRefused(Plan(follow, ScriptF), CutsceneShots.NoMonitor,
            "Cutscene 'f' has no MONITOR. Add one with cutscene_add_entity, type MONITOR.", null);
        const string noMainObject = "Cutscene 'g' has no entity with the user property main_object. In space, only " +
                                    "that entity moves with the anchor. Add a MARKER with cutscene_add_entity and the " +
                                    "field userprops.main_object = \"main_object\".";
        AssertRefused(Plan(follow, ScriptG), CutsceneShots.NoMainObject, noMainObject, null);
        AssertRefused(Plan(track, ScriptG), CutsceneShots.NoMainObject, noMainObject, null);
        var anchorPoint = track with
        {
            Frame = ShotFrame.System, Position = new PointForm(PointRefs.Anchor, new Vector3(0, 0, 50)),
        };
        var noLine = Plan(anchorPoint, ScriptD);
        Assert.Equal((PointRefs.NoAnchorPose, "position"), (noLine.Refusals[0].Rule, noLine.Refusals[0].Key));
        Run(anchorPoint with { Frame = null }, ScriptD);
    }

    /// <summary>The camera takes the name of the request. A name in use refuses, also for its path and its marker, and
    /// a name that a save cannot write refuses.</summary>
    [Fact]
    public void TheNamesOfTheCameraAndOfItsPartsMustBeFree()
    {
        var path = new ShotSpec(ShotKind.Path, 1, 1)
        {
            Points = [new ShotKey(PointForm.Fixed(Vector3.Zero)), new ShotKey(PointForm.Fixed(Vector3.UnitX))],
        };

        AssertRefused(Plan(path with { Camera = "cam" }), MissionErrors.NameTaken, "Another entity has the name cam.", "camera");
        AssertRefused(Plan(path with { Camera = "Camera_02" }, ScriptE), MissionErrors.NameTaken,
            "Another entity has the name Camera_02_path.", "camera");
        Assert.Equal(MissionErrors.NameInvalid, Plan(path with { Camera = "  " }).Refusals[0].Rule);
        var named = Added(Run(path with { Camera = " Flyby " }));
        Assert.Equal(["Flyby", "Flyby_path"], named.Entities.Select(e => ThnScriptModel.NameOf(e)));
    }

    private ThnScriptModel W(string script) => session.Cutscene(script)!;

    private string Text(string script) => ThnWriter.Write(W(script).ToGlobals());

    private CutscenePlan Plan(ShotSpec spec, string script = ScriptA) => CutsceneShots.Plan(session, script, spec);

    /// <summary>Plans and runs a shot through the runner of the editor. The script has no new error.</summary>
    private CutscenePlan Run(ShotSpec spec, string script = ScriptA)
    {
        var plan = Plan(spec, script);
        Assert.True(plan.CanRun, plan.Refusals.FirstOrDefault()?.Message);
        Assert.Equal(EditStatus.Applied, FakeCommandHost.Runner(session).Run(plan).Status);
        Assert.Equal(plan.Label, session.UndoLabel);
        Assert.Empty(session.CutsceneErrors(script));
        return plan;
    }

    /// <summary>The new entities and events of the last run of a plan.</summary>
    private (List<ThnTable> Entities, List<ThnTable> Events) Added(CutscenePlan plan)
    {
        var working = W(plan.Path);
        var added = plan.Added(session);
        List<ThnTable> Of(ThnElementKind kind) =>
            added.Where(a => a.Kind == kind).Select(a => working.Element(kind, a.Id)!.Table).ToList();
        return (Of(ThnElementKind.Entity), Of(ThnElementKind.Event));
    }

    private static void AssertRefused(CutscenePlan plan, string detail, string message, string? input)
    {
        Assert.False(plan.CanRun);
        var refusal = Assert.Single(plan.Refusals);
        Assert.Equal((detail, message, input), (refusal.Rule, refusal.Message, refusal.Key));
    }

    private string? Type(ThnTable ev) => ThnSchema.TypeOf(ThnElementKind.Event, ev, session.ThnSymbols);

    /// <summary>The time, the type and the targets of an event, for example
    /// <c>2 SET_CAMERA Monitor Camera_01</c>.</summary>
    private string Head(ThnTable ev) =>
        string.Join(" ", new[] { TimelineClip.TimeOf(ev).ToString(CultureInfo.InvariantCulture), Type(ev) }
            .Concat(((ThnTable)ev.List[2]).List.Select(t => ((ThnText)t).Value)));

    /// <summary>The length, the offset and the bits of an attach.</summary>
    private (float, Vector3, string) Attach(ThnTable ev) => (
        Number(ev, "props.duration"),
        ThnPose.Vector(Value(ev, "props.offset"))!.Value,
        string.Join(" ", AttachFlags.Bits.Select(b => b.Name)
            .Where(ThnFlags.BitsOn(Value(ev, "props.flags"), AttachFlags, session.ThnSymbols).Contains)));

    private static float Number(ThnTable entityOrEvent, string path) => ((ThnNumber)Value(entityOrEvent, path)!).Value;

    private static ThnValue? Value(ThnTable entityOrEvent, string path) =>
        new ThnPath(path).ValueIn(entityOrEvent.IsRecord ? ThnElementKind.Entity : ThnElementKind.Event, entityOrEvent);

    /// <summary>The direction that a rotation turns the view of a camera to: its negative Z axis.</summary>
    private static Vector3 Forward(Quaternion rotation) => Vector3.Transform(-Vector3.UnitZ, rotation);
}
