using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Thn;
using Xunit;
using static OpenLancer.Tests.ThnScripts;

namespace OpenLancer.Tests;

/// <summary>
/// The script checks of a space cutscene (test H.1 item 7 of the space cutscene design, the part of the script checks):
/// each rule with a passing and a failing case. A script with one MONITOR, one CAMERA and no cut passes, because the
/// THN loader of the game adds the cut. The session gives the problems of a space script also before a mission line
/// names it, and gives none for a room script.
/// </summary>
[Collection(nameof(CompilerCollection))]
public sealed class SpaceCutsceneChecksTests
{
    private const string Script = @"DATA\MISSIONS\MX01\flyby.thn";

    private const string Monitor = """{ entity_name = "Monitor", type = MONITOR }""";
    private const string Camera = """{ entity_name = "Cam", type = CAMERA }""";
    private const string Cut = """{ 0, SET_CAMERA, { "Monitor", "Cam" } }""";

    /// <summary>The problems of a script with these entities and events.</summary>
    private static IReadOnlyList<Diagnostic> Check(string entities, string events = "", bool onlyInSpace = true)
    {
        var globals = Evaluate($"duration = 10\nentities = {{\n{entities}\n}}\nevents = {{\n{events}\n}}\n");
        var script = ThnScriptModel.From(globals, ThnElementId.Counter());
        return SpaceCutsceneChecks.Check(Script, script, Evaluator.Symbols, onlyInSpace);
    }

    private static IEnumerable<string?> Rules(IReadOnlyList<Diagnostic> problems) => problems.Select(p => p.Rule);

    [Fact]
    public void AScriptWithAMonitorACameraAndACutAtTheStartHasAView()
    {
        Assert.Empty(Check($"{Monitor},\n{Camera}", Cut));
        Assert.Empty(Check($"{Monitor},\n{Camera},\n" + """{ entity_name = "Cam_2", type = CAMERA }""",
            Cut + ",\n" + """{ 2, SET_CAMERA, { "Monitor", "Cam_2" } }"""));
    }

    /// <summary>The THN loader adds a cut at 0 s to a script with exactly one MONITOR, one CAMERA and no SET_CAMERA. A
    /// second camera, or a cut at a later time, stops that default.</summary>
    [Fact]
    public void TheLoaderGivesTheCutOnlyToOneMonitorAndOneCameraWithoutACut()
    {
        Assert.Empty(Check($"{Monitor},\n{Camera}"));

        var twoCameras = Check($"{Monitor},\n{Camera},\n" + """{ entity_name = "Cam_2", type = CAMERA }""");
        var lateCut = Check($"{Monitor},\n{Camera}", """{ 1, SET_CAMERA, { "Monitor", "Cam" } }""");

        Assert.Equal([SpaceCutsceneChecks.NoViewRule], Rules(twoCameras));
        Assert.Equal([SpaceCutsceneChecks.NoViewRule], Rules(lateCut));
    }

    /// <summary>A script without a MONITOR or without a CAMERA has no view in space. The error is about the whole
    /// script, and its text tells what the game does and how to fix it.</summary>
    [Fact]
    public void AScriptWithoutAMonitorOrACameraHasNoView()
    {
        var noMonitor = Assert.Single(Check(Camera));
        var noCamera = Check(Monitor);

        Assert.Equal((DiagnosticSeverity.Error, SpaceCutsceneChecks.NoViewRule, Script),
            (noMonitor.Severity, noMonitor.Rule, noMonitor.Source));
        Assert.Equal(new ThnLocation(Script), noMonitor.Cutscene);
        Assert.Equal("Cutscene 'flyby' plays in space, but it has no MONITOR, no CAMERA or no cut at 0 s. In space, the " +
                     "game shows the view of the MONITOR, and a SET_CAMERA moves the MONITOR to a camera. Without them, " +
                     "the retail games show an undefined view, and OpenLancer can stop the cutscene. Add a MONITOR, a " +
                     "CAMERA and a SET_CAMERA at 0 s.", noMonitor.Message);
        Assert.Equal([SpaceCutsceneChecks.NoViewRule], Rules(noCamera));
    }

    /// <summary>A script with two monitors gets a warning that names the last one, which the retail games use. The
    /// type can also be a number.</summary>
    [Fact]
    public void TwoMonitorsGiveAWarningThatNamesTheLastOne()
    {
        var warning = Assert.Single(Check($"{Monitor},\n{Camera},\n" + """{ entity_name = "Mon_2", type = 4 }""", Cut));

        Assert.Equal((DiagnosticSeverity.Warning, SpaceCutsceneChecks.MonitorsRule), (warning.Severity, warning.Rule));
        Assert.Equal("Cutscene 'flyby' plays in space and has 2 MONITOR entities. The retail games use only the last " +
                     "one, 'Mon_2'. OpenLancer uses another one, so F5 shows another view. Remove the other monitors, or " +
                     "move their cuts to 'Mon_2'.", warning.Message);
    }

