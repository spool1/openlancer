using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Editor.Missions;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The story order of the mission scripts and the link texts: each story mission, the story windows before the story
/// missions that end them with the new missions of each window, the window after the story and the scripts without a
/// link. The Missions tab and the agent tools show the same order.
/// </summary>
public sealed class MissionStoryOrderTests
{
    private const string Slot = @"DATA\MISSIONS\M01A\m01a.ini";
    private const string ListPath = @"DATA\MODS\act\ol_missions.ini";

    [Fact]
    public void EachWindowComesBeforeTheStoryMissionThatEndsItAndASlotWithNoWindowAfterItHasNone()
    {
        var parts = MissionStoryOrder.Parts(Run(""));

        Assert.Equal(
        [
            "Mission 1", "Free time after Mission 1 (stage 5)", "Mission 2", "Free time after Mission 2 (stage 9)",
            "Mission 3", "Free time after Mission 3 (stage 12)", "Mission 4", "Free time after Mission 4 (stage 15)",
            "Mission 5", "Free time after Mission 5 (stage 18)", "Mission 6", "Mission 7",
            "Free time after Mission 7 (stage 24)", "Mission 8", "Free time after Mission 8 (stage 27)", "Mission 9",
            "Mission 10", "Mission 11", "Mission 12", "Mission 13", "After the story (stage 42)",
        ], parts.Select(p => p.Title));
        Assert.Equal(["M01a", "M01b"], parts[0].Scripts.Select(s => s.Slot!.Slot));
        Assert.All(parts.Where(p => p.Kind == StoryOrderKind.Mission),
            p => Assert.All(p.Scripts, s => Assert.NotNull(s.Slot)));
        Assert.All(parts.Where(p => p.Kind == StoryOrderKind.Window), p => Assert.Empty(p.Scripts));
        Assert.Equal(MissionListLinks.Windows, parts.Where(p => p.Kind == StoryOrderKind.Window).Select(p => p.Window));
        Assert.Contains("grows by 3,500 credits. Then it starts Mission 2.", parts[1].Tooltip);
        Assert.Contains("stays open", parts[^1].Tooltip);
        Assert.Contains("M01a and M01b", parts[0].Tooltip);
        // The run has no script without a slot, so the part "Not linked" does not come.
        Assert.DoesNotContain(parts, p => p.Kind == StoryOrderKind.NotLinked);
    }

    [Fact]
    public void ANewMissionShowsInItsFirstWindowAndItsTextNamesTheLastWindow()
    {
        var result = Run(LinkCheckData.Section("act_long", @"missions\act\long.ini", "first_window = after_m03",
                             "last_window = after_m07") +
                         LinkCheckData.Section("act_late", @"missions\act\late.ini", "first_window = after_story"),
            Script("long"), Script("late"));
        var parts = MissionStoryOrder.Parts(result);
        var ranged = result.Scripts.Single(s => s.Link?.Nickname == "act_long");

        Assert.Equal(["long"], Names(Part(parts, "Free time after Mission 3 (stage 12)")));
        Assert.Equal(["late"], Names(Part(parts, "After the story (stage 42)")));
        Assert.Empty(Part(parts, "Free time after Mission 7 (stage 24)").Scripts);
        Assert.Equal("After Mission 3 to after Mission 7: At a launch from li01_01_base, after 3 s",
            MissionStoryOrder.LinkText(ranged, result.Links));
        Assert.Equal("After the story: At a launch from Planet Manhattan, after 3 s",
            MissionStoryOrder.LinkText(result.Scripts.Single(s => s.Link?.Nickname == "act_late"), result.Links, Manhattan));
        var tooltip = MissionStoryOrder.LinkTooltip(ranged, result.Links, Manhattan);
        Assert.Contains("the mission act_long", tooltip);
        Assert.Contains("Windows: After Mission 3 (stage 12) to after Mission 7 (stage 24).", tooltip);
        Assert.Contains("Start: 3 s after the player launches from Planet Manhattan (li01_01_base).", tooltip);
        // A base without a name shows its nickname once.
        Assert.Contains("Start: 3 s after the player launches from li01_01_base.",
            MissionStoryOrder.LinkTooltip(ranged, result.Links));
        Assert.Equal(("At a launch, after 3 s", "li01_01_base"),
            (MissionStoryOrder.StartRuleText(ranged.Link!), MissionStoryOrder.BaseText("li01_01_base", null)));
    }

