using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Editor;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Logs;
using OpenLancer.Editor.Missions;
using OpenLancer.Editor.Play;
using OpenLancer.Runtime.Play;
using Xunit;
using static OpenLancer.Tests.MissionEdits;

namespace OpenLancer.Tests;

/// <summary>
/// The mission play request (section 7.2 of the M6c design, build step 2.4): the play start of each script, the start
/// of a request, the agent play rule of the user decision of 2026-10-20, and the start that Play prepares after its save.
/// The editor is a fake, and the script is the synthetic script of the start plan tests.
/// </summary>
public sealed class MissionPlayTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly TestWorkspace ws = new();
    private readonly FakeEditor editor;
    private readonly MissionPlay plays;

    public MissionPlayTests()
    {
        editor = new FakeEditor(Path.Combine(ws.Root, "profiles", "p.json"));
        plays = new MissionPlay(editor);
    }

    private static string ScriptPath => MissionTestData.Path;

    public void Dispose() => ws.Dispose();

    private IReadOnlyList<string> Console => editor.Log.Entries.Select(e => e.Message).ToList();

    [Fact]
    public void AScriptPlaysFromTheMissionStartUntilAPlayStartIsSet()
    {
        Assert.Equal("Mission start", plays.StartNameOf(ScriptPath));

        plays.SetPlayStart(ScriptPath, plays.PlayStartOf(ScriptPath) with { Trigger = "t_kill" });

        Assert.Equal("t_kill (approximate)", plays.StartNameOf(ScriptPath));
        plays.SetPlayStart(ScriptPath, plays.PlayStartOf(ScriptPath) with { Trigger = "t_restore" });
        Assert.Equal("Checkpoint t_restore", plays.StartNameOf(ScriptPath));
    }

    /// <summary>F5 plays the play start. A request of the user does what F5 does: no question, and the play start does
    /// not change.</summary>
    [Fact]
    public async Task F5RequestsAPlayOfThePlayStart()
    {
        editor.UnsavedMod = "act";
        plays.SetPlayStart(ScriptPath, new PlayStartSetting("t_kill", "base:ol_base_a"));

        var result = plays.PlayFromPlayStart(ScriptPath);

        Assert.Null(editor.Asked);
        var start = Assert.IsType<MissionPlayStart>(Assert.Single(editor.Requests));
        Assert.Equal(MissionStartPoint.At("t_kill"), start.Request.Start);
        Assert.Equal((StartPlaceChoice.Base, "ol_base_a"), (start.Request.Place, start.Request.PlaceBase));
        Assert.Equal(EditOrigin.User, start.Request.Origin);
        Assert.True(start.Request.FromPlayStart);
        Assert.Equal([PlaySaveRule.Save], editor.Saves);
        await result.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.True((await result).Started);
    }

    /// <summary>"Play from here" sets the play start and plays. The place choice of the play start stays.</summary>
    [Fact]
    public void PlayFromHereSetsThePlayStartAndPlays()
    {
        plays.SetPlayStart(ScriptPath, new PlayStartSetting("", "camera"));

        plays.PlayFromHere(ScriptPath, "t_kill");

        Assert.Equal(new PlayStartSetting("t_kill", "camera"), plays.PlayStartOf(ScriptPath));
        var start = Assert.IsType<MissionPlayStart>(Assert.Single(editor.Requests));
        Assert.Equal((MissionStartPoint.At("t_kill"), StartPlaceChoice.Camera), (start.Request.Start, start.Request.Place));
    }

    /// <summary>The Play buttons of the nodes of the tests, with passes that run at once.</summary>
    private static PlayFromHereStates Buttons() => new(_ => null, _ => { }, (pass, _) => Task.FromResult(pass()));

    /// <summary>A click on the Play button of a node (note of 2026-10-27 in section 8.1 of the M6c design) plays after the
    /// canvas, as "Play from here" does: it sets the play start and plays the start that the state of the button shows,
    /// the trigger at the place of the state. The click plays once.</summary>
    [Fact]
    public void AClickOnAPlayButtonPlaysTheStartOfItsState()
    {
        plays.SetPlayStart(ScriptPath, new PlayStartSetting("t_restore", "base:ol_base_a"));
        var states = PlayFromHereStates.Make(editor.Index, editor.Host, plays.PlayStartOf(ScriptPath),
            System.Threading.CancellationToken.None);
        var state = states["t_kill"];
        var buttons = Buttons();
        Assert.Null(buttons.PlayClick(plays, ScriptPath));

        buttons.Click(editor.Index.Trigger("t_kill")!, 1);
        var result = buttons.PlayClick(plays, ScriptPath);

        Assert.NotNull(result);
        Assert.Null(buttons.PlayClick(plays, ScriptPath));
        Assert.Equal(new PlayStartSetting("t_kill", "base:ol_base_a"), plays.PlayStartOf(ScriptPath));
        var start = Assert.IsType<MissionPlayStart>(Assert.Single(editor.Requests));
        var plan = StartPlan.Make(editor.Index, editor.Host, start.Request.Start, start.Request.Place, start.Request.PlaceBase);
        Assert.Equal(MissionStartPoint.At("t_kill"), start.Request.Start);
        Assert.True(start.Request.FromPlayStart);
        Assert.Equal((state.CanStart, state.Place), (plan.CanStart, plan.Place));
        Assert.Equal(StartPlaceKind.Base, state.Place.Kind);
    }

    /// <summary>A double-click on a Play button plays once. The release that ends the double-click, and each later click
    /// in the row, does not start the game again. A click that the frame does not play is gone in the next
    /// frame.</summary>
    [Fact]
    public void ADoubleClickOnAPlayButtonPlaysOnce()
    {
        var buttons = Buttons();
        var trigger = editor.Index.Trigger("t_kill")!;

        buttons.Click(trigger, 1);
        buttons.PlayClick(plays, ScriptPath);
        buttons.Click(trigger, 2);
        Assert.Null(buttons.PlayClick(plays, ScriptPath));
        buttons.Click(trigger, 3);
        Assert.Null(buttons.PlayClick(plays, ScriptPath));

        Assert.Single(editor.Requests);
        buttons.Click(trigger, 1);
        buttons.Sync(null, PlayStartSetting.Default, false);
        Assert.Null(buttons.PlayClick(plays, ScriptPath));
        Assert.Single(editor.Requests);
    }

    /// <summary>The agent play rule: with unsaved edits, the editor asks. Cancel gives refused with the reason, and no
    /// play starts. "Save and continue" asks Play for the play, and Play saves first.</summary>
    [Fact]
    public async Task AnAgentRequestWithUnsavedEditsAsksTheUserFirst()
    {
        editor.UnsavedMod = "act";

        var cancelled = Request(AgentRequest("t_kill"));
        editor.Asked!.Value.Choices.Single(c => c.Label == "Cancel").Action();

        await cancelled.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal("The user did not save. Play did not start.", (await cancelled).Error!.Message);
        Assert.Empty(editor.Requests);

        var saved = Request(AgentRequest("t_kill"));
        editor.Asked!.Value.Choices.Single(c => c.Label == "Save and continue").Action();

        await saved.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.True((await saved).Started);
        Assert.Single(editor.Requests);
        Assert.Equal([PlaySaveRule.Save], editor.Saves);
    }

    /// <summary>The cancel of an agent request, for example at the end of the call of the agent, closes its question as
    /// Cancel does. "Save and continue" after the cancel does not start the play.</summary>
    [Fact]
    public async Task TheCancelOfAnAgentRequestClosesItsQuestion()
    {
        editor.UnsavedMod = "act";
        using var cancel = new CancellationTokenSource();
        var result = plays.Request(AgentRequest("t_kill"), cancel.Token);
        var question = editor.Asked!.Value;

        cancel.Cancel();
        question.Choices.Single(c => c.Label == "Save and continue").Action();

        Assert.Same(question.Choices, Assert.Single(editor.Withdrawn));
        var done = await result.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(PlayRequests.NotSavedDetail, done.Error!.Detail);
        Assert.Empty(editor.Requests);
    }

    /// <summary>A second agent request while the question of the first is open gives busy, so the first question stays
    /// and its agent gets its answer. After the answer, a new request asks again.</summary>
    [Fact]
    public async Task ASecondAgentRequestWhileTheQuestionIsOpenGivesBusy()
    {
        editor.UnsavedMod = "act";
        var first = Request(AgentRequest("t_kill"));
        var question = editor.Asked!.Value;

        var second = Request(AgentRequest(null));

        var error = (await second.WaitAsync(Wait, TestContext.Current.CancellationToken)).Error!;
        Assert.Equal(EditErrorKind.Busy, error.Kind);
        Assert.Equal(PlayRequests.AgentWaitsReason, error.Message);
        Assert.False(first.IsCompleted);
        question.Cancel();
        await first.WaitAsync(Wait, TestContext.Current.CancellationToken);

        _ = Request(AgentRequest(null));
        Assert.NotSame(question.Choices, editor.Asked!.Value.Choices);
    }

    /// <summary>After "Save and continue", the earlier agent request runs until Play gives its result, for example until
    /// the game answers a restart. A second agent request then gets busy, and the reason does not say that the user did
    /// not answer. After the result, a new request starts.</summary>
    [Fact]
    public async Task ASecondAgentRequestAfterTheAnswerGivesBusyUntilTheFirstEnds()
    {
        var cancel = TestContext.Current.CancellationToken;
        editor.UnsavedMod = "act";
        var running = new TaskCompletionSource<PlayRequestResult>();
        editor.Result = running;
        var first = Request(AgentRequest("t_kill"));
        editor.Asked!.Value.Choices.Single(c => c.Label == "Save and continue").Action();

        var second = await Request(AgentRequest(null)).WaitAsync(Wait, cancel);

        Assert.Equal(EditErrorKind.Busy, second.Error!.Kind);
        Assert.Equal(PlayRequests.AgentWaitsDetail, second.Error.Detail);
        Assert.Equal(PlayRequests.AgentRunsReason, second.Error.Message);
        Assert.False(first.IsCompleted);

        running.SetResult(new PlayRequestResult(PlayStatus.Running));
        Assert.True((await first.WaitAsync(Wait, cancel)).Started);
        editor.Result = null;
        editor.UnsavedMod = null;
        var third = await Request(AgentRequest(null)).WaitAsync(Wait, cancel);

        Assert.True(third.Started);
        Assert.Equal(2, editor.Requests.Count);
    }

    /// <summary>Only a base that the user picked keeps the start check of a mission play away from the Scene, so Play
    /// waits for the Scene in the other cases. A base choice without a base uses the suggested place.</summary>
    [Theory]
    [InlineData(StartPlaceChoice.Suggested, null, true)]
    [InlineData(StartPlaceChoice.Camera, null, true)]
    [InlineData(StartPlaceChoice.Base, null, true)]
    [InlineData(StartPlaceChoice.Base, "ol_base_a", false)]
    public void AStartReadsTheSceneUnlessItsPlaceIsAPickedBase(StartPlaceChoice place, string? dock, bool reads)
    {
        var request = new MissionPlayRequest(ScriptPath, MissionStartPoint.MissionStart) { Place = place, PlaceBase = dock };

        Assert.Equal(reads, new MissionPlayStart(plays, request).ReadsScene);
    }

    /// <summary>The user can start another play while the question is open. "Save and continue" then checks the rule
    /// again, and the agent gets refused, so the request does not close the play of the user.</summary>
    [Fact]
    public async Task SaveAndContinueChecksTheRuleOfAnotherPlayAgain()
    {
        editor.UnsavedMod = "act";
        var result = Request(AgentRequest("t_kill"));
        editor.PlayStatus = PlayStatus.Running;

        editor.Asked!.Value.Choices.Single(c => c.Label == "Save and continue").Action();

        await result.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(MissionPlay.OtherPlayDetail, (await result).Error!.Detail);
        Assert.Empty(editor.Requests);
    }

    /// <summary>The setting skips the question, and a request without unsaved edits starts at once.</summary>
    [Theory]
    [InlineData("act", true)]
    [InlineData(null, false)]
    public async Task AnAgentRequestStartsAtOnceWithTheSettingOrWithoutUnsavedEdits(string? unsaved, bool autoSave)
    {
        editor.UnsavedMod = unsaved;
        editor.AutoSaveAgentPlay = autoSave;

        var result = Request(AgentRequest("t_kill"));

        Assert.Null(editor.Asked);
        Assert.Single(editor.Requests);
        // Without the setting, nobody allowed a save, so Play refuses edits that come before its save.
        Assert.Equal([autoSave ? PlaySaveRule.Save : PlaySaveRule.NoEdits], editor.Saves);
        await result.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.True((await result).Started);
    }

    /// <summary>A request of an agent gives refused while another play runs: a play from the camera, or the game of a
    /// play copy. While a mission play runs, the game starts again at the new start, so the request goes on.</summary>
    [Fact]
    public async Task AnAgentRequestWhileAnotherPlayRunsIsRefused()
    {
        editor.GameRuns = true;
        Assert.Equal(MissionPlay.OtherPlayDetail, (await Request(AgentRequest(null))).Error!.Detail);

        editor.GameRuns = false;
        editor.PlayStatus = PlayStatus.Running;
        Assert.Equal(MissionPlay.OtherPlayDetail, (await Request(AgentRequest(null))).Error!.Detail);

        editor.RunningMission = new MissionPlayStart(plays, new MissionPlayRequest(ScriptPath, MissionStartPoint.MissionStart));
        Assert.Null((await Request(AgentRequest(null))).Error);
        Assert.Single(editor.Requests);
    }

    /// <summary>A plan that cannot start refuses the request of an agent with the reason of the plan, before the
    /// question. A trigger that the script does not have gives not_found.</summary>
    [Fact]
    public async Task AnAgentRequestWithAPlanThatCannotStartIsRefusedBeforeTheQuestion()
    {
        editor.UnsavedMod = "act";
        editor.Index = MissionTestData.Index(StartPlanTests.NoConditionPath);

        var noCondition = await Request(AgentRequest("s_chosen"));

        Assert.Equal(EditErrorKind.Refused, noCondition.Error!.Kind);
        Assert.Equal(StartPlanTests.NoConditionReason, noCondition.Error.Message);
        Assert.Equal(StartRefusal.NoCondition, noCondition.Plan!.Refusal);
        editor.Index = MissionTestData.Index(StartPlanTests.Script);
        Assert.Equal(EditErrorKind.NotFound, (await Request(AgentRequest("t_gone"))).Error!.Kind);
        Assert.Equal(StartPlan.NoTriggerReason("t_gone"), (await Request(AgentRequest("t_gone"))).Error!.Message);
        editor.Missing = "The session has no such mission script.";
        var noScript = (await Request(AgentRequest(null))).Error!;
        Assert.Equal((EditErrorKind.NotFound, MissionErrors.ScriptNotFound), (noScript.Kind, noScript.Detail));
        Assert.Null(editor.Asked);
        Assert.Empty(editor.Requests);
    }

    /// <summary>The start makes its plan from the model when Play prepares it, after the save. So the plan reads the
    /// script that the game reads, not the model of the request.</summary>
    [Fact]
    public void ThePlanUsesTheModelOfTheSavedScript()
    {
        plays.PlayFromHere(ScriptPath, "t_kill");
        var start = (MissionPlayStart)editor.Requests[0];
        // The save writes an edit after the request: t_launch also starts a timer beside t_kill.
        editor.Index = MissionTestData.Index(StartPlanTests.Script.Replace("Act_ActTrig = t_fail",
            "Act_ActTrig = t_fail\nAct_ActTrig = t_extra") + "\n[Trigger]\nnickname = t_extra\nCnd_Timer = 30\n");

        var fromSave = start.Prepare();

        Assert.NotNull(fromSave);
        Assert.Contains("t_extra", start.Plan!.ActiveSet);
        Assert.Equal(PlayFolder.StartSavePath(editor.ProfilePath!), fromSave.Save);
        Assert.Equal(PlayFolder.TestLayerPath(editor.ProfilePath!), fromSave.TestLayer);
        Assert.True(File.Exists(fromSave.Save));
        Assert.True(Directory.Exists(fromSave.TestLayer));
        Assert.Equal("t_kill (approximate)", start.StartName);
        Assert.Equal("M99", start.HostName);
        Assert.True(start.Approximate);
        Assert.Equal(start.Plan.Setup.Select(t => t.Nickname), start.SetupTriggers);
    }

    /// <summary>Play makes the plan again with the place of the play after the start check (the note of 2026-10-28 in
    /// section 5.3 of the M6c design). A start at the Scene camera then makes only the world of the camera system, and
    /// the companions start next to the camera.</summary>
    [Fact]
    public void ThePlanOfThePlayUsesThePlaceOfThePlay()
    {
        editor.Index = MissionTestData.Index(StartWorldTests.Script(), StartWorldTests.World());
        editor.Camera = new StartSavePlace("ol_sys_b", null, new Vector3(-5000, 0, 0), Quaternion.Identity);
        Request(new MissionPlayRequest(ScriptPath, MissionStartPoint.At("t_chosen")) { Place = StartPlaceChoice.Camera });
        var start = (MissionPlayStart)editor.Requests[0];

        var fromSave = start.Prepare();

        Assert.NotNull(fromSave);
        Assert.Contains(start.Plan!.LeftOut, l => l.Object == "ol_guard");
        Assert.DoesNotContain(StartWorld.CameraWarning, start.Plan.Warnings);
        var patch = Directory.GetFiles(fromSave.TestLayer!, "*.ini", SearchOption.AllDirectories).Single();
        var text = File.ReadAllText(patch);
        Assert.Contains("Act_RelocateShip = ol_wing, -5300, 0, 0, 1, 0, 0, 0", text);
        Assert.DoesNotContain("ol_guard", text);
    }

    /// <summary>The ship part of the package of the field "Ship" in the tests.</summary>
    private static readonly StartSaveShip FieldShip = new("ol_field_ship", [("ol_gun", "HpWeapon01")], [("ol_ammo", 20)]);

    /// <summary>The ship part of the package of the Play menu in the tests.</summary>
    private static readonly StartSaveShip ProfileShip = new("ol_profile_ship", [("ol_engine", "internal")], []);

    /// <summary>
    /// The start save holds the ship and the loadout of the field "Ship" of the play start (issue #48). Without a ship in
    /// the field, it holds the ship of the profile. Without both, it has no ship lines, so the game gives the ship of a
    /// new character. Play prepares the start again for each restart, so a restart reads a changed field.
    /// </summary>
    [Fact]
    public void TheStartSaveHoldsTheShipOfTheFieldElseTheShipOfTheProfile()
    {
        editor.Packages["ol_field_package"] = FieldShip;
        editor.Packages["ol_profile_package"] = ProfileShip;
        var start = new MissionPlayStart(plays, new MissionPlayRequest(ScriptPath, MissionStartPoint.At("t_restore")));
        string StartSave() => File.ReadAllText(start.Prepare()!.Save);

        Assert.DoesNotContain("ship_archetype", StartSave());
        Assert.Empty(editor.ShipCalls);

        editor.PlayPackage = "ol_profile_package";
        var profile = StartSave();
        plays.SetPlayStart(ScriptPath, plays.PlayStartOf(ScriptPath) with { Ship = "ol_field_package" });
        var field = StartSave();

        Assert.Contains("ship_archetype = ol_profile_ship", profile);
        Assert.Contains("equip = ol_engine, internal", profile);
        Assert.Contains("ship_archetype = ol_field_ship", field);
        Assert.Contains("equip = ol_gun, HpWeapon01", field);
        Assert.Contains("cargo = ol_ammo, 20", field);
        Assert.DoesNotContain("ol_profile_ship", field);
        Assert.Equal(["ol_profile_package", "ol_field_package"], editor.ShipCalls);
        Assert.Empty(Console);
    }

    /// <summary>A ship package that the edit view cannot resolve stops the start with the reason of the builder. Play
    /// gives the reason to the Console and to the result of F5, of a Play button and of the agent tool. The start writes
    /// no start save.</summary>
    [Fact]
    public void AShipThatTheEditViewCannotResolveStopsTheStart()
    {
        plays.SetPlayStart(ScriptPath, new PlayStartSetting("t_restore", "suggested", "ol_lost_package"));
        var start = new MissionPlayStart(plays, new MissionPlayRequest(ScriptPath, MissionStartPoint.At("t_restore")));

        Assert.Null(start.Prepare());

        Assert.Equal("The edit view has no ship package 'ol_lost_package'. Play cannot give the player this ship.",
            start.Refusal);
        Assert.Null(start.Plan);
        Assert.False(File.Exists(PlayFolder.StartSavePath(editor.ProfilePath!)));
    }

    private const string PlayStartNote = "The play start of M99 named trigger 't_gone'. The script does not have this " +
                                         "trigger now. The play start is the mission start again.";

    private const string OtherStartNote = "This play of M99 started at trigger 't_gone'. The script does not have this " +
                                          "trigger now, so the game plays the mission start.";

    /// <summary>A start whose trigger is gone becomes the mission start, and the Console tells it (decision D762). Only a
    /// request of the user from the play start also makes the play start the mission start. A Play menu item, a request
    /// of an agent and a play start that the user changed during the play keep the play start of the user.</summary>
    [Theory]
    [InlineData(EditOrigin.User, true, "t_gone", "", PlayStartNote)]
    [InlineData(EditOrigin.User, false, "t_gone", "t_gone", OtherStartNote)]
    [InlineData(EditOrigin.Agent, true, "t_gone", "t_gone", OtherStartNote)]
    [InlineData(EditOrigin.User, true, "t_kill", "t_kill", OtherStartNote)]
    public void AMissingStartFallsBackToTheMissionStart(EditOrigin origin, bool fromPlayStart, string playStart,
        string playStartAfter, string note)
    {
        plays.SetPlayStart(ScriptPath, new PlayStartSetting(playStart, "suggested"));
        var start = new MissionPlayStart(plays, new MissionPlayRequest(ScriptPath, MissionStartPoint.At("t_gone"))
        {
            Origin = origin,
            FromPlayStart = fromPlayStart,
        });

        Assert.NotNull(start.Prepare());

        Assert.Equal(StartKind.MissionStart, start.Plan!.Kind);
        Assert.Equal([note], Console);
        Assert.Equal(playStartAfter, plays.PlayStartOf(ScriptPath).Trigger);
    }

    /// <summary>A start that cannot start keeps its reason for the result of the request. Play gives it to the Console
    /// with the text of a start or of a restart (see <c>PlayControllerTests</c>).</summary>
    [Fact]
    public void AStartThatCannotStartTellsWhy()
    {
        editor.Index = MissionTestData.Index(StartPlanTests.NoConditionPath);
        var start = new MissionPlayStart(plays, new MissionPlayRequest(ScriptPath, MissionStartPoint.At("s_chosen")));

        Assert.Null(start.Prepare());

        Assert.Equal(StartPlanTests.NoConditionReason, start.Refusal);
        Assert.Empty(Console);
        Assert.Null(start.Plan);
    }

    /// <summary>
    /// A rename of the trigger of the start during a mission play moves the start of the running play, of its restart and
    /// of a request that waits (section 5.2 of the M6c design, review fix). So the restart after the save of the rename
    /// starts at the renamed trigger, and the play start of the user follows the rename. An Undo moves it back.
    /// </summary>
    [Fact]
    public void ARestartUsesTheStartOfTheRunningPlayAfterARenameAndItsUndo()
    {
        plays.SetPlayStart(ScriptPath, new PlayStartSetting("t_kill", "suggested"));
        plays.PlayFromPlayStart(ScriptPath);
        var running = (MissionPlayStart)editor.Requests.Single();
        editor.Kept.Add(running);
        Assert.NotNull(running.Prepare());

        plays.Renamed(Renames(("t_kill", "t_kill_two")));
        // The save writes the rename, so the model of the saved script has the new name.
        editor.Index = MissionTestData.Index(StartPlanTests.Script.Replace("t_kill", "t_kill_two"));

        Assert.NotNull(running.Prepare());
        Assert.Equal(MissionStartPoint.At("t_kill_two"), running.Plan!.Start);
        Assert.Equal(StartKind.Approximate, running.Plan.Kind);
        Assert.Equal("t_kill_two", plays.PlayStartOf(ScriptPath).Trigger);
        Assert.Empty(Console);

        plays.Renamed(Renames(("t_kill_two", "t_kill")));
        editor.Index = MissionTestData.Index(StartPlanTests.Script);
        Assert.NotNull(running.Prepare());
        Assert.Equal(MissionStartPoint.At("t_kill"), running.Plan!.Start);
        Assert.Equal("t_kill", plays.PlayStartOf(ScriptPath).Trigger);
    }

    /// <summary>The name of a start comes from the kind of the plan, on the toolbar chip as on the Play start page. The
    /// kind does not depend on the host, so a new mission gives the same name as a slot.</summary>
    [Fact]
    public void TheNameOfTheStartIsTheNameOfThePlan()
    {
        plays.SetPlayStart(ScriptPath, new PlayStartSetting("t_restore", "suggested"));
        Assert.Equal("Checkpoint t_restore", plays.StartNameOf(ScriptPath));

        editor.Host = StartHost.NewMission("ol_test");

        Assert.Equal("Checkpoint t_restore", plays.StartNameOf(ScriptPath));
        Assert.Equal(StartPlan.Make(editor.Index, editor.Host, MissionStartPoint.At("t_restore")).StartName,
            plays.StartNameOf(ScriptPath));
    }

    /// <summary>F5 of a script without a story slot plays it as a new mission. The start save has no story mission, and
    /// the save section of the new missions names the mission and its script.</summary>
    [Fact]
    public void AStartOfANewMissionWritesTheSaveSectionOfTheNewMissions()
    {
        editor.Host = StartHost.NewMission("ol_test");
        var start = new MissionPlayStart(plays, new MissionPlayRequest(ScriptPath, MissionStartPoint.MissionStart));

        var text = File.ReadAllText(start.Prepare()!.Save);

        Assert.Equal(StartKind.MissionStart, start.Plan!.Kind);
        Assert.Contains("Mission = No_Mission\r\nMissionNum = 42\r\n", text);
        Assert.Contains("[OLMissions]\r\nversion = 2\r\nrunning = ol_test\r\nscript = MISSIONS\\TEST\\test.ini\r\n", text);
        Assert.Null(start.Refusal);
        Assert.Equal("ol_test", start.HostName);
        Assert.Equal($"OpenLancer plays ol_test from {start.StartName}.", MissionPlayTexts.Start(start));
    }

    /// <summary>
    /// "From the link" in the Play menu plays a script as the start rule of its link starts it (section 5.2 of the mission
    /// list design). The request saves as F5 does. The start save names no running mission, and the play starts docked
    /// at the base of the link without a read of the Scene. The test layer gives the link the test key in the mission list
    /// of its mod. The play start of the user does not change.
    /// </summary>
    [Fact]
    public async Task AStartFromTheLinkWritesTheSaveAndTheLayerOfTheLinkAndKeepsThePlayStart()
    {
        editor.Host = StartHost.NewMission(StartPlanTests.Link);
        var playStart = new PlayStartSetting("t_restore", "camera");
        plays.SetPlayStart(ScriptPath, playStart);

        var result = plays.PlayFromLink(ScriptPath);

        var start = Assert.IsType<MissionPlayStart>(Assert.Single(editor.Requests));
        Assert.Equal((true, MissionStartPoint.MissionStart, EditOrigin.User, false),
            (start.Request.FromLink, start.Request.Start, start.Request.Origin, start.Request.FromPlayStart));
        Assert.Equal([PlaySaveRule.Save], editor.Saves);
        Assert.Null(editor.Asked);
        Assert.True((await result.WaitAsync(Wait, TestContext.Current.CancellationToken)).Started);
        Assert.Equal((false, StartPlan.LinkStartName), (start.ReadsScene, start.StartName));

        var files = start.Prepare()!;

        Assert.Null(start.Refusal);
        Assert.Equal((true, StartPlaceKind.Base, "ol_base_b"), (start.Plan!.FromLink, start.Plan.Place.Kind,
            start.Plan.Place.Base));
        var save = File.ReadAllText(files.Save);
        Assert.Contains("system = ol_sys_a\r\nbase = ol_base_b\r\n", save);
        Assert.Contains("Mission = No_Mission\r\nMissionNum = 12\r\n", save);
        Assert.Contains("[OLMissions]\r\nversion = 2\r\n\r\n", save);
        Assert.DoesNotContain("running", save);
        var list = Path.Combine(files.TestLayer!, "patches", "DATA", "MODS", "ol_mod", "ol_missions.ini");
        Assert.Equal("[OLMission]\r\nnickname = ol_rescue\r\ntest = true\r\n", File.ReadAllText(list));
        Assert.Equal([list], Directory.GetFiles(Path.Combine(files.TestLayer!, "patches"), "*", SearchOption.AllDirectories));
        Assert.Equal("OpenLancer plays ol_rescue from Link start.", MissionPlayTexts.Start(start));
        Assert.Empty(Console);
        Assert.Equal(playStart, plays.PlayStartOf(ScriptPath));
    }

    /// <summary>A start from the link of the script of a story slot or of a script without a link does not start. The
    /// start keeps the reason of the plan, and it writes no start save.</summary>
    [Fact]
    public void AStartFromTheLinkOfAScriptWithoutALinkTellsWhy()
    {
        var request = new MissionPlayRequest(ScriptPath, MissionStartPoint.MissionStart) { FromLink = true };
        var slot = new MissionPlayStart(plays, request);

        Assert.Null(slot.Prepare());

        Assert.Equal(StartPlan.SlotLinkReason("M99"), slot.Refusal);
        editor.Host = StartHost.NewMission("ol_test");
        var none = new MissionPlayStart(plays, request);
        Assert.Null(none.Prepare());
        Assert.Equal(StartPlan.NoLinkReason, none.Refusal);
        Assert.All([slot, none], s => Assert.Null(s.Plan));
        Assert.False(File.Exists(PlayFolder.StartSavePath(editor.ProfilePath!)));
        Assert.Empty(Console);
    }

    /// <summary>The Console note of a start whose trigger is gone names the nickname of a new mission, as the banner of
    /// the play does.</summary>
    [Fact]
    public void TheNoteOfAMissingStartNamesTheNewMission()
    {
        editor.Host = StartHost.NewMission("ol_test");
        var start = new MissionPlayStart(plays, new MissionPlayRequest(ScriptPath, MissionStartPoint.At("t_gone")));

        Assert.NotNull(start.Prepare());

        Assert.Equal([OtherStartNote.Replace("M99", "ol_test")], Console);
    }

    private static MissionScriptsChange Renames(params (string From, string To)[] pairs) =>
        new(new Dictionary<string, long>(),
            pairs.Select(p => (new TriggerRef(ScriptPath, p.From), new TriggerRef(ScriptPath, p.To))).ToList());

    /// <summary>The play start follows a rename of its trigger, also the Undo and the Redo of the rename (section 5.2 of
    /// the M6c design). The renames come from the event of each change of the history.</summary>
    [Fact]
    public void ThePlayStartFollowsARenameItsUndoAndItsRedo()
    {
        using var m = Create();
        var settings = EditorSettings.Transient();
        var profile = m.Session.Profile.FilePath;
        settings.SetPlayStart(profile, Script, new PlayStartSetting("ol_end", "suggested"));
        m.Missions.ScriptsChanged += change => MissionPlay.Rename(settings, profile, change);

        m.Apply(new RenameTrigger(T("ol_end"), "ol_finish"));
        Assert.Equal("ol_finish", settings.PlayStartOf(profile, Script).Trigger);

        m.Session.Undo();
        Assert.Equal("ol_end", settings.PlayStartOf(profile, Script).Trigger);

        m.Session.Redo();
        Assert.Equal("ol_finish", settings.PlayStartOf(profile, Script).Trigger);

        // A rename of another trigger does not move the play start.
        m.Apply(new RenameTrigger(T("ol_wave"), "ol_wave_2"));
        Assert.Equal("ol_finish", settings.PlayStartOf(profile, Script).Trigger);
    }

    /// <summary>The settings keep the play start of each profile and script. The mission start with the suggested place
    /// keeps no entry, and a read of the settings file gives the same play starts.</summary>
    [Fact]
    public void TheSettingsKeepThePlayStarts()
    {
        var settings = EditorSettings.Transient();
        const string profile = @"C:\p\sample.json";
        settings.SetPlayStart(profile, ScriptPath, new PlayStartSetting("t_kill", "base:ol_base_a"));

        var read = EditorSettings.Parse(settings.ToJson(), DateTime.UtcNow);

        var start = read.PlayStartOf(profile, ScriptPath.ToLowerInvariant());
        Assert.Equal(MissionStartPoint.At("t_kill"), start.Start);
        Assert.Equal((StartPlaceChoice.Base, "ol_base_a"), start.PlaceChoice);
        read.SetPlayStart(profile, ScriptPath, new PlayStartSetting("", "suggested"));
        Assert.Empty(read.PlayStarts[profile]);
        Assert.Equal((StartPlaceChoice.Suggested, (string?)null), new PlayStartSetting("", "unknown").PlaceChoice);
        Assert.Equal(new PlayStartSetting("", "camera"),
            PlayStartSetting.Default.WithPlace(StartPlaceChoice.Camera, null));
    }

    /// <summary>The play start of a mission is an item of the Mission tab: the toolbar chip selects it, and the
    /// Inspector shows the Play start page. A run of the checks keeps the selection while the run has the
    /// script.</summary>
    [Fact]
    public void ThePlayStartIsAnItemThatARunKeeps()
    {
        var item = MissionRef.PlayStartOf("DATA/MISSIONS/TEST/test.ini");
        using var folder = new MissionFolder();
        folder.Write(MissionTestData.Path, StartPlanTests.Script);
        var result = MissionRun.Execute(folder.Inputs());

        Assert.Equal((MissionTestData.Path, MissionItemKind.PlayStart), (item.Script, item.Kind));
        Assert.Null(item.Section);
        Assert.Equal(item, MissionWorkspace.Valid(result, item));
        Assert.NotEqual(MissionRef.Of(MissionTestData.Path), item);
    }

    /// <summary>A mission play request. The cancel of the test closes the question of an agent request.</summary>
    private Task<PlayRequestResult> Request(MissionPlayRequest request) =>
        plays.Request(request, TestContext.Current.CancellationToken);

    private static MissionPlayRequest AgentRequest(string? trigger) =>
        new(ScriptPath, trigger == null ? MissionStartPoint.MissionStart : MissionStartPoint.At(trigger))
        {
            Origin = EditOrigin.Agent,
        };

    /// <summary>The editor side of the mission play. It gives the synthetic script of the start plan tests and keeps
    /// each request and the last question.</summary>
    private sealed class FakeEditor(string profile) : IMissionPlayEditor
    {
        public string? ProfilePath { get; } = profile;

        public EditorSettings Settings { get; } = EditorSettings.Transient();

        public ConsoleLog Log { get; } = new();

        public MissionIndex Index { get; set; } = MissionTestData.Index(StartPlanTests.Script);

        public StartHost Host { get; set; } = StartPlanTests.Host;

        /// <summary>The ship package of the Play menu, or null for the default ship.</summary>
        public string? PlayPackage { get; set; }

        /// <summary>The ship parts of the packages of the edit view of the fake.</summary>
        public Dictionary<string, StartSaveShip> Packages { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The package of each call of <see cref="ShipPart"/>, in order.</summary>
        public List<string> ShipCalls { get; } = [];

        public StartSaveShip? ShipPart(string package, out string? problem)
        {
            ShipCalls.Add(package);
            var ship = Packages.GetValueOrDefault(package);
            problem = ship == null
                ? $"The edit view has no ship package '{package}'. Play cannot give the player this ship."
                : null;
            return ship;
        }

        public PlayStatus PlayStatus { get; set; } = PlayStatus.Idle;

        public IMissionStart? RunningMission { get; set; }

        /// <summary>The starts that Play keeps, for the renames.</summary>
        public List<IMissionStart> Kept { get; } = [];

        public IReadOnlyList<IMissionStart> MissionStarts => Kept;

        public bool GameRuns { get; set; }

        public string? UnsavedMod { get; set; }

        public bool AutoSaveAgentPlay { get; set; }

        public List<IMissionStart> Requests { get; } = [];

        /// <summary>The save rule of each request, in order.</summary>
        public List<PlaySaveRule> Saves { get; } = [];

        public (string Title, string Message, IReadOnlyList<Choice> Choices, Action Cancel)? Asked { get; private set; }

        public MissionIndex? IndexOf(string script) => Index;

        /// <summary>The reason of a script that the session does not have, or null.</summary>
        public string? Missing { get; set; }

        public (MissionIndex Index, StartHost Host)? ModelOf(string script, out string? problem)
        {
            problem = Missing;
            return Missing == null ? (Index, Host) : null;
        }

        /// <summary>The place of a start at the Scene camera, or null for the point of the plan.</summary>
        public StartSavePlace? Camera { get; set; }

        public StartSavePlace? PlaceOf(StartPlace place, out string? problem)
        {
            problem = null;
            if (place.Kind == StartPlaceKind.Camera && Camera != null)
                return Camera;
            return place.Kind == StartPlaceKind.Base
                ? StartSavePlace.AtBase("ol_sys_a", place.Base!)
                : new StartSavePlace(place.System ?? "ol_sys_a", null, place.Position, place.Orientation);
        }

        /// <summary>The result of the next requests, or null for a play that started at once.</summary>
        public TaskCompletionSource<PlayRequestResult>? Result { get; set; }

        public Task<PlayRequestResult> RequestMission(IMissionStart start, PlaySaveRule save)
        {
            Requests.Add(start);
            Saves.Add(save);
            return Result?.Task ?? Task.FromResult(new PlayRequestResult(PlayStatus.Starting));
        }

        public void Ask(string title, string message, IReadOnlyList<Choice> choices, Action cancel) =>
            Asked = (title, message, choices, cancel);

        /// <summary>The buttons of each question that a cancel closed.</summary>
        public List<IReadOnlyList<Choice>> Withdrawn { get; } = [];

        public void Withdraw(IReadOnlyList<Choice> choices) => Withdrawn.Add(choices);

        public AgentPlayRule AgentPlays { get; } = new();
    }
}
