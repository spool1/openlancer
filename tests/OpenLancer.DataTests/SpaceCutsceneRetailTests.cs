using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using LibreLancer;
using LibreLancer.Thn;
using LibreLancer.World;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Thn;
using OpenLancer.Runtime.Thn;
using OpenLancer.Studio.Commands;
using OpenLancer.Tests;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The space cutscenes of the retail data: the scripts that an <c>Act_CallThorn</c> line plays. The test reads the
/// local game data at run time. It names no retail path or value in the product code.
/// </summary>
public sealed class SpaceCutsceneRetailTests(ITestOutputHelper output)
{
    private const string SpaceKey = "Act_CallThorn";

    /// <summary>A retail space script whose cameras follow the anchor.</summary>
    private const string Flyby = @"DATA\MISSIONS\M04\M04_LSF_Flyby.thn";

    static SpaceCutsceneRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>
    /// The value of the user property <c>main_object</c> of a new space cutscene is the value that most retail space
    /// scripts give it. Most such scripts have one entity with the property, a MARKER. Each retail space script with
    /// such an entity is space kind also without its mission line, so the property alone gives the kind.
    /// </summary>
    [Fact]
    public void TheMainObjectMarkerOfANewSpaceCutsceneHasTheMostCommonRetailValue()
    {
        GameDataPaths.RequireBase();
        var items = RetailGame.Instance.Data.Items;
        var references = ThnReferences.Scan(items.VFS);
        var evaluator = ThornEvaluator.Instance;
        var scripts = references.All.Where(r => r.Key.Equals(SpaceKey, StringComparison.OrdinalIgnoreCase))
            .Select(r => ThnReferences.PathOf(r.Value)!).Distinct(VfsPath.Comparer).Where(items.VFS.FileExists).ToList();

        var bound = scripts.Select(path =>
        {
            var model = ThnScriptModel.From(evaluator.Evaluate(items.VFS.ReadAllBytes(path), path),
                ThnElementId.Counter());
            var found = model.Entities.Select(e => (e, Props: e.Table["userprops"] as ThnTable))
                .Select(p => (Entity: p.e, Value: p.Props?.Record
                    .Where(f => f.Key.Equals(ThnTemplates.MainObjectKey, StringComparison.OrdinalIgnoreCase))
                    .Select(f => f.Value).FirstOrDefault()))
                .Where(p => p.Value != null)
                .Select(p => (Type: ThnSchema.TypeOf(ThnElementKind.Entity, p.Entity.Table, evaluator.Symbols),
                    Value: p.Value!))
                .ToList();
            if (found.Count > 0)
                Assert.Equal(ThnScriptKind.Space, ThnTemplates.KindOf(model, playsInSpace: false));
            return found;
        }).ToList();

        var withOne = bound.Count(b => b.Count == 1);
        var markers = bound.SelectMany(b => b).Where(b => b.Type == "MARKER").ToList();
        var forms = markers.GroupBy(m => m.Value).OrderByDescending(g => g.Count()).ToList();
        output.WriteLine($"{scripts.Count} space scripts, {withOne} with one main_object entity, " +
                         $"{bound.Count(b => b.Count == 0)} with none, {markers.Count} markers.");
        foreach (var form in forms)
            output.WriteLine($"{form.Key}: {form.Count()} markers.");

        Assert.Equal(60, scripts.Count);
        Assert.Equal(47, withOne);
        Assert.Equal(47, markers.Count);
        Assert.Equal(forms[0].Key, ThnTemplates.MainObjectValue);
    }

    /// <summary>
    /// The space checks of a session on the retail data give no error of a space script without a view, for each of
    /// the 60 retail space scripts. The test prints the count of each warning rule as the baseline (test H.2 item 2 of
    /// the space cutscene design).
    /// </summary>
    [Fact]
    public void NoRetailSpaceScriptHasTheErrorOfASpaceScriptWithoutAView()
    {
        using var ws = new RetailWorkspace(GameDataPaths.RequireBase(), "spacechecks");
        var session = ws.Open();
        var scripts = session.CutsceneReferences.All.Where(r => r.Key.Equals(SpaceKey, StringComparison.OrdinalIgnoreCase))
            .Select(r => ThnReferences.PathOf(r.Value)!).Distinct(VfsPath.Comparer).Where(p => session.Cutscene(p) != null)
            .ToList();

        var problems = scripts.SelectMany(session.SpaceScriptProblems).ToList();

        Assert.Equal(60, scripts.Count);
        foreach (var rule in problems.GroupBy(p => p.Rule).OrderBy(g => g.Key, StringComparer.Ordinal))
            output.WriteLine($"{rule.Key}: {rule.Count()} {rule.First().Severity} problems.");
        output.WriteLine($"{problems.Count} problems in {scripts.Count} space scripts.");
        Assert.DoesNotContain(problems, p => p.Rule == SpaceCutsceneChecks.NoViewRule);
        Assert.All(problems, p => Assert.Equal(DiagnosticSeverity.Warning, p.Severity));
    }

