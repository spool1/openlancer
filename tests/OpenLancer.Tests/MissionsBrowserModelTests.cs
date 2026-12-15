using System.Linq;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Mods;
using OpenLancer.Editor.Missions;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The model of the Missions tab (section 5 of the M6a design): the columns, and the results that it keeps between
/// frames. <see cref="MissionSummaryTests"/> checks the queries that make them.
/// </summary>
public sealed class MissionsBrowserModelTests
{
    private const string Script = @"DATA\MISSIONS\M01A\m01a.ini";

    [Fact]
    public void TheModelKeepsItsRowsUntilTheRunOrTheToggleChanges()
    {
        using var folder = new MissionFolder();
        folder.Write(Script, Story);
        var result = MissionRun.Execute(folder.Inputs());
        var model = new MissionsBrowserModel();

        var rows = model.Rows(result, showBaseGame: false);

        Assert.Same(rows, model.Rows(result, showBaseGame: false));
        Assert.NotSame(rows, model.Rows(result, showBaseGame: true));
        var again = MissionRun.Execute(folder.Inputs());
        Assert.NotSame(model.Rows(again, showBaseGame: true), model.Rows(result, showBaseGame: true));
    }

    [Fact]
    public void TheModelKeepsTheSearchMatchesAndTheBundleOfARun()
    {
        using var folder = new MissionFolder();
        folder.Write(Script, Story);
        var result = MissionRun.Execute(folder.Inputs());
        var analysis = result.Of(Script)!;
        var model = new MissionsBrowserModel();

        var matches = model.MatchingTriggers(result, analysis, "succeed");

        Assert.Equal(["t_end"], matches.Select(t => t.Nickname));
        Assert.Same(matches, model.MatchingTriggers(result, analysis, "succeed"));
        Assert.Empty(model.MatchingTriggers(result, analysis, "nothing_here"));
        Assert.True(model.Matches(result, model.Rows(result, false)[0], "succeed"));
        Assert.Same(model.Bundle(result, analysis, null), model.Bundle(result, analysis, null));
        Assert.Contains("M01a", model.Rows(result, false).Select(r => r.Slot));

        model.Reset();
        Assert.NotSame(matches, model.MatchingTriggers(result, analysis, "succeed"));
    }

    /// <summary>With the comm lines of W, the bundle counts the comm lines that the game plays without audio. The model
    /// keeps the rows for the same comm lines, and a new object of the comm lines (a new revision of W) gives new
    /// rows.</summary>
    [Fact]
    public void TheBundleCountsTheLinesWithoutAudioOfTheCommLinesOfW()
    {
        using var ws = VoicePageTests.Workspace();
        var session = MissionAudioTests.Session(ws);
        using var folder = new MissionFolder();
        folder.Write(Script, MissionAudioTests.Script);
        var result = MissionRun.Execute(folder.Inputs());
        var analysis = result.Of(Script)!;
        var model = new MissionsBrowserModel();
        var audio = new MissionAudio(session);
        string VoiceLines(System.Collections.Generic.IReadOnlyList<MissionBundleRow> rows) =>
            rows.Single(r => r.Name == "Voice lines").Value;

        var rows = model.Bundle(result, analysis, audio);

        // low_line has no audio, and the ship talks with a voice that has no pilot_line.
        Assert.EndsWith(", 2 without audio", VoiceLines(rows));
        Assert.Same(rows, model.Bundle(result, analysis, audio));
        var again = model.Bundle(result, analysis, new MissionAudio(session));
        Assert.NotSame(rows, again);
        Assert.Equal(VoiceLines(rows), VoiceLines(again));
        Assert.DoesNotContain("without audio", VoiceLines(model.Bundle(result, analysis, null)));
    }

    /// <summary>A base-game problem is a warning (decision D410), so only the Warnings column has a hidden count.</summary>
    [Fact]
    public void OnlyTheWarningsColumnNamesTheHiddenCount()
    {
        var columns = MissionsBrowserModel.Columns.ToDictionary(c => c.Name, c => c.Tooltip);

        Assert.DoesNotContain("brackets", columns["Errors"]);
        Assert.Contains("brackets", columns["Warnings"]);
        Assert.Equal("OpenLancer", MissionsBrowserModel.Columns[MissionsBrowserModel.OpenLancerColumn].Name);
    }

    /// <summary>The column Link comes after the script. The OpenLancer column stays last, so the tab can leave it out
    /// for a mod whose targets have no OpenLancer.</summary>
    [Fact]
    public void TheColumnLinkComesAfterTheScriptAndTheOpenLancerColumnStaysLast()
    {
        Assert.Equal(["Slot", "Mission script", "Link"], MissionsBrowserModel.Columns.Take(3).Select(c => c.Name));
        Assert.Contains("Not linked", MissionsBrowserModel.Columns[2].Tooltip);
        Assert.Equal(MissionsBrowserModel.OpenLancerColumn, MissionsBrowserModel.Columns.Count - 1);
    }

