using System;
using System.Linq;
using System.Numerics;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.IO;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Editor.Play;
using OpenLancer.Editor.Ui;
using OpenLancer.Runtime.Play;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>The lists of the Play menu: the bases of Play at base (section 9.7 of the M4 design) and the ship packages
/// (section 11.2). Also the checks before a play, which the Play menu and the agent tool play share, and the state of the
/// item "From the link" of the submenu "Play mission".</summary>
public sealed class PlayMenuTests
{
    private static readonly StarSystem[] Systems =
    [
        new() { Nickname = "Li01", SourceFile = "" },
        new() { Nickname = "Li02", SourceFile = "" },
        new() { Nickname = "Br01", SourceFile = "" },
        new() { Nickname = "Ew01", SourceFile = "" },
    ];

    private static readonly Base[] Bases =
    [
        new() { Nickname = "Br01_01_Base", System = "br01" },
        new() { Nickname = "Li01_01_Base", System = "Li01" },
        new() { Nickname = "Li02_01_Base", System = "Li02" },
        new() { Nickname = "Li01_02_Base", System = "LI01" },
        // A base that no system of the data has, and a base without a system.
        new() { Nickname = "Xx01_01_Base", System = "xx01" },
        new() { Nickname = "intro_base" },
    ];

    [Fact]
    public void TheBasesOfTheOpenSystemComeFirstThenTheOtherSystemsInTheOrderOfTheData()
    {
        var groups = PlayMenu.BaseGroups(Systems, Bases, "br01");

        // A system without bases is not in the list.
        Assert.Equal(["Br01", "Li01", "Li02"], groups.Select(g => g.System.Nickname));
        Assert.Equal(["Br01_01_Base"], groups[0].Bases.Select(b => b.Nickname));
        // The bases of a system keep the order of the data.
        Assert.Equal(["Li01_01_Base", "Li01_02_Base"], groups[1].Bases.Select(b => b.Nickname));
    }

    /// <summary>No open system, an open system without bases, and an open system that is the first system of the
    /// data.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("ew01")]
    [InlineData("li01")]
    public void ElseTheListHasTheOrderOfTheData(string? open)
    {
        var groups = PlayMenu.BaseGroups(Systems, Bases, open);

        Assert.Equal(["Li01", "Li02", "Br01"], groups.Select(g => g.System.Nickname));
        Assert.DoesNotContain(groups.SelectMany(g => g.Bases), b => b.Nickname is "Xx01_01_Base" or "intro_base");
    }

    [Fact]
    public void AShipPackageIsAGoodOfCategoryShip()
    {
        using var ws = ItemWorkspace.Create();
        var session = ws.Session("act");
        var package = ItemWorkspace.Good(ItemWorkspace.GoodsPath, "s1_package");

        Assert.Equal(package, PlayShips.Find(session, "S1_PACKAGE"));
        Assert.True(PlayShips.IsPackage(package, session.Get(package)!));
        // A hull good, an equipment good and an unknown nickname are no packages.
        Assert.Null(PlayShips.Find(session, "s1_hull"));
        Assert.Null(PlayShips.Find(session, "eng1"));
        Assert.Null(PlayShips.Find(session, "no_such_package"));
        var hull = ItemWorkspace.Good(ItemWorkspace.GoodsPath, "s1_hull");
        Assert.False(PlayShips.IsPackage(hull, session.Get(hull)!));
        // The menu names the ship of the package.
        Assert.Equal([ItemWorkspace.Ship("s1")], session.Related(package, ItemRelation.Ship));
    }

    /// <summary>The checks before a play (review finding R21 of MCP1-2): a profile, its game data, a system of the game
    /// data that the Scene shows for a start in space, and a base of the game data in one of its systems, as the Play at
    /// base list has it.</summary>
    [Fact]
    public void TheChecksBeforeAPlayNeedThePlaceInTheGameData()
    {
        using var ws = new TestWorkspace();
        var items = Items(ws);
        PlayStart Space(string system) => new PlayStart.InSpace(system, Vector3.Zero, Quaternion.Identity);

        Assert.Equal(new PlayBlock("No profile is open."), PlayChecks.StartBlock(false, null, null, Space("ol_sys")));
        Assert.Equal(new PlayBlock("The game data of the profile did not load."),
            PlayChecks.StartBlock(true, null, null, Space("ol_sys")));
        Assert.Null(PlayChecks.StartBlock(true, items, "OL_SYS", Space("ol_sys")));
        Assert.Equal(new PlayBlock("The game data of the profile has no system 'ol_gone'."),
            PlayChecks.StartBlock(true, items, "ol_gone", Space("ol_gone")));
        Assert.Equal(new PlayBlock("The Scene does not show the system 'ol_sys', so Play cannot check the start point. " +
                                   "Open the system in the Scene first."),
            PlayChecks.StartBlock(true, items, "ol_other", Space("ol_sys")));
        Assert.Null(PlayChecks.StartBlock(true, items, null, new PlayStart.AtBase("OL_BASE_01")));
        foreach (var dock in new[] { "ol_gone_base", "ol_base_nowhere", "ol_base_lost" })
        {
            Assert.Equal(new PlayBlock($"The game data of the profile has no base '{dock}' in one of its systems."),
                PlayChecks.StartBlock(true, items, "ol_sys", new PlayStart.AtBase(dock)));
        }
        Assert.Equal("The game data of the profile did not load.", PlayChecks.DataBlock(true, null));
        Assert.Null(PlayChecks.DataBlock(true, items));
        // Play from camera: the checks of the start at the camera, and an open system.
        var camera = new PlayStart.InSpace("ol_sys", new Vector3(1, 2, 3), Quaternion.Identity);
        Assert.Null(PlayChecks.CameraBlock(true, items, camera));
        Assert.Equal("No profile is open.", PlayChecks.CameraBlock(false, null, null));
        Assert.Equal("The game data of the profile did not load.", PlayChecks.CameraBlock(true, null, camera));
        Assert.Equal("No system is open. Play from camera starts the ship at the Scene camera.",
            PlayChecks.CameraBlock(true, items, null));
        Assert.Equal("The game data of the profile has no system 'ol_gone'.",
            PlayChecks.CameraBlock(true, items, camera with { System = "ol_gone" }));
        // The Play at base list has the bases that the checks let start.
        Assert.Equal(["ol_base_01"], PlayMenu.BaseGroups(items.Systems, items.Bases, null)
            .SelectMany(g => g.Bases).Select(b => b.Nickname));
    }

