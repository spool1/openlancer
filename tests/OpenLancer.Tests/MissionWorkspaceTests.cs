using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Missions;
using OpenLancer.Editor.Play;
using OpenLancer.Runtime.Play;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The rules of the mission workspace that need no editor window (section 4 of the M6a design): the selection of a line
/// of a problem, the check of a kept selection of the Mission tab, and the script of the mission of the live view.
/// </summary>
public sealed class MissionWorkspaceTests
{
    private const string Script = @"DATA\MISSIONS\M01A\m01a.ini";

    [Fact]
    public void AProblemSelectsItsLineOrItsSection()
    {
        var trigger = new SectionRef(Script, new SectionIdentity("Trigger", "t1"));
        var ship = new SectionRef(Script, new SectionIdentity("MsnShip", "s1"));
        var other = new SectionRef(Script, new SectionIdentity("Constants", null));
        var mission = new SectionRef(Script, new SectionIdentity("Mission", null));

        Assert.Equal(new MissionRef(Script, MissionItemKind.Row, trigger, Row: 3), MissionRef.OfSection(trigger, 3));
        Assert.Equal(new MissionRef(Script, MissionItemKind.Trigger, trigger), MissionRef.OfSection(trigger, -1));
        // A line of another section selects the section.
        Assert.Equal(new MissionRef(Script, MissionItemKind.Ship, ship), MissionRef.OfSection(ship, 2));
        Assert.Equal(MissionItemKind.OtherSection, MissionRef.OfSection(other, -1).Kind);
        Assert.Equal(MissionRef.Of(Script), MissionRef.OfSection(mission, 0));
    }

    /// <summary>
    /// Follow mode shows the item of a reference of an agent edit in the Mission tab (section 8.5 of the MCP1 design): a
    /// trigger, a line or a section of the script. Before the mission run reads a script, only the reference of the
    /// script shows, as its root. A template of a prefab and a bad reference show nothing.
    /// </summary>
    [Fact]
    public void FollowModeFindsTheItemOfAReferenceInTheMissionTab()
    {
        using var m = MissionEdits.Create();
        var script = MissionEdits.Script;
        var analysis = m.Missions.Model(script).Analysis;
        var wave = new SectionRef(script, new SectionIdentity("Trigger", "ol_wave"));

        Assert.Equal(new MissionRef(script, MissionItemKind.Trigger, wave),
            MissionWorkspace.FollowItem(script, $"trg:{script}#ol_wave", analysis, null));
        Assert.Equal(new MissionRef(script, MissionItemKind.Row, wave, Row: 2),
            MissionWorkspace.FollowItem(script, $"line:{script}#Trigger/ol_wave/2", analysis, null));
        Assert.Equal(MissionItemKind.Ship, MissionWorkspace.FollowItem(script, $"sec:{script}#MsnShip/ol_ship_1", analysis, null)?.Kind);
        Assert.Equal(MissionRef.Of(script), MissionWorkspace.FollowItem(script, $"msn:{script}", null, null));
        Assert.Null(MissionWorkspace.FollowItem(script, $"trg:{script}#ol_wave", null, null));
        Assert.Null(MissionWorkspace.FollowItem("prefab:mod:ol_gate", "trg:prefab:mod:ol_gate#ol_open", analysis, null));
        Assert.Null(MissionWorkspace.FollowItem(script, "trg:", null, null));
    }

    [Fact]
    public void AKeptSelectionStaysWhileTheRunHasItsSection()
    {
        using var folder = new MissionFolder();
        folder.Write(Script, Story);
        var result = MissionRun.Execute(folder.Inputs());
        var start = result.Of(Script)!.Index.Trigger("t_start")!.Section.Ref;
        var kept = new MissionRef(Script, MissionItemKind.Trigger, start);
        var gone = new MissionRef(Script, MissionItemKind.Trigger, new SectionRef(Script, new SectionIdentity("Trigger", "t_gone")));

        Assert.Equal(kept, MissionWorkspace.Valid(result, kept));
        // A selection whose section is gone becomes its mission.
        Assert.Equal(MissionRef.Of(Script), MissionWorkspace.Valid(result, gone));
        // A selection of a script that the run does not have, and a selection of another kind, are not valid.
        Assert.Null(MissionWorkspace.Valid(result, MissionRef.Of(@"DATA\MISSIONS\M02\m02.ini")));
        Assert.Null(MissionWorkspace.Valid(result, new object()));
        // Before the first run, each mission selection stays.
        Assert.Equal(gone, MissionWorkspace.Valid(null, gone));
    }

