using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Thn;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The script checks of a space cutscene on each <c>Act_CallThorn</c> line (section D of the space cutscene design,
/// part (b), and test H.1 item 7): the error of a script without a view, and the warnings of two monitors and of the
/// entities that the game does not make in space. Only a script that the active mod adds or changes gives them. The
/// texts come from <see cref="SpaceCutsceneChecks"/>. A line that the active mod does not change gives a warning, and
/// an edit of the script runs the checks of its line again.
/// </summary>
public sealed partial class MissionChecksTests
{
    private const string FlybyPath = @"DATA\MISSIONS\MX01\flyby.thn";
    private const string FlybyLine = @"missions\mx01\flyby.thn";

    /// <summary>The facts of a script of the active mod with a view in space: one MONITOR, one CAMERA and a cut at
    /// 0 s.</summary>
    private static readonly SpaceScriptFacts WithView = new()
    {
        Monitors = 1, LastMonitor = "Monitor", Cameras = 1, StartCut = true, Duration = 10, OnlyInSpace = true,
        OwnLayer = true,
    };

    /// <summary>The problems of a trigger whose <c>Act_CallThorn</c> line plays a script with these facts, or a script
    /// that the world does not know.</summary>
    private static IReadOnlyList<Diagnostic> CheckCall(SpaceScriptFacts? facts)
    {
        var cutscenes = new Dictionary<string, SpaceScriptFacts>(VfsPath.Comparer);
        if (facts != null)
            cutscenes[FlybyPath] = facts;
        var world = World(null, @"MISSIONS\MX01\flyby.thn").WithCutscenes(cutscenes);
        return Check(With($"[Trigger]\nnickname = t2\nCnd_True = no_params\nAct_CallThorn = {FlybyLine}\n"), world);
    }

    private static IEnumerable<Diagnostic> SpaceRules(IEnumerable<Diagnostic> problems) =>
        problems.Where(p => p.Rule is SpaceCutsceneChecks.NoViewRule or SpaceCutsceneChecks.MonitorsRule or
            SpaceCutsceneChecks.StandInsRule);

    /// <summary>A script without a view gives an error on the line, with the text of the space checks. A script with
    /// a view gives no problem of the space checks.</summary>
    [Fact]
    public void SC01AScriptWithoutAViewIsAnErrorOnItsLine()
    {
        var facts = WithView with { Monitors = 0, LastMonitor = null };

        var problem = Assert.Single(SpaceRules(CheckCall(facts)));

        Assert.Equal((SpaceCutsceneChecks.NoViewRule, DiagnosticSeverity.Error, "Act_CallThorn", 2),
            (problem.Rule, problem.Severity, problem.Key, problem.EntryIndex));
        Assert.Equal(new SectionIdentity("Trigger", "t2"), problem.Target!.Id);
        Assert.Equal($"SC01|t2|{FlybyLine}", problem.Subject);
        Assert.Equal(SpaceCutsceneChecks.Problems("flyby", facts).Single().Message, problem.Message);
        Assert.StartsWith("Cutscene 'flyby' plays in space, but it has no MONITOR, no CAMERA or no cut at 0 s.",
            problem.Message);
        Assert.Empty(SpaceRules(CheckCall(WithView)));
        Assert.Single(SpaceRules(CheckCall(WithView with { StartCut = false })));
    }

    /// <summary>A script with two monitors gives a warning on the line that names the last monitor. One monitor gives
    /// none.</summary>
    [Fact]
    public void SC02TwoMonitorsGiveAWarningOnTheLine()
    {
        var problem = Assert.Single(SpaceRules(CheckCall(WithView with { Monitors = 2, LastMonitor = "Mon_2" })));

        Assert.Equal((SpaceCutsceneChecks.MonitorsRule, DiagnosticSeverity.Warning), (problem.Rule, problem.Severity));
        Assert.Equal("Cutscene 'flyby' plays in space and has 2 MONITOR entities. The retail games use only the last " +
                     "one, 'Mon_2'. OpenLancer uses another one, so F5 shows another view. Remove the other monitors, or " +
                     "move their cuts to 'Mon_2'.", problem.Message);
        Assert.Empty(SpaceRules(CheckCall(WithView)));
    }

    /// <summary>A script that plays only in space gives a warning on the line for the entities that the game does not
    /// make there. A script that a room plays too gives none.</summary>
    [Fact]
    public void SC05EntitiesThatTheGameDoesNotMakeInSpaceGiveAWarningOnTheLine()
    {
        var standIns = WithView with { NotMadeInSpace = ["SOUND", "PSYS"] };

        var problem = Assert.Single(SpaceRules(CheckCall(standIns)));

        Assert.Equal((SpaceCutsceneChecks.StandInsRule, DiagnosticSeverity.Warning), (problem.Rule, problem.Severity));
        Assert.StartsWith("Cutscene 'flyby' plays only in space and has SOUND and PSYS entities.", problem.Message);
        Assert.Empty(SpaceRules(CheckCall(standIns with { OnlyInSpace = false })));
        Assert.Empty(SpaceRules(CheckCall(WithView)));
    }

    /// <summary>A script of the base game or of a lower mod gives no problem of the space checks on the line, also
    /// without a view. A script that the world does not know gives none either.</summary>
    [Fact]
    public void AScriptOfALowerLayerGivesNoScriptProblemOnTheLine()
    {
        var lower = WithView with { Monitors = 2, LastMonitor = "Mon_2", Cameras = 0, NotMadeInSpace = ["SOUND"], OwnLayer = false };

        Assert.Empty(SpaceRules(CheckCall(lower)));
        Assert.Empty(SpaceRules(CheckCall(null)));
    }

    /// <summary>
    /// The session gives the line the facts of the script in W. A script of the base game gives nothing, and its facts
    /// open no cutscene. When the active mod changes the script and removes its MONITOR, the line of the base game gets
    /// the error as a warning with the origin base game, because the active mod does not change the line.
    /// </summary>
    [Fact]
    public void ALineThatTheActiveModDoesNotChangeGetsAWarningOfTheBaseGame()
    {
        using var ws = SpaceScenesTests.Install(
            $"[Trigger]\nnickname = t1\nsystem = Zz02\nCnd_True = no_params\nAct_CallThorn = {FlybyLine}\n");
        ws.WriteBase(FlybyPath, Script("""{ entity_name = "Monitor", type = MONITOR }""", Camera));
        var session = ws.Session("act");
        Assert.Empty(SpaceRules(session.Missions.Model(SpaceScenesTests.MissionPath).Problems));
        var facts = session.MissionCutsceneFacts[FlybyPath];
        Assert.Equal((false, 1, 1), (facts.OwnLayer, facts.Monitors, facts.Cameras));
        // The facts read the script of the base game without an open of the cutscene.
        Assert.Empty(session.OpenCutscenes);

        var monitor = session.Cutscene(FlybyPath)!.EntityNamed("Monitor")!;
        session.Execute(ThnEdits.Delete(new ThnRef(FlybyPath, ThnElementKind.Entity, monitor.Id)));

        var problem = Assert.Single(SpaceRules(session.Missions.Model(SpaceScenesTests.MissionPath).Problems));
        Assert.Equal((SpaceCutsceneChecks.NoViewRule, DiagnosticSeverity.Warning, MessageOrigin.BaseGame),
            (problem.Rule, problem.Severity, problem.Origin));
        Assert.True(session.MissionCutsceneFacts[FlybyPath].OwnLayer);
    }

    /// <summary>
    /// A new cutscene of the active mod without a MONITOR gives an error on a new line at once, before its save. An edit
    /// of the script that adds the MONITOR runs the checks of the line again, and its undo gives the error back. An edit
    /// that does not change the facts keeps the mission world, so the mission models stay.
    /// </summary>
    [Fact]
    public void AnEditOfTheScriptRunsTheChecksOfItsLineAgain()
    {
        const string path = @"DATA\MODS\act\CUTSCENES\ol_fly.thn";
        using var ws = SpaceScenesTests.Install("[Trigger]\nnickname = t1\nsystem = Zz02\nCnd_True = no_params\n");
        var session = ws.Session("act");
        session.Execute(ThnEdits.NewCutscene(path, ThnScripts.Evaluate(Script(Camera))));
        session.Execute(Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1")), "Act_CallThorn",
            [@"MODS\act\CUTSCENES\ol_fly.thn"])));
        IEnumerable<Diagnostic> Problems() => SpaceRules(session.Missions.Model(SpaceScenesTests.MissionPath).Problems);

        var error = Assert.Single(Problems());
        Assert.Equal((SpaceCutsceneChecks.NoViewRule, DiagnosticSeverity.Error, "act"),
            (error.Rule, error.Severity, error.Origin!.ModId));
        var world = session.Missions.WorldNow();
        var camera = session.Cutscene(path)!.EntityNamed("Cam")!;
        session.Execute(ThnEdits.Set(new ThnRef(path, ThnElementKind.Entity, camera.Id), new ThnPath("cameraprops.fovh"),
            new ThnNumber(40)));
        Assert.Same(world, session.Missions.WorldNow());

        session.Execute(ThnEdits.AddEntity(path, ThnTemplates.NewEntity("MONITOR", "Monitor", null, null, null)));

        Assert.Empty(Problems());
        Assert.NotSame(world, session.Missions.WorldNow());
        session.Undo();
        Assert.Equal(SpaceCutsceneChecks.NoViewRule, Assert.Single(Problems()).Rule);
    }

    private const string Camera = """{ entity_name = "Cam", type = CAMERA }""";

    private static string Script(params string[] entities) =>
        $"duration = 10\nentities = {{\n{string.Join(",\n", entities)}\n}}\nevents = {{}}\n";
}