    /// <summary>Without a search and a filter, the story order shows each story window, also a window without new
    /// missions. A search or a filter shows only the parts with a row that matches. The rows are the rows of the
    /// model.</summary>
    [Fact]
    public void TheStoryOrderShowsEachWindowUntilASearchOrAFilterHidesItsRows()
    {
        var result = MissionStoryOrderTests.Run(LinkCheckData.Section("act_good", @"missions\act\good.ini"),
            MissionStoryOrderTests.Script("good"), MissionStoryOrderTests.Script("test"));
        var model = new MissionsBrowserModel();
        var rows = model.Rows(result, showBaseGame: false);

        var all = model.StoryOrder(result, showBaseGame: false, _ => true, filtered: false);
        var linked = model.StoryOrder(result, showBaseGame: false, r => r.Script.Link != null, filtered: true);
        var everyRow = model.StoryOrder(result, showBaseGame: false, _ => true, filtered: true);

        Assert.Equal(MissionListLinks.Windows.Count, all.Count(p => p.Part.Kind == StoryOrderKind.Window));
        Assert.Equal(StoryOrderKind.NotLinked, all[^1].Part.Kind);
        Assert.Same(rows[^1], Assert.Single(all[^1].Rows));
        Assert.Equal(rows.Count, all.Sum(p => p.Rows.Count));
        var window = Assert.Single(linked);
        Assert.Equal("Free time after Mission 3 (stage 12)", window.Part.Title);
        Assert.Equal("After Mission 3 or later: At a launch from li01_01_base, after 3 s",
            Assert.Single(window.Rows).Link);
        Assert.Equal(["Free time after Mission 3 (stage 12)"],
            everyRow.Where(p => p.Part.Kind == StoryOrderKind.Window).Select(p => p.Part.Title));
        Assert.Equal(rows.Count, everyRow.Sum(p => p.Rows.Count));
    }

    /// <summary>The rows keep the base names of the link texts until the names version changes. So a new name of a base
    /// shows at once in the column Link and in the story order, before the next run of the mission checks.</summary>
    [Fact]
    public void ANewNamesVersionMakesTheLinkTextsWithTheNewBaseName()
    {
        var result = MissionStoryOrderTests.Run(LinkCheckData.Section("act_good", @"missions\act\good.ini"),
            MissionStoryOrderTests.Script("good"));
        var model = new MissionsBrowserModel();
        var name = "Base A";
        string? BaseName(string nickname) => name;

        var before = model.Rows(result, showBaseGame: false, BaseName, namesVersion: 1).Single(r => r.Script.Link != null);
        name = "Base B";
        var same = model.Rows(result, showBaseGame: false, BaseName, namesVersion: 1).Single(r => r.Script.Link != null);
        var after = model.Rows(result, showBaseGame: false, BaseName, namesVersion: 2).Single(r => r.Script.Link != null);
        var story = model.StoryOrder(result, showBaseGame: false, r => r.Script.Link != null, filtered: true, BaseName,
            namesVersion: 3);

        Assert.Equal("After Mission 3 or later: At a launch from Base A, after 3 s", before.Link);
        Assert.Same(before, same);
        Assert.Equal("After Mission 3 or later: At a launch from Base B, after 3 s", after.Link);
        name = "Base C";
        Assert.Equal("After Mission 3 or later: At a launch from Base B, after 3 s",
            Assert.Single(Assert.Single(story).Rows).Link);
        Assert.Equal("After Mission 3 or later: At a launch from Base C, after 3 s",
            Assert.Single(Assert.Single(model.StoryOrder(result, showBaseGame: false, r => r.Script.Link != null,
                filtered: true, BaseName, namesVersion: 4)).Rows).Link);
    }

    /// <summary>
    /// The item "Link to the story..." of the row menu and the chip "Link: {state}" of the Mission tab select the link of
    /// the script, so the Inspector shows the Mission link page. The item is off on the row of a story slot and gives
    /// the reason, and the script of a story slot has no chip. The chip names the windows of the link, or "Not
    /// linked".
    /// </summary>
    [Fact]
    public void TheRowMenuAndTheChipShowTheMissionLinkPageOfANewMission()
    {
        using var ws = LinkCheckData.Workspace(LinkCheckData.GoodLink);
        var result = MissionRun.Execute(ws.Session("act").Missions.RunInputs());
        var page = MissionRef.LinkOf(LinkCheckData.Good);

        var item = MissionLinkWays.MenuItem(Info(result, LinkCheckData.Good), read: true);
        Assert.Equal((MissionLinkWays.MenuLabel, null, MissionLinkWays.MenuTip, page),
            (item.Text, item.Reason, item.Tooltip, item.Page));
        Assert.Equal(MissionItemKind.Link, item.Page.Kind);
        // A run keeps the selection, so the Inspector keeps the page.
        Assert.Equal(page, MissionWorkspace.Valid(result, item.Page));
        Assert.Null(MissionLinkWays.MenuItem(Info(result, LinkCheckData.Unlinked), read: true).Reason);
        Assert.Equal(MissionLinkWays.SlotReason("M01a"), MissionLinkWays.MenuItem(Info(result, Script), read: true).Reason);
        Assert.Equal(MissionLinkWays.NotReadReason,
            MissionLinkWays.MenuItem(Info(result, LinkCheckData.Unlinked), read: false).Reason);

        var chip = MissionLinkWays.Chip(result, LinkCheckData.Good, MissionStoryOrderTests.Manhattan)!;
        Assert.Equal(("Link: After Mission 3 or later", page, 0), (chip.Text, chip.Page, chip.Errors));
        Assert.Contains("Start: 3 s after the player launches from Planet Manhattan (li01_01_base).", chip.Tooltip);
        Assert.EndsWith($"\n{MissionLinkWays.ChipClick}", chip.Tooltip);
        Assert.True(MissionLinkPageModel.Of(chip.Page.Script, new LinkPageContext(result) { ActiveMod = "act" }).Linked);
        var unlinked = MissionLinkWays.Chip(result, LinkCheckData.Unlinked)!;
        Assert.Equal(("Link: Not linked", MissionRef.LinkOf(LinkCheckData.Unlinked)), (unlinked.Text, unlinked.Page));
        Assert.Null(MissionLinkWays.Chip(result, Script));
    }

