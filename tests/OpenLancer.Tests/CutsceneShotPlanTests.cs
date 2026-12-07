using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using LibreLancer.World;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Agent;
using OpenLancer.Editor.Cutscene;
using OpenLancer.Runtime.Thn;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.ThnScripts;

namespace OpenLancer.Tests;

/// <summary>
/// The plan of an image of <c>render_cutscene</c> in space and its result (content phase C11, section E.8 of the space
/// cutscene design): the Space context of the call, the anchor of the call, the stand-ins of the image, and the
/// stand-ins that the result tells about. The mission is the mission of <see cref="AgentSpaceContextTests"/>. The names
/// are synthetic. A world logs to the global engine log, so the class runs in the collection of the tests that capture
/// it.
/// </summary>
[Collection(nameof(EngineLogCollection))]
public sealed class CutsceneShotPlanTests
{
    private const string Script = PointRefsTests.ScriptA;

    private static readonly SpacePose Start = new(new Vector3(4, 5, 6), Quaternion.Identity);

    private static readonly SpacePose At =
        new(new Vector3(100, 0, -50), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1));

    private static PreviewPlan SpacePlan(string? system) =>
        new(null, [Script], Script, null, null, null, new Dictionary<string, string>()) { System = system };

    private static ThnScriptModel Model(string text) => ThnScriptModel.From(Evaluate(text), ThnElementId.Counter());

    private static string Row(StandIn s) => $"{s.Nickname}|{s.Pose.Position.X},{s.Pose.Position.Y},{s.Pose.Position.Z}";

    private static string Row(StandInNote n) => $"{n.Nickname}|{n.Gap}";

    /// <summary>The Space context of a call has the system and the space use of the call.</summary>
    [Fact]
    public void TheSpaceContextOfACallHasItsSystemAndItsUse()
    {
        using var ws = AgentSpaceContextTests.Install();
        var use = ws.Session("act").SpaceScenes.Of(Script)[0];

        var context = CutsceneWorkspace.SpaceContextOf(new CutsceneSpaceShot("Zz02", use, "zz_escort", null, null, []));
        var withoutUse = CutsceneWorkspace.SpaceContextOf(new CutsceneSpaceShot("Zz02", null, "zz_x", null, null, []));

        Assert.Equal(PreviewContextKind.Space, context.Kind);
        Assert.Equal("Zz02", context.System);
        Assert.Same(use, context.Use);
        Assert.Equal("Zz02", withoutUse.System);
        Assert.Null(withoutUse.Use);
    }

    /// <summary>
    /// The main object takes the anchor of the call at the pose of <c>anchor_at</c>, else at the start pose of the
    /// anchor. A script without a <c>main_object</c> marker keeps its plan: nothing binds to the anchor.
    /// </summary>
    [Fact]
    public void TheMainObjectTakesTheAnchorOfTheCallOnlyWithAMarker()
    {
        var plan = SpacePlan("Zz02") with
        {
            MainObject = "zz_escort",
            MainObjectStart = new SpacePose(new Vector3(10, 20, 30), Quaternion.Identity),
        };
        var marked = Model(PointRefsTests.SpaceScript);
        var plain = Model("duration = 1\nentities = { { entity_name = \"Mk\", type = MARKER } }\nevents = {}");
        var shot = new CutsceneSpaceShot("Zz02", null, "zz_buoy", Start, At, []);

        var moved = CutsceneWorkspace.WithAnchor(plan, shot, marked);
        var started = CutsceneWorkspace.WithAnchor(plan, shot with { AnchorAt = null }, marked);

        Assert.Equal("zz_buoy", moved.MainObject);
        Assert.Same(At, moved.MainObjectStart);
        Assert.Equal("zz_buoy", started.MainObject);
        Assert.Same(Start, started.MainObjectStart);
        Assert.Same(plan, CutsceneWorkspace.WithAnchor(plan, shot, plain));
    }

    /// <summary>
    /// The stand-ins of an image come from the mission objects of the call, with the anchor at the pose of
    /// <c>anchor_at</c>. Without a space context of the call, they come from the space use of the context. A plan
    /// without a system, and a context without a use, get none.
    /// </summary>
    [Fact]
    public void TheStandInsOfAnImageComeFromTheCallElseFromTheUseOfTheContext()
    {
        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");
        var (items, _) = MissionStandInsTests.GameData(ws);
        var use = session.SpaceScenes.Of(Script)[0];
        var objects = SpaceMissionObjects.Of(session, use).InSystem();
        var shot = new CutsceneSpaceShot("Zz02", use, "zz_escort", null, At, objects.Take(2).ToList());
        var context = CutsceneWorkspace.SpaceContextOf(shot);
        var inSystem = SpacePlan("Zz02");

        var ofCall = CutsceneWorkspace.ShotStandIns(inSystem, context, shot, session, items);
        var ofUse = CutsceneWorkspace.ShotStandIns(inSystem, context, null, session, items);

        Assert.Equal(["zz_escort|100,0,-50", "zz_buoy|4,5,6"], ofCall!.StandIns.Select(Row));
        Assert.Equal(["zz_escort|10,20,30", "zz_buoy|4,5,6", "zz_pirate|7,8,9"], ofUse!.StandIns.Select(Row));
        Assert.Null(CutsceneWorkspace.ShotStandIns(SpacePlan(null), context, shot, session, items));
        Assert.Null(CutsceneWorkspace.ShotStandIns(inSystem, context with { Use = null }, null, session, items));
    }

    /// <summary>
    /// The result of an image tells the stand-ins that the image shows, also when the job frees them before the encode
    /// of the image ends. Without stand-ins, the result has the notes of the plan.
    /// </summary>
    [Fact]
    public async Task TheResultKeepsTheStandInsOfTheImageAfterTheJobFreesThem()
    {
        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");
        var (items, resources) = MissionStandInsTests.GameData(ws);
        using var world = new GameWorld(null, null, resources, null, initPhys: false);
        var plan = MissionStandIns.Plan(session, session.SpaceScenes.Of(Script)[0], null, MissionStandIns.KnownIn(items));
        plan = plan with { Notes = [new StandInNote("zz_lost", StandInGap.NoStart, MissionStandInsTests.Fighter)] };
        var standIns = MissionStandIns.Make(plan, world, items, resources);
        var encode = new TaskCompletionSource<ToolImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var image = new ToolImage([1, 2, 3], 4, 2);

        var result = CutsceneShotDone.After(encode.Task, 1.5, "Cam", standIns, plan);
        var withoutStandIns = CutsceneShotDone.After(encode.Task, 1.5, "Cam", null, plan);
        standIns.Dispose();
        encode.SetResult(image);
        var done = await result;

        Assert.Empty(standIns.Objects);
        Assert.Equal(3, done.StandIns);
        Assert.Equal(["zz_lost|NoStart"], done.StandInNotes.Select(Row));
        Assert.Equal(1.5, done.Time);
        Assert.Equal("Cam", done.Camera);
        Assert.Same(image, done.Image);
        var plain = await withoutStandIns;
        Assert.Equal(0, plain.StandIns);
        Assert.Equal(["zz_lost|NoStart"], plain.StandInNotes.Select(Row));
    }
}