    /// <summary>A script that plays only in space gets a warning for its SOUND, PSYS and DEFORMABLE entities, which
    /// the game does not make there. A script that a room also plays does not get it, and a MARKER never does.</summary>
    [Fact]
    public void EntitiesThatTheGameDoesNotMakeInSpaceGiveAWarningOnlyInSpace()
    {
        const string standIns = """
            { entity_name = "Hero", type = DEFORMABLE },
            { entity_name = "Fx", type = PSYS },
            { entity_name = "Mk", type = MARKER },
            { entity_name = "Boom", type = SOUND }
            """;

        var warning = Assert.Single(Check($"{Monitor},\n{Camera},\n{standIns}", Cut));
        var room = Check($"{Monitor},\n{Camera},\n{standIns}", Cut, onlyInSpace: false);
        var one = Assert.Single(Check($"{Monitor},\n{Camera},\n" + """{ entity_name = "Fx", type = PSYS }""", Cut));

        Assert.Equal((DiagnosticSeverity.Warning, SpaceCutsceneChecks.StandInsRule), (warning.Severity, warning.Rule));
        Assert.Equal("Cutscene 'flyby' plays only in space and has SOUND, PSYS and DEFORMABLE entities. The retail games " +
                     "and OpenLancer make no SOUND, PSYS or DEFORMABLE object of a space cutscene. So the game does not " +
                     "show or play these entities. Play a voice line with a mission comm line.", warning.Message);
        Assert.Empty(room);
        Assert.StartsWith("Cutscene 'flyby' plays only in space and has PSYS entities.", one.Message);
        Assert.Empty(Check($"{Monitor},\n{Camera},\n" + """{ entity_name = "Mk", type = MARKER }""", Cut));
    }