    /// <summary>The chip counts the errors of the link checks of its script: the errors of its section in the mission
    /// list and the errors of the script rules. A warning does not count.</summary>
    [Fact]
    public void TheChipCountsTheErrorsOfTheLinkChecks()
    {
        using var ws = LinkCheckData.Workspace(LinkCheckData.Link("base = li99_99_base") +
                                               LinkCheckData.Section("act_save", @"missions\act\save.ini") +
                                               LinkCheckData.PlainLink());
        var result = MissionRun.Execute(ws.Session("act").Missions.RunInputs());

        Assert.Equal(1, MissionLinkWays.Chip(result, LinkCheckData.Good)!.Errors);
        Assert.Equal(1, MissionLinkWays.Chip(result, LinkCheckData.SaveAtAccept)!.Errors);
        Assert.Equal(0, MissionLinkWays.Chip(result, LinkCheckData.Plain)!.Errors);
        Assert.Equal(0, MissionLinkWays.Chip(result, LinkCheckData.Unlinked)!.Errors);
        Assert.Equal("The link has an error. The Mission link page shows each error at its field.",
            MissionLinkWays.ErrorsTip(1));
        Assert.StartsWith("The link has 2 errors.", MissionLinkWays.ErrorsTip(2));
    }

    /// <summary>The texts of the ways to the Mission link page pass the STE lint.</summary>
    [Fact]
    public void TheTextsOfTheWaysToTheLinkPagePassTheSteLint()
    {
        string[] texts =
        [
            MissionLinkWays.MenuTip, MissionLinkWays.NotReadReason, MissionLinkWays.ChipClick,
            MissionLinkWays.SlotReason("M01a"), MissionLinkWays.ErrorsTip(1), MissionLinkWays.ErrorsTip(3),
        ];

        Assert.Empty(texts.SelectMany(t => SteLint.Problems(t)));
    }

    private static MissionScriptInfo Info(MissionRunResult result, string path) =>
        result.Scripts.Single(s => VfsPath.Comparer.Equals(s.Path, path));

    [Fact]
    public void ABundleTooltipSaysWhatADoubleClickDoes()
    {
        var script = new MissionBundleRow("Script", "x.ini", "The mission script.", MissionBundleAction.OpenMission, ["x.ini"]);
        var clips = new MissionBundleRow("Space cutscenes", "2 files", "a.thn\nb.thn", MissionBundleAction.OpenCutscene,
            ["a.thn", "b.thn"]);
        var news = new MissionBundleRow("News and rumors", "0 news items, 0 rumors", "Where the items are.",
            MissionBundleAction.None, []);

        Assert.Equal("The mission script.\nDouble-click to open the mission.", MissionsBrowser.BundleTooltip(script));
        Assert.EndsWith("Double-click to open the first file in the Cutscene tab. Right-click to pick a file.",
            MissionsBrowser.BundleTooltip(clips));
        Assert.Equal("Where the items are.", MissionsBrowser.BundleTooltip(news));
    }

    [Fact]
    public void TheOpenLancerColumnHidesForAModWhoseTargetsHaveNoOpenLancer()
    {
        using var ws = new TestWorkspace();
        ws.WriteBase(Script, Story);
        ws.Mod("data", []);
        System.IO.File.WriteAllText(System.IO.Path.Combine(ws.ModFolder("data"), ModManifest.FileName),
            """{ "id": "data", "formatVersion": 2, "tier": 1, "targets": [ "vanilla-1.1" ] }""");
        ws.Mod("all", []);
        ws.WriteProfile("data", "all");

        using (var session = ws.Session("data"))
        {
            Assert.True(session.HidesOpenLancer);
            Assert.False(session.MissionInputs(FullCoverage.Instance).Options.TargetsOpenLancer);
        }
        using (var session = ws.Session("all"))
        {
            Assert.False(session.HidesOpenLancer);
            Assert.True(session.MissionInputs(FullCoverage.Instance).Options.TargetsOpenLancer);
        }
        using (var session = ws.Session(null))
            Assert.False(session.HidesOpenLancer);
    }
}