    /// <summary>
    /// A new base that the edit view has and the loaded game data does not have needs a save first (section E.5 of the
    /// bases design). The block tells it, so the Play menu and the agent tool give the same text. A base that neither
    /// has gets the reason of a missing base. A base of the game data starts, whatever the edit view has.
    /// </summary>
    [Fact]
    public void ANewBaseOfTheEditViewNeedsASaveFirst()
    {
        using var ws = new TestWorkspace();
        var items = Items(ws);
        bool EditView(string nickname) => nickname.Equals("ol_new_base", StringComparison.OrdinalIgnoreCase) ||
                                          nickname.Equals("ol_base_01", StringComparison.OrdinalIgnoreCase);

        var block = PlayChecks.StartBlock(true, items, null, new PlayStart.AtBase("OL_NEW_BASE"), EditView);

        Assert.Equal(new PlayBlock("The game data gets the new base 'OL_NEW_BASE' after the save. Save the mod, wait " +
                                   "until the editor loads the game data again, and then start Play again.", SaveFirst: true),
            block);
        Assert.Equal(new PlayBlock(PlayChecks.NoBase("ol_gone_base")),
            PlayChecks.StartBlock(true, items, null, new PlayStart.AtBase("ol_gone_base"), EditView));
        Assert.Null(PlayChecks.StartBlock(true, items, null, new PlayStart.AtBase("ol_base_01"), EditView));
        // Without a profile and without game data, the data reasons come first.
        Assert.Equal(new PlayBlock(PlayChecks.NoGameData),
            PlayChecks.StartBlock(true, null, null, new PlayStart.AtBase("ol_new_base"), EditView));
    }

    /// <summary>
    /// Final finding of V1-C4: the Play at base list shows the bases of the loaded game data. When the edit view has a
    /// base that the game data does not have yet, for example a base that an agent made, a note tells why the list does
    /// not show it. Without such a base, the list has no note.
    /// </summary>
    [Fact]
    public void ThePlayAtBaseListTellsAboutTheNewBasesBeforeTheSave()
    {
        using var ws = new TestWorkspace();
        var items = Items(ws);
        bool GameData(string nickname) => items.Bases.Get(nickname) != null;

        Assert.Equal("New bases of the mod show here after the save and the reload of the game data.",
            PlayChecks.NewBases(["ol_base_01", "ol_new_base"], GameData));
        Assert.Null(PlayChecks.NewBases(["ol_base_01", "OL_BASE_NOWHERE"], GameData));
        Assert.Null(PlayChecks.NewBases([], GameData));
    }

    /// <summary>
    /// "From the link" is on for a script with its own link, and its tooltip tells the start rule of the link: a launch
    /// from the base or the offer on the job board (section 5.2 of the mission list design). The item is off for the
    /// script of a story slot, for a script without a link and for a link that names another script. Its tooltip then
    /// gives the reason of the start plan.
    /// </summary>
    [Fact]
    public void TheItemFromTheLinkTellsTheStartRuleOrWhyItIsOff()
    {
        var path = MissionTestData.Path;
        var board = StartPlanTests.Link with { Start = MissionStart.JobBoard };

        Assert.Equal((null, PlayMenu.LaunchLinkTip), PlayMenu.LinkItem(path, StartHost.NewMission(StartPlanTests.Link)));
        Assert.Equal((null, PlayMenu.JobBoardLinkTip), PlayMenu.LinkItem(path, StartHost.NewMission(board)));
        Assert.Equal((StartPlan.SlotLinkReason("M99"), null), PlayMenu.LinkItem(path, StartPlanTests.Host));
        Assert.Equal((StartPlan.NoLinkReason, null), PlayMenu.LinkItem(path, StartHost.NewMission("ol_test")));
        Assert.Equal((StartPlan.OtherScriptReason("ol_rescue", @"missions\test\test.ini"), null),
            PlayMenu.LinkItem(@"DATA\MISSIONS\XTEST\test.ini", StartHost.NewMission(StartPlanTests.Link)));
    }

