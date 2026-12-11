using System;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The completeness of a space cutscene (section C.8 of the space cutscene design): each step done and not done, the
/// fix and the place of each missing step, no report for a room script, and the unsaved mission lines that mark the
/// mission steps done. The install is the install of <see cref="AgentSpaceContextTests"/>: t1 plays a.thn and starts
/// t1_end with an "End camera" line, t2 plays b.thn and starts t2_end with an "End camera" line, t3 plays c.thn with no
/// end of the camera, and no line plays d.thn.
/// </summary>
public sealed class CutsceneCompletenessTests : IDisposable
{
    private const string Folder = @"DATA\MISSIONS\MX01\";
    private const string Camera = """{ entity_name = "Cam", type = CAMERA }""";
    private const string Marker = """{ entity_name = "Mk", type = MARKER, userprops = { main_object = "main_object" } }""";
    private const string Monitor = """{ entity_name = "Monitor", type = MONITOR }""";
    private const string CutAtStart = """{ 0, SET_CAMERA, { "Monitor", "Cam" } }""";

    private readonly TestWorkspace ws = AgentSpaceContextTests.Install();

    public void Dispose() => ws.Dispose();

    private static string Script(string[] entities, params string[] events) =>
        $"duration = 10\nentities = {{\n{string.Join(",\n", entities)}\n}}\nevents = {{\n{string.Join(",\n", events)}\n}}\n";

    private static CompletenessStep Step(CompletenessReport report, string name) => report.Steps.Single(s => s.Name == name);