    [Fact]
    public void TheScriptsWithoutALinkComeLastInTheGroupNotLinked()
    {
        var result = Run(LinkCheckData.Section("act_good", @"missions\act\good.ini") +
                         LinkCheckData.Section("act_skipped", @"missions\act\skipped.ini", "start = boat"),
            Script("good"), Script("test"), Script("skipped"));
        var parts = MissionStoryOrder.Parts(result);
        var skipped = result.Scripts.Single(s => Name(s) == "skipped");

        Assert.Equal(StoryOrderKind.NotLinked, parts[^1].Kind);
        Assert.Equal(MissionStoryOrder.NotLinked, parts[^1].Title);
        Assert.Equal(["skipped", "test"], Names(parts[^1]));
        Assert.Equal(MissionStoryOrder.NotLinked, MissionStoryOrder.LinkText(skipped, result.Links));
        Assert.Contains("skips the link", MissionStoryOrder.LinkTooltip(skipped, result.Links));
        Assert.Contains("never starts it",
            MissionStoryOrder.LinkTooltip(result.Scripts.Single(s => Name(s) == "test"), result.Links));
        Assert.Equal(["good"], Names(Part(parts, "Free time after Mission 3 (stage 12)")));
    }

    /// <summary>In a window, a mission comes after the missions that it waits for, also when its link comes first in
    /// the list. A loop does not stop the order: the order of the links breaks it.</summary>
    [Fact]
    public void AChainOfMissionsDoneFirstReadsFromTopToBottom()
    {
        var result = Run(LinkCheckData.Section("act_c", @"missions\act\c.ini", "after = act_b") +
                         LinkCheckData.Section("act_b", @"missions\act\b.ini", "after = act_a") +
                         LinkCheckData.Section("act_a", @"missions\act\a.ini") +
                         LinkCheckData.Section("act_y", @"missions\act\y.ini", "after = act_x") +
                         LinkCheckData.Section("act_x", @"missions\act\x.ini", "after = act_y"),
            Script("a"), Script("b"), Script("c"), Script("x"), Script("y"));
        var window = Part(MissionStoryOrder.Parts(result), "Free time after Mission 3 (stage 12)");

        Assert.Equal(["a", "b", "c", "x", "y"], Names(window));
        Assert.Contains("Missions done first: act_b.",
            MissionStoryOrder.LinkTooltip(window.Scripts[2], result.Links));
    }

    /// <summary>The start text of the cell and the start line of its tooltip tell the start in the same way.</summary>
    [Theory]
    [InlineData("At a launch from Planet Manhattan", "Start: when the player launches from Planet Manhattan",
        "delay = 0")]
    [InlineData("At a launch from Planet Manhattan, after 2.5 s",
        "Start: 2.5 s after the player launches from Planet Manhattan", "delay = 2.5")]
    [InlineData("On the job board of Planet Manhattan", "Start: the job board of Planet Manhattan", "start = jobboard",
        "offer_title = 1", "offer_text = 2", "offer_briefing = 3", "offer_icon = 2")]
    public void TheStartTextSaysHowTheMissionStarts(string text, string tooltip, params string[] lines)
    {
        var result = Run(LinkCheckData.Section("act_good", @"missions\act\good.ini", lines), Script("good"));
        var script = result.Scripts.Single(s => s.Link != null);
        var link = script.Link!;

        Assert.Equal(text, MissionStoryOrder.StartText(link, Manhattan));
        Assert.Equal("After Mission 3 or later", MissionStoryOrder.WindowsText(link));
        Assert.Contains(tooltip, MissionStoryOrder.LinkTooltip(script, result.Links, Manhattan));
    }

    [Fact]
    public void ASlotScriptShowsItsSlot()
    {
        var script = Run("").Scripts[0];

        Assert.Equal("Story slot M01a", MissionStoryOrder.LinkText(script, MissionListLinks.Empty));
        Assert.Contains("needs no link", MissionStoryOrder.LinkTooltip(script, MissionListLinks.Empty));
    }

    /// <summary>An edit of a list gives the result the links now, without a new run. So the column Link and the story
    /// order show the new link at once, and an Undo takes it away.</summary>
    [Fact]
    public void ALinkEditShowsInTheStoryOrderWithoutANewRun()
    {
        using var ws = LinkCheckData.Workspace(LinkCheckData.GoodLink);
        var session = ws.Session("act");
        var changes = new List<MissionScriptsChange>();
        session.Missions.ScriptsChanged += changes.Add;
        var run = MissionRun.Execute(session.Missions.RunInputs());
        Assert.Contains(LinkCheckData.Unlinked, NotLinked(run), VfsPath.Comparer);

        var set = new SetMissionLink(new ScriptRef(LinkCheckData.Unlinked))
        {
            FirstWindow = "after_m05", Start = "launch", Base = "li01_01_base",
        };
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(set).Status);
        var linked = MissionWorkspace.AfterChange(run, changes[^1], session.Missions)!;

        Assert.DoesNotContain(LinkCheckData.Unlinked, NotLinked(linked), VfsPath.Comparer);
        Assert.Contains(LinkCheckData.Unlinked,
            Part(MissionStoryOrder.Parts(linked), "Free time after Mission 5 (stage 18)").Scripts.Select(s => s.Path),
            VfsPath.Comparer);
        Assert.Equal("After Mission 5 or later: At a launch from li01_01_base, after 3 s",
            MissionSummary.Rows(linked, showBaseGame: false)
                .Single(r => VfsPath.Comparer.Equals(r.Script.Path, LinkCheckData.Unlinked)).Link);

