using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Inspector;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The gate part of the script checks of a space cutscene (section D of the space cutscene design, rule 7 of the shared
/// rules of the 1.0 content scope). The save gate checks each script that the active mod changes and that plays in
/// space, as its last layer. A script without a view stops the save. More monitors and entities that the game does not
/// make in space give warnings. A script of the lower layer gives no result, and a problem that the base game has too is
/// a warning. The Problems section of the Cutscene page and the tool <c>check</c> give the texts of the gate.
/// </summary>
public sealed class SpaceCutsceneGateTests
{
    private const string Trigger = "[Trigger]\nnickname = t1\nsystem = Zz02\n";

    private static readonly SectionRef T1 =
        new(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1"));

    /// <summary>The problems of the space checks in the save gate.</summary>
    private static List<Diagnostic> SpaceProblems(EditSession session) =>
        session.SaveProblems().Where(p => p.Rule is SpaceCutsceneChecks.NoViewRule or SpaceCutsceneChecks.MonitorsRule
            or SpaceCutsceneChecks.StandInsRule).ToList();

    /// <summary>Makes a new cutscene of the active mod with the globals of a template, and gives its path.</summary>
    private static string New(EditSession session, string name, ThnTable globals)
    {
        var path = session.NewCutscenePath(name)!;
        session.Execute(ThnEdits.NewCutscene(path, globals));
        return session.CutscenePath(path)!;
    }

    private static ThnRef Entity(EditSession session, string path, string name) =>
        new(path, ThnElementKind.Entity,
            session.Cutscene(path)!.Entities.Single(e => ThnScriptModel.NameOf(e.Table) == name).Id);

    private static string Text(string entities) => $"duration = 10\nentities = {{\n{entities}\n}}\nevents = {{}}\n";

    /// <summary>
    /// A new space script of the active mod without a MONITOR stops the save with the error of the space checks, on
    /// the script. The Problems section and the tool check give the same text. An undo heals it. A room script without
    /// a MONITOR does not play in space, so it gives no problem.
    /// </summary>
    [Fact]
    public void ASpaceScriptWithoutAMonitorStopsTheSaveAndARoomScriptDoesNot()
    {
        using var ws = SpaceScenesTests.Install(Trigger);
        var session = ws.Session("act");
        var space = New(session, "flyby", ThnTemplates.NewSpaceScript());
        var room = New(session, "lounge", ThnTemplates.NewScript());
        Assert.Empty(SpaceProblems(session));

        session.Execute(ThnEdits.Delete(Entity(session, room, ThnTemplates.NewMonitor)));
        Assert.Empty(SpaceProblems(session));
        Assert.Empty(session.SpaceGateProblems(room));

        session.Execute(ThnEdits.Delete(Entity(session, space, ThnTemplates.NewMonitor)));
        var refused = session.Save();

        Assert.False(refused.Saved);
        var error = Assert.Single(refused.Problems, p => p.Rule == SpaceCutsceneChecks.NoViewRule);
        Assert.Equal((DiagnosticSeverity.Error, new ThnLocation(space), "act"),
            (error.Severity, error.Cutscene, error.Origin!.ModId));
        Assert.StartsWith("Cutscene 'flyby' plays in space, but it has no MONITOR", error.Message);
        Assert.Equal([error.Message], session.CutsceneGateProblems(space).Select(p => p.Message));
        Assert.Equal("Space view", ThnPage.ProblemLabel(error));
        Assert.EndsWith($"{ThnPage.GateStopsText} Click to select the element.", ThnPage.ProblemTooltip(error, null));

        var check = Ok(new TestAgentHost(session), "check",
            $$"""{ "scope": "cutscene", "ref": {{Json("thn:" + space)}} }""");
        Assert.Equal([error.Message], check["problems"]!.AsArray().Select(p => (string?)p!["message"]));

        session.Undo();
        Assert.Empty(SpaceProblems(session));
        Assert.True(session.Save().Saved);
    }

    /// <summary>
    /// An <c>Act_CallThorn</c> line makes a script of the active mod without the marker of the anchor play in space. So
    /// the gate checks it too. More than one MONITOR and a SOUND give warnings, and the save continues with them.
    /// </summary>
    [Fact]
    public void ALineMakesAScriptPlayInSpaceAndItsWarningsDoNotStopTheSave()
    {
        using var ws = SpaceScenesTests.Install(Trigger);
        var session = ws.Session("act");
        var path = New(session, "ol_shot", ThnTemplates.NewScript());
        session.Execute(ThnEdits.AddEntity(path, ThnTemplates.NewEntity("MONITOR", "Mon_2", null, null, null)));
        session.Execute(ThnEdits.AddEntity(path, ThnTemplates.NewEntity("SOUND", "Boom", null, null, null)));
        Assert.Empty(SpaceProblems(session));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(T1, "Act_CallThorn",
            [@"mods\act\cutscenes\ol_shot.thn"])));
        var saved = session.Save();

        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        var warnings = saved.Problems.Where(p => p.Cutscene == new ThnLocation(path)).ToList();
        Assert.Equal([SpaceCutsceneChecks.MonitorsRule, SpaceCutsceneChecks.StandInsRule], warnings.Select(w => w.Rule));
        Assert.All(warnings, w => Assert.Equal((DiagnosticSeverity.Warning, "act"), (w.Severity, w.Origin!.ModId)));
        Assert.Equal("Space warning", ThnPage.ProblemLabel(warnings[0]));
        Assert.EndsWith($"{ThnPage.GateWarnsText} Click to select the element.", ThnPage.ProblemTooltip(warnings[0], null));
        Assert.All(warnings, w => Assert.Empty(SteLint.Problems(ThnPage.ProblemTooltip(w, null))));
    }

    /// <summary>
    /// A script of the base game without a MONITOR that a base-game line plays in space gives no result while the
    /// active mod does not change it. After an edit of the active mod, the problem stays a warning with the origin base
    /// game, because B has it too. An edit that removes the MONITOR of a script whose B has one is an error.
    /// </summary>
    [Fact]
    public void ALowerScriptGivesNoResultAndABaseGameProblemStaysAWarning()
    {
        const string old = @"DATA\MISSIONS\MX01\old.thn";
        const string kept = @"DATA\MISSIONS\MX01\kept.thn";
        using var ws = SpaceScenesTests.Install(Trigger + "Act_CallThorn = missions\\mx01\\old.thn\n" +
                                                "Act_CallThorn = missions\\mx01\\kept.thn\n");
        ws.WriteBase(old, Text("""{ entity_name = "Cam", type = CAMERA }"""));
        ws.WriteBase(kept, Text("""{ entity_name = "Monitor", type = MONITOR },""" + "\n" +
                                """{ entity_name = "Cam", type = CAMERA }"""));
        var session = ws.Session("act");

        Assert.Equal([SpaceCutsceneChecks.NoViewRule], session.SpaceScriptProblems(old).Select(p => p.Rule));
        Assert.Empty(session.SpaceGateProblems(old));
        Assert.Empty(SpaceProblems(session));

        session.Execute(ThnEdits.SetDuration(old, 12));
        var warning = Assert.Single(SpaceProblems(session));
        Assert.Equal((SpaceCutsceneChecks.NoViewRule, DiagnosticSeverity.Warning, MessageOrigin.BaseGame),
            (warning.Rule, warning.Severity, warning.Origin));
        Assert.EndsWith(EditSession.BaseGameSaveSuffix, warning.Message);
        Assert.Equal("Space warning", ThnPage.ProblemLabel(warning));

        session.Execute(ThnEdits.Delete(Entity(session, kept, "Monitor")));
        var error = Assert.Single(SpaceProblems(session), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal((new ThnLocation(kept), "act"), (error.Cutscene, error.Origin!.ModId));
        Assert.False(session.Save().Saved);
    }

    /// <summary>
    /// A problem that B has too is a base-game warning only when no lower mod adds or changes the script. Here a lower
    /// mod replaces the script with a whole file without a MONITOR, so B has the problem too. After an edit of the
    /// active mod, the problem stays an error of the active mod. A save gate error of a section that a lower mod
    /// changes stays an error too.
    /// </summary>
    [Fact]
    public void AProblemOfAScriptThatALowerModChangesStaysAnErrorOfTheActiveMod()
    {
        const string old = @"DATA\MISSIONS\MX01\old.thn";
        using var ws = SpaceScenesTests.Install(Trigger + "Act_CallThorn = missions\\mx01\\old.thn\n");
        ws.WriteBase(old, Text("""{ entity_name = "Monitor", type = MONITOR },""" + "\n" +
                               """{ entity_name = "Cam", type = CAMERA }"""));
        ws.Mod("low", new Dictionary<string, string> { [@"files\" + old] = Text("""{ entity_name = "Cam", type = CAMERA }""") });
        ws.WriteProfile("low", "act");
        var session = ws.Session("act");
        Assert.Empty(SpaceProblems(session));

        session.Execute(ThnEdits.SetDuration(old, 12));

        var error = Assert.Single(SpaceProblems(session));
        Assert.Equal((SpaceCutsceneChecks.NoViewRule, DiagnosticSeverity.Error, "act"),
            (error.Rule, error.Severity, error.Origin!.ModId));
        Assert.DoesNotContain(EditSession.BaseGameSaveSuffix, error.Message);
        Assert.False(session.Save().Saved);
    }

    /// <summary>
    /// A line of the active mod makes a room script of the base game play only in space. B does not play in space,
    /// because the lines of the lower layer do not name it in space. So after an edit of the active mod, the warning of
    /// its SOUND is a warning of the active mod, not of the base game.
    /// </summary>
    [Fact]
    public void AProblemThatOnlyALineOfTheActiveModCausesIsNotABaseGameProblem()
    {
        const string room = @"DATA\MISSIONS\MX01\room.thn";
        using var ws = SpaceScenesTests.Install(Trigger);
        ws.WriteBase(room, Text("""{ entity_name = "Monitor", type = MONITOR },""" + "\n" +
                                """{ entity_name = "Cam", type = CAMERA },""" + "\n" +
                                """{ entity_name = "Boom", type = SOUND }"""));
        var session = ws.Session("act");

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(T1, "Act_CallThorn", [@"missions\mx01\room.thn"])));
        Assert.Empty(SpaceProblems(session));
        session.Execute(ThnEdits.SetDuration(room, 12));

        var warning = Assert.Single(SpaceProblems(session));
        Assert.Equal((SpaceCutsceneChecks.StandInsRule, DiagnosticSeverity.Warning, "act"),
            (warning.Rule, warning.Severity, warning.Origin!.ModId));
        Assert.DoesNotContain(EditSession.BaseGameSaveSuffix, warning.Message);
    }
}