    private static SectionRef Trigger(string nickname) =>
        new(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", nickname));

    private static string TriggerOf(CompletenessStep step) => ((SectionRef)step.GoTo!).Id.Key!;

    /// <summary>
    /// A space script with a view, a marker, a line and an end of the camera has each step done. The comm lines are an
    /// optional step: the step is missing and goes to the trigger, but the report counts it as done and does not show
    /// it.
    /// </summary>
    [Fact]
    public void ACompleteSpaceScriptHasEachStepDoneAndTheCommLinesAreOptional()
    {
        var session = ws.Session("act");

        var report = CutsceneCompleteness.Of(session, PointRefsTests.ScriptA)!;

        Assert.Equal(CutsceneCompleteness.Title, report.Title);
        Assert.Equal(
        [
            CutsceneCompleteness.ViewStep, CutsceneCompleteness.CutStep, CutsceneCompleteness.MarkerStep,
            CutsceneCompleteness.LineStep, CutsceneCompleteness.CameraStep, CutsceneCompleteness.CommStep,
        ], report.Steps.Select(s => s.Name));
        Assert.All(report.Steps.SkipLast(1), s => Assert.Equal((CompletenessState.Done, null, null, false),
            (s.State, s.Fix, s.GoTo, s.Optional)));
        var comm = Step(report, CutsceneCompleteness.CommStep);
        Assert.Equal((CompletenessState.Missing, true, false, CutsceneCompleteness.AddActionFix, "t1"),
            (comm.State, comm.Optional, comm.IsError, comm.Fix, TriggerOf(comm)));
        Assert.Equal("No comm line plays after the cutscene line of trigger 't1'.", comm.Detail);
        Assert.True(report.Complete);
        Assert.Equal((6, 6, "All 6 steps complete."), (report.Done, report.Total, report.Summary));
        Assert.Empty(report.Missing);
    }

    /// <summary>
    /// The view steps follow the rule of the space checks that gives a script without a view an error. A script without
    /// a MONITOR or a CAMERA misses the first step, and the fix adds the MONITOR or a shot. A cut after 0 s misses the
    /// second step, which goes to the last MONITOR. One MONITOR, one CAMERA and no cut give the cut of the THN loader.
    /// </summary>
    [Fact]
    public void TheViewStepsFollowTheRuleOfTheViewError()
    {
        ws.WriteBase(Folder + "f.thn", Script([Marker]));
        ws.WriteBase(Folder + "g.thn", Script([Marker, Monitor]));
        ws.WriteBase(Folder + "h.thn", Script([Marker, Camera, Monitor], """{ 2, SET_CAMERA, { "Monitor", "Cam" } }"""));
        ws.WriteBase(Folder + "i.thn", Script([Marker, Camera, Monitor]));
        ws.WriteBase(Folder + "j.thn",
            Script([Marker, Camera, Monitor, """{ entity_name = "Monitor_2", type = MONITOR }"""]));
        var session = ws.Session("act");
        string Row(CompletenessStep step) =>
            $"{step.State}|{step.Detail}|{step.Fix}|{step.IsError}|" +
            (step.GoTo is ThnLocation place ? place.ElementIn(session.Cutscene(place.Path)!) is { } element
                ? ThnScriptModel.NameOf(element.Table)
                : "script" : "-");
        (string View, string Cut) Rows(string name)
        {
            var report = CutsceneCompleteness.Of(session, Folder + name)!;
            var rows = (Row(Step(report, CutsceneCompleteness.ViewStep)), Row(Step(report, CutsceneCompleteness.CutStep)));
            var error = session.SpaceScriptProblems(Folder + name).Any(p => p.Rule == SpaceCutsceneChecks.NoViewRule);
            Assert.Equal(error, report.HasError);
            return rows;
        }

        Assert.Equal(("Missing|The script has no MONITOR and no CAMERA.|cutscene_add_entity|True|script",
            "Missing|The script has no SET_CAMERA at 0 s.|cutscene_add_shot|True|script"), Rows("f.thn"));
        Assert.Equal(("Missing|The script has no CAMERA.|cutscene_add_shot|True|script",
            "Missing|The script has no SET_CAMERA at 0 s.|cutscene_add_shot|True|Monitor"), Rows("g.thn"));
        Assert.Equal(("Done|||False|-", "Missing|The script has no SET_CAMERA at 0 s.|cutscene_add_event|True|Monitor"),
            Rows("h.thn"));
        Assert.Equal(("Done|||False|-", "Done|||False|-"), Rows("i.thn"));
        Assert.Equal(("Done|||False|-", "Missing|The script has no SET_CAMERA at 0 s.|cutscene_add_event|True|Monitor_2"),
            Rows("j.thn"));
    }

    /// <summary>A script that a mission line plays is a space script also without a marker. It then misses the marker
    /// step, which goes to the script and adds the marker with <c>cutscene_add_entity</c>.</summary>
    [Fact]
    public void AScriptThatALinePlaysWithoutAMarkerMissesTheMarker()
    {
        ws.WriteBase(PointRefsTests.ScriptA, Script([Camera, Monitor], CutAtStart));
        var session = ws.Session("act");

        var marker = Step(CutsceneCompleteness.Of(session, PointRefsTests.ScriptA)!, CutsceneCompleteness.MarkerStep);

        Assert.Equal((CompletenessState.Missing, CutsceneCompleteness.AddEntityFix, false),
            (marker.State, marker.Fix, marker.IsError));
        Assert.Equal("No entity of the script has the user property main_object.", marker.Detail);
        Assert.Equal(new ThnLocation(PointRefsTests.ScriptA), marker.GoTo);
    }

    /// <summary>A room script gives no report, and a script that the editor cannot read gives none too.</summary>
    [Fact]
    public void ARoomScriptAndAMissingScriptGiveNoReport()
    {
        ws.WriteBase(Folder + "e.thn", ThnSessions.Script);
        var session = ws.Session("act");

        Assert.Null(CutsceneCompleteness.Of(session, Folder + "e.thn"));
        Assert.Null(CutsceneCompleteness.Of(session, Folder + "none.thn"));
    }

    /// <summary>Each fix of a step names an agent tool of this build, so the fix never sends the agent to a tool of a
    /// later phase.</summary>
    [Fact]
    public void EachFixIsAToolOfThisBuild()
    {
        string[] fixes =
        [
            CutsceneCompleteness.AddEntityFix, CutsceneCompleteness.AddEventFix, CutsceneCompleteness.AddShotFix,
            CutsceneCompleteness.AddSpaceCutsceneFix, CutsceneCompleteness.AddTriggerFix, CutsceneCompleteness.AddActionFix,
        ];

        Assert.All(fixes, fix => Assert.NotNull(AgentTools.Find(fix)));
    }

    /// <summary>
    /// A space script without a line misses the three mission steps, and the fix of each one is the tool that adds the
    /// line with its comm lines. After the line, the comm step names the tool that adds a comm line. An unsaved line in
    /// t2, which starts a trigger with an "End camera" line, marks the trigger step and the camera step done at once.
    /// Its undo makes them missing again.
    /// </summary>
    [Fact]
    public void AnUnsavedLineMarksTheTriggerStepDone()
    {
        var session = ws.Session("act");
        string Rows() => string.Join("\n", CutsceneCompleteness.Of(session, PointRefsTests.ScriptD)!.Steps.Skip(3)
            .Select(s => $"{s.Name}|{s.State}|{s.Detail}|{s.Fix}|{(s.GoTo is SectionRef r ? r.Id.Key : "-")}"));
        var missing = string.Join("\n",
            "A trigger plays it|Missing|No Act_CallThorn line of a mission names the script.|mission_add_space_cutscene|-",
            "A trigger ends the camera|Missing|No trigger plays the cutscene yet.|mission_add_space_cutscene|-",
            "Comm lines (optional)|Missing|No trigger plays the cutscene yet.|mission_add_space_cutscene|-");

        Assert.Equal(missing, Rows());

        session.Execute(AgentCutsceneToolTests.AddLineOfD());

        Assert.Equal(string.Join("\n", "A trigger plays it|Done|||-", "A trigger ends the camera|Done|||-",
            "Comm lines (optional)|Missing|No comm line plays after the cutscene line of trigger 't2'.|mission_add_action|t2"),
            Rows());

        session.Undo();

        Assert.Equal(missing, Rows());
    }

    /// <summary>
    /// The camera step reads the lines as the mission check of the end of the camera does. The line of t3 has no end of
    /// the camera, so the step goes to t3 and the fix adds a trigger. An unsaved trigger with an "End camera" line that
    /// t3 starts marks the step done at once. Its undo makes it missing again.
    /// </summary>
    [Fact]
    public void AnUnsavedTriggerThatEndsTheCameraMarksTheCameraStepDone()
    {
        var session = ws.Session("act");
        CompletenessStep CameraStep() =>
            Step(CutsceneCompleteness.Of(session, PointRefsTests.ScriptC)!, CutsceneCompleteness.CameraStep);

        var stuck = CameraStep();
        Assert.Equal((CompletenessState.Missing, "No trigger after 't3' ends the camera.", CutsceneCompleteness.AddTriggerFix,
            "t3"), (stuck.State, stuck.Detail, stuck.Fix, TriggerOf(stuck)));
        Assert.Contains(session.Missions.Model(SpaceScenesTests.MissionPath).Problems, p => p.Rule == "G06");

        session.Execute(MissionTestData.Raw(EditCommand.Group("End camera",
        [
            EditCommand.AddSection(SpaceScenesTests.MissionPath, "Trigger",
                [ListWorkspace.Line("nickname", "t3_end"), ListWorkspace.Line("Act_RevertCam", "no_params")]),
            EditCommand.SetLinesFromText(Trigger("t3"), "Act_ActTrig", ["t3_end"]),
        ])));

        Assert.Equal(CompletenessState.Done, CameraStep().State);
        Assert.DoesNotContain(session.Missions.Model(SpaceScenesTests.MissionPath).Problems, p => p.Rule == "G06");

        session.Undo();

        Assert.Equal(CompletenessState.Missing, CameraStep().State);
    }

    /// <summary>
    /// The comm step is done when a comm line plays after the line in its trigger, or in a trigger that its trigger
    /// starts. An unsaved comm line in t1_end, which t1 starts, counts at once, and so does one in t2 after its line.
    /// </summary>
    [Fact]
    public void AnUnsavedCommLineMarksTheCommStepDone()
    {
        var session = ws.Session("act");
        CompletenessState Comm(string path) =>
            Step(CutsceneCompleteness.Of(session, path)!, CutsceneCompleteness.CommStep).State;

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(Trigger("t1_end"), "Act_SendComm",
            ["zz_escort, Player, zz_line"])));
        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(Trigger("t2"), "Act_SendComm",
            ["zz_escort, Player, zz_line"])));

        Assert.Equal((CompletenessState.Done, CompletenessState.Done, CompletenessState.Missing),
            (Comm(PointRefsTests.ScriptA), Comm(PointRefsTests.ScriptB), Comm(PointRefsTests.ScriptC)));

        session.Undo();
        session.Undo();

        Assert.Equal(CompletenessState.Missing, Comm(PointRefsTests.ScriptA));
    }

    /// <summary>
    /// The camera step reads the line of the script, not the first line of its trigger. In t4, the line of d.thn comes
    /// before an "End camera" line, and the line of f.thn comes after it. So the camera of d.thn comes back, and the
    /// camera of f.thn does not.
    /// </summary>
    [Fact]
    public void TheCameraStepReadsTheLineOfTheScriptAndNotTheFirstLineOfItsTrigger()
    {
        ws.WriteBase(Folder + "f.thn", PointRefsTests.SpaceScript);
        var session = ws.Session("act");
        AddTrigger(session, "t4", ListWorkspace.Line("Act_CallThorn", @"missions\mx01\d.thn", "zz_escort"),
            ListWorkspace.Line("Act_RevertCam", "no_params"),
            ListWorkspace.Line("Act_CallThorn", @"missions\mx01\f.thn", "zz_escort"));
        CompletenessStep CameraStep(string path) =>
            Step(CutsceneCompleteness.Of(session, path)!, CutsceneCompleteness.CameraStep);

        var stuck = CameraStep(Folder + "f.thn");

        Assert.Equal(CompletenessState.Done, CameraStep(PointRefsTests.ScriptD).State);
        Assert.Equal((CompletenessState.Missing, "No trigger after 't4' ends the camera.", "t4"),
            (stuck.State, stuck.Detail, TriggerOf(stuck)));
    }

    /// <summary>A comm line before the cutscene line in its trigger plays before the cutscene, so it does not count. The
    /// trigger t4 has no other comm line and starts no trigger.</summary>
    [Fact]
    public void ACommLineBeforeTheCutsceneLineDoesNotCount()
    {
        var session = ws.Session("act");
        AddTrigger(session, "t4", ListWorkspace.Line("Act_SendComm", "zz_escort", "Player", "zz_line"),
            ListWorkspace.Line("Act_CallThorn", @"missions\mx01\d.thn", "zz_escort"));

        var comm = Step(CutsceneCompleteness.Of(session, PointRefsTests.ScriptD)!, CutsceneCompleteness.CommStep);

        Assert.Equal((CompletenessState.Missing, "No comm line plays after the cutscene line of trigger 't4'.", "t4"),
            (comm.State, comm.Detail, TriggerOf(comm)));
    }

    /// <summary>
    /// The trigger step needs a trigger that can start. Nothing starts t4, so the game never plays its line: the step
    /// goes to t4, and the fix adds the line that starts it. An unsaved Act_ActTrig line in t1 marks the step done at
    /// once.
    /// </summary>
    [Fact]
    public void ALineInATriggerThatNothingStartsDoesNotPlay()
    {
        var session = ws.Session("act");
        AddTrigger(session, "t4", ListWorkspace.Line("Act_CallThorn", @"missions\mx01\d.thn", "zz_escort"));
        CompletenessStep LineStep() =>
            Step(CutsceneCompleteness.Of(session, PointRefsTests.ScriptD)!, CutsceneCompleteness.LineStep);

        var never = LineStep();

        Assert.Equal((CompletenessState.Missing, CutsceneCompleteness.AddActionFix, "t4"),
            (never.State, never.Fix, TriggerOf(never)));
        Assert.Equal("Nothing starts the trigger 't4' of the line, so the game never plays it. Start it with Act_ActTrig " +
                     "from a trigger that has a system.", never.Detail);

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(Trigger("t1"), "Act_ActTrig", ["t1_end", "t4"])));

        Assert.Equal(CompletenessState.Done, LineStep().State);
    }

    /// <summary>Adds a trigger to the mission as an unsaved edit.</summary>
    private static void AddTrigger(EditSession session, string nickname, params EntryView[] lines) =>
        session.Execute(MissionTestData.Raw(EditCommand.AddSection(SpaceScenesTests.MissionPath, "Trigger",
            [ListWorkspace.Line("nickname", nickname), .. lines])));

    /// <summary>The names, the reasons and the details of the steps, and the info text of the panel, pass the STE
    /// lint.</summary>
    [Fact]
    public void TheTextsOfTheStepsAndThePanelPassTheSteLint()
    {
        ws.WriteBase(Folder + "f.thn", Script([Marker]));
        var session = ws.Session("act");
        var steps = new[] { PointRefsTests.ScriptA, PointRefsTests.ScriptC, PointRefsTests.ScriptD, Folder + "f.thn" }
            .SelectMany(p => CutsceneCompleteness.Of(session, p)!.Steps).ToList();
        string[] texts =
        [
            .. steps.SelectMany(s => new[] { s.Reason, s.Detail }).OfType<string>().Distinct(),
            ThnPage.CompletenessHelp.WhatItIs, ThnPage.CompletenessHelp.WhatItWrites,
        ];

        Assert.Equal(6, steps.Select(s => s.Name).Distinct().Count());
        Assert.All(texts, t => Assert.True(SteLint.Problems(t).Count == 0, $"{t}: {string.Join(", ", SteLint.Problems(t))}"));
    }
}