    /// <summary>A run that ran while a script changed takes the newer model of the script. A new script needs a new
    /// run (section 6.11 of the M6b design).</summary>
    [Fact]
    public void ARunTakesTheNewerModelOfAScriptThatChangedWhileItRan()
    {
        using var m = MissionEdits.Create();
        var run = MissionRun.Execute(m.Missions.RunInputs());
        m.Apply(new SetTriggerStart(MissionEdits.T("ol_wave"), true));
        var scripts = m.Missions.ScriptPaths();

        var newer = MissionWorkspace.WithNewerModels(run, [MissionEdits.Script], scripts, p => m.Missions.Model(p).Analysis);
        var unchanged = MissionWorkspace.WithNewerModels(run, [], scripts, p => m.Missions.Model(p).Analysis);
        var added = MissionWorkspace.WithNewerModels(run, [@"DATA\MISSIONS\OL_NEW\ol_new.ini"],
            [.. scripts, @"DATA\MISSIONS\OL_NEW\ol_new.ini"], p => m.Missions.Model(p).Analysis);

        Assert.Same(m.Missions.Model(MissionEdits.Script).Analysis, newer!.Of(MissionEdits.Script));
        Assert.Same(run.Of(MissionEdits.Script), unchanged!.Of(MissionEdits.Script));
        Assert.Null(added);
    }

    /// <summary>
    /// The Mission link page follows a change of the link before the next run: the change of the page gives a new result,
    /// and the page of the new result shows the new value. The selection of the page stays after a run. The chip
    /// "Link: {state}" of the Mission tab shows the new value too.
    /// </summary>
    [Fact]
    public void TheMissionLinkPageShowsAChangeOfTheLinkBeforeTheNextRun()
    {
        using var ws = LinkCheckData.Workspace(LinkCheckData.GoodLink);
        var session = ws.Session("act");
        var changes = new List<MissionScriptsChange>();
        session.Missions.ScriptsChanged += changes.Add;
        var run = MissionRun.Execute(session.Missions.RunInputs());
        var item = MissionRef.LinkOf(LinkCheckData.Good);
        Assert.Equal(item, MissionWorkspace.Valid(run, item));

        var batch = Page(run).Set(MissionLinkFields.Keys.FirstWindow, v => v with { FirstWindow = "after_m05" })!;
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(batch).Status);
        var changed = MissionWorkspace.AfterChange(run, changes[^1], session.Missions)!;

        Assert.Equal(("After Mission 3", "After Mission 5"), (Page(run).FirstWindowText, Page(changed).FirstWindowText));
        Assert.Equal(item, MissionWorkspace.Valid(changed, item));
        // The chip of the Mission tab follows the change too, and still shows the page.
        Assert.Equal(("Link: After Mission 3 or later", "Link: After Mission 5 or later"),
            (MissionLinkWays.Chip(run, LinkCheckData.Good)!.Text, MissionLinkWays.Chip(changed, LinkCheckData.Good)!.Text));
        Assert.Equal(item, MissionLinkWays.Chip(changed, LinkCheckData.Good)!.Page);

