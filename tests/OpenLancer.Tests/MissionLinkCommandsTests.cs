using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data.IO;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The commands of the links of the mission lists: set_mission_link and remove_mission_link write the list of the active
/// mod, its texts and the inverses. A delete of a script takes its links with it.
/// </summary>
public sealed class MissionLinkCommandsTests
{
    internal const string SlotScript = @"DATA\MISSIONS\M01A\m01a.ini";
    internal const string Rescue = @"DATA\MISSIONS\LOW\rescue.ini";
    internal const string Escort = @"DATA\MISSIONS\ACT\escort.ini";
    internal const string Patrol = @"DATA\MISSIONS\ACT\patrol.ini";
    internal const string Shared = @"DATA\MISSIONS\ACT\shared.ini";
    internal const string Lone = @"DATA\MISSIONS\ACT\lone.ini";
    internal const string ActList = @"DATA\MODS\act\ol_missions.ini";

    // The low mod links its script and the shared script of the act mod. A link to a script that does not exist takes
    // the nickname act_patrol, so the reader skips it.
    private const string LowList = """
        [OLMission]
        nickname = low_rescue
        script = missions\low\rescue.ini
        first_window = after_m02
        start = launch
        base = li01_01_base

        [OLMission]
        nickname = act_patrol
        script = missions\low\gone.ini
        first_window = after_m02
        start = launch
        base = li01_01_base

        [OLMission]
        nickname = low_shared
        script = missions\act\shared.ini
        first_window = after_m02
        start = launch
        base = li01_01_base
        """;

    // A hand-made list: the escort link has its own nickname, and a text id as its offer title.
    internal const string HandList = """
        [OLMission]
        nickname = act_lone
        script = missions\act\lone.ini
        first_window = after_m04
        start = launch
        base = li01_01_base

        [OLMission]
        nickname = my_escort
        script = missions\act\escort.ini
        first_window = after_m03
        start = jobboard
        base = li01_01_base
        offer_title = 1234
        offer_text = $str:my_escort_text
        offer_briefing = $ifc:my_escort_briefing
        offer_icon = 2
        """;

    private static SetMissionLink Launch(string script) => new(new ScriptRef(script))
    {
        FirstWindow = "after_m03",
        Start = "launch",
        Base = "li01_01_base",
    };

    private static SetMissionLink JobBoard(string script) => new(new ScriptRef(script))
    {
        FirstWindow = "after_m03",
        LastWindow = "after_m08",
        Start = "jobboard",
        Base = "li01_01_base",
        WorthMin = 20000,
        After = [new ScriptRef(Rescue)],
        OfferTitle = "Escort the convoy",
        OfferText = "A convoy needs an escort.",
        OfferBriefing = "Meet the convoy.\nTake it to the station.",
        OfferIcon = 2,
        OfferReward = 8000,
    };

    [Fact]
    public void TheFirstSetMakesTheListWithEachKeyAndPutsTheOfferTextsIntoTheTextOfTheMod()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");

        var result = Apply(session, JobBoard(Escort));