    /// <summary>
    /// "Play mission in the game > From the link in &lt;game&gt;" (section 6.6 of the mission list design) is off with the
    /// reason of "From the link" for a script without a link of its own, and else with the reason of Play in the game.
    /// Its tooltip tells the install of the test line, the next step for the start rule of the link, and that a play
    /// from a trigger in the game comes later.
    /// </summary>
    [Fact]
    public void TheItemFromTheLinkInTheGameTellsTheNextStepOrWhyItIsOff()
    {
        var path = MissionTestData.Path;
        var launch = StartHost.NewMission(StartPlanTests.Link);
        var board = StartHost.NewMission(StartPlanTests.Link with { Start = MissionStart.JobBoard });
        var other = @"DATA\MISSIONS\XTEST\test.ini";

        Assert.Equal((null, PlayMenu.GameLaunchLinkTip), PlayMenu.GameLinkItem(path, launch, null));
        Assert.Equal((null, PlayMenu.GameJobBoardLinkTip), PlayMenu.GameLinkItem(path, board, null));
        // The item adds the note of the game, as the item of Play in the game does.
        Assert.Equal((null, PlayMenu.GameLaunchLinkTip + "\n\nA note of the game."),
            PlayMenu.GameLinkItem(path, launch, null, "A note of the game."));
        Assert.Equal((GamePlay.BusyReason, null), PlayMenu.GameLinkItem(path, launch, GamePlay.BusyReason));
        Assert.Equal((MenuItems.NoProfile, null), PlayMenu.GameLinkItem(path, board, MenuItems.NoProfile));
        Assert.Equal((StartPlan.SlotLinkReason("M99"), null),
            PlayMenu.GameLinkItem(path, StartPlanTests.Host, GamePlay.BusyReason));
        Assert.Equal((StartPlan.NoLinkReason, null), PlayMenu.GameLinkItem(path, StartHost.NewMission("ol_test"), null));
        Assert.Equal((StartPlan.OtherScriptReason("ol_rescue", @"missions\test\test.ini"), null),
            PlayMenu.GameLinkItem(other, launch, null));
        foreach (var tip in new[] { PlayMenu.GameLaunchLinkTip, PlayMenu.GameJobBoardLinkTip })
        {
            Assert.Contains("Only the mission list of the play copy gets test = true for this link.", tip);
            Assert.Contains("Load a saved game in a story window", tip);
            Assert.EndsWith("A play from a trigger in the game comes with a later version.", tip);
        }

        Assert.Contains("launch from the base of the link", PlayMenu.GameLaunchLinkTip);
        Assert.Contains("accept the offer of the link on the job board", PlayMenu.GameJobBoardLinkTip);
    }

    [Fact]
    public void TheTextsOfTheChecksPassTheSteLint()
    {
        string[] texts =
        [
            PlayChecks.NoProfile, PlayChecks.NoGameData, PlayChecks.NoOpenSystem, PlayChecks.NoSystem("ol_sys"),
            PlayChecks.NotInScene("ol_sys"), PlayChecks.NoBase("ol_base_01"), PlayChecks.SaveFirst("ol_base_02"),
            PlayChecks.NewBasesNote, PlayMenu.LaunchLinkTip, PlayMenu.JobBoardLinkTip, StartPlan.SlotLinkReason("M02"),
            StartPlan.NoLinkReason, StartPlan.OtherScriptReason("ol_rescue", @"missions\test\test.ini"),
            PlayMenu.NoMission, PlayMenu.GameLaunchLinkTip, PlayMenu.GameJobBoardLinkTip, PlayMenu.GameMissionTip,
            GamePlay.BusyReason, GamePlay.LinkNote(StartPlanTests.Link),
            GamePlay.LinkNote(StartPlanTests.Link with { Start = MissionStart.JobBoard, Delay = 3 }),
        ];

        Assert.Empty(texts.SelectMany(t => SteLint.Problems(t)));
    }

    /// <summary>Game data with the system ol_sys, the base ol_base_01 in it, a base without a system and a base in a
    /// system that the game data does not have.</summary>
    internal static GameItemDb Items(TestWorkspace ws)
    {
        // A freelancer.ini without the resource DLLs, so the game data object loads no string resources.
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n");
        var items = new GameItemDb(FileSystem.FromPath(ws.Base));
        Add(items.Systems, new StarSystem { Nickname = "ol_sys", SourceFile = "" });
        Add(items.Bases, new Base { Nickname = "ol_base_01", System = "ol_sys" });
        Add(items.Bases, new Base { Nickname = "ol_base_nowhere" });
        Add(items.Bases, new Base { Nickname = "ol_base_lost", System = "ol_lost" });
        return items;
    }

    private static void Add<T>(GameItemCollection<T> collection, T item) where T : IdentifiableItem
    {
        item.CRC = FLHash.CreateID(item.Nickname);
        collection.Add(item);
    }
}
