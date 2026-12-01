using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.GameData;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.Schema.Solar;
using OpenLancer.Data.Editing;
using OpenLancer.Editor;
using OpenLancer.Editor.Hierarchy;
using OpenLancer.Editor.Scene;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

public sealed class HierarchyModelTests
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [1] = "Medium White",
        [2] = "Planet Manhattan",
        [3] = "Fort Bush",
        [4] = "New York -> Texas",
        [5] = "New York -> Alaska",
        [6] = "Jump Hole",
        [7] = "Trade Lane Ring",
        [10] = "New York",
    };

    private static SystemObject Object(string nickname, ArchetypeType type, int ids = 0) => new()
    {
        Nickname = nickname, IdsName = ids, Archetype = new Archetype { Nickname = type.ToString(), Type = type },
    };

    private static SystemObject Ring(string nickname, string? next, string? previous, int spaceName = 0)
    {
        var ring = Object(nickname, ArchetypeType.tradelane_ring, 7);
        ring.Dock = new DockAction { Kind = DockKinds.Tradelane, Target = next, TargetLeft = previous };
        ring.TradelaneSpaceName = spaceName;
        return ring;
    }

    private static StarSystem System(bool lights = true)
    {
        var field = SystemIndexTests.Zone("zone_field");
        return new StarSystem
        {
            Nickname = "li01",
            IdsName = 10,
            SourceFile = "",
            Objects =
            [
                Object("sun1", ArchetypeType.sun, 1),
                Object("planet1", ArchetypeType.planet, 2),
                Object("station1", ArchetypeType.station, 3),
                Object("ring_dock", ArchetypeType.docking_ring),
                Object("gate1", ArchetypeType.jump_gate, 4),
                Object("gate2", ArchetypeType.jump_gate, 5),
                Object("hole1", ArchetypeType.jump_hole, 6),
                Ring("lane_1", "lane_2", null, 2),
                Ring("lane_2", "lane_3", "lane_1"),
                Ring("lane_3", null, "lane_2", 3),
                Object("sat1", ArchetypeType.satellite),
                Object("buoy", ArchetypeType.non_targetable),
            ],
            Zones = [field, SystemIndexTests.Zone("zone_other")],
            AsteroidFields = [new AsteroidField { SourceFile = "", Zone = field }],
            LightSources = lights ? [new LightSource { Nickname = "light1", AttenuationCurveName = null }] : [],
        };
    }

    private static HierarchyModel Model(StarSystem? system = null)
    {
        system ??= System();
        return new HierarchyModel(new SystemIndex(system, system), IdText);
    }

    /// <summary>The text of a key from the text id of the item, as the game data gives it when W has no edit.</summary>
    private static string IdText(object item, string key) => Names.GetValueOrDefault(key switch
    {
        "tradelane_space_name" => ((SystemObject)item).TradelaneSpaceName,
        _ => ItemTexts.NameIds(item),
    }, "");

    private static HierarchyNode Group(HierarchyModel model, string id) => model.Root.Children.Single(c => c.Id == id);

    private static string[] RowNames(HierarchyModel model) => model.Rows.Select(r => r.Node.Name).ToArray();

    [Fact]
    public void PutsTheObjectsZonesAndLightsInGroupsWithCounts()
    {
        var model = Model();

        Assert.Equal("New York", model.Root.Name);
        Assert.Equal("li01", model.Root.Detail);
        Assert.Equal("", model.Root.CountText);
        Assert.Equal(["suns", "stations", "gates", "lanes", "satellites", "other", "fields", "zones", "lights"],
            model.Root.Children.Select(c => c.Id));
        Assert.Equal(["2", "2", "3", "3", "1", "1", "1", "2", "1"], model.Root.Children.Select(c => c.CountText));
    }

    [Fact]
    public void HidesAGroupWithoutItems()
    {
        Assert.DoesNotContain(Model(System(lights: false)).Root.Children, c => c.Id == "lights");
    }

    [Fact]
    public void ShowsATradeLaneAsOneNodeWithItsRingsInLaneOrder()
    {
        var lane = Group(Model(), "lanes").Children.Single();

        Assert.Equal("Planet Manhattan -> Fort Bush", lane.Name);
        Assert.Null(lane.Item);
        Assert.Equal(["lane_1", "lane_2", "lane_3"], lane.Children.Select(c => c.Detail));
    }

    [Fact]
    public void NamesALaneByTheNicknamesOfItsEndsWhenTheRingNamesAreTheSame()
    {
        var system = System();
        foreach (var ring in system.Objects.Where(o => o.Dock != null))
        {
            ring.TradelaneSpaceName = 0;
        }

        Assert.Equal("lane_1 -> lane_3", Group(Model(system), "lanes").Children.Single().Name);
    }

    [Fact]
    public void ShowsTheZonesInOneNodeForEachRole()
    {
        var zones = Group(Model(), "zones");

        Assert.Equal(["Field zones", "Other zones"], zones.Children.Select(c => c.Name));
    }

    /// <summary>
    /// The nebulae and the asteroid fields are scene items with top-level groups after "Other objects" and before
    /// "Zones" (decision D158 of the M22 design). A row shows the name of the zone, or else the file name, and the zone
    /// nickname. The id of a row is its prefix and the zone nickname, with "#k" for the k-th repeat.
    /// </summary>
    [Fact]
    public void NebulaeAndFieldsHaveTheirOwnGroups()
    {
        var system = System();
        var cloudZone = SystemIndexTests.Zone("zone_cloud");
        cloudZone.IdsName = 10;
        system.Zones.Add(cloudZone);
        var cloud = new Nebula { SourceFile = @"solar\nebula\cloud.ini", Zone = cloudZone };
        var repeat = new Nebula { SourceFile = @"solar\nebula\cloud_two.ini", Zone = cloudZone };
        system.Nebulae.AddRange([cloud, repeat]);
        var model = Model(system);

        var ids = model.Root.Children.Select(c => c.Id).ToList();
        Assert.Equal(ids.IndexOf("other") + 1, ids.IndexOf("nebulae"));
        Assert.Equal(ids.IndexOf("nebulae") + 1, ids.IndexOf("fields"));
        Assert.Equal(ids.IndexOf("fields") + 1, ids.IndexOf("zones"));
        var nebulae = Group(model, "nebulae");
        Assert.Equal(("Nebulae", ObjectKinds.Nebula), (nebulae.Name, nebulae.Kind));
        Assert.Equal(["n:zone_cloud", "n:zone_cloud#2"], nebulae.Children.Select(c => c.Id));
        Assert.All(nebulae.Children, c => Assert.Equal(("New York", "zone_cloud"), (c.Name, c.Detail)));
        Assert.Equal([cloud, repeat], nebulae.Children.Select(c => c.Item));

        // A zone without a name gives the file name without the extension.
        var field = Group(model, "fields").Children.Single();
        Assert.Equal(("f:zone_field", "zone_field", "zone_field"), (field.Id, field.Name, field.Detail));
        system.AsteroidFields[0] = new AsteroidField { SourceFile = @"solar\asteroids\li01_rock.ini", Zone = system.Zones[0] };
        Assert.Equal("li01_rock", Group(Model(system), "fields").Children.Single().Name);
    }

    /// <summary>A nebula of a zone that a field also uses has its row in "Nebulae", and the field in "Asteroid
    /// fields". The zone is in "Field zones" only, as before.</summary>
    [Fact]
    public void ANebulaOfASharedZoneIsInTheNebulae()
    {
        var system = System();
        var shared = system.AsteroidFields[0].Zone!;
        var nebula = new Nebula { SourceFile = "smog.ini", Zone = shared };
        system.Nebulae.Add(nebula);
        var model = Model(system);

        Assert.Same(nebula, Group(model, "nebulae").Children.Single().Item);
        Assert.Same(system.AsteroidFields[0], Group(model, "fields").Children.Single().Item);
        Assert.Equal(["Field zones", "Other zones"], Group(model, "zones").Children.Select(c => c.Name));
        Assert.True(model.Reveal(nebula));
    }

    [Fact]
    public void TypeWordsSelectTheItems()
    {
        var system = System();
        system.Nebulae.Add(new Nebula { SourceFile = "smog.ini", Zone = system.Zones[1] });
        var model = Model(system);

        model.SetSearch("t:nebula");
        Assert.Equal(["New York", "Nebulae", "smog"], RowNames(model));

        model.SetSearch("t:field");
        Assert.Equal(["New York", "Asteroid fields", "zone_field"], RowNames(model));

        // "t:zone" still selects the zones, so a user who searched the zones of fields uses it.
        model.SetSearch("t:zone");
        Assert.Equal(2, model.Root.Matches);
        Assert.Equal(1, HierarchyModel.TypeCounts(system)["nebula"]);
    }

    [Fact]
    public void ShowsTheSystemAndTheClosedGroupsFirst()
    {
        var model = Model();

        Assert.Equal(10, model.Rows.Count);
        Assert.Equal(0, model.Rows[0].Depth);
        Assert.All(model.Rows.Skip(1), r => Assert.Equal(1, r.Depth));
    }

    [Fact]
    public void SortsTheItemsByNameAndShowsTheNicknameOfAnItemWithoutName()
    {
        var model = Model();

        model.SetOpen(Group(model, "stations"), true);

        var items = model.Rows.Where(r => r.Depth == 2).Select(r => r.Node).ToArray();
        Assert.Equal(["Fort Bush", "ring_dock"], items.Select(n => n.Name));
        Assert.Equal(["station1", ""], items.Select(n => n.Detail));
    }

    [Fact]
    public void KeepsOnlyTheTypeOfATypeWordAndCountsTheMatches()
    {
        var model = Model();

        model.SetSearch("t:gate");

        Assert.True(model.IsSearching);
        Assert.Equal(["New York", "Gates and holes", "New York -> Alaska", "New York -> Texas"], RowNames(model));
        Assert.Equal("2 / 3", Group(model, "gates").CountText);
    }

    [Fact]
    public void MatchesTheNameOrTheNicknameWithoutCase()
    {
        var model = Model();

        model.SetSearch("MANHATTAN");
        Assert.Equal(["New York", "Suns and planets", "Planet Manhattan"], RowNames(model));

        model.SetSearch("Lane_2");
        Assert.Equal(["New York", "Trade lanes", "Planet Manhattan -> Fort Bush", "Trade Lane Ring"],
            RowNames(model));
    }

    [Fact]
    public void MatchesNothingForAnUnknownType()
    {
        var model = Model();

        model.SetSearch("t:spaceship");

        Assert.Equal(0, model.Root.Matches);
        Assert.Equal(["New York"], RowNames(model));
    }

    [Fact]
    public void KeepsTheOpenGroupsOfTheSearchApartFromTheNormalOpenGroups()
    {
        var model = Model();
        var gates = Group(model, "gates");
        model.SetSearch("t:gate");

        model.SetOpen(gates, false);
        Assert.Equal(["New York", "Gates and holes"], RowNames(model));

        model.SetSearch("");
        Assert.False(model.IsOpen(gates));
        model.SetSearch("t:gate");
        Assert.True(model.IsOpen(gates));
    }

    [Fact]
    public void OpensTheParentsOfAnItemSoThatItsRowShows()
    {
        var model = Model();
        var ring = model.Index!.ObjectsByNickname["lane_2"];
        Assert.Equal(-1, model.IndexOf(ring));

        Assert.True(model.Reveal(ring));

        var index = model.IndexOf(ring);
        Assert.Equal(3, model.Rows[index].Depth);
        Assert.Same(ring, model.Rows[index].Node.Item);
    }

    [Fact]
    public void DoesNotRevealAnItemThatTheSearchHides()
    {
        var model = Model();
        model.SetSearch("t:gate");

        Assert.False(model.Reveal(model.Index!.ObjectsByNickname["planet1"]));
        Assert.False(model.Reveal(new SystemObject { Nickname = "elsewhere" }));
    }

    [Fact]
    public void TypeCountsMatchTheSearchOfEachTypeWord()
    {
        var system = System();
        var counts = HierarchyModel.TypeCounts(system);
        Assert.Equal(1, counts["sun"]);
        Assert.Equal(2, counts["gate"]);
        Assert.Equal(1, counts["hole"]);
        Assert.Equal(3, counts["lane"]);
        Assert.Equal(1, counts["ring"]);
        Assert.Equal(2, counts["zone"]);
        Assert.Equal(1, counts["field"]);
        Assert.Equal(0, counts["nebula"]);
        Assert.Equal(1, counts["light"]);

        // The Contents links of the Inspector set this search, so each count must be the match count of the tree.
        var model = Model(system);
        foreach (var (word, count) in counts)
        {
            model.SetSearch($"t:{word}");
            Assert.Equal(count, model.Root.Matches);
        }
    }

    /// <summary>
    /// The names come from the text function, which reads W (section 14 of the design): the system row shows the
    /// <c>strid_name</c> of the system, an item its <c>ids_name</c>, for example a placeholder name of the active mod,
    /// and a lane the <c>tradelane_space_name</c> of its end rings.
    /// </summary>
    [Fact]
    public void TheNamesComeFromTheTextFunction()
    {
        var system = System();
        string Text(object item, string key) => (item, key) switch
        {
            (StarSystem, "strid_name") => "New New York",
            (SystemObject { Nickname: "station1" }, "ids_name") => "Water depot",
            (SystemObject { Nickname: "lane_1" }, "tradelane_space_name") => "Manhattan",
            (SystemObject { Nickname: "lane_3" }, "tradelane_space_name") => "Freeport 1",
            _ => IdText(item, key),
        };

        var model = new HierarchyModel(new SystemIndex(system, system), Text);

        Assert.Equal("New New York", model.Root.Name);
        Assert.Equal("Water depot", model.NodeOf(system.Objects.Single(o => o.Nickname == "station1"))!.Name);
        Assert.Equal("Manhattan -> Freeport 1", Group(model, "lanes").Children.Single().Name);
        model.SetSearch("water");
        Assert.Equal(1, model.Root.Matches);
    }

    /// <summary>
    /// A tree of the same system that the names or the index make again keeps the open groups and the search of the
    /// tree before it. A tree of another system starts with closed groups and no search.
    /// </summary>
    [Fact]
    public void ATreeOfTheSameSystemKeepsTheOpenGroupsAndTheSearch()
    {
        var system = System();
        var model = new HierarchyModel(new SystemIndex(system, system), IdText);
        model.SetOpen(Group(model, "stations"), true);
        model.SetSearch("t:lane");
        model.SetOpen(Group(model, "lanes"), false);

        var again = new HierarchyModel(new SystemIndex(system, system), (item, key) => "x" + IdText(item, key), model);

        Assert.Equal("t:lane", again.Search);
        Assert.False(again.IsOpen(Group(again, "lanes")));
        again.SetSearch("");
        Assert.True(again.IsOpen(Group(again, "stations")));
        Assert.Equal("xNew York", again.Root.Name);

        var other = System();
        var fresh = new HierarchyModel(new SystemIndex(other, other), IdText, model);
        Assert.Equal("", fresh.Search);
        Assert.False(fresh.IsOpen(Group(fresh, "stations")));
    }

    /// <summary>
    /// The panel keeps its tree until the index of the scene or a name changes. A new name of an item, for example a
    /// rename before the save, builds the tree again with the new name, and the tree keeps its open groups.
    /// </summary>
    [Fact]
    public void TheTreeBuildsAgainOnlyForANewIndexOrANewName()
    {
        var system = System();
        var index = new SystemIndex(system, system);
        var model = HierarchyModel.For(index, 1, IdText, null);
        model.SetOpen(Group(model, "stations"), true);

        Assert.Same(model, HierarchyModel.For(index, 1, (item, key) => "x" + IdText(item, key), model));

        var renamed = HierarchyModel.For(index, 2, (item, key) => "x" + IdText(item, key), model);
        Assert.NotSame(model, renamed);
        Assert.Equal("xNew York", renamed.Root.Name);
        Assert.True(renamed.IsOpen(Group(renamed, "stations")));

        var reindexed = HierarchyModel.For(new SystemIndex(system, system), 2, IdText, renamed);
        Assert.NotSame(renamed, reindexed);
        Assert.Equal("New York", reindexed.Root.Name);
    }

    /// <summary>The marks of the rows (decision D245 of the M3 design): a section that the active mod adds, a section
    /// that it changes, and a section of the lower layer.</summary>
    [Fact]
    public void TheMarksFollowTheSectionsOfTheActiveMod()
    {
        var section = new LibreLancer.Data.Ini.Section("Object");

        Assert.Equal(RowMark.None, HierarchyModel.MarkOf(null));
        Assert.Equal(RowMark.Added, HierarchyModel.MarkOf(new Data.Editing.SectionView(section, null, true, true)));
        Assert.Equal(RowMark.Changed, HierarchyModel.MarkOf(new Data.Editing.SectionView(section, null, false, true)));
        Assert.Equal(RowMark.None, HierarchyModel.MarkOf(new Data.Editing.SectionView(section, null, false, false)));
    }

    /// <summary>A create and a delete give the scene a new index, and the new tree has the row of the new item and no row
    /// of the deleted item. It keeps the open groups.</summary>
    [Fact]
    public void TheRowsFollowAnAddAndADelete()
    {
        var system = System();
        var model = HierarchyModel.For(new SystemIndex(system, system), 1, IdText, null);
        model.SetOpen(Group(model, "stations"), true);

        var added = Object("li01_station_1", ArchetypeType.station);
        system.Objects.Add(added);
        system.Objects.RemoveAll(o => o.Nickname == "gate1");
        var after = HierarchyModel.For(new SystemIndex(system, system), 1, IdText, model);

        Assert.NotNull(after.NodeOf(added));
        Assert.Contains(after.NodeOf(added)!, Group(after, "stations").Children);
        Assert.DoesNotContain(after.Rows, r => r.Node.Detail == "gate1" || r.Node.Name == "gate1");
        Assert.True(after.IsOpen(Group(after, "stations")));
    }

    /// <summary>
    /// The next tree of a system that has a new jump gate and the rings of a new lane: the gate is in the gates, and the
    /// lane is one node with its rings in lane order. The open groups stay. The test makes the items by hand. The
    /// retail test of the lanes proves that the scene makes such items from the edit view.
    /// </summary>
    [Fact]
    public void TheNextTreeShowsANewGateAndTheRingsOfANewLane()
    {
        var system = System();
        var model = HierarchyModel.For(new SystemIndex(system, system), 1, IdText, null);
        model.SetOpen(Group(model, "lanes"), true);

        var gate = Object("gate_new", ArchetypeType.jump_gate, 4);
        gate.Dock = new DockAction { Kind = DockKinds.Jump, Target = "li02", Exit = "gate_back" };
        system.Objects.AddRange([gate, Ring("new_1", "new_2", null, 2), Ring("new_2", "new_3", "new_1"),
            Ring("new_3", null, "new_2", 3)]);
        var after = HierarchyModel.For(new SystemIndex(system, system), 1, IdText, model);

        Assert.Contains(after.NodeOf(gate)!, Group(after, "gates").Children);
        var lanes = Group(after, "lanes").Children;
        Assert.Equal(2, lanes.Count);
        Assert.Contains(lanes, lane => lane.Children.Select(c => c.Detail).SequenceEqual(["new_1", "new_2", "new_3"]));
        Assert.True(after.IsOpen(Group(after, "lanes")));
    }

    /// <summary>The plain tree of ForList: a node without a search text matches its name and its detail as before. A
    /// node with a search text also matches a word of that text. A "t:" word matches nothing, and a new tree with the
    /// same identity keeps the open groups (section 4.4 of the cutscene categories design).</summary>
    [Fact]
    public void APlainTreeMatchesTheSearchTextOfANode()
    {
        static HierarchyModel Tree(HierarchyModel? previous)
        {
            var root = new HierarchyNode("root", ObjectKinds.Thn.Script, "Root");
            var group = new HierarchyNode("g", ObjectKinds.Thn.Script, "Group");
            group.Add(new HierarchyNode("a", ObjectKinds.Thn.Script, "alpha", "first", "a"));
            group.Add(new HierarchyNode("b", ObjectKinds.Thn.Script, "beta", "", "b", search: "hidden words\nharbor"));
            root.Add(group);
            return HierarchyModel.ForList(root, "list", previous);
        }

        var model = Tree(null);
        Assert.Equal(["Root", "Group"], RowNames(model));

        model.SetSearch("FIRST");
        Assert.Equal(["Root", "Group", "alpha"], RowNames(model));
        model.SetSearch("harbor hidden");
        Assert.Equal(["Root", "Group", "beta"], RowNames(model));
        Assert.Equal("1 / 2", Group(model, "g").CountText);
        model.SetSearch("t:camera");
        Assert.Equal(0, model.Root.Matches);

        model.SetSearch("");
        model.SetOpen(Group(model, "g"), true);
        var again = Tree(model);
        Assert.Equal(["Root", "Group", "alpha", "beta"], RowNames(again));
        Assert.Equal("", again.NodeOf("a")!.Search);
    }

    /// <summary>
    /// The group "Bases" comes from the bases of W (section F of the bases design), so a new base shows before the save.
    /// It comes after "Stations". A base row is one item: it selects its [Base], and its parts are the rooms, the
    /// characters and the market. The Market row has the blue mark when the active mod adds or changes a [BaseGood] of
    /// the base.
    /// </summary>
    [Fact]
    public void TheBasesGroupShowsANewBaseOfWBeforeTheSave()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session, deckOnly: false);
        var texts = new ItemTexts(session, _ => "", _ => "");
        var system = new StarSystem { Nickname = "Ol01", SourceFile = "" };

        var model = new HierarchyModel(new SystemIndex(system, system), texts.TextOf, null,
            HierarchyModel.BasesOf(session, "Ol01"));

        var bases = Group(model, "bases");
        Assert.Equal("Bases", bases.Name);
        Assert.Equal("3", bases.CountText);
        Assert.Equal(["Harbor Rock", "Ol01_01_Base", "Ol01_02_Base"], bases.Children.Select(c => c.Name));
        var harbor = bases.Children[0];
        Assert.True(harbor.IsCompound);
        Assert.Equal("Ol01_05_Base", harbor.Detail);
        Assert.Equal(BasePlansDeleteTests.Entry, harbor.Item);
        Assert.Equal(RowMark.Added, HierarchyModel.MarkOf(session.Get(BasePlansDeleteTests.Entry)));
        Assert.Equal(["Rooms", "Characters", "Market"], harbor.Children.Select(c => c.Name));
        var rooms = harbor.Children[0];
        Assert.Equal(["Deck", "Bar"], rooms.Children.Select(c => c.Name));
        Assert.Equal("start room, commodity trader, equipment dealer", rooms.Children[0].Detail);
        Assert.Equal(session.Base("Ol01_05_Base")!.Rooms[0].Section, rooms.Children[0].Item);
        var characters = harbor.Children[1];
        Assert.Contains(characters.Children, c => c.Name == "Kim Trader" && c.Detail == "Commodity trader");
        Assert.Contains(characters.Children, c => c.Detail == "Crowd");
        Assert.All(characters.Children, c => Assert.True(session.IsCharacterSection((SectionRef)c.Item!)));
        var market = harbor.Children[2];
        Assert.Equal(new BaseMarket(BasePlansDeleteTests.Entry), market.Item);
        Assert.Equal("2 goods", market.Detail);
        Assert.Equal(session.Base("Ol01_05_Base")!.Market.Select(r => r.Line.Section).Distinct(), market.MarkSections);
        Assert.Equal(RowMark.Changed, HierarchyModel.MarkOfAll(market.MarkSections.Select(s => session.Get(s))));
        var lowerMarket = bases.Children[1].Children.Single(c => c.Name == "Market");
        Assert.Equal(RowMark.None, HierarchyModel.MarkOfAll(lowerMarket.MarkSections.Select(s => session.Get(s))));
    }

    /// <summary>A search shows a base when the base or one of its parts matches. A part shows only when it matches. The
    /// tree of the same system keeps the open base row after the base data changes. A new version of the edit view makes
    /// a new tree, except during a gesture.</summary>
    [Fact]
    public void ASearchShowsABaseWhenTheBaseOrAPartMatches()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session, deckOnly: false);
        var texts = new ItemTexts(session, _ => "", _ => "");
        var system = new StarSystem { Nickname = "Ol01", SourceFile = "" };
        var index = new SystemIndex(system, system);
        var model = HierarchyModel.For(index, 0, texts.TextOf, null, 1, () => HierarchyModel.BasesOf(session, "Ol01"));

        model.SetSearch("harbor");
        Assert.Equal(["Ol01", "Bases", "Harbor Rock"], RowNames(model));
        model.SetSearch("kim");
        Assert.Equal(["Ol01", "Bases", "Harbor Rock", "Characters", "Kim Trader"], RowNames(model));
        Assert.Equal("1 / 3", Group(model, "bases").CountText);

        model.SetSearch("");
        model.SetOpen(Group(model, "bases"), true);
        model.SetOpen(model.NodeOf(BasePlansDeleteTests.Entry)!, true);
        Assert.Same(model, HierarchyModel.For(index, 0, texts.TextOf, model, 1, () => throw new InvalidOperationException()));
        // During a gesture, for example a drag of the gizmo, the tree of the start of the gesture stays.
        Assert.Same(model, HierarchyModel.For(index, 0, texts.TextOf, model, 5, () => throw new InvalidOperationException(),
            inGesture: true));
        var again = HierarchyModel.For(index, 0, texts.TextOf, model, 2, () => HierarchyModel.BasesOf(session, "Ol01"));
        Assert.NotSame(model, again);
        Assert.Equal(["Ol01", "Bases", "Harbor Rock", "Rooms", "Characters", "Market", "Ol01_01_Base", "Ol01_02_Base"],
            RowNames(again));
    }

    /// <summary>
    /// The tree of Li01 with the nebula and the field of Zone_cloud of the scene workspace, and their rows. The tree
    /// gets the file and the hole zones of each volume from <see cref="HierarchyModel.VolumesOf"/>, as the panel gives
    /// them.
    /// </summary>
    private static (HierarchyModel Tree, HierarchyNode Nebula, HierarchyNode Field) VolumeRows(EditSession session)
    {
        var zone = new Zone { Nickname = "Zone_cloud" };
        var nebula = new Nebula { SourceFile = @"solar\nebula\cloud.ini", Zone = zone };
        var field = new AsteroidField { SourceFile = @"solar\asteroids\rocks.ini", Zone = zone };
        var system = new StarSystem { Nickname = "Li01", SourceFile = "", Zones = [zone], Nebulae = [nebula], AsteroidFields = [field] };
        var sections = new Dictionary<object, SectionRef>
        {
            [nebula] = VolumeNebula,
            [field] = VolumeField,
        };
        var tree = HierarchyModel.For(new SystemIndex(system, system), 0, IdText, null, 1,
            volumes: HierarchyModel.VolumesOf(session, item => sections.GetValueOrDefault(item)));
        return (tree, tree.NodeOf(nebula)!, tree.NodeOf(field)!);
    }

    private static readonly SectionRef VolumeNebula = SceneWorkspace.Li01("Nebula", "Zone_cloud");

    private static readonly SectionRef VolumeField = SceneWorkspace.Li01("Asteroids", "Zone_cloud");

    /// <summary>The marks of the rows of the nebula and the field of Zone_cloud, as the panel draws them.</summary>
    private static (RowMark Nebula, RowMark Field) VolumeMarks(EditSession session, HierarchyNode nebula,
        HierarchyNode field) =>
        (HierarchyModel.RowMarkOf(nebula, VolumeNebula, session), HierarchyModel.RowMarkOf(field, VolumeField, session));

    /// <summary>
    /// The row of a nebula or a field also shows a change of its file and its hole zones (section F of the fields
    /// design). So it gets the blue bar when only its file changes, or when one of its hole zones changes. The cloud
    /// file has the holes Zone_hole and Zone_ring, and the rocks file has the hole Zone_hole. A delete of a section of
    /// the lower file is a change of the file too. An undo takes the mark away. The zone of the volume has its own row,
    /// so a change of it does not mark the row of the volume.
    /// </summary>
    [Fact]
    public void TheRowOfAVolumeShowsAChangeOfItsFileOrOfAHoleZone()
    {
        using var ws = SceneWorkspace.Create();
        var session = ws.Session("act");
        var (_, nebulaRow, fieldRow) = VolumeRows(session);
        var fog = session.Sections(SceneWorkspace.CloudPath).First(s => s.Id.Type == "Fog");
        var loot = session.Sections(SceneWorkspace.RocksPath).Last(s => s.Id.Type == "LootableZone");

        Assert.Equal(SceneWorkspace.CloudPath, nebulaRow.Volume!.File);
        Assert.Equal([SceneWorkspace.Zone("Zone_ring"), SceneWorkspace.Zone("Zone_hole")], nebulaRow.Volume.HoleZones);
        Assert.Equal(SceneWorkspace.RocksPath, fieldRow.Volume!.File);
        Assert.Equal([SceneWorkspace.Zone("Zone_hole")], fieldRow.Volume.HoleZones);
        Assert.Equal((RowMark.None, RowMark.None), VolumeMarks(session, nebulaRow, fieldRow));

        session.Execute(EditCommand.SetLinesFromText(fog, "near", ["10"]));
        Assert.Equal((RowMark.Changed, RowMark.None), VolumeMarks(session, nebulaRow, fieldRow));
        session.Undo();
        session.Execute(EditCommand.DeleteSection(loot));
        Assert.Equal((RowMark.None, RowMark.Changed), VolumeMarks(session, nebulaRow, fieldRow));
        session.Undo();
        session.Execute(EditCommand.SetLinesFromText(SceneWorkspace.Zone("Zone_ring"), "pos", ["1, 2, 3"]));
        Assert.Equal((RowMark.Changed, RowMark.None), VolumeMarks(session, nebulaRow, fieldRow));
        session.Undo();
        session.Execute(EditCommand.SetLinesFromText(SceneWorkspace.Zone("Zone_hole"), "pos", ["1, 2, 3"]));
        Assert.Equal((RowMark.Changed, RowMark.Changed), VolumeMarks(session, nebulaRow, fieldRow));
        session.Undo();
        Assert.Equal((RowMark.None, RowMark.None), VolumeMarks(session, nebulaRow, fieldRow));
        session.Execute(EditCommand.SetLinesFromText(SceneWorkspace.Zone("Zone_cloud"), "pos", ["1, 2, 3"]));
        Assert.Equal((RowMark.None, RowMark.None), VolumeMarks(session, nebulaRow, fieldRow));
        Assert.Null(VolumeCommands.MarkSourcesOf(session, SceneWorkspace.Zone("Zone_cloud")));
    }

    /// <summary>
    /// The mark of a file change stays after the save, because the patch of the active mod changes the file. A row
    /// without the file and the hole zones of its volume gives no mark for a change of the file.
    /// </summary>
    [Fact]
    public void TheRowOfAVolumeKeepsTheMarkOfASavedFileChange()
    {
        using var ws = SceneWorkspace.Create();
        var session = ws.Session("act");
        var loot = session.Sections(SceneWorkspace.RocksPath).Last(s => s.Id.Type == "LootableZone");
        session.Execute(EditCommand.DeleteSection(loot));
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join(", ", saved.Problems));
        session.Dispose();

        var again = ws.Session("act");
        var (_, nebulaRow, fieldRow) = VolumeRows(again);
        var plain = new HierarchyNode("f:Zone_cloud", ObjectKinds.AsteroidField, "Zone_cloud");

        Assert.Equal((RowMark.None, RowMark.Changed), VolumeMarks(again, nebulaRow, fieldRow));
        Assert.Equal(RowMark.None, HierarchyModel.RowMarkOf(plain, VolumeField, again));
    }

    /// <summary>The row of a new nebula has the "+" of an added section. This is also true when it shares a file of the
    /// base game with another nebula. The other nebula keeps no mark, because its file does not change.</summary>
    [Fact]
    public void TheRowOfANewVolumeHasTheAddedMark()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var plan = Data.Editing.Scene.VolumePlans.Create(session, "Li01", Data.Editing.Scene.VolumeKind.Nebula,
            VolumePlanWorkspace.MistNebula, Data.Editing.Scene.VolumeFileMode.Share, null,
            new Data.Editing.Scene.VolumeZone(Position: new System.Numerics.Vector3(0, 0, 9000)));
        session.Execute(plan.Command!);
        HierarchyNode Row(SectionRef volume) =>
            new("n:x", ObjectKinds.Nebula, "x") { Volume = VolumeCommands.MarkSourcesOf(session, volume) };

        Assert.Equal(VolumePlanWorkspace.MistPath, VolumeCommands.MarkSourcesOf(session, plan.Volume!)!.File);
        Assert.Equal(RowMark.Added, HierarchyModel.RowMarkOf(Row(plan.Volume!), plan.Volume!, session));
        Assert.Equal(RowMark.None,
            HierarchyModel.RowMarkOf(Row(VolumePlanWorkspace.MistNebula), VolumePlanWorkspace.MistNebula, session));
    }

    /// <summary>
    /// The row of a nebula or a field shows the robot glyph of an agent edit of its file (section 8.5 of the MCP1
    /// design). An agent delete of a section of the file gives the glyph too. The section of the volume itself has no
    /// agent mark, and an edit of the user gives no glyph. An undo takes the glyph away.
    /// </summary>
    [Fact]
    public void TheRowOfAVolumeShowsTheAgentGlyphForAnAgentEditOfItsFile()
    {
        using var ws = SceneWorkspace.Create();
        var session = ws.Session("act");
        var marks = new Editor.Agent.AgentMarks(() => DateTime.UtcNow);
        marks.Track(session);
        var (tree, nebulaRow, fieldRow) = VolumeRows(session);
        var fog = session.Sections(SceneWorkspace.CloudPath).First(s => s.Id.Type == "Fog");
        var loot = session.Sections(SceneWorkspace.RocksPath).Last(s => s.Id.Type == "LootableZone");
        (bool Nebula, bool Field) Glyphs() =>
            (tree.AgentMarked(nebulaRow, VolumeNebula, marks), tree.AgentMarked(fieldRow, VolumeField, marks));
        void Agent(EditCommand command)
        {
            using var batch = session.BeginBatch("Agent edit", EditOrigin.Agent);
            batch.Run(command);
            batch.Commit();
        }

        Agent(EditCommand.SetLinesFromText(fog, "near", ["10"]));
        Assert.Equal((true, false), Glyphs());
        Assert.False(marks.Marked(VolumeNebula));
        session.Undo();
        Assert.Equal((false, false), Glyphs());

        Agent(EditCommand.DeleteSection(loot));
        Assert.Equal((false, true), Glyphs());
        session.Undo();
        Agent(EditCommand.SetLinesFromText(SceneWorkspace.Zone("Zone_hole"), "pos", ["1, 2, 3"]));
        Assert.Equal((true, true), Glyphs());
        session.Undo();

        session.Execute(EditCommand.SetLinesFromText(fog, "near", ["10"]));
        Assert.Equal((false, false), Glyphs());
    }
}
