using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.IO;
using LibreLancer.Data.Schema.MissionLists;
using LibreLancer.Resources;
using LibreLancer.Server;
using OpenLancer.Data;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Data.Mods;
using OpenLancer.Runtime.Play;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proofs of a mission play from a start save (sections 5.6 and 12.3 of the M6c design): a headless server loads
/// the start save of each checkpoint and each mission start of the 14 story scripts, with the mission observer of the
/// play (fork commit OL-0070). The trigger of the start reports Started or Ran. Three approximate starts load with their
/// test layer, and the triggers that wait at the start report Started or Ran. A mod with a mission list and a script of
/// its own proves the start saves of a new mission outside the story slots. The tests count and compare triggers. They
/// hold no retail text.
/// </summary>
public sealed class MissionPlayRetailTests(ITestOutputHelper output, MissionPlayRetailTests.NewMissionData newMissions)
    : IDisposable, IClassFixture<MissionPlayRetailTests.NewMissionData>
{
    /// <summary>The limit from the start of the server to the changes of the observer.</summary>
    private static readonly TimeSpan ChangeLimit = TimeSpan.FromSeconds(20);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "openlancer-tests", Guid.NewGuid().ToString("N"));

    static MissionPlayRetailTests() => AppHandler.ConsoleInit(silent: true);

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    private static IReadOnlyList<MissionAnalysis> Scripts()
    {
        var run = RetailMissions.Run();
        return run.Scripts.Where(s => s.Slot != null).Select(s => run.Of(s.Path)!).ToList();
    }

    [Fact]
    public void EachCheckpointStartLoadsAndItsRestoreTriggerReports()
    {
        var data = RetailGame.Instance.Data;
        var count = 0;
        foreach (var analysis in Scripts())
        {
            foreach (var restore in DryRun.Checkpoints(analysis.Index))
            {
                var plan = StartPlan.Make(analysis.Index, analysis.Script.Host, MissionStartPoint.At(restore.Nickname));
                var changes = Load(data, plan, [restore.Nickname]);
                Assert.True(changes.Contains(restore.Nickname),
                    $"{analysis.Script.Slot!.Slot}: the restore trigger {count} gave no change.");
                count++;
            }
        }

        Assert.Equal(34, count);
    }

    [Fact]
    public void EachMissionStartLoadsAndItsStartTriggersReport()
    {
        var data = RetailGame.Instance.Data;
        var count = 0;
        foreach (var analysis in Scripts())
        {
            var plan = StartPlan.Make(analysis.Index, analysis.Script.Host, MissionStartPoint.MissionStart);
            var starts = analysis.Index.StartTriggers.Select(t => t.Nickname).ToList();
            var changes = Load(data, plan, starts);
            foreach (var start in starts)
                Assert.True(changes.Contains(start), $"{analysis.Script.Slot!.Slot}: a start trigger gave no change.");
            count++;
        }

        Assert.Equal(14, count);
    }

    /// <summary>One approximate start in M02, M04 and M07: the first trigger in file order whose plan can start and has
    /// a setup trigger of the world. One test layer holds the three patches, so the data loads once.</summary>
    [Fact]
    public void ThreeApproximateStartsLoadAndTheirActiveSetsReport()
    {
        var plans = new List<StartPlan>();
        foreach (var slot in new[] { "M02", "M04", "M07" })
        {
            var analysis = RetailMissions.Slot(slot);
            var index = analysis.Index;
            var exact = index.StartTriggers.Concat(DryRun.Checkpoints(index)).ToHashSet();
            plans.Add(index.Triggers.Where(t => !t.IsDuplicate && index.Reached.Contains(t) && !exact.Contains(t))
                .Select(t => StartPlan.Make(index, analysis.Script.Host, MissionStartPoint.At(t.Nickname)))
                .First(p => p.CanStart && p.Setup.Count == 2));
        }

        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "m6cplay");
        var layer = Path.Combine(folder, "start", "layer");
        TestLayer.Write(layer, plans[0]);
        foreach (var plan in plans.Skip(1))
        {
            var patch = Path.Combine([layer, Mod.PatchesFolder, .. plan.Script.Split('\\')]);
            Directory.CreateDirectory(Path.GetDirectoryName(patch)!);
            File.WriteAllText(patch, plan.SetupPatch);
        }
        var files = PlayView.Build(ModProfile.Load(workspace.ProfilePath), workspace.ModId, layer).CreateFileSystem();
        // The layer changes no shape, so the data shares the convex shapes of the retail data, which live as long as the
        // test host. A world of a stopped server can still load its shapes in the background. Shapes of its own would
        // then fill a buffer pool after their dispose, and in a Debug build the pool fails an assert when the collector
        // finds it, and the test host ends.
        var data = new GameDataManager(new GameItemDb(files),
            new ServerResourceManager(RetailGame.Instance.Data.Resources.ConvexCollection, files));
        data.LoadData(null);

        foreach (var plan in plans)
        {
            var changes = Load(data, plan, [plan.Setup[0].Nickname, .. plan.ActiveSet]);
            output.WriteLine($"{plan.Host.Name}: {plan.ActiveSet.Count} triggers wait, {plan.Path.Count} on the path, " +
                             $"{changes.Count} changes.");
            Assert.True(changes.Contains(plan.Setup[0].Nickname), $"{plan.Host.Name}: the setup trigger gave no change.");
            foreach (var trigger in plan.ActiveSet)
                Assert.True(changes.Contains(trigger), $"{plan.Host.Name}: a trigger of the active set gave no change.");
        }
    }

    /// <summary>
    /// The first approximate start whose path adds an ambient script: the start save gives the id of the room of the
    /// base, so the server finds the room and loads the mission (review fix of M6c-2). The id of the room name alone
    /// stopped the load on the server thread. A start save whose room the base does not have refuses with its reason.
    /// </summary>
    [Fact]
    public void AStartWithAnAmbientScriptLoads()
    {
        var data = RetailGame.Instance.Data;
        var plan = Scripts().SelectMany(a => a.Index.Triggers
                .Where(t => !t.IsDuplicate && a.Index.Reached.Contains(t))
                .Select(t => StartPlan.Make(a.Index, a.Script.Host, MissionStartPoint.At(t.Nickname))))
            .First(p => p.CanStart && p.State.Ambients.Count > 0);
        output.WriteLine($"{plan.Host.Name}: {plan.State.Ambients.Count} ambient scripts, {plan.Path.Count} on the path.");

        Load(data, plan, []);

        var (script, room, dock) = plan.State.Ambients[0];
        var file = Path.Combine(folder, "start.fl");
        var right = FLHash.CreateLocationID(dock, room).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var wrong = FLHash.CreateLocationID(dock, "ol_no_room").ToString(System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(file, File.ReadAllText(file).Replace($", {right}, ", $", {wrong}, "));
        var known = data.Items.Bases.Get(dock)!;
        Assert.Equal($"The start save names the ambient script '{script}' in a room of base '{known.Nickname}' that the game " +
                     "data does not have. The game cannot load the save.",
            PlaySave.Check(data.Items, new PlayStart.FromSave(file, null), null));
    }

    /// <summary>A start save with the ship package of the Play menu: the save of the play has the story, mission and
    /// trigger parts of the start save, and the ship of the package (section 12.1 of the M6c design).</summary>
    [Fact]
    public void AStartSaveWithAShipPackageKeepsItsMissionParts()
    {
        const string package = "le_package";
        var data = RetailGame.Instance.Data;
        var analysis = RetailMissions.Slot("M02");
        var restore = DryRun.Checkpoints(analysis.Index).First();
        var plan = StartPlan.Make(analysis.Index, analysis.Script.Host, MissionStartPoint.At(restore.Nickname));
        var file = Path.Combine(Directory.CreateDirectory(folder).FullName, "start.fl");
        File.WriteAllText(file, StartSaveText.OpenLancer(plan, Place(data.Items, plan.Place), DateTime.Now));
        var start = new PlayStart.FromSave(file, null);
        Assert.Null(PlaySave.Check(data.Items, start, package));
        using var headless = new HeadlessServer(data);

        var save = PlaySave.Create(headless.Server, start, package);

        Assert.Equal(plan.Host.Slot!.Controller, save.StoryInfo!.Mission);
        Assert.Equal(plan.Stage, save.StoryInfo.MissionNum);
        Assert.NotNull(save.MissionState);
        Assert.Equal([FLHash.CreateID(restore.Nickname)], save.TriggerSave.Select(t => (uint)t.Trigger));
        Assert.Equal(new HashValue(data.Items.GetShipPackage(FLHash.CreateID(package))!.Ship.Nickname),
            save.Player!.ShipArchetype);
    }

    /// <summary>The check of the start place of the Play start page (UI rule 2, review fix of M6c-2): a system or a base
    /// that the game data does not have, the Scene camera without an open system, and a suggested Scene camera in a
    /// system that the Scene does not show give their reasons. A known place gives none.</summary>
    [Fact]
    public void TheCheckOfTheStartPlaceGivesTheReasonOfEachPlace()
    {
        var items = RetailGame.Instance.Data.Items;
        var home = HomeBase(items);
        StartPlace Base(string dock) => new(StartPlaceKind.Base, null, dock, Vector3.Zero, Quaternion.Identity, "");
        StartPlace Space(string system) => new(StartPlaceKind.Space, system, null, Vector3.Zero, Quaternion.Identity, "");
        var other = items.Systems.First(s => !s.Nickname.Equals(home.System, StringComparison.OrdinalIgnoreCase)).Nickname;

        Assert.Null(Editor.Missions.MissionPlay.PlaceProblem(items, null, Base(home.Base!)));
        Assert.Null(Editor.Missions.MissionPlay.PlaceProblem(items, null, Space(home.System)));
        Assert.Null(Editor.Missions.MissionPlay.PlaceProblem(items, other, StartPlace.Camera("")));
        Assert.Null(Editor.Missions.MissionPlay.PlaceProblem(items, home.System.ToUpperInvariant(),
            StartPlace.Camera("", home.System)));
        Assert.Equal("The start place names the base 'ol_no_base', which is not in the game data. Pick a base or the " +
                     "Scene camera on the Play start page.",
            Editor.Missions.MissionPlay.PlaceProblem(items, home.System, Base("ol_no_base")));
        Assert.Equal("The start place names the system 'ol_no_system', which is not in the game data. Pick a base or the " +
                     "Scene camera on the Play start page.",
            Editor.Missions.MissionPlay.PlaceProblem(items, home.System, Space("ol_no_system")));
        Assert.Equal(Editor.Missions.MissionPlay.NoCameraSystem,
            Editor.Missions.MissionPlay.PlaceProblem(items, null, StartPlace.Camera("")));
        // A suggested Scene camera must be in the system of the suggestion.
        Assert.Equal(Editor.Missions.MissionPlay.CameraSystemReason(home.System),
            Editor.Missions.MissionPlay.PlaceProblem(items, other, StartPlace.Camera("", home.System)));
        Assert.Equal(Editor.Missions.MissionPlay.CameraSystemReason(home.System),
            Editor.Missions.MissionPlay.PlaceProblem(items, null, StartPlace.Camera("", home.System)));
        Assert.Equal("The game data of the profile did not load.",
            Editor.Missions.MissionPlay.PlaceProblem(null, home.System, Base(home.Base!)));
    }

    /// <summary>The problem of a place choice that holds for each trigger (the warning chip of the play start, note of
    /// 2026-10-27 in section 8.1 of the M6c design): a base that the game data does not have, and the Scene camera
    /// without an open system. The choice "Suggested" gives each trigger its own place, so it has no such problem while
    /// the game data loaded.</summary>
    [Fact]
    public void ThePlaceChoiceOfAPlayStartGivesTheProblemOfEachTrigger()
    {
        var items = RetailGame.Instance.Data.Items;
        var home = HomeBase(items);
        static Editor.PlayStartSetting Choice(string place) => new("t_any", place);

        Assert.Null(Editor.Missions.MissionPlay.ChoiceProblem(items, null, Choice($"base:{home.Base}")));
        Assert.Null(Editor.Missions.MissionPlay.ChoiceProblem(items, home.System, Choice("camera")));
        Assert.Null(Editor.Missions.MissionPlay.ChoiceProblem(items, null, Choice("")));
        Assert.Equal("The start place names the base 'ol_no_base', which is not in the game data. Pick a base or the " +
                     "Scene camera on the Play start page.",
            Editor.Missions.MissionPlay.ChoiceProblem(items, home.System, Choice("base:ol_no_base")));
        Assert.Equal(Editor.Missions.MissionPlay.NoCameraSystem,
            Editor.Missions.MissionPlay.ChoiceProblem(items, null, Choice("camera")));
    }

    [Fact]
    public void AStartSaveOfAnUnknownMissionRefusesWithItsReason()
    {
        var data = RetailGame.Instance.Data;
        var file = Path.Combine(Directory.CreateDirectory(folder).FullName, "start.fl");
        var home = HomeBase(data.Items);
        File.WriteAllText(file, $"[Player]\r\nsystem = {home.System}\r\nbase = {home.Base}\r\n\r\n[StoryInfo]\r\nMission = ol_mission\r\n");

        var problem = PlaySave.Check(data.Items, new PlayStart.FromSave(file, null), null);

        Assert.Equal("The start save names the mission 'ol_mission', which the storyline of the game data does not have.",
            problem);
    }

    /// <summary>
    /// The start save of a new mission outside the story slots (fork commits OL-0104 and OL-0105): the server makes the
    /// mission of <c>[OLMissions]</c>, and the observer reports its start trigger under the nickname of the link. The
    /// repair rule accepts the mission once, the accept trigger runs, and the success writes the mission as done. The
    /// worth target -1 keeps the story at its stage, so the story does not start Mission 4.
    /// </summary>
    [Fact]
    public void TheStartSaveOfANewMissionStartsItAndItsSuccessDoesNotStartTheStory()
    {
        // Play reads the list of the mod through the data of the play.
        var link = newMissions.Data.Items.Ini.MissionLists.Find(NewMissionData.Link)!;
        Assert.Equal((MissionStart.Launch, NewMissionData.Base, NewMissionData.Script), (link.Start, link.Base, link.Script));
        using var play = new NewMissionPlay(newMissions.Data, newMissions.StartSave(folder, null));

        play.WaitForEnd();
        var end = play.Server.Leave();

        Assert.Equal([NewMissionData.Link], play.Loads);
        Assert.Equal(1, play.Count(NewMissionData.Accept, MissionChangeKind.Started));
        Assert.Equal(1, play.Count(NewMissionData.Accept, MissionChangeKind.Ran));
        Assert.Equal(1, play.Count(NewMissionData.Watch, MissionChangeKind.Ran));
        Assert.Equal(0, play.Count(NewMissionData.Again, MissionChangeKind.Ran));
        Assert.Equal(1, play.Count(NewMissionData.Win, MissionChangeKind.Ran));
        Assert.Equal([NewMissionData.Link], end.Save.OLMissions!.Done);
        Assert.Null(end.Save.OLMissions.Running);
        Assert.Equal(("No_Mission", NewMissionData.Stage), (end.Save.StoryInfo!.Mission, end.Save.StoryInfo.MissionNum));
    }

    /// <summary>
    /// The checkpoint form of the start save of a new mission: <c>mission_accepted = 1</c> and the saved restore trigger.
    /// The restore trigger runs at the load, and the mission runs to its success with no second accept.
    /// </summary>
    [Fact]
    public void TheCheckpointOfANewMissionStartsAtItsRestoreTriggerWithNoSecondAccept()
    {
        using var play = new NewMissionPlay(newMissions.Data, newMissions.StartSave(folder, NewMissionData.Restore));

        play.WaitForEnd();

        Assert.Equal([NewMissionData.Link], play.Loads);
        Assert.Equal(1, play.Count(NewMissionData.Restore, MissionChangeKind.Ran));
        Assert.Equal(1, play.Count(NewMissionData.Again, MissionChangeKind.Started));
        Assert.Equal(0, play.Count(NewMissionData.Again, MissionChangeKind.Ran));
        Assert.Equal(0, play.Count(NewMissionData.Accept, MissionChangeKind.Started));
        Assert.Equal(1, play.Count(NewMissionData.Win, MissionChangeKind.Ran));
    }

    /// <summary>
    /// An approximate start of a new mission after the accept (section 5.4 of the mission list design): the start save
    /// has the accept, and the setup triggers of the test layer rebuild the state of the path. The observer reports the
    /// triggers under the nickname of the link, no accept runs a second time, and the mission runs to its success.
    /// </summary>
    [Fact]
    public void AnApproximateStartOfANewMissionAfterTheAcceptLoadsItsSetupWithNoSecondAccept()
    {
        var plan = newMissions.Plan(MissionStartPoint.At(NewMissionData.Win));
        Assert.Equal((StartKind.Approximate, true), (plan.Kind, plan.Accepted));
        var layer = Path.Combine(folder, "layer");
        TestLayer.Write(layer, plan);

        using var play = new NewMissionPlay(newMissions.WithLayer(layer), newMissions.PlanSave(folder, plan));
        play.WaitForEnd();

        Assert.Equal([NewMissionData.Link], play.Loads);
        foreach (var setup in plan.Setup)
            Assert.True(play.Count(setup.Nickname, MissionChangeKind.Ran) > 0, $"{setup.Nickname} did not run.");
        Assert.Equal(0, play.Count(NewMissionData.Accept, MissionChangeKind.Ran));
        Assert.Equal(0, play.Count(NewMissionData.Again, MissionChangeKind.Ran));
        Assert.Equal(1, play.Count(NewMissionData.Win, MissionChangeKind.Ran));
    }

    /// <summary>
    /// A hot reload while a new mission runs (fork commit OL-0105): the autosave of the reload keeps the running mission
    /// and its accept, so the new server loads the mission again and does not accept it a second time. The mission then
    /// runs to its success.
    /// </summary>
    [Fact]
    public void AHotReloadKeepsTheNewMissionRunningWithNoSecondAccept()
    {
        PlayPlace place;
        using (var before = new NewMissionPlay(newMissions.Data, newMissions.StartSave(folder, null)))
        {
            before.WaitForRun(NewMissionData.Watch);
            place = before.Server.Leave();
            Assert.Equal(1, before.Count(NewMissionData.Watch, MissionChangeKind.Ran));
            Assert.True(before.Count(NewMissionData.Win, MissionChangeKind.Ran) == 0,
                "The mission ended before the reload. The machine is too slow for the timer of the script.");
        }
        Assert.Equal((NewMissionData.Link, NewMissionData.Script),
            (place.Save.OLMissions!.Running, place.Save.OLMissions.Script));
        Assert.Equal(1, place.Save.MissionState!.MissionAccepted);

        using var after = new NewMissionPlay(newMissions.Data, place);
        after.WaitForEnd();
        var end = after.Server.Leave();

        Assert.Equal([NewMissionData.Link], after.Loads);
        Assert.Equal(1, after.Count(NewMissionData.Again, MissionChangeKind.Started));
        Assert.Equal(0, after.Count(NewMissionData.Again, MissionChangeKind.Ran));
        Assert.Equal(0, after.Count(NewMissionData.Accept, MissionChangeKind.Ran));
        Assert.Equal(1, after.Count(NewMissionData.Win, MissionChangeKind.Ran));
        Assert.Equal([NewMissionData.Link], end.Save.OLMissions!.Done);
    }

    /// <summary>
    /// A start from a launch link (section 5.2 of the mission list design): the start save has no running mission, and
    /// the test layer gives the link <c>test = true</c>. The play loads with no mission. A launch from the base of the
    /// link starts the mission after the delay of the link, and the mission runs to its success. The link waits for a
    /// mission without a success, so the decide lines show that the test key opened its gates.
    /// </summary>
    [Fact]
    public void AStartFromALaunchLinkLoadsWithNoMissionAndALaunchStartsItAfterTheDelay()
    {
        var plan = newMissions.LinkPlan(NewMissionData.LaunchLink);
        var layer = Path.Combine(folder, "layer");
        TestLayer.Write(layer, plan);
        var data = newMissions.WithLayer(layer);
        Assert.True(data.Items.Ini.MissionLists.Find(NewMissionData.LaunchLink)!.Test);
        Assert.False(newMissions.Data.Items.Ini.MissionLists.Find(NewMissionData.LaunchLink)!.Test);

        using var capture = EngineLogCapture.Start(LogSeverity.Info);
        using var play = new NewMissionPlay(data, newMissions.PlanSave(folder, plan));
        play.Server.WaitForPacket(HeadlessServer.BaseEnterPacket, HeadlessServer.WaitLimit);
        Assert.Empty(play.Loads);
        var clock = Stopwatch.StartNew();
        play.Server.Launch();
        play.WaitForLoad(NewMissionData.LaunchLink);
        var started = clock.Elapsed;
        play.WaitForEnd();
        var decisions = Decisions(capture);

        Assert.Equal([NewMissionData.LaunchLink], play.Loads);
        Assert.True(started >= TimeSpan.FromSeconds(NewMissionData.Delay),
            $"The mission started {started.TotalSeconds:0.0} s after the launch.");
        Assert.Equal(1, play.Count(NewMissionData.Accept, MissionChangeKind.Ran));
        Assert.Equal(1, play.Count(NewMissionData.Win, MissionChangeKind.Ran));
        Assert.Equal([$"launch {NewMissionData.LaunchLink} start gate=open", $"timer {NewMissionData.LaunchLink} start gate=open"],
            decisions.Select(Head));
        Assert.All(decisions, d => Assert.EndsWith(TestNote, d));
        Assert.Contains($" base={NewMissionData.LaunchBase} timer={NewMissionData.Delay}.0 ", decisions[0]);
    }

    /// <summary>
    /// A start from a job-board link (section 5.2 of the mission list design): the play loads docked at the base of the
    /// link with no mission, and the job board of the base entry shows the offer of the link. The accept of the offer
    /// starts the mission. Without the test layer, the same start save shows no offer, because the link waits for a
    /// mission without a success.
    /// </summary>
    [Fact]
    public void AStartFromAJobBoardLinkShowsItsOfferAtTheBaseEntryAndItsAcceptStartsTheMission()
    {
        var plan = newMissions.LinkPlan(NewMissionData.BoardLink);
        var save = newMissions.PlanSave(folder, plan);
        var layer = Path.Combine(folder, "layer");
        TestLayer.Write(layer, plan);
        IReadOnlyList<string> closed;
        using (var capture = EngineLogCapture.Start(LogSeverity.Info))
        using (var control = new NewMissionPlay(newMissions.Data, save))
        {
            control.Server.WaitForPacket(HeadlessServer.BaseEnterPacket, HeadlessServer.WaitLimit);
            Assert.DoesNotContain(control.Server.BaseEnterOffers(), o => o.Reward == NewMissionData.Reward);
            closed = Decisions(capture);
        }

        using var opened = EngineLogCapture.Start(LogSeverity.Info);
        using var play = new NewMissionPlay(newMissions.WithLayer(layer), save);
        play.Server.WaitForPacket(HeadlessServer.BaseEnterPacket, HeadlessServer.WaitLimit);
        var offer = Assert.Single(play.Server.BaseEnterOffers(), o => o.Reward == NewMissionData.Reward);
        Assert.Empty(play.Loads);
        play.Server.AcceptMissionOffer(offer.Id);
        play.WaitForEnd();
        var decisions = Decisions(opened);

        Assert.Equal([$"base_enter {NewMissionData.BoardLink} wait gate=after after={NewMissionData.Link} " +
                      $"base={NewMissionData.Base}"], closed);
        Assert.Equal([NewMissionData.BoardLink], play.Loads);
        Assert.Equal(1, play.Count(NewMissionData.Accept, MissionChangeKind.Ran));
        Assert.Equal(1, play.Count(NewMissionData.Win, MissionChangeKind.Ran));
        Assert.Equal([$"base_enter {NewMissionData.BoardLink} offer gate=open",
                $"accept {NewMissionData.BoardLink} start gate=open", $"timer {NewMissionData.BoardLink} start gate=open"],
            decisions.Select(Head));
        Assert.All(decisions, d => Assert.EndsWith(TestNote, d));
    }

    /// <summary>The end of a decide line of a link with <c>test = true</c>.</summary>
    private const string TestNote = " test=true (the gates done, window, after and worth do not apply)";

    /// <summary>The decide lines of the list runner in a capture, without the word "decide". The capture stops.</summary>
    private static IReadOnlyList<string> Decisions(EngineLogCapture capture) =>
        capture.StopLines()
            .Where(l => l.Component == "ListMissions" && l.Message.StartsWith("decide ", StringComparison.Ordinal))
            .Select(l => l.Message["decide ".Length..])
            .ToList();

    /// <summary>The event, the link, the action and the gate of a decide line.</summary>
    private static string Head(string decision) => string.Join(' ', decision.Split(' ').Take(4));

    /// <summary>The server holds the launch events and the mission clock of a space entry until the client reports that it
    /// loaded the system (fork commit OL-0103). The wait starts with the spawn, and the trigger of the space entry runs
    /// only after the report.</summary>
    [Fact]
    public void TheReportOfTheHeadlessClientEndsTheWaitOfTheSpaceEntry()
    {
        using var entry = new HeldEntry(folder);
        Assert.True(entry.Server.Player.SpaceEntryWaits);

        // The server runs for 1 s without the report.
        Thread.Sleep(1000);
        Assert.Equal(0, entry.Ran(HeldEntry.EntryTrigger));
        Assert.True(entry.Server.Player.SpaceEntryWaits);

        entry.Server.ReleaseReports();
        Assert.Equal(1, entry.WaitForRun(HeldEntry.EntryTrigger));
        Assert.False(entry.Server.Player.SpaceEntryWaits);
    }

    /// <summary>A base entry during the wait ends the wait. The space entry does not run, also when the report of the
    /// spawn comes after the base entry (fork commit OL-0103).</summary>
    [Fact]
    public void ABaseEntryEndsTheWaitAndTheSpaceEntryDoesNotRun()
    {
        using var entry = new HeldEntry(folder);
        Assert.True(entry.Server.Player.SpaceEntryWaits);
        var dock = HomeBase(RetailGame.Instance.Data.Items).Base!;

        // A dock calls ForceLand on the thread of the world.
        entry.Server.OnWorld(_ =>
        {
            entry.Server.Player.ForceLand(dock);
            return true;
        });
        entry.Server.WaitForPacket(HeadlessServer.BaseEnterPacket, HeadlessServer.WaitLimit);
        Assert.False(entry.Server.Player.SpaceEntryWaits);

        // The server reads the report in one of its next updates. 1 s has about 60 updates.
        entry.Server.ReleaseReports();
        Thread.Sleep(1000);
        Assert.Equal(0, entry.Ran(HeldEntry.EntryTrigger));
    }

    /// <summary>A mission that loads during the wait fires no space event. The new runtime gets the events when the
    /// client reports (fork commit OL-0103).</summary>
    [Fact]
    public void AMissionThatLoadsDuringTheWaitGetsTheSpaceEventsAtTheReport()
    {
        using var entry = new HeldEntry(folder);

        entry.Server.OnWorld(_ =>
        {
            entry.Server.Player.LoadMission();
            return true;
        });
        Assert.Equal(0, entry.Ran(HeldEntry.EntryTrigger));
        Assert.True(entry.Server.Player.SpaceEntryWaits);

        entry.Server.ReleaseReports();
        Assert.Equal(1, entry.WaitForRun(HeldEntry.EntryTrigger));
    }

    /// <summary>
    /// The mission start of M01A in space, with the reports of the client held. The trigger <c>tr_fp7_cam</c> starts with
    /// the mission and runs at the space entry. The plan starts at the Scene camera, which a headless test does not have.
    /// So the start save puts the player at a point in the system of that trigger.
    /// </summary>
    private sealed class HeldEntry : IDisposable
    {
        public const string EntryTrigger = "tr_fp7_cam";

        private readonly MissionObserver observer = new();
        private readonly List<MissionChange> changes = [];

        public HeldEntry(string folder)
        {
            var data = RetailGame.Instance.Data;
            var analysis = RetailMissions.Slot("M01a");
            var plan = StartPlan.Make(analysis.Index, analysis.Script.Host, MissionStartPoint.MissionStart);
            Assert.True(plan.CanStart, plan.Reason);
            var place = new StartSavePlace("fp7_system", null, new Vector3(3254, 1354, -21807), Quaternion.Identity);
            var file = Path.Combine(Directory.CreateDirectory(folder).FullName, "start.fl");
            File.WriteAllText(file, StartSaveText.OpenLancer(plan, place, DateTime.Now));
            var start = new PlayStart.FromSave(file, null);
            Assert.Null(PlaySave.Check(data.Items, start, null));
            Server = new HeadlessServer(data);
            Server.HoldReports();
            Server.Server.MissionObserver = observer;
            Server.Start(PlaySave.Create(Server.Server, start, null));
            Server.WaitForPacket(HeadlessServer.SpawnPacket, ChangeLimit);
        }

        public HeadlessServer Server { get; }

        /// <summary>The number of runs of the trigger that the observer reported until now.</summary>
        public int Ran(string trigger)
        {
            foreach (var line in observer.Take())
                changes.AddRange(line.Changes);
            return changes.Count(c =>
                c.Change == MissionChangeKind.Ran && c.Trigger.Equals(trigger, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Waits until the trigger ran or <see cref="HeadlessServer.WaitLimit"/> ends, and gives its runs.</summary>
        public int WaitForRun(string trigger)
        {
            var clock = Stopwatch.StartNew();
            while (Ran(trigger) == 0 && clock.Elapsed < HeadlessServer.WaitLimit)
                Thread.Sleep(20);
            return Ran(trigger);
        }

        public void Dispose() => Server.Dispose();
    }

    /// <summary>
    /// The game data of the new-mission tests: the retail data with a mod that has a mission list and a small script of
    /// its own. The data loads at the first use, and it is the same for each test of the class. The mod has no retail
    /// text.
    /// </summary>
    public sealed class NewMissionData : IDisposable
    {
        public const string Link = ModId + "_rescue";

        public const string Script = @"missions\" + ModId + @"\rescue.ini";

        /// <summary>The start trigger. It runs at the accept and starts the checkpoint.</summary>
        public const string Accept = ModId + "_accept";

        /// <summary>The restore trigger of the checkpoint. It starts the triggers that the checkpoint starts, with
        /// <see cref="Again"/> at once, because a load has no accept in progress.</summary>
        public const string Restore = ModId + "_restore";

        /// <summary>Runs one second after the checkpoint and starts <see cref="Again"/>. The accept that runs the
        /// checkpoint would also run <see cref="Again"/> when the checkpoint started it at once.</summary>
        public const string Watch = ModId + "_watch";

        /// <summary>Runs at a second accept and ends the mission with a failure.</summary>
        public const string Again = ModId + "_again";

        /// <summary>Runs five seconds after the checkpoint and ends the mission with a success.</summary>
        public const string Win = ModId + "_win";

        /// <summary>The story stage of the window after Mission 3.</summary>
        public const int Stage = 12;

        /// <summary>The base of the link, in Li01.</summary>
        public const string Base = "Li01_01_Base";

        /// <summary>A launch link of the script at another base of Li01. It waits for the success of
        /// <see cref="Link"/>, so only its test key lets it start in a start from the link.</summary>
        public const string LaunchLink = ModId + "_launch";

        /// <summary>The base of <see cref="LaunchLink"/>.</summary>
        public const string LaunchBase = "Li01_03_Base";

        /// <summary>The delay of <see cref="LaunchLink"/> in seconds.</summary>
        public const int Delay = 2;

        /// <summary>A job-board link of the script at <see cref="Base"/>. It also waits for the success of
        /// <see cref="Link"/>.</summary>
        public const string BoardLink = ModId + "_board";

        /// <summary>The reward of the offer of <see cref="BoardLink"/>. The tests find the offer by it.</summary>
        public const int Reward = 4321;

        private const string ModId = "m1bplay";

        private const string Checkpoint = ModId + "_checkpoint";

        private readonly Lazy<(RetailWorkspace Workspace, FileSystem Files, GameDataManager Data)> loaded = new(Load);

        public GameDataManager Data => loaded.Value.Data;

        /// <summary>
        /// Writes the start save of the new mission as the editor writes it (section 5.2 of the mission list design): the
        /// plan of the script with the link of the mod as its host, and the text of the start save of that plan. The
        /// suggested place of each start is docked at the base of the link, because no line of the script gives a
        /// place.
        /// </summary>
        /// <param name="restore">The restore trigger of a checkpoint start, or null for the start of the mission.</param>
        public string StartSave(string folder, string? restore) =>
            PlanSave(folder, Plan(restore == null ? MissionStartPoint.MissionStart : MissionStartPoint.At(restore)));

        /// <summary>Writes the start save of a plan of the new mission.</summary>
        public string PlanSave(string folder, StartPlan plan)
        {
            Assert.True(plan.CanStart, plan.Reason);
            Assert.Equal((StartPlaceKind.Base, plan.Host.Link!.Base), (plan.Place.Kind, plan.Place.Base));
            var dock = RetailGame.Instance.Data.Items.Bases.Get(plan.Place.Base!)!;
            var file = Path.Combine(Directory.CreateDirectory(folder).FullName, "start.fl");
            File.WriteAllText(file, StartSaveText.OpenLancer(plan, StartSavePlace.AtBase(dock.System, dock.Nickname),
                DateTime.Now));
            return file;
        }

        /// <summary>The plan of a start of the script with the link of the mod as its host.</summary>
        public StartPlan Plan(MissionStartPoint start) =>
            StartPlan.Make(ScriptIndex(), StartHost.NewMission(Data.Items.Ini.MissionLists.Find(Link)!), start);

        /// <summary>The plan of a start from a link of the script, as the editor makes it.</summary>
        public StartPlan LinkPlan(string link) =>
            StartPlan.MakeFromLink(@"DATA\" + Script, StartHost.NewMission(Data.Items.Ini.MissionLists.Find(link)!));

        /// <summary>The game data of the mod with a test layer, as Play builds it for a start with setup triggers. The
        /// data shares the convex shapes of the retail data (see <see cref="Load"/>).</summary>
        public GameDataManager WithLayer(string layer)
        {
            var workspace = loaded.Value.Workspace;
            var files = PlayView.Build(ModProfile.Load(workspace.ProfilePath), workspace.ModId, layer).CreateFileSystem();
            var data = new GameDataManager(new GameItemDb(files),
                new ServerResourceManager(RetailGame.Instance.Data.Resources.ConvexCollection, files));
            data.LoadData(null);
            return data;
        }

        /// <summary>The index of the script of the mod, as the editor builds it.</summary>
        private MissionIndex ScriptIndex()
        {
            var path = @"DATA\" + Script;
            return MissionIndex.Build(MissionDocument.Parse(path, loaded.Value.Files.ReadAllBytes(path)),
                MissionSchema.Retail, MissionWorld.Empty, FullCoverage.Instance);
        }

        public void Dispose()
        {
            if (loaded.IsValueCreated)
                loaded.Value.Workspace.Dispose();
        }

        private static (RetailWorkspace, FileSystem, GameDataManager) Load()
        {
            var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), ModId);
            Write(workspace, $@"DATA\MODS\{ModId}\ol_missions.ini", $"""
                [OLMission]
                nickname = {Link}
                script = {Script}
                first_window = after_m03
                start = launch
                base = {Base}

                [OLMission]
                nickname = {LaunchLink}
                script = {Script}
                first_window = after_m03
                start = launch
                base = {LaunchBase}
                delay = {Delay}
                after = {Link}

                [OLMission]
                nickname = {BoardLink}
                script = {Script}
                first_window = after_m03
                start = jobboard
                base = {Base}
                after = {Link}
                offer_title = 0
                offer_text = 0
                offer_briefing = 0
                offer_icon = 2
                offer_reward = {Reward}
                """);
            Write(workspace, @"DATA\" + Script, $"""
                [Mission]
                mission_title = 0
                mission_offer = 0
                reward = 0

                [Trigger]
                nickname = {Accept}
                InitState = ACTIVE
                Cnd_MsnResponse = accept
                Act_ActTrig = {Checkpoint}

                [Trigger]
                nickname = {Checkpoint}
                Cnd_True = no_params
                Act_Save = {Restore}, 0
                Act_ActTrig = {Watch}
                Act_ActTrig = {Win}

                [Trigger]
                nickname = {Restore}
                Cnd_True = no_params
                Act_ActTrig = {Again}
                Act_ActTrig = {Win}

                [Trigger]
                nickname = {Watch}
                Cnd_Timer = 1
                Act_ActTrig = {Again}

                [Trigger]
                nickname = {Again}
                Cnd_MsnResponse = accept
                Act_ChangeState = FAIL

                [Trigger]
                nickname = {Win}
                Cnd_Timer = 5
                Act_ChangeState = SUCCEED
                """);
            var files = PlayView.Build(ModProfile.Load(workspace.ProfilePath), workspace.ModId).CreateFileSystem();
            // The mod changes no shape, so the data shares the convex shapes of the retail data (see
            // ThreeApproximateStartsLoadAndTheirActiveSetsReport).
            var data = new GameDataManager(new GameItemDb(files),
                new ServerResourceManager(RetailGame.Instance.Data.Resources.ConvexCollection, files));
            data.LoadData(null);
            return (workspace, files, data);
        }

        private static void Write(RetailWorkspace workspace, string path, string text)
        {
            var file = Path.Combine([workspace.ModFolder, Mod.FilesFolder, .. path.Split('\\')]);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text.ReplaceLineEndings("\r\n"));
        }
    }

    /// <summary>
    /// A play of the new mission of <see cref="NewMissionData"/> on a headless server with a mission observer, as the
    /// play host starts it: from a start save, or at the place of a hot reload.
    /// </summary>
    private sealed class NewMissionPlay : IDisposable
    {
        /// <summary>The limit from the start of the server to the success of the mission.</summary>
        private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(30);

        private readonly MissionObserver observer = new();
        private readonly List<MissionChange> changes = [];
        private readonly List<string> loads = [];

        public NewMissionPlay(GameDataManager data, string startSave)
        {
            var start = new PlayStart.FromSave(startSave, null);
            Assert.Null(PlaySave.Check(data.Items, start, null));
            Server = new HeadlessServer(data);
            Server.Server.MissionObserver = observer;
            Server.Start(PlaySave.Create(Server.Server, start, null));
        }

        public NewMissionPlay(GameDataManager data, PlayPlace place)
        {
            Server = new HeadlessServer(data);
            Server.Server.MissionObserver = observer;
            Server.Resume(place);
        }

        public HeadlessServer Server { get; }

        /// <summary>The name of each mission that the server loaded until now, in order.</summary>
        public IReadOnlyList<string> Loads
        {
            get
            {
                Take();
                return loads;
            }
        }

        /// <summary>The number of changes of this kind of the trigger that the observer reported until now.</summary>
        public int Count(string trigger, MissionChangeKind kind)
        {
            Take();
            return changes.Count(c => c.Change == kind && c.Trigger.Equals(trigger, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Waits until the mission ends with <see cref="NewMissionData.Win"/> or
        /// <see cref="NewMissionData.Again"/>, or until <see cref="RunLimit"/> ends.</summary>
        public void WaitForEnd() => WaitForRun(NewMissionData.Win, NewMissionData.Again);

        /// <summary>Waits until the server loaded the mission or <see cref="RunLimit"/> ends.</summary>
        public void WaitForLoad(string mission)
        {
            var clock = Stopwatch.StartNew();
            while (!Loads.Contains(mission) && clock.Elapsed < RunLimit)
                Thread.Sleep(20);
        }

        /// <summary>Waits until one of the triggers ran or <see cref="RunLimit"/> ends.</summary>
        public void WaitForRun(params string[] triggers)
        {
            var clock = Stopwatch.StartNew();
            while (!triggers.Any(t => Count(t, MissionChangeKind.Ran) > 0) && clock.Elapsed < RunLimit)
                Thread.Sleep(20);
        }

        public void Dispose() => Server.Dispose();

        private void Take()
        {
            foreach (var line in observer.Take())
            {
                if (line.Reset)
                    loads.Add(line.Mission);
                changes.AddRange(line.Changes);
            }
        }
    }

    /// <summary>
    /// Writes the start save of a plan, checks it, and loads it on a new headless server with a mission observer, as
    /// the play host does. Gives the names of the triggers that reported a change, when each wanted trigger reported a
    /// change or after <see cref="ChangeLimit"/>.
    /// </summary>
    private HashSet<string> Load(GameDataManager data, StartPlan plan, IReadOnlyList<string> wanted)
    {
        Assert.True(plan.CanStart, plan.Reason);
        var file = Path.Combine(Directory.CreateDirectory(folder).FullName, "start.fl");
        File.WriteAllText(file, StartSaveText.OpenLancer(plan, Place(data.Items, plan.Place), DateTime.Now));
        var start = new PlayStart.FromSave(file, null);
        Assert.Null(PlaySave.Check(data.Items, start, null));
        using var headless = new HeadlessServer(data);
        var observer = new MissionObserver();
        headless.Server.MissionObserver = observer;
        headless.Start(PlaySave.Create(headless.Server, start, null));

        var changes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var loaded = false;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < ChangeLimit)
        {
            foreach (var line in observer.Take())
            {
                loaded |= line.Reset && line.Mission.Equals(plan.Host.Slot!.Controller, StringComparison.OrdinalIgnoreCase);
                changes.UnionWith(line.Changes.Select(c => c.Trigger));
            }
            if (loaded && wanted.All(changes.Contains))
                break;
            Thread.Sleep(20);
        }

        Assert.True(loaded, $"{plan.Host.Name}: the server did not load the mission.");
        return changes;
    }

    /// <summary>The place of the start save: the place of the plan, or the home base of a new character for the Scene
    /// camera, which a headless test does not have.</summary>
    private static StartSavePlace Place(GameItemDb items, StartPlace place) => place.Kind switch
    {
        StartPlaceKind.Space => new StartSavePlace(place.System!, null, place.Position, place.Orientation),
        StartPlaceKind.Base when items.Bases.Get(place.Base!) is { System: { } system } dock =>
            StartSavePlace.AtBase(system, dock.Nickname),
        _ => HomeBase(items),
    };

    private static StartSavePlace HomeBase(GameItemDb items)
    {
        var dock = items.Bases.Get(items.Ini.NewCharDB.Factions[0].Base)!;
        return StartSavePlace.AtBase(dock.System!, dock.Nickname);
    }
}