        Assert.Equal([
            "nickname = act_escort", @"script = MISSIONS\ACT\escort.ini", "first_window = after_m03",
            "last_window = after_m08", "start = jobboard", "base = li01_01_base", "worth_min = 20000", "after = low_rescue",
            "offer_title = $str:act_escort.offer_title", "offer_text = $str:act_escort.offer_text",
            "offer_briefing = $ifc:act_escort.offer_briefing", "offer_icon = 2", "offer_reward = 8000",
        ], Lines(session, 0));
        var text = session.CurrentText;
        Assert.Equal("Escort the convoy", text.Get(StringKind.String, "act_escort.offer_title"));
        Assert.Equal("A convoy needs an escort.", text.Get(StringKind.String, "act_escort.offer_text"));
        Assert.Equal(ItemEdits.ToInfocard("Meet the convoy.\nTake it to the station."),
            text.Get(StringKind.Infocard, "act_escort.offer_briefing"));
        // The path has the letter case of the data folder.
        Assert.Equal([$"sec:{ActList}#OLMission/act_escort"], result.Adds, StringComparer.OrdinalIgnoreCase);
        var link = session.Missions.Model(Escort).Analysis.Script.Link!;
        Assert.Equal(("act_escort", "act", MissionStart.JobBoard), (link.Nickname, link.Mod, link.Start));
        Assert.Equal(["low_rescue"], link.After);
    }

    [Fact]
    public void ALaunchLinkWritesItsDelayAndNoOfferLine()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");

        Apply(session, Launch(Escort) with { Delay = 2.5, LastWindow = "after_story" });

        Assert.Equal([
            "nickname = act_escort", @"script = MISSIONS\ACT\escort.ini", "first_window = after_m03",
            "last_window = after_story", "start = launch", "base = li01_01_base", "delay = 2.5",
        ], Lines(session, 0));
        Assert.Equal(2.5f, session.Missions.Model(Escort).Analysis.Script.Link!.Delay);
    }

    [Fact]
    public void ANewLinkGetsANumberWhenASectionOfTheListsHasTheNickname()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");

        Apply(session, Launch(Patrol));

        // The reader skips the section of the low mod with the nickname act_patrol, but a save can name it later.
        Assert.Equal("nickname = act_patrol_2", Lines(session, 0)[0]);
    }

    [Fact]
    public void AChangeKeepsTheNicknameThePlaceAndTheTextsAndUndoAndRedoAreOneStep()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var before = Lines(session, 1);
        var revision = session.Revision;

        var result = Apply(session, JobBoard(Escort) with { Base = "li01_02_base", After = [] });

        var lines = Lines(session, 1);
        Assert.Equal("nickname = my_escort", lines[0]);
        // The script line keeps the letter case of the list, also when the data folder has another letter case.
        Assert.Equal(@"script = missions\act\escort.ini", lines[1]);
        Assert.Contains("base = li01_02_base", lines);
        // The old placeholders keep their keys. The text id of the title becomes a text of the mod.
        Assert.Contains("offer_title = $str:my_escort.offer_title", lines);
        Assert.Contains("offer_text = $str:my_escort_text", lines);
        Assert.Contains("offer_briefing = $ifc:my_escort_briefing", lines);
        Assert.Equal("A convoy needs an escort.", session.CurrentText.Get(StringKind.String, "my_escort_text"));
        Assert.Equal("nickname = act_lone", Lines(session, 0)[0]);
        Assert.Equal([$"sec:{ActList}#OLMission/my_escort"], result.Changes, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(revision + 1, session.Revision);

        session.Undo();
        Assert.Equal(before, Lines(session, 1));
        Assert.Equal("Escort", session.CurrentText.Get(StringKind.String, "my_escort_text"));
        session.Redo();
        Assert.Equal(lines, Lines(session, 1));
    }

    [Fact]
    public void ASetWithTheSameValuesChangesNothing()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");
        Apply(session, JobBoard(Escort));

        var result = session.Missions.Apply(JobBoard(Escort));

        Assert.Equal(EditStatus.NoChange, result.Status);
    }

    [Fact]
    public void AChangeOfOnlyAnOfferTextKeepsTheLinesAndWritesTheTextUnderTheSameKey()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");
        Apply(session, JobBoard(Escort));
        var lines = Lines(session, 0);
        const string key = "act_escort.offer_title";

        var result = session.Missions.Apply(JobBoard(Escort) with { OfferTitle = "Guard the convoy" });

        Assert.Equal(EditStatus.Applied, result.Status);
        Assert.Equal(lines, Lines(session, 0));
        Assert.Equal("Guard the convoy", session.CurrentText.Get(StringKind.String, key));
        session.Undo();
        Assert.Equal("Escort the convoy", session.CurrentText.Get(StringKind.String, key));
        session.Redo();
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        using var json = System.Text.Json.JsonDocument.Parse(
            System.IO.File.ReadAllText(System.IO.Path.Combine(ws.ModFolder("act"), "strings.json")));
        Assert.Equal("Guard the convoy", json.RootElement.GetProperty("strings").GetProperty(key).GetString());
    }

    [Fact]
    public void ARemoveRemovesTheSectionAndTheRemoveOfTheLastLinkRemovesTheFile()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var result = Apply(session, new RemoveMissionLink(new ScriptRef(Escort)));

        Assert.Equal([new ResultDelete($"sec:{ActList}#OLMission/my_escort", DeleteReason.Target, null)], result.Deletes);
        Assert.Single(List(session).Working);
        Assert.Null(session.Missions.Model(Escort).Analysis.Script.Link);
        Apply(session, new RemoveMissionLink(new ScriptRef(Lone)));
        Assert.False(List(session).State.Exists);
        session.Undo();
        Assert.Equal("nickname = act_lone", Lines(session, 0)[0]);
        session.Undo();
        Assert.Equal("nickname = my_escort", Lines(session, 1)[0]);
        Assert.Equal("my_escort", session.Missions.Model(Escort).Analysis.Script.Link?.Nickname);
    }

    [Fact]
    public void EachInverseGivesBackTheStateBefore()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var before = State(session);

        foreach (var command in new MissionCommand[]
                 {
                     JobBoard(Escort) with { After = [] }, new RemoveMissionLink(new ScriptRef(Escort)),
                     Launch(Patrol), new DeleteScript(new ScriptRef(Lone)),
                 })
        {
            var start = State(session);
            var inverse = Apply(session, command).Inverse!;
            var back = MissionJson.ReadCommand(MissionJson.Write(inverse));
            Apply(session, back);
            Assert.Equal(start, State(session));
        }
        Assert.Equal(before, State(session));
    }

    [Fact]
    public void TheFirstSetOfAModWithoutAListHasAnInverseThatRemovesTheNewFile()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");

        var inverse = Apply(session, JobBoard(Escort)).Inverse!;
        Apply(session, inverse);

        Assert.False(List(session).State.Exists);
        Assert.Null(session.CurrentText.Get(StringKind.String, "act_escort.offer_title"));
        Assert.Null(session.CurrentText.Get(StringKind.Infocard, "act_escort.offer_briefing"));
    }

    [Fact]
    public void MissionsDoneFirstWriteTheNicknamesAlsoOfALinkOfTheSameBatch()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");

        var result = session.Missions.Apply(new MissionBatch("Link two", [
            Launch(Patrol),
            Launch(Escort) with { After = [new ScriptRef(Patrol), new ScriptRef(Rescue), new ScriptRef(Patrol)] },
        ]));

        Assert.Equal(EditStatus.Applied, result.Status);
        Assert.Equal(["after = act_patrol_2", "after = low_rescue"], Lines(session, 1).Where(l => l.StartsWith("after")));
    }

    [Fact]
    public void ADeleteOfALinkedScriptRemovesItsLinkInTheSameStepAndTheInverseGivesBothBack()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var before = State(session);
        var revision = session.Revision;

        var result = Apply(session, new DeleteScript(new ScriptRef(Escort)));

        Assert.Contains(new ResultDelete($"sec:{ActList}#OLMission/my_escort", DeleteReason.Cascade, "script"), result.Deletes);
        Assert.Equal(["nickname = act_lone"], List(session).Working.Select(s => $"nickname = {s.First()[0]}"));
        Assert.Equal(revision + 1, session.Revision);
        Apply(session, result.Inverse!);
        Assert.Equal(before, State(session));
        session.Undo();
        session.Undo();
        Assert.Equal(before, State(session));
    }

    [Fact]
    public void ADeleteOfAScriptWithTwoLinksGivesBothBackAtTheirPlaces()
    {
        using var ws = Workspace(actList: HandList + """

            [OLMission]
            nickname = my_escort_again
            script = missions\act\escort.ini
            first_window = after_m05
            start = launch
            base = li01_01_base
            """);
        var session = ws.Session("act");
        var before = State(session);

        var inverse = Apply(session, new DeleteScript(new ScriptRef(Escort))).Inverse!;

        Assert.Single(List(session).Working);
        Apply(session, MissionJson.ReadCommand(MissionJson.Write(inverse)));
        Assert.Equal(before, State(session));
    }

    [Fact]
    public void TheVersionOfTheLinkedScriptGrowsWithEachChangeOfItsLink()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var escort = session.Missions.Version(Escort);
        var lone = session.Missions.Version(Lone);

        var result = Apply(session, JobBoard(Escort) with { After = [] });

        Assert.Equal(escort + 1, result.Versions[Escort]);
        Assert.Equal(escort + 1, session.Missions.Version(Escort));
        session.Undo();
        Assert.Equal(escort + 2, session.Missions.Version(Escort));
        Assert.Equal(lone, session.Missions.Version(Lone));
    }

    [Fact]
    public void AfterTheSaveTheEngineReaderReadsTheListOfTheModWithNoSkippedLink()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");
        Apply(session, Launch(Patrol) with { Delay = 0.25, WorthMin = 4000000000 });
        Apply(session, JobBoard(Escort) with { After = [new ScriptRef(Patrol)] });

        var saved = session.Save();

        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        var files = FileSystem.FromPath(System.IO.Path.Combine(ws.ModFolder("act"), "files"));
        var list = MissionList.Read(files, @"DATA\", textPlaceholders: true);
        Assert.Equal(["act_patrol_2", "act_escort"], list.Links.Select(l => l.Nickname));
        var patrol = list.Find("act_patrol_2")!;
        Assert.Equal((0.25f, 4000000000u), (patrol.Delay, patrol.WorthMin));
        var escort = list.Find("act_escort")!;
        Assert.Equal(new MissionText(0, "$str:act_escort.offer_title"), escort.OfferTitle);
        Assert.Equal(["act_patrol_2"], escort.After);
        Assert.Equal((2u, 8000u, 20000u), (escort.OfferIcon, escort.OfferReward, escort.WorthMin));
    }

    public static IEnumerable<object[]> Refusals() =>
    [
        [new SetMissionLink(new ScriptRef(SlotScript)) { FirstWindow = "after_m03" }, MissionErrors.SlotScript, "script"],
        [Launch(Rescue), MissionErrors.NotWholeFile, "script"],
        [Launch(@"DATA\MISSIONS\ACT\none.ini"), MissionErrors.ScriptNotFound, "script"],
        [Launch(Shared), MissionErrors.LowerModLink, null!],
        [Launch(Escort) with { FirstWindow = "after_m06" }, MissionErrors.LinkValue, "first_window"],
        [Launch(Escort) with { FirstWindow = null }, MissionErrors.LinkValue, "first_window"],
        [Launch(Escort) with { LastWindow = "after_m02" }, MissionErrors.LinkValue, "last_window"],
        [Launch(Escort) with { Start = "dock" }, MissionErrors.LinkValue, "start"],
        [Launch(Escort) with { Start = null }, MissionErrors.LinkValue, "start"],
        [Launch(Escort) with { Base = null }, MissionErrors.LinkValue, "base"],
        [Launch(Escort) with { Base = "li01_01_base\r" }, MissionErrors.LinkValue, "base"],
        [Launch(Escort) with { Base = "li01,base" }, MissionErrors.LinkValue, "base"],
        [Launch(Escort) with { Delay = 61 }, MissionErrors.LinkValue, "delay"],
        [Launch(Escort) with { OfferTitle = "Escort" }, MissionErrors.LinkValue, "offer_title"],
        [JobBoard(Escort) with { Delay = 3 }, MissionErrors.LinkValue, "delay"],
        [JobBoard(Escort) with { OfferText = null }, MissionErrors.LinkValue, "offer_text"],
        [JobBoard(Escort) with { OfferBriefing = " " }, MissionErrors.LinkValue, "offer_briefing"],
        [JobBoard(Escort) with { OfferIcon = null }, MissionErrors.LinkValue, "offer_icon"],
        [JobBoard(Escort) with { OfferIcon = 7 }, MissionErrors.LinkValue, "offer_icon"],
        [Launch(Escort) with { After = [new ScriptRef(Patrol)] }, MissionErrors.AfterNotLinked, "after"],
        [Launch(Escort) with { After = [new ScriptRef(SlotScript)] }, MissionErrors.AfterNotLinked, "after"],
        [Launch(Escort) with { After = [new ScriptRef(Escort)] }, MissionErrors.LinkLoop, "after"],
        [Launch(Escort) with { Index = 0 }, MissionErrors.LinkValue, "index"],
        [Launch(Escort) with { Lines = [new RawEntry("script", [@"missions\act\escort.ini"])] }, MissionErrors.LinkValue,
            "lines"],
        [new SetMissionLink(new ScriptRef(Escort)) { Lines = [new RawEntry("script", [@"missions\act\patrol.ini"])] },
            MissionErrors.LinkValue, "lines"],
        [new SetMissionLink(new ScriptRef(SlotScript)) { Lines = [new RawEntry("script", [@"missions\m01a\m01a.ini"])] },
            MissionErrors.SlotScript, "script"],
        [new SetMissionLink(new ScriptRef(Rescue)) { Lines = [new RawEntry("script", [@"missions\low\rescue.ini"])], Index = 0 },
            MissionErrors.NotWholeFile, "script"],
        [new RemoveMissionLink(new ScriptRef(Patrol)), MissionErrors.NoLink, null!],
        [new RemoveMissionLink(new ScriptRef(Shared)), MissionErrors.LowerModLink, null!],
        [new RemoveMissionLink(new ScriptRef(Escort)) { Index = 0 }, MissionErrors.NoLink, "index"],
    ];

    [Theory]
    [MemberData(nameof(Refusals))]
    public void EachRefusalGivesItsReasonAndChangesNothing(MissionCommand command, string detail, string? field)
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var before = State(session);
        var revision = session.Revision;

        var result = session.Missions.Apply(command);

        Assert.Equal(EditStatus.Refused, result.Status);
        var error = Assert.Single(result.Errors);
        Assert.True((detail, field) == (error.Detail, error.Field), $"{error.Detail} {error.Field}: {error.Message}");
        Assert.Equal(before, State(session));
        Assert.Equal(revision, session.Revision);
    }

    [Fact]
    public void ARemoveRefusesALinkThatASetRefusesButTheLinkOfAScriptWithoutAFileGoesAndComesBack()
    {
        using var ws = Workspace(actList: """
            [OLMission]
            nickname = act_slot
            script = missions\m01a\m01a.ini
            first_window = after_m03
            start = launch
            base = li01_01_base

            [OLMission]
            nickname = act_rescue
            script = missions\low\rescue.ini
            first_window = after_m03
            start = launch
            base = li01_01_base

            [OLMission]
            nickname = act_gone
            script = missions\act\gone.ini
            first_window = after_m03
            start = launch
            base = li01_01_base
            """);
        var session = ws.Session("act");
        var before = State(session);

        var slot = Error(session, new RemoveMissionLink(new ScriptRef(SlotScript)));
        var lower = Error(session, new RemoveMissionLink(new ScriptRef(Rescue)));
        var inverse = Apply(session, new RemoveMissionLink(new ScriptRef(@"DATA\MISSIONS\ACT\gone.ini"))).Inverse!;

        Assert.Equal((MissionErrors.SlotScript, "script"), (slot.Detail, slot.Field));
        Assert.Equal((MissionErrors.NotWholeFile, "script"), (lower.Detail, lower.Field));
        Assert.Contains("text editor", slot.Message);
        Assert.Contains("text editor", lower.Message);
        Assert.Equal(2, List(session).Working.Count);
        Apply(session, MissionJson.ReadCommand(MissionJson.Write(inverse)));
        Assert.Equal(before, State(session));
    }

    [Fact]
    public void AChangeGivesANewNicknameToALinkWithTheNicknameOfAnEarlierLink()
    {
        using var ws = Workspace(actList: """
            [OLMission]
            nickname = my_escort
            script = missions\act\lone.ini
            first_window = after_m04
            start = launch
            base = li01_01_base

            [OLMission]
            nickname = my_escort
            script = missions\act\escort.ini
            first_window = after_m03
            start = launch
            base = li01_01_base
            """);
        var session = ws.Session("act");

        Apply(session, Launch(Escort));
        Apply(session, Launch(Lone));

        // The reader skips the second section, so its link gets a new nickname. The first link keeps its nickname.
        Assert.Equal("nickname = my_escort", Lines(session, 0)[0]);
        Assert.Equal("nickname = act_escort", Lines(session, 1)[0]);
    }

    /// <summary>The reader skips a link with a ',' in its nickname or with a nickname that is too long. A change of such
    /// a link gives it the nickname &lt;mod id&gt;_&lt;file name&gt;.</summary>
    [Theory]
    [InlineData("act,lone")]
    [InlineData("too_long")]
    public void AChangeGivesANewNicknameToALinkWithABadNickname(string nickname)
    {
        var bad = nickname == "too_long" ? "act_" + new string('x', MissionList.MaxNickname) : nickname;
        using var ws = Workspace(HandList.Replace("nickname = act_lone", "nickname = " + bad));
        var session = ws.Session("act");

        var result = session.Missions.Apply(Launch(Lone) with { FirstWindow = "after_m05" });

        Assert.Equal(EditStatus.Applied, result.Status);
        Assert.Equal(["nickname = act_lone", "first_window = after_m05"], Lines(session, 0).Where(l =>
            l.StartsWith("nickname", StringComparison.Ordinal) || l.StartsWith("first_window", StringComparison.Ordinal)));
        Assert.Equal("act_lone", session.Missions.Model(Lone).Analysis.Script.Link?.Nickname);
    }

    [Fact]
    public void TheRefusalsNameTheModTheSlotAndTheLoop()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");
        Apply(session, Launch(Patrol));
        Apply(session, Launch(Lone) with { After = [new ScriptRef(Patrol)] });
        Apply(session, Launch(Escort) with { After = [new ScriptRef(Lone)] });

        Assert.Contains("'low'", Error(session, Launch(Shared)).Message);
        Assert.Contains("story slot M01a", Error(session, new SetMissionLink(new ScriptRef(SlotScript))).Message);
        var loop = Error(session, Launch(Patrol) with { After = [new ScriptRef(Escort)] });
        Assert.Equal(MissionErrors.LinkLoop, loop.Detail);
        Assert.Contains("act_patrol_2 > act_escort > act_lone > act_patrol_2", loop.Message);
    }

    [Fact]
    public void AScriptPathThatTheGameCannotOpenRefusesWithTheReasonOfTheReader()
    {
        using var ws = Workspace(actList: null);
        var session = ws.Session("act");
        var path = @"DATA\MISSIONS\ACT\" + new string('a', 50) + ".ini";
        Apply(session, new CreateScript(path));

        var error = Error(session, Launch(path));

        Assert.Equal((MissionErrors.LinkValue, "script"), (error.Detail, error.Field));
        Assert.Contains("more than 59 characters", error.Message);
    }

    /// <summary>
    /// The commit check of a batch compares the link checks of the session too. A link to a base that does not exist
    /// gives the new error L02 in new_problems, and strict mode refuses it. The check reads the net result of the batch,
    /// so a batch that removes a link and the "after" line that waits for it has no new error. A transaction gets the
    /// same check.
    /// </summary>
    [Fact]
    public void TheCommitCheckComparesTheLinkChecksOfTheNetResult()
    {
        using var ws = Workspace(HandList + "\nafter = act_lone\n");
        var session = ws.Session("act");
        var nowhere = Launch(Patrol) with { Base = "zz_nowhere" };
        var before = State(session);

        var strict = session.Missions.Apply(new MissionBatch("Link", [nowhere]) { Options = MissionEditOptions.Strict });

        Assert.Equal((EditStatus.Refused, MissionErrors.NewErrors), (strict.Status, strict.Errors[0].Detail));
        Assert.Equal(before, State(session));

        var net = session.Missions.Apply(new MissionBatch("Unlink", [
            new RemoveMissionLink(new ScriptRef(Lone)), JobBoard(Escort) with { After = [] },
        ]) { Options = MissionEditOptions.Strict });
        var loose = Apply(session, nowhere);

        Assert.Equal(EditStatus.Applied, net.Status);
        Assert.DoesNotContain(net.NewProblems, p => p.Severity == DiagnosticSeverity.Error);
        Assert.Contains(loose.NewProblems, p => p.Rule == "L02");

        using (var transaction = session.Missions.Begin("Base"))
        {
            Assert.Equal(EditStatus.Applied, transaction.Apply(new MissionBatch("Base", [Launch(Patrol)])).Status);
            var committed = transaction.Commit();
            Assert.Contains(committed.FixedProblems, p => p.Rule == "L02");
        }
    }

    /// <summary>
    /// A remove of a link that another link waits for applies, also in strict mode (issue #112). Unity keeps a reference
    /// to a deleted object in the same way. The "after" line of the other link stays: the result names it in Missing,
    /// and the link checks give the error L04, which stops the save. One Undo gives the link back, and the line names a
    /// link again. Redo removes it again.
    /// </summary>
    [Fact]
    public void ARemoveOfALinkThatAnotherLinkWaitsForLeavesAMissingLineAndOneUndoGivesTheLinkBack()
    {
        using var ws = Workspace(HandList + "\nafter = act_lone\n");
        var session = ws.Session("act");
        var before = State(session);

        var result = session.Missions.Apply(new MissionBatch("Remove", [new RemoveMissionLink(new ScriptRef(Lone))])
        {
            Options = MissionEditOptions.Strict,
        });

        Assert.Equal(EditStatus.Applied, result.Status);
        var missing = Assert.Single(result.Missing);
        Assert.Equal($"sec:{ActList}#OLMission/my_escort", missing.Ref, ignoreCase: true);
        Assert.Equal(("after", true), (missing.Key, missing.BlocksSave));
        Assert.Contains("never starts the mission", missing.Consequence);
        Assert.Contains("after = act_lone", Lines(session, 0));
        Assert.Equal("L04", Assert.Single(result.NewProblems).Rule);
        var check = Assert.Single(Waits(session));
        Assert.Equal(("L04", DiagnosticSeverity.Error, "L04|my_escort|after|act_lone"),
            (check.Problem.Rule, check.Problem.Severity, check.Problem.Subject));
        Assert.Contains(session.SaveProblems(), p => p.Rule == "L04" && p.Severity == DiagnosticSeverity.Error);

        session.Undo();
        Assert.Equal(before, State(session));
        Assert.Empty(Waits(session));
        session.Redo();
        Assert.Equal(["nickname = my_escort"], List(session).Working.Select(s => $"nickname = {s.First()[0]}"));
        Assert.Single(Waits(session));
    }

    /// <summary>A delete of a linked script that another link waits for applies in strict mode too. Its link goes in the
    /// same step, and the line that waits for it shows "Missing". One Undo gives the script and the link back.</summary>
    [Fact]
    public void ADeleteOfALinkedScriptThatAnotherLinkWaitsForLeavesAMissingLine()
    {
        using var ws = Workspace(HandList + "\nafter = act_lone\n");
        var session = ws.Session("act");
        var before = State(session);

        var result = session.Missions.Apply(new MissionBatch("Delete", [new DeleteScript(new ScriptRef(Lone))])
        {
            Options = MissionEditOptions.Strict,
        });

        Assert.Equal(EditStatus.Applied, result.Status);
        Assert.Contains(new ResultDelete($"sec:{ActList}#OLMission/act_lone", DeleteReason.Cascade, "script"), result.Deletes);
        Assert.Equal($"sec:{ActList}#OLMission/my_escort", Assert.Single(result.Missing).Ref, ignoreCase: true);
        Assert.Single(Waits(session));
        session.Undo();
        Assert.Equal(before, State(session));
    }

    /// <summary>A line of the list of another mod that waits for the removed link shows "Missing" too. Its problem is a
    /// warning, because the active mod cannot change that list, so the line does not stop the save.</summary>
    [Fact]
    public void AMissingLineOfTheListOfAnotherModDoesNotStopTheSave()
    {
        using var ws = Workspace();
        File.WriteAllText(System.IO.Path.Combine(ws.ModFolder("low"), "files", "DATA", "MODS", "low", "ol_missions.ini"),
            LowList.Replace("nickname = low_rescue\n", "nickname = low_rescue\nafter = act_lone\n"));
        var session = ws.Session("act");
        Assert.Empty(Waits(session));

        var result = session.Missions.Apply(new MissionBatch("Remove", [new RemoveMissionLink(new ScriptRef(Lone))])
        {
            Options = MissionEditOptions.Strict,
        });

        Assert.Equal(EditStatus.Applied, result.Status);
        var missing = Assert.Single(result.Missing);
        Assert.Equal(@"sec:DATA\MODS\low\ol_missions.ini#OLMission/low_rescue", missing.Ref, ignoreCase: true);
        Assert.False(missing.BlocksSave);
        var check = Assert.Single(Waits(session));
        Assert.Equal(("low", DiagnosticSeverity.Warning), (check.Problem.Origin!.ModId, check.Problem.Severity));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Rule == "L04");
    }

    /// <summary>A line that names a link that the batch removes counts as a new error when the batch adds it. Only a line
    /// that was there before the batch shows "Missing" (decision D81).</summary>
    [Fact]
    public void ANewLineThatNamesARemovedLinkIsANewError()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var before = State(session);
        var wait = new SetMissionLink(new ScriptRef(Escort))
        {
            Lines = [.. Lines(session, 1).Select(l => l.Split(" = ", 2)).Select(p => new RawEntry(p[0], [p[1]])),
                new RawEntry("after", ["act_lone"])],
        };

        var result = session.Missions.Apply(new MissionBatch("Remove", [new RemoveMissionLink(new ScriptRef(Lone)), wait])
        {
            Options = MissionEditOptions.Strict,
        });

        Assert.Equal((EditStatus.Refused, MissionErrors.NewErrors), (result.Status, result.Errors[0].Detail));
        Assert.Contains("act_lone", result.Errors[0].Message);
        Assert.Equal(before, State(session));
    }

    /// <summary>
    /// The error L04 of a "Missing" line has the fix "Remove the line" (issue #112). The fix writes the lines of the
    /// link without the line, as the Mission link page does. It is one Undo step: Undo gives the line back, and Redo
    /// takes it away again. A fix of a problem that is gone refuses with FixNotFound.
    /// </summary>
    [Fact]
    public void TheFixOfAMissingLineRemovesTheLineInOneUndoStep()
    {
        using var ws = Workspace(HandList + "\nafter = act_lone\n");
        var session = ws.Session("act");
        Apply(session, new RemoveMissionLink(new ScriptRef(Lone)));
        var problem = Assert.Single(Waits(session)).Problem;
        var fixes = MissionFixes.OfLink(session.Missions.Links, "act", Escort, problem);
        var missing = State(session);

        Assert.Equal([("remove", "Remove the line")], fixes.Select(f => (f.Id, f.Label)));
        Assert.Empty(MissionFixes.OfLink(session.Missions.Links, "low", Escort, problem));
        var fix = new ApplyFix(new ScriptRef(Escort), problem.Subject!, "remove");
        var lines = Lines(session, 0);
        var revision = session.Revision;
        var result = Apply(session, fix);

        Assert.Equal(revision + 1, session.Revision);
        Assert.Equal(lines.Where(l => l != "after = act_lone"), Lines(session, 0));
        Assert.Contains(result.FixedProblems, p => p.Rule == "L04");
        Assert.Empty(Waits(session));
        session.Undo();
        Assert.Equal(missing, State(session));
        session.Redo();
        Assert.DoesNotContain("after = act_lone", Lines(session, 0));
        Assert.Equal(MissionErrors.FixNotFound, Error(session, fix).Detail);
    }

    /// <summary>
    /// A set with fields keeps a "Missing" line of "Missions done first" at its place when KeepMissing names it (issue
    /// #112). The Mission link page gives it. A set without it removes the line, as mission_set_link of an agent does.
    /// KeepMissing cannot add a line: a nickname that the link does not have, or that a link has, refuses with
    /// LinkValue. The JSON form keeps the lines.
    /// </summary>
    [Fact]
    public void ASetWithFieldsKeepsAMissingLineOnlyWhenKeepMissingNamesIt()
    {
        using var ws = Workspace(HandList + "\nafter = act_lone\nafter = low_rescue\n");
        var session = ws.Session("act");
        Apply(session, new RemoveMissionLink(new ScriptRef(Lone)));
        var set = JobBoard(Escort) with { KeepMissing = [new KeptAfterLine("act_lone", 0)] };

        Apply(session, set);

        Assert.Equal(["after = act_lone", "after = low_rescue"], Lines(session, 0).Where(l => l.StartsWith("after")));
        Assert.Single(Waits(session));
        var json = MissionJson.Write(set);
        Assert.Contains("\"keep_missing\"", json);
        Assert.Equal(json, MissionJson.Write(MissionJson.ReadCommand(json)));
        Assert.Equal(MissionErrors.LinkValue,
            Error(session, set with { KeepMissing = [new KeptAfterLine("act_other", 0)] }).Detail);
        Assert.Equal(MissionErrors.LinkValue,
            Error(session, set with { KeepMissing = [new KeptAfterLine("low_rescue", 0)] }).Detail);
        Apply(session, JobBoard(Escort));
        Assert.Equal(["after = low_rescue"], Lines(session, 0).Where(l => l.StartsWith("after")));
        Assert.Empty(Waits(session));
    }

    /// <summary>The problems of rule L04 of the link checks: the lines of "Missions done first" that name no
    /// link.</summary>
    private static IReadOnlyList<MissionLinkCheck> Waits(EditSession session) =>
        session.Missions.LinkChecks().Where(c => c.Problem.Rule == "L04").ToList();

    private static MissionEditResult Apply(EditSession session, MissionCommand command)
    {
        var result = session.Missions.Apply(command);
        Assert.True(result.Status == EditStatus.Applied, string.Join("\n", result.Errors.Select(e => $"{e.Detail}: {e.Message}")));
        return result;
    }

    private static EditError Error(EditSession session, MissionCommand command)
    {
        var result = session.Missions.Apply(command);
        Assert.Equal(EditStatus.Refused, result.Status);
        return Assert.Single(result.Errors);
    }

    internal static EditDocument List(EditSession session) => session.OpenDocument(ActList)!;

    /// <summary>The lines of a section of W of the list of the act mod as "key = value".</summary>
    internal static string[] Lines(EditSession session, int index) =>
        MissionLinkLists.ListSection(List(session).Working[index]).Lines.Select(l => $"{l.Key} = {l.Value}").ToArray();

    /// <summary>W of the list and of the scripts of the act mod, and the text of the mod.</summary>
    internal static string State(EditSession session) => string.Join("\n---\n",
        new[] { ActList, Escort, Patrol, Lone, Shared }.Select(path => session.OpenDocument(path) is { State.Exists: true } d
                ? path + "\n" + string.Join("\n", d.Working.Select(s =>
                    $"[{s.Name}]\n" + string.Join("\n", s.Select(e => $"{e.Name} = {string.Join(", ", MissionValues.TextsOf(e))}"))))
                : path + " none")
            .Append(string.Join("\n", session.CurrentText.Strings.Select(p => $"{p.Key} = {p.Value}")))
            .Append(string.Join("\n", session.CurrentText.Infocards.Select(p => $"{p.Key} = {p.Value}"))));

    // A workspace with the mods low and act. The act mod has the list text, or no list.
    internal static TestWorkspace Workspace(string? actList = HandList)
    {
        var ws = new TestWorkspace();
        ws.WriteBase(SlotScript, Story);
        // The base of the links, so the link checks find it.
        LinkCheckData.WriteLinkBase(ws);
        ws.Mod("low", new Dictionary<string, string>
        {
            [@"files\DATA\MODS\low\ol_missions.ini"] = LowList,
            [@"files\" + Rescue] = Story,
        });
        var act = new Dictionary<string, string>
        {
            [@"files\" + Escort] = Story,
            [@"files\" + Patrol] = Story,
            [@"files\" + Shared] = Story,
            [@"files\" + Lone] = Story,
            ["strings.json"] = """
                { "strings": { "my_escort_text": "Escort" }, "infocards": { "my_escort_briefing": "<RDL/>" } }
                """,
        };
        if (actList != null)
            act[@"files\" + ActList] = actList;
        ws.Mod("act", act);
        ws.WriteProfile("low", "act");
        return ws;
    }
}