    /// <summary>
    /// The session gives the space problems of a space script in W. A new space script with a stand-in and no mission
    /// line plays only in space, so it gets the warning of the stand-ins. A room script gets no space problem, also
    /// without a camera. An unsaved mission line makes a script space kind at once. A fidget line that names the script
    /// stops the warning of the stand-ins.
    /// </summary>
    [Fact]
    public void TheSessionGivesTheProblemsOfASpaceScriptOnlyInSpace()
    {
        using var ws = SpaceScenesTests.Install("[Trigger]\nnickname = t1\nsystem = Zz02\n");
        ws.WriteBase(@"DATA\MISSIONS\MX01\space.thn", Text(
            $"{Monitor},\n{Camera},\n" + """{ entity_name = "Mk_main_object", type = MARKER, userprops = { main_object = "main_object" } },""" +
            "\n" + """{ entity_name = "Boom", type = SOUND }""", Cut));
        ws.WriteBase(@"DATA\MISSIONS\MX01\room.thn", Text(Monitor, ""));
        ws.WriteBase(@"DATA\MISSIONS\MX01\used.thn", Text($"{Monitor},\n" + """{ entity_name = "Boom", type = SOUND }""", ""));
        ws.WriteBase(@"DATA\SCRIPTS\GenericScripts.ini",
            "[GenericScripts]\nset_segment = fidget\nscript = missions\\mx01\\used.thn\n");
        var session = ws.Session("act");

        var space = session.SpaceScriptProblems(@"DATA\MISSIONS\MX01\space.thn");

        Assert.Equal([SpaceCutsceneChecks.StandInsRule], Rules(space));
        Assert.Empty(session.SpaceScriptProblems(@"DATA\MISSIONS\MX01\room.thn"));
        Assert.Empty(session.SpaceScriptProblems(@"DATA\MISSIONS\MX01\used.thn"));
        Assert.Empty(session.SpaceScriptProblems(@"DATA\MISSIONS\MX01\none.thn"));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1")),
            "Act_CallThorn", [@"missions\mx01\used.thn"])));

        Assert.Equal([SpaceCutsceneChecks.NoViewRule], Rules(session.SpaceScriptProblems(@"DATA\MISSIONS\MX01\used.thn")));
        Assert.Equal(ThnScriptKind.Space, session.CutsceneScriptKind(@"DATA\MISSIONS\MX01\used.thn"));
    }

    /// <summary>
    /// The script checks have one source of texts. The problems of the facts of a script are the problems of the
    /// script, with the same rules, severities and texts. The mission checks give each rule with the same severity.
    /// </summary>
    [Fact]
    public void TheFactsOfAScriptGiveTheTextsAndTheSeveritiesOfTheScriptChecks()
    {
        var globals = Evaluate(Text(
            $"{Monitor},\n" + """{ entity_name = "Mon_2", type = MONITOR },""" + "\n" +
            """{ entity_name = "Boom", type = SOUND }""", ""));
        var script = ThnScriptModel.From(globals, ThnElementId.Counter());

        var problems = SpaceCutsceneChecks.Check(Script, script, Evaluator.Symbols, onlyInSpace: true);
        var fromFacts = SpaceCutsceneChecks.Problems("flyby",
            SpaceScriptFacts.Of(script, Evaluator.Symbols) with { OnlyInSpace = true });

        Assert.Equal([SpaceCutsceneChecks.NoViewRule, SpaceCutsceneChecks.MonitorsRule, SpaceCutsceneChecks.StandInsRule],
            Rules(problems));
        Assert.Equal(problems.Select(p => (p.Rule, p.Severity, p.Message)),
            fromFacts.Select(p => ((string?)p.Rule, p.Severity, p.Message)));
        Assert.All(fromFacts, p => Assert.Equal(p.Severity, MissionChecks.SeverityOf(p.Rule)));
        Assert.All(fromFacts, p => Assert.Contains(p.Rule, MissionChecks.Rules));
    }

    /// <summary>The facts of a script read its parts, and two facts compare by value. A change of one fact makes them
    /// differ.</summary>
    [Fact]
    public void TheFactsOfAScriptReadItsPartsAndCompareByValue()
    {
        const string marker = """{ entity_name = "Mk", type = MARKER, userprops = { main_object = "main_object" } }""";
        const string effect = """{ entity_name = "Fx", type = PSYS, template_name = "fx1" }""";
        var globals = Evaluate(Text($"{Monitor},\n{Camera},\n{marker},\n{effect}", Cut).Replace("duration = 10", "duration = 12"));
        var script = ThnScriptModel.From(globals, ThnElementId.Counter());

        var facts = SpaceScriptFacts.Of(script, Evaluator.Symbols);

        Assert.Equal((1, "Monitor", 1, true, true, 12f, true, false, false),
            (facts.Monitors, facts.LastMonitor, facts.Cameras, facts.StartCut, facts.MainObject, facts.Duration,
                facts.RoomTemplates, facts.OnlyInSpace, facts.OwnLayer));
        Assert.Equal(["PSYS"], facts.NotMadeInSpace);
        Assert.Equal(facts, SpaceScriptFacts.Of(script, Evaluator.Symbols));
        Assert.Equal(facts.GetHashCode(), SpaceScriptFacts.Of(script, Evaluator.Symbols).GetHashCode());
        Assert.NotEqual(facts, facts with { NotMadeInSpace = ["PSYS", "SOUND"] });
        Assert.NotEqual(facts, facts with { OwnLayer = true });
        Assert.False(SpaceScriptFacts.Of(ThnScriptModel.From(Evaluate(Text(Monitor, "")), ThnElementId.Counter()),
            Evaluator.Symbols).RoomTemplates);
    }

    /// <summary>
    /// The notes of the elements of a space script are info for the Inspector and get_item. A COMPOUND, a DEFORMABLE, a
    /// LIGHT, a PSYS and a SOUND get the stand-in note. A CAMERA and a START_CAMERA_PROP_ANIM event get the lens note,
    /// and their lens records go into the closed section "Advanced". Other elements get no note.
    /// </summary>
    [Fact]
    public void TheElementsOfASpaceScriptGetTheStandInAndLensNotes()
    {
        foreach (var type in new[] { "COMPOUND", "DEFORMABLE", "LIGHT", "PSYS", "SOUND" })
        {
            Assert.True(SpaceCutsceneChecks.IsStandIn(type));
            Assert.Equal([SpaceCutsceneChecks.StandInNote], SpaceCutsceneChecks.NotesOf(ThnElementKind.Entity, type));
        }

        foreach (var type in new[] { "MONITOR", "MARKER", "MOTION_PATH", "SCENE", null })
        {
            Assert.False(SpaceCutsceneChecks.IsStandIn(type));
            Assert.Empty(SpaceCutsceneChecks.NotesOf(ThnElementKind.Entity, type));
        }

        Assert.Equal([SpaceCutsceneChecks.LensNote], SpaceCutsceneChecks.NotesOf(ThnElementKind.Entity, "CAMERA"));
        Assert.Equal([SpaceCutsceneChecks.LensNote],
            SpaceCutsceneChecks.NotesOf(ThnElementKind.Event, "START_CAMERA_PROP_ANIM"));
        Assert.Empty(SpaceCutsceneChecks.NotesOf(ThnElementKind.Event, "SET_CAMERA"));
        Assert.Empty(SpaceCutsceneChecks.NotesOf(ThnElementKind.Event, "SOUND"));
        Assert.True(SpaceCutsceneChecks.IsLensRecord(ThnElementKind.Entity, "cameraprops"));
        Assert.True(SpaceCutsceneChecks.IsLensRecord(ThnElementKind.Event, "props.cameraprops"));
        Assert.False(SpaceCutsceneChecks.IsLensRecord(ThnElementKind.Entity, "spatialprops"));
        Assert.False(SpaceCutsceneChecks.IsLensRecord(ThnElementKind.Event, "cameraprops"));
        Assert.Empty(SteLint.Problems(SpaceCutsceneChecks.StandInNote));
        Assert.Empty(SteLint.Problems(SpaceCutsceneChecks.LensNote));
    }

    private static string Text(string entities, string events) =>
        $"duration = 10\nentities = {{\n{entities}\n}}\nevents = {{\n{events}\n}}\n";
}