        session.Undo();
        var undone = MissionWorkspace.AfterChange(linked, changes[^1], session.Missions)!;
        Assert.Contains(LinkCheckData.Unlinked, NotLinked(undone), VfsPath.Comparer);

        static IEnumerable<string> NotLinked(MissionRunResult result) =>
            MissionStoryOrder.Parts(result).Single(p => p.Kind == StoryOrderKind.NotLinked).Scripts.Select(s => s.Path);
    }

    /// <summary>A remove of a link that another link waits for shows "Missing" in the column Link of the other script
    /// and in its tooltip at once (issue #112). An Undo takes the mark away.</summary>
    [Fact]
    public void ARemovedLinkShowsAsMissingInTheColumnLinkOfTheLinkThatWaitsForIt()
    {
        using var ws = LinkCheckData.Workspace(LinkCheckData.Link("after = act_plain") + LinkCheckData.PlainLink());
        var session = ws.Session("act");
        var changes = new List<MissionScriptsChange>();
        session.Missions.ScriptsChanged += changes.Add;
        var run = MissionRun.Execute(session.Missions.RunInputs());

        Assert.Equal(EditStatus.Applied,
            session.Missions.Apply(new RemoveMissionLink(new ScriptRef(LinkCheckData.Plain))).Status);
        var removed = MissionWorkspace.AfterChange(run, changes[^1], session.Missions)!;
        var good = removed.Scripts.Single(s => VfsPath.Comparer.Equals(s.Path, LinkCheckData.Good));

        Assert.Equal("After Mission 3 or later: At a launch from li01_01_base, after 3 s (Missing: act_plain)",
            Row(removed).Link);
        Assert.Equal(["act_plain"], MissionStoryOrder.MissingAfter(good.Link!, removed.Links));
        var tooltip = MissionStoryOrder.LinkTooltip(good, removed.Links);
        Assert.Contains("Missions done first: act_plain.", tooltip);
        Assert.Contains("Missing: act_plain. No link has this nickname, so the game never starts this mission.", tooltip);

        session.Undo();
        var undone = MissionWorkspace.AfterChange(removed, changes[^1], session.Missions)!;
        Assert.Equal("After Mission 3 or later: At a launch from li01_01_base, after 3 s", Row(undone).Link);
        Assert.DoesNotContain("Missing", MissionStoryOrder.LinkTooltip(
            undone.Scripts.Single(s => VfsPath.Comparer.Equals(s.Path, LinkCheckData.Good)), undone.Links));

        static MissionRow Row(MissionRunResult result) => MissionSummary.Rows(result, showBaseGame: false)
            .Single(r => VfsPath.Comparer.Equals(r.Script.Path, LinkCheckData.Good));
    }

    /// <summary>A list edit while a run runs shows when the run ends: the result takes the links and the link checks of
    /// the session now.</summary>
    [Fact]
    public void ALinkEditWhileARunRunsShowsWhenTheRunEnds()
    {
        using var ws = LinkCheckData.Workspace(LinkCheckData.GoodLink);
        var session = ws.Session("act");
        var run = MissionRun.Execute(session.Missions.RunInputs());

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new SetMissionLink(new ScriptRef(LinkCheckData.Unlinked))
        {
            FirstWindow = "after_m05", Start = "launch", Base = "li99_99_base",
        }).Status);
        var shown = MissionWorkspace.AfterRun(run, session.Missions);

        Assert.Contains(LinkCheckData.Unlinked,
            Part(MissionStoryOrder.Parts(shown), "Free time after Mission 5 (stage 18)").Scripts.Select(s => s.Path),
            VfsPath.Comparer);
        Assert.Empty(run.LinkChecks);
        Assert.Equal(["L02"], shown.LinkChecks.Select(c => c.Problem.Rule));
    }

    /// <summary>The name of li01_01_base in the game data of the tests.</summary>
    internal static string? Manhattan(string nickname) => nickname == "li01_01_base" ? "Planet Manhattan" : null;

    internal static string Script(string name) => $@"DATA\MISSIONS\ACT\{name}.ini";

    /// <summary>A run over a folder with the slot script M01a, the scripts and the list of the mod act.</summary>
    internal static MissionRunResult Run(string list, params string[] scripts)
    {
        using var folder = new MissionFolder();
        folder.Write(Slot, Story);
        foreach (var script in scripts)
            folder.Write(script, Story);
        if (list.Length > 0)
            folder.Write(ListPath, list);
        return MissionRun.Execute(folder.Inputs() with
        {
            Links = MissionListLinks.Read(folder.Files(), folder.FreelancerIni()),
        });
    }

    private static StoryOrderPart Part(IReadOnlyList<StoryOrderPart> parts, string title) =>
        parts.Single(p => p.Title == title);

    private static string Name(MissionScriptInfo script) =>
        script.Path[(script.Path.LastIndexOf('\\') + 1)..^".ini".Length];

    private static List<string> Names(StoryOrderPart part) => part.Scripts.Select(Name).ToList();
}