        static MissionLinkPageModel Page(MissionRunResult result) =>
            MissionLinkPageModel.Of(LinkCheckData.Good, new LinkPageContext(result) { ActiveMod = "act" });
    }

    /// <summary>
    /// An edit of a mission list gives the result the link checks of the session now. A fix of the base of a link
    /// removes its error from the run, from the row and from the Mission page of its script. A remove of a link whose
    /// script does not exist changes no script, but the change still comes and removes its error.
    /// </summary>
    [Fact]
    public void AnEditOfAListGivesTheResultTheLinkChecksNow()
    {
        using var ws = LinkCheckData.Workspace(LinkCheckData.Link("base = li99_99_base") +
                                               LinkCheckData.Section("act_gone", @"missions\act\nothing.ini"));
        var session = ws.Session("act");
        var changes = new List<MissionScriptsChange>();
        session.Missions.ScriptsChanged += changes.Add;
        var run = MissionRun.Execute(session.Missions.RunInputs());
        Assert.Equal(["L01", "L02"], LinkRules(run));
        Assert.Equal(1, Row(run, LinkCheckData.Good).Errors);
        Assert.Contains(GoodPageProblems(run), f => f.Value.Contains("li99_99_base"));

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new SetMissionLink(new ScriptRef(LinkCheckData.Good))
        {
            FirstWindow = "after_m03", Start = "launch", Base = "li01_01_base",
        }).Status);
        var fixedBase = MissionWorkspace.AfterChange(run, changes[^1], session.Missions)!;

        Assert.Equal(LinkCheckData.Good, Assert.Single(changes[^1].Versions.Keys), VfsPath.Comparer);
        Assert.Equal(["L01"], LinkRules(fixedBase));
        Assert.Equal(0, Row(fixedBase, LinkCheckData.Good).Errors);
        Assert.DoesNotContain(GoodPageProblems(fixedBase), f => f.Value.Contains("li99_99_base"));

        var count = changes.Count;
        session.Execute(Raw(EditCommand.DeleteSection(new SectionRef(LinkCheckData.ActListPath,
            new SectionIdentity(MissionListSection.Type, "act_gone")))));

        Assert.Equal(count + 1, changes.Count);
        Assert.Empty(changes[^1].Versions);
        Assert.Empty(LinkRules(MissionWorkspace.AfterChange(fixedBase, changes[^1], session.Missions)!));

        static List<string> LinkRules(MissionRunResult result) =>
            result.Problems.Where(LinkCheckData.IsLinkProblem).Select(p => p.Rule!).Order().ToList();
        static MissionRow Row(MissionRunResult result, string script) =>
            MissionSummary.Rows(result, showBaseGame: false)
                .Single(r => VfsPath.Comparer.Equals(r.Script.Path, script));
        static IReadOnlyList<PageField> GoodPageProblems(MissionRunResult result) =>
            MissionPageModel.Mission(new PageContext(result, result.Of(LinkCheckData.Good)!, false, false))
                .Section("problems")!.Fields;
    }

    /// <summary>
    /// An edit of a cutscene gives its model again to each mission file whose <c>Act_CallThorn</c> line plays the
    /// cutscene, because the line has the checks of the script. An unsaved line counts at once. A fidget line of the
    /// script does not play it in space, and a script that no line names gives no file.
    /// </summary>
    [Fact]
    public void AnEditOfACutsceneGivesTheScriptsThatPlayItInSpace()
    {
        const string flyby = @"DATA\MISSIONS\MX01\flyby.thn";
        using var ws = SpaceScenesTests.Install("[Trigger]\nnickname = t1\nsystem = Zz02\nCnd_True = no_params\n");
        ws.WriteBase(@"DATA\SCRIPTS\GenericScripts.ini",
            "[GenericScripts]\nset_segment = fidget\nscript = missions\\mx01\\flyby.thn\n");
        var session = ws.Session("act");
        Assert.Empty(session.Missions.ScriptsThatPlay([flyby]));

        session.Execute(Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1")), "Act_CallThorn",
            [@"missions\mx01\flyby.thn"])));

        Assert.Equal([SpaceScenesTests.MissionPath], session.Missions.ScriptsThatPlay([flyby, flyby]));
        Assert.Empty(session.Missions.ScriptsThatPlay([@"DATA\MISSIONS\MX01\other.thn"]));
    }

    /// <summary>
    /// An edit of a cutscene gives the scripts that play it a newer analysis with the same raw text. The raw view then
    /// shows the marks of the newer analysis. So the error mark of a script without a view goes away when the script
    /// gets a MONITOR. The marks stay while the text, the analysis and the toggle stay the same.
    /// </summary>
    [Fact]
    public void TheRawMarksFollowTheNewerAnalysisAfterACutsceneEdit()
    {
        const string thn = @"DATA\MODS\act\CUTSCENES\ol_fly.thn";
        using var ws = SpaceScenesTests.Install("[Trigger]\nnickname = t1\nsystem = Zz02\nCnd_True = no_params\n");
        var session = ws.Session("act");
        session.Execute(ThnEdits.NewCutscene(thn,
            ThnScripts.Evaluate("duration = 10\nentities = {\n{ entity_name = \"Cam\", type = CAMERA }\n}\nevents = {}\n")));
        session.Execute(Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1")), "Act_CallThorn",
            [@"MODS\act\CUTSCENES\ol_fly.thn"])));
        var before = session.Missions.Model(SpaceScenesTests.MissionPath).Analysis;
        var raw = before.RawText();
        static bool NoView(RawMark m) => m.Severity == DiagnosticSeverity.Error && m.Message.Contains("no MONITOR");

        var marks = MissionWorkspace.ScriptMarks.Of(null, raw, before, true);
        Assert.Contains(marks.Marks, NoView);
        Assert.Same(marks, MissionWorkspace.ScriptMarks.Of(marks, raw, before, true));
        Assert.NotSame(marks, MissionWorkspace.ScriptMarks.Of(marks, raw, before, false));

        session.Execute(ThnEdits.AddEntity(thn, ThnTemplates.NewEntity("MONITOR", "Monitor", null, null, null)));
        var after = session.Missions.Model(SpaceScenesTests.MissionPath).Analysis;
        Assert.NotSame(before, after);

        var newer = MissionWorkspace.ScriptMarks.Of(marks, raw, after, true);
        Assert.DoesNotContain(newer.Marks, NoView);
    }

    /// <summary>The raw block of each file and the raw view of a script give one Console text for a refused edit, with
    /// the whole text of the user (decision D114).</summary>
    [Fact]
    public void ARefusedRawEditKeepsTheTextOfTheUser()
    {
        Assert.Equal("Line 2: The game reads no such key. The editor kept the lines before the edit. Your text:\n[Trigger]\nx",
            MissionWorkspace.RawRefusal(["Line 2: The game reads no such key."], "[Trigger]\nx"));
    }

    /// <summary>
    /// The live view maps the mission that the game names to a script (section 5.1 of the mission list design). A story
    /// mission maps by its story slot, and a new mission by its link. A new mission without a link maps to the script of
    /// the mission play that plays it, also when a link of another script has the same nickname. The game names a
    /// random mission of the job board by its type, which maps to no script.
    /// </summary>
    [Fact]
    public void TheMissionOfTheGameMapsToItsScript()
    {
        const string linked = @"DATA\MISSIONS\TEST\test.ini";
        const string loose = @"DATA\MISSIONS\LOOSE\rescue.ini";
        IReadOnlyList<MissionScriptInfo> scripts =
        [
            new(StartPlanTests.Slot.Path, StartPlanTests.Slot, MissionScriptState.Changed, "ol_mod", false),
            new(linked, null, MissionScriptState.Replaced, "ol_mod", false) { Link = StartPlanTests.Link },
            new(loose, null, MissionScriptState.Replaced, "ol", false),
        ];
        var play = new MissionWorkspace.LivePlay("ol_rescue", loose);

        Assert.Equal(StartPlanTests.Slot.Path, MissionWorkspace.LiveScriptOf("MISSION_99", scripts, null));
        Assert.Equal(linked, MissionWorkspace.LiveScriptOf("ol_rescue", scripts, null));
        Assert.Equal(loose, MissionWorkspace.LiveScriptOf("ol_rescue", scripts, play));
        Assert.Equal(loose, MissionWorkspace.LiveScriptOf("OL_RESCUE", [], play));
        Assert.Equal(linked, MissionWorkspace.LiveScriptOf("ol_rescue", scripts, play with { Nickname = "ol_other" }));
        Assert.Null(MissionWorkspace.LiveScriptOf("DestroyMission", scripts, play));
        Assert.Null(MissionWorkspace.LiveScriptOf(null, scripts, play));
        Assert.Null(MissionWorkspace.LiveScriptOf("ol_rescue", null, null));
    }

    /// <summary>The live view keeps the new mission of a mission play only. A story slot and a play without a plan give
    /// none, so the nickname of a link never maps to the script of a story slot.</summary>
    [Fact]
    public void OnlyThePlanOfANewMissionGivesTheLivePlay()
    {
        Assert.Equal(new MissionWorkspace.LivePlay("ol_rescue", "s.ini"),
            MissionWorkspace.LivePlay.Of(new Start("s.ini", StartHost.NewMission(StartPlanTests.Link))));
        Assert.Equal(new MissionWorkspace.LivePlay("ol_test", "s.ini"),
            MissionWorkspace.LivePlay.Of(new Start("s.ini", StartHost.NewMission("ol_test"))));
        Assert.Null(MissionWorkspace.LivePlay.Of(new Start("s.ini", StartPlanTests.Host)));
        Assert.Null(MissionWorkspace.LivePlay.Of(new Start("s.ini", null)));
        Assert.Null(MissionWorkspace.LivePlay.Of(null));
    }

    /// <summary>A mission start with the plan of a host, or without a plan.</summary>
    private sealed class Start(string script, StartHost? host) : IMissionStart
    {
        public string Script => script;

        public string HostName => host?.Name ?? script;

        public string StartName => "Mission start";

        public bool Approximate => false;

        public bool ReadsScene => false;

        public IReadOnlySet<string> SetupTriggers { get; } = new HashSet<string>();

        public StartPlan? Plan { get; } = host == null
            ? null
            : StartPlan.Make(MissionTestData.Index(StartPlanTests.Script), host, MissionStartPoint.MissionStart);

        public string? Refusal => null;

        public PlayStart.FromSave? Prepare() => null;
    }

    /// <summary>The note of the Mission tab while the session takes no edits (section 8.11 of the M6b design).</summary>
    [Fact]
    public void TheReadOnlyNoteGivesTheReason()
    {
        Assert.Equal("The editor cannot change missions now. There is no active mod. Select a mod to edit.",
            MissionErrors.NotEditableMessage("There is no active mod. Select a mod to edit."));
    }
}