    /// <summary>
    /// The script checks of the mission lines give no error of a space script without a view on the 70 retail
    /// <c>Act_CallThorn</c> lines (test H.2 item 2 of the space cutscene design). The session has the facts of the 60
    /// retail space scripts, each of the base game. The run counts each script as a script of the active mod, so the
    /// checks run on each line. The test prints the count of each warning rule as the baseline.
    /// </summary>
    [Fact]
    public void TheRetailLinesGiveNoErrorOfASpaceScriptWithoutAView()
    {
        using var ws = new RetailWorkspace(GameDataPaths.RequireBase(), "spacelines");
        var session = ws.Open();
        var facts = session.MissionCutsceneFacts;
        var owned = facts.ToDictionary(p => p.Key, p => p.Value with { OwnLayer = true }, VfsPath.Comparer);
        var inputs = session.Missions.RunInputs();

        var problems = MissionRun.Execute(inputs with { World = inputs.World.WithCutscenes(owned) }).Problems
            .Where(p => p.Rule is SpaceCutsceneChecks.NoViewRule or SpaceCutsceneChecks.MonitorsRule or
                SpaceCutsceneChecks.StandInsRule).ToList();

        Assert.Equal(70, session.CutsceneReferences.All.Count(ThnReferences.IsSpace));
        Assert.Equal(60, facts.Count);
        Assert.All(facts.Values, f => Assert.False(f.OwnLayer));
        foreach (var rule in problems.GroupBy(p => p.Rule).OrderBy(g => g.Key, StringComparer.Ordinal))
            output.WriteLine($"{rule.Key}: {rule.Count()} problems on the lines.");
        Assert.DoesNotContain(problems, p => p.Rule == SpaceCutsceneChecks.NoViewRule);
    }

    /// <summary>
    /// The checks of the anchor and of the end of the camera on the 70 retail <c>Act_CallThorn</c> lines (tests H.2
    /// items 2 and 5 of the space cutscene design). They run on each line of the base game, and each problem is a
    /// warning of the base game. The test prints the count of each rule as the baseline. The retail games play each
    /// line, so no anchor is outside space: a trigger that can run before each line spawns its anchor.
    /// </summary>
    [Fact]
    public void TheLineChecksGiveOnlyWarningsOfTheBaseGameOnTheRetailLines()
    {
        var problems = RetailMissions.Run().Problems.Where(p => p.Rule is "SC03" or "SC04" or "G07").ToList();

        foreach (var rule in problems.GroupBy(p => p.Rule).OrderBy(g => g.Key, StringComparer.Ordinal))
            output.WriteLine($"{rule.Key}: {rule.Count()} problems on the lines.");
        foreach (var problem in problems)
            output.WriteLine($"{problem.Target?.Path} {problem.Subject}");
        Assert.All(problems, p => Assert.Equal(DiagnosticSeverity.Warning, p.Severity));
        Assert.All(problems, p => Assert.True(p.Origin!.IsBaseGame, p.Message));
        Assert.DoesNotContain(problems, p => p.Rule == "SC04");
    }

