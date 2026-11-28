using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The delete of a base that the active mod adds (section C.5 of the bases design, decision D81). Also the delete of a
/// character of such a base. The base is a new base Ol01_05_Base from the station of <see cref="BaseWorkspace"/>. It has
/// a station, a copy of a room file, its bar data, its news and its market. The data is made up.
/// </summary>
public sealed class BasePlansDeleteTests
{
    internal const string New = "Ol01_05_Base";
    internal static readonly string NewFile = ContentPaths.NewBaseFile("act", New);
    internal static readonly string RoomCopy = ContentPaths.NewRoomFile("act", New, "Deck");
    internal static readonly SectionRef Entry = new(BaseWorkspace.UniversePath, new SectionIdentity("Base", New));
    internal static readonly SectionRef Station = new(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "ol01_station_1"));

    /// <summary>The files of W that a base changes, to compare two states.</summary>
    internal static readonly string[] Paths =
    [
        BaseWorkspace.UniversePath, BaseWorkspace.MBasesPath, BaseWorkspace.NewsPath, BaseWorkspace.Ol01Path,
        BaseWorkspace.MiscMarketPath, BaseWorkspace.CommodityMarketPath, BaseWorkspace.ShipMarketPath,
    ];

    /// <summary>Makes Ol01_05_Base with a station. With <paramref name="deckOnly"/>, the base keeps only the deck, so its
    /// deck gets a copy of its room file, and the trader is its only character. Else it keeps the deck and the bar with
    /// the bartender, the trader and one character of the crowd.</summary>
    internal static BasePlan CreateHarbor(EditSession session, bool deckOnly = true)
    {
        var plan = BasePlans.Create(session, new BaseSpec(New, "Ol01", BaseWorkspace.Station, "Harbor Rock")
        {
            Dock = new DockSpec { Position = new Vector3(5000, 0, -3000) },
            Info = "A rock with a harbor.",
            Rooms = deckOnly ? ["Deck"] : null,
            Text = BasePlansCreateTests.Texts(session),
        });
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
        return plan;
    }

    /// <summary>The state of the files of W that a base changes, and of the files of the base.</summary>
    internal static List<string> State(EditSession session, params string[] files) =>
        [.. Paths.Concat(files).Select(p => BasePlansCreateTests.Dump(session, p))];

    internal static string? Text(EditSession session, StringKind kind, string key) =>
        session.Text(new StringPlaceholder(kind, key));

    /// <summary>Checks that each text of a plan is STE.</summary>
    internal static void AssertSte(EditPlan plan)
    {
        foreach (var text in plan.Warnings.Concat(plan.Refusals).Select(d => d.Message).Concat(plan.Fixes.Select(f => f.Text)))
            Assert.True(SteLint.Problems(text).Count == 0, $"{text}: {string.Join(", ", SteLint.Problems(text))}");
    }

    private static bool Exists(EditSession session, string path) => session.OpenDocument(path)?.State.Exists == true;

    /// <summary>
    /// The delete removes the [Base], the base file, the copy of the room file and the [MBase] with its children. The
    /// [BaseGood] sections and the news items of the base go too. The station stays without its dock_with and base lines. The
    /// name text stays, because the station shows it. The name text of the trader goes. The plan always asks.
    /// </summary>
    [Fact]
    public void ADeleteRemovesTheBaseWithItsFilesBarDataMarketAndNews()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        var create = CreateHarbor(session);
        var mbase = create.MBase!;
        Assert.NotNull(Text(session, StringKind.String, "ol01_05_base_trader.individual_name"));

        var plan = BasePlans.Delete(session, ["ol01_05_base"]);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.True(plan.NeedsConfirmation);
        Assert.Equal("Delete base Ol01_05_Base", plan.Label);
        Assert.Equal((Entry, DeleteReason.Target), (plan.Deletes[0].Section, plan.Deletes[0].Why));
        Assert.Contains(plan.Deletes, d => d.Section.Equals(mbase) && d.Cause == "nickname = Ol01_05_Base" && d.Children == 4);
        Assert.Equal(2, plan.Deletes.Count(d => d.Section.Id.Type == "BaseGood" && d.Cause == "base = Ol01_05_Base"));
        Assert.Equal(2, plan.Deletes.Count(d => d.Section.Id.Type == "NewsItem"));
        Assert.Equal([NewFile, RoomCopy], plan.RemovedFiles);
        Assert.Equal(["ol01.ini: the 'base' line of ol01_station_1", "ol01.ini: the 'dock_with' line of ol01_station_1"],
            plan.Fixes.Select(f => f.Text).Order());
        Assert.Empty(plan.Missing);
        Assert.Equal($"A save game that ended at Ol01_05_Base does not find the base after the delete. The files " +
                     $"{NewFile}, {RoomCopy} go too.", plan.Warnings[0].Message);

        session.Execute(plan.Command!);

        Assert.Null(session.Base(New));
        Assert.Null(session.Get(Entry));
        Assert.False(Exists(session, NewFile));
        Assert.False(Exists(session, RoomCopy));
        Assert.Null(session.Get(mbase));
        Assert.DoesNotContain(session.Sections(BaseWorkspace.MBasesPath), s => s.Id.Parent?.Key == New);
        Assert.Equal(3, session.Sections(BaseWorkspace.NewsPath).Count);
        Assert.Empty(session.Items.BaseMarketLines(New));
        Assert.NotNull(session.Get(Station));
        Assert.Empty(session.Get(Station)!.Lines("base"));
        Assert.Empty(session.Get(Station)!.Lines("dock_with"));
        Assert.Equal("Harbor Rock", Text(session, StringKind.String, "ol01_05_base"));
        Assert.Null(Text(session, StringKind.String, "ol01_05_base_trader.individual_name"));
        Assert.Equal(plan.Label, session.UndoLabel);
    }

    /// <summary>One Undo after the delete gives back each file, each section and the text of the mod.</summary>
    [Fact]
    public void OneUndoAfterTheDeleteGivesBackEachFileSectionAndText()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        CreateHarbor(session);
        var before = State(session, NewFile, RoomCopy);
        var text = session.CurrentText;

        session.Execute(BasePlans.Delete(session, [New]).Command!);
        session.Undo();

        Assert.Equal(before, State(session, NewFile, RoomCopy));
        Assert.True(Exists(session, NewFile));
        Assert.True(Exists(session, RoomCopy));
        Assert.Same(text, session.CurrentText);
        Assert.Equal("Kim Trader", Text(session, StringKind.String, "ol01_05_base_trader.individual_name")?.Split('\n')[^1]);
        Assert.NotNull(session.Base(New)!.NamedObject);
        session.Redo();
        Assert.Null(session.Base(New));
    }

    /// <summary>A base of the game or of a lower mod refuses with the detail LowerBase. A base that W does not have
    /// refuses with ItemNotFound.</summary>
    [Fact]
    public void ADeleteRefusesABaseOfALowerLayer()
    {
        using var ws = BasePlansCreateTests.Workspace();
        var session = ws.Session("act");

        var plan = BasePlans.Delete(session, [BaseWorkspace.Station]);

        Assert.False(plan.CanRun);
        AssertSte(plan);
        Assert.Equal((BasePlans.LowerBase, "The active mod does not add the base Ol01_01_Base. In this version, the editor " +
                                           "deletes only a base that the active mod adds."),
            (plan.Refusals[0].Rule, plan.Refusals[0].Message));
        Assert.Equal(MissionErrors.ItemNotFound, BasePlans.Delete(session, ["Xx99_Base"]).Refusals[0].Rule);
    }

    /// <summary>The mission lines that name the base stay and show "Missing". The plan names them, and the confirmation
    /// of the editor lists them with the stop of the save.</summary>
    [Fact]
    public void TheMissionLinesThatNameTheBaseShowMissing()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        ws.WriteBase(@"DATA\MISSIONS\OL_TEST\ol_test.ini", $"""
            [Mission]
            mission_title = 0
            [Trigger]
            nickname = ol_start
            InitState = ACTIVE
            Cnd_BaseEnter = {New}
            Act_ChangeState = SUCCEED
            """);
        var session = ws.Session("act");
        CreateHarbor(session);

        var plan = BasePlans.Delete(session, [New]);

        var missing = Assert.Single(plan.MissionMissing);
        Assert.Equal("Cnd_BaseEnter", missing.Key);
        Assert.StartsWith("trg:", missing.Ref, System.StringComparison.Ordinal);
        Assert.Equal([$"{missing.Ref} 'Cnd_BaseEnter'. The game ignores this line, because the game data has no item " +
                      "with this name. The save stops until you fix it."], Editor.Dialogs.PlanDialog.MissingLines(plan));
        session.Execute(plan.Command!);
        Assert.Contains(session.OpenDocument(@"DATA\MISSIONS\OL_TEST\ol_test.ini")!.Working[1],
            e => e.Name == "Cnd_BaseEnter" && e[0].ToString() == New);
    }

    /// <summary>A news item of the active mod that names the base and another base keeps its other base line. The plan
    /// lists the line that goes as a fix.</summary>
    [Fact]
    public void ANewsItemThatNamesMoreBasesLosesOnlyItsBaseLine()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        CreateHarbor(session);
        session.Execute(EditCommand.AddSection(BaseWorkspace.NewsPath, "NewsItem",
        [
            ListWorkspace.Line("rank", "mission_end", "mission_end"), ListWorkspace.Line("headline", "2009"),
            ListWorkspace.Line("base", New), ListWorkspace.Line("base", BaseWorkspace.Pirate),
        ]));
        var shared = session.Sections(BaseWorkspace.NewsPath)[^1];

        var plan = BasePlans.Delete(session, [New]);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.Equal(2, plan.Deletes.Count(d => d.Section.Id.Type == "NewsItem"));
        Assert.Contains(plan.Fixes, f => f.Section.Equals(shared) && f.Key == "base" &&
                                         f.Text.StartsWith("news.ini: the base line of Ol01_05_Base", System.StringComparison.Ordinal));
        session.Execute(plan.Command!);
        var news = session.Sections(BaseWorkspace.NewsPath);
        Assert.Equal(4, news.Count);
        Assert.Equal([BaseWorkspace.Pirate], EditSessionTests.Values(session, news[^1], "base"));
    }

    /// <summary>
    /// A news item of the active mod that names two bases of one delete goes one time. No line of it stays, and no fix
    /// says that it stays for other bases. One undo gives it back.
    /// </summary>
    [Fact]
    public void ANewsItemThatNamesOnlyTheDeletedBasesGoesOneTime()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        CreateHarbor(session);
        const string cove = "Ol01_06_Base";
        var create = BasePlans.Create(session, new BaseSpec(cove, "Ol01", BaseWorkspace.Station, "Cove Rock")
        {
            Dock = new DockSpec { Position = new Vector3(-5000, 0, 3000) },
            Rooms = ["Deck"],
            Text = BasePlansCreateTests.Texts(session),
        });
        Assert.True(create.CanRun, string.Join("\n", create.Refusals.Select(r => r.Message)));
        session.Execute(create.Command!);
        session.Execute(EditCommand.AddSection(BaseWorkspace.NewsPath, "NewsItem",
        [
            ListWorkspace.Line("rank", "mission_end", "mission_end"), ListWorkspace.Line("headline", "2009"),
            ListWorkspace.Line("base", New), ListWorkspace.Line("base", cove),
        ]));
        var shared = session.Sections(BaseWorkspace.NewsPath)[^1];
        var before = BasePlansCreateTests.Dump(session, BaseWorkspace.NewsPath);

        var plan = BasePlans.Delete(session, [New, cove]);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.Single(plan.Deletes, d => d.Section.Equals(shared));
        Assert.DoesNotContain(plan.Fixes, f => f.Section.Equals(shared));
        session.Execute(plan.Command!);
        Assert.DoesNotContain(session.Sections(BaseWorkspace.NewsPath),
            s => EditSessionTests.Values(session, s, "headline").Contains("2009"));
        Assert.All(session.Sections(BaseWorkspace.NewsPath), s => Assert.NotEmpty(EditSessionTests.Values(session, s, "base")));
        session.Undo();
        Assert.Equal(before, BasePlansCreateTests.Dump(session, BaseWorkspace.NewsPath));
    }

    /// <summary>
    /// A news item of the game that names the new base stays, because a patch cannot find a news item without a key. The
    /// delete warns about it. The rename warns that its line keeps the old nickname, and asks first.
    /// </summary>
    [Fact]
    public void ANewsItemOfALowerLayerStaysAndWarns()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        ws.WriteBase(BaseWorkspace.NewsPath, $"""
            [NewsItem]
            rank = mission_end, mission_end
            icon = world
            logo = ol_news_logo
            headline = 2001
            text = 2002
            base = Ol01_01_Base
            [NewsItem]
            rank = mission_end, mission_end
            icon = critical
            logo = ol_news_logo
            headline = 2003
            text = 2004
            base = {New}
            """);
        var session = ws.Session("act");
        CreateHarbor(session);
        var lower = session.Sections(BaseWorkspace.NewsPath)[1];
        Assert.False(session.Get(lower)!.IsNew);
        Assert.Equal([New], EditSessionTests.Values(session, lower, "base"));

        var delete = BasePlans.Delete(session, [New]);
        var rename = BasePlans.Rename(session, New, "Ol01_09_Base");

        Assert.True(delete.CanRun, string.Join("\n", delete.Refusals.Select(r => r.Message)));
        AssertSte(delete);
        AssertSte(rename);
        Assert.DoesNotContain(delete.Deletes, d => d.Section.Equals(lower));
        Assert.Single(delete.Deletes, d => d.Section.Id.Type == "NewsItem");
        var warning = Assert.Single(delete.Warnings, w => lower.Equals(w.Target));
        Assert.Equal($"The news item {lower.Id} of news.ini names {New}. A mod only adds news items, so the editor cannot " +
                     "change a news item of a lower layer.", warning.Message);
        Assert.True(rename.NeedsConfirmation);
        var renameWarning = Assert.Single(rename.Warnings, w => lower.Equals(w.Target));
        Assert.EndsWith("Its line keeps the old nickname.", renameWarning.Message);

        session.Execute(delete.Command!);
        Assert.Equal([New], EditSessionTests.Values(session, lower, "base"));
        session.Undo();
        session.Execute(rename.Command!);
        Assert.Equal([New], EditSessionTests.Values(session, lower, "base"));
        Assert.Single(session.Sections(BaseWorkspace.NewsPath),
            s => EditSessionTests.Values(session, s, "base").Contains("Ol01_09_Base"));
    }

    /// <summary>The base file and the room copy stay when another base uses them. The warning tells why.</summary>
    [Fact]
    public void AFileThatAnotherBaseUsesStays()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        CreateHarbor(session);
        session.Execute(EditCommand.AddSection(BaseWorkspace.UniversePath, "Base",
        [
            ListWorkspace.Line("nickname", "Ol01_06_Base"), ListWorkspace.Line("system", "Ol01"),
            ListWorkspace.Line("file", ContentPaths.DataValue(NewFile)!),
        ]));

        var plan = BasePlans.Delete(session, [New]);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.Empty(plan.RemovedFiles);
        Assert.Equal("A save game that ended at Ol01_05_Base does not find the base after the delete. The base file " +
                     $"{NewFile} stays, because the base Ol01_06_Base uses it too. The room file {RoomCopy} stays, because " +
                     "the base Ol01_06_Base uses it too.", plan.Warnings[0].Message);
        session.Execute(plan.Command!);
        Assert.True(Exists(session, NewFile));
        Assert.True(Exists(session, RoomCopy));

        // When both bases go in one delete, their files go too.
        session.Undo();
        var both = BasePlans.Delete(session, [New, "Ol01_06_Base"]);
        Assert.Equal("Delete base Ol01_05_Base and 1 more", both.Label);
        Assert.Equal([NewFile, RoomCopy], both.RemovedFiles);
        session.Execute(both.Command!);
        Assert.False(Exists(session, NewFile));
        Assert.Null(session.Base("Ol01_06_Base"));
    }

    /// <summary>
    /// The delete of a character of a base of the active mod removes its [GF_NPC], its fixture line and its crowd line.
    /// These lines are parts of the character, so the plan does not ask. The name text of a copied dealer goes too. One
    /// Undo gives everything back.
    /// </summary>
    [Fact]
    public void ADeleteOfACharacterRemovesItsFixtureAndCrowdLines()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        CreateHarbor(session, deckOnly: false);
        var trader = BaseWorkspace.MBasePart(session, New, "GF_NPC", "Ol01_05_Base_trader");
        var crowd = BaseWorkspace.MBasePart(session, New, "GF_NPC", "Ol01_05_Base_npc_1");
        var before = State(session);

        var plan = BasePlans.DeleteCharacters(session, [trader, crowd]);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.False(plan.NeedsConfirmation);
        Assert.Equal("Delete Ol01_05_Base_trader and 1 more", plan.Label);
        Assert.All(plan.Fixes, f => Assert.True(f.Part));
        Assert.Equal(["fixture", "npc"], plan.Fixes.Select(f => f.Key).Order());
        session.Execute(plan.Command!);

        var view = session.Base(New)!;
        Assert.Equal(["Ol01_05_Base_bartender"], view.Characters.Select(c => c.Nickname));
        var deck = BaseWorkspace.MBasePart(session, New, "MRoom", "Deck");
        Assert.Empty(EditSessionTests.Values(session, deck, "fixture"));
        Assert.Empty(EditSessionTests.Values(session, BaseWorkspace.MBasePart(session, New, "BaseFaction"), "npc"));
        Assert.Null(Text(session, StringKind.String, "ol01_05_base_trader.individual_name"));
        Assert.NotNull(Text(session, StringKind.String, "ol01_05_base_bartender.individual_name"));

        session.Undo();
        Assert.Equal(before, State(session));
        Assert.NotNull(Text(session, StringKind.String, "ol01_05_base_trader.individual_name"));
    }

    /// <summary>
    /// The editor and the agent use one plan. The command of the delete gives the plan of the base. The dialog of the
    /// editor lists the parts that go too with their files. The rename of the Database gives the plan of the base
    /// rename for a [Base]. The rename field gets the reason of a base of the game and the problem of a taken nickname.
    /// </summary>
    [Fact]
    public void TheEditorCommandsUseThePlansOfTheBase()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        CreateHarbor(session);

        var delete = Studio.Commands.BaseCommands.Delete(session, [Entry]);
        var rename = Studio.Commands.DatabaseCommands.Rename(session, Entry, "Ol01_09_Base");

        Assert.Equal(BasePlans.Delete(session, [New]).Deletes, delete.Deletes);
        Assert.Contains("Ol01_05_Base (nickname = Ol01_05_Base) in mBases.ini", Editor.Dialogs.PlanDialog.GoesToo(delete));
        Assert.Equal(2, Editor.Dialogs.PlanDialog.GoesToo(delete).Count(l => l.EndsWith("in news.ini", System.StringComparison.Ordinal)));
        var basePlan = Assert.IsType<BasePlan>(rename);
        Assert.Equal([ContentPaths.NewRoomFile("act", "Ol01_09_Base", "Deck"), ContentPaths.NewBaseFile("act", "Ol01_09_Base")],
            basePlan.Files);
        var game = new SectionRef(BaseWorkspace.UniversePath, new SectionIdentity("Base", BaseWorkspace.Station));
        Assert.Equal("The active mod does not add the base Ol01_01_Base. In this version, the editor renames only a base " +
                     "that the active mod adds.", Studio.Commands.BaseCommands.RenameUnavailable(session, game));
        Assert.Null(Studio.Commands.BaseCommands.RenameUnavailable(session, Entry));
        Assert.Equal("The base nickname Ol02_01_Base is taken by the base Ol02_01_Base.",
            Studio.Commands.BaseCommands.RenameProblem(session, Entry, BaseWorkspace.Pirate));
        Assert.Null(Studio.Commands.BaseCommands.RenameProblem(session, Entry, New));
    }

    /// <summary>A character of a base of the game refuses with the detail LowerBase.</summary>
    [Fact]
    public void ADeleteOfACharacterOfABaseOfTheGameRefuses()
    {
        using var ws = BasePlansCreateTests.Workspace();
        var session = ws.Session("act");
        var trader = BaseWorkspace.MBasePart(session, BaseWorkspace.Station, "GF_NPC", "ol01_01_trader");

        var plan = BasePlans.DeleteCharacters(session, [trader]);

        Assert.False(plan.CanRun);
        AssertSte(plan);
        Assert.Equal(BasePlans.LowerBase, plan.Refusals[0].Rule);
    }
}