    /// <summary>
    /// A follow shot on the retail flyby in a test mod attaches its camera to the main_object entity with the bits of
    /// each retail attach to that entity in the script. The headless player then binds the main_object entity to a
    /// moving anchor.
    /// The new camera keeps its offset in the axes of the anchor and turns with the anchor during the shot.
    /// </summary>
    [Fact]
    public void AFollowShotOnTheRetailFlybyHasTheBitsOfTheRetailAttachAndFollowsAMovingAnchor()
    {
        var baseFolder = GameDataPaths.RequireBase();
        using var ws = new RetailWorkspace(baseFolder, "shots");
        var session = ws.Open();
        var symbols = ThornEvaluator.Instance.Symbols;
        var row = ThnSchema.Find(ThnElementKind.Event, "ATTACH_ENTITY", new ThnPath("props.flags"))!;
        var retail = session.Cutscene(Flyby)!;
        var main = ThnScriptModel.NameOf(ThnTemplates.MainObjectOf(retail)!.Table)!;
        string? Type(ThnElementKind kind, ThnTable table) => ThnSchema.TypeOf(kind, table, symbols);
        string Target(ThnTable ev, int index) => ((ThnText)((ThnTable)ev.List[2]).List[index]).Value;
        string Bits(ThnTable ev) => string.Join(" ", row.Bits.Select(b => b.Name)
            .Where(ThnFlags.BitsOn(new ThnPath("props.flags").ValueIn(ThnElementKind.Event, ev), row, symbols).Contains));
        // The retail script attaches the stand-in of the ship and the path of its cameras to the anchor.
        var follows = retail.Events.Select(e => e.Table)
            .Where(e => Type(ThnElementKind.Event, e) == "ATTACH_ENTITY" &&
                        Target(e, 1).Equals(main, StringComparison.OrdinalIgnoreCase))
            .Select(e => (Child: Type(ThnElementKind.Entity, retail.EntityNamed(Target(e, 0))!.Table), Bits: Bits(e)))
            .ToList();
        foreach (var (child, bits) in follows)
            output.WriteLine($"Retail attach of the {child} to {main}: {bits}.");

        var offset = new Vector3(0, 20, 80);
        const float start = 1, length = 2;
        var plan = CutsceneShots.Plan(session, Flyby, new ShotSpec(ShotKind.Follow, start, length) { Offset = offset });
        Assert.True(plan.CanRun, plan.Refusals.FirstOrDefault()?.Message);
        Assert.Equal(EditStatus.Applied, FakeCommandHost.Runner(session).Run(plan).Status);
        var working = session.Cutscene(Flyby)!;
        var added = plan.Added(session);
        var camera = ThnScriptModel.NameOf(working.Element(added[0].Kind, added[0].Id)!.Table)!;
        var attach = added.Where(r => r.Kind == ThnElementKind.Event).Select(r => working.Element(r.Kind, r.Id)!.Table)
            .Single(e => Type(ThnElementKind.Event, e) == "ATTACH_ENTITY");

        Assert.NotEmpty(follows);
        Assert.All(follows, f => Assert.Equal(Bits(attach), f.Bits));
        Assert.Empty(session.CutsceneErrors(Flyby));

        var text = Encoding.ASCII.GetBytes(ThnWriter.Write(working.ToGlobals()));
        var script = new ThnScript(text, include => throw new FileNotFoundException(include), Flyby);
        var anchor = new GameObject();
        var game = RetailGame.Instance;
        using var player = new HeadlessCutscenePlayer(script, game.Data, game.Resources, anchor);
        var checks = 0;
        while (player.Time + CutsceneClock.StepSeconds < start + length)
        {
            // The anchor flies and turns. The pose is the pose after the step.
            var time = player.Time + CutsceneClock.StepSeconds;
            var pose = new Transform3D(new Vector3(1000 + (float)time * 200, 50, -2000 - (float)time * 100),
                Quaternion.CreateFromYawPitchRoll((float)time * 0.3f, (float)time * 0.1f, 0));
            anchor.SetTransform(pose);
            player.Step(CutsceneClock.StepSeconds);
            if (player.Time <= start + CutsceneClock.StepSeconds)
                continue;
            var shown = player.PoseOf(camera);
            Assert.True(Vector3.Distance(pose.Position + Vector3.Transform(offset, pose.Orientation), shown.Position) < 1e-2f,
                $"At {player.Time:F3} s the camera is at {shown.Position}.");
            Assert.True(MathF.Abs(Quaternion.Dot(pose.Orientation, shown.Orientation)) > 1 - 1e-5f,
                $"At {player.Time:F3} s the camera has the rotation {shown.Orientation}.");
            checks++;
        }
        output.WriteLine($"The camera {camera} kept its offset from the moving anchor in {checks} steps.");
        Assert.True(checks > 0);
    }
}
