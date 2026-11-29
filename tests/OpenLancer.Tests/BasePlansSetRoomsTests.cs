using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The change of the rooms of a base that the active mod adds (section C.5 of the bases design, owner decision O28). The
/// workspace is the station workspace of the create tests with two more bases. Ol02_02_Base is a station with a deck,
/// the shared bar, a ship dealer room, a commodity trader room and a second deck without a door. Its ship dealer stands
/// in the ship dealer room. Ol02_03_Base is a planet base whose start room is Planetscape. The data is made up.
/// </summary>
public sealed class BasePlansSetRoomsTests
{
    private const string New = BasePlansDeleteTests.New;
    private const string Station2 = "Ol02_02_Base";
    private const string Planet2 = "Ol02_03_Base";
    private const string Station2Path = @"DATA\UNIVERSE\SYSTEMS\OL02\BASES\ol02_02_base.ini";
    private const string ShipDealerPath = @"DATA\UNIVERSE\SYSTEMS\OL02\BASES\ROOMS\ol02_02_shipdealer.ini";
    private const string ShipDealerValue = @"Universe\Systems\Ol02\Bases\Rooms\ol02_02_shipdealer.ini";

    private static readonly string NewFile = BasePlansDeleteTests.NewFile;
    private static readonly string DeckCopy = ContentPaths.NewRoomFile("act", New, "Deck");
    private static readonly string ShipDealerCopy = ContentPaths.NewRoomFile("act", New, "ShipDealer");

    /// <summary>The texts of the game for the tests: the texts of the create tests, the ship dealer of Ol02_02_Base and
    /// the name of its faction.</summary>
    internal static readonly Dictionary<string, string> Names = new(BasePlansCreateTests.GameTexts)
    {
        ["1105"] = "Red Hand\nTest Station Ship Dealer\nIvo Keel",
        ["3002"] = "Red Hand",
    };

    private const string MoreBases = """
        [Base]
        nickname = Ol02_02_Base
        system = Ol02
        strid_name = 1004
        file = Universe\Systems\Ol02\Bases\ol02_02_base.ini
        [Base]
        nickname = Ol02_03_Base
        system = Ol02
        strid_name = 1005
        file = Universe\Systems\Ol02\Bases\ol02_03_base.ini

        """;

    /// <summary>The bar data of <see cref="BaseWorkspace.MBases"/> with the ship dealer of Ol02_02_Base. The dealer has a
    /// bribe line, which a copy leaves out.</summary>
    private const string MBases = BaseWorkspace.MBases + """

        [MBase]
        nickname = Ol02_02_Base
        local_faction = ol_pirates
        [GF_NPC]
        nickname = ol02_02_shipdealer
        body = ol_body
        head = ol_head
        lefthand = ol_left
        righthand = ol_right
        individual_name = 1105
        affiliation = ol_pirates
        voice = ol_voice
        bribe = ol_grp, 1000, 5004
        [MRoom]
        nickname = ShipDealer
        character_density = 1
        fixture = ol02_02_shipdealer, Zs/NPC/ShipDealer/01/A/Stand, scripts\vendors\ol_shipdealer_fidget.thn, ShipDealer
        """;

    /// <summary>The station workspace of the create tests with the full system file, the two more bases and a name for
    /// each faction.</summary>
    private static TestWorkspace Workspace()
    {
        var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        AddBases(ws);
        return ws;
    }

    /// <summary>Writes the two more bases, their bar data and a name for each faction into the base folder of a
    /// workspace of <see cref="BasePlansCreateTests.Workspace"/>.</summary>
    internal static void AddBases(TestWorkspace ws)
    {
        ws.WriteBase(BaseWorkspace.UniversePath, BaseWorkspace.Universe.Replace("[system]\nnickname = Ol01",
            MoreBases + "[system]\nnickname = Ol01", StringComparison.Ordinal));
        ws.WriteBase(@"DATA\initialworld.ini", """
            [Group]
            nickname = ol_grp
            ids_name = 3001
            [Group]
            nickname = ol_pirates
            ids_name = 3002
            """);
        ws.WriteBase(BaseWorkspace.MBasesPath, MBases);
        ws.WriteBase(Station2Path, """
            [BaseInfo]
            nickname = Ol02_02_Base
            start_room = Deck
            [Room]
            nickname = Deck
            file = Universe\Systems\Ol02\Bases\Rooms\ol02_02_deck.ini
            [Room]
            nickname = Bar
            file = Universe\Systems\Ol01\Bases\Rooms\ol_shared_bar.ini
            [Room]
            nickname = ShipDealer
            file = Universe\Systems\Ol02\Bases\Rooms\ol02_02_shipdealer.ini
            [Room]
            nickname = Trader
            file = Universe\Systems\Ol02\Bases\Rooms\ol02_02_trader.ini
            [Room]
            nickname = Deck2
            file = Universe\Systems\Ol02\Bases\Rooms\ol02_02_deck2.ini
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\OL02\BASES\ROOMS\ol02_02_deck.ini", """
            [Room_Info]
            set_script = Scripts\Bases\ol_deck_set.thn
            [Hotspot]
            name = IDS_HOTSPOT_BAR
            behavior = ExitDoor
            room_switch = Bar
            [Hotspot]
            name = IDS_HOTSPOT_COMMODITYTRADER_ROOM
            behavior = ExitDoor
            room_switch = Trader
            [Hotspot]
            name = IDS_HOTSPOT_SHIPDEALER_ROOM
            behavior = ExitDoor
            room_switch = ShipDealer
            """);
        ws.WriteBase(ShipDealerPath, """
            [Room_Info]
            set_script = Scripts\Bases\ol_shipdealer_set.thn
            [ForSaleShipPlacement]
            name = X/Shipcentre/01
            [Hotspot]
            name = IDS_HOTSPOT_DECK
            behavior = ExitDoor
            room_switch = Deck
            [Hotspot]
            name = IDS_HOTSPOT_BAR
            behavior = ExitDoor
            room_switch = Bar
            [Hotspot]
            name = IDS_HOTSPOT_EQUIPMENTDEALER_ROOM
            behavior = ExitDoor
            room_switch = Deck
            set_virtual_room = Equipment
            [Hotspot]
            name = IDS_HOTSPOT_SHIPDEALER_ROOM
            behavior = ExitDoor
            room_switch = ShipDealer
            [Hotspot]
            name = IDS_HOTSPOT_SHIPDEALER
            behavior = StartShipDealer
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\OL02\BASES\ROOMS\ol02_02_trader.ini", """
            [Room_Info]
            set_script = Scripts\Bases\ol_deck_set.thn
            [Hotspot]
            name = IDS_HOTSPOT_DECK
            behavior = ExitDoor
            room_switch = Deck
            [Hotspot]
            name = IDS_HOTSPOT_COMMODITYTRADER
            behavior = StartDealer
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\OL02\BASES\ROOMS\ol02_02_deck2.ini", """
            [Room_Info]
            set_script = Scripts\Bases\ol_deck_set.thn
            [Hotspot]
            name = IDS_HOTSPOT_DECK
            behavior = ExitDoor
            room_switch = Deck
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\OL02\BASES\ol02_03_base.ini", """
            [BaseInfo]
            nickname = Ol02_03_Base
            start_room = Planetscape
            [Room]
            nickname = Planetscape
            file = Universe\Systems\Ol02\Bases\Rooms\ol02_03_planetscape.ini
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\OL02\BASES\ROOMS\ol02_03_planetscape.ini", """
            [Room_Info]
            set_script = Scripts\Bases\ol_city_set.thn
            [PlayerShipPlacement]
            name = X/Shipcentre/01
            """);
    }

    /// <summary>A text source of the host that knows <see cref="Names"/>.</summary>
    internal static Func<SectionRef, string, string?> Texts(EditSession session) => (section, key) =>
        session.Get(section) is { } view && SceneSections.Last(view, key) is { } value &&
        Names.TryGetValue(value, out var text)
            ? text
            : null;

    /// <summary>Makes the new base Ol01_05_Base "Harbor Rock" from a template, with a station for a station
    /// template.</summary>
    private static void Create(EditSession session, string template = BaseWorkspace.Station,
        IReadOnlyList<string>? rooms = null)
    {
        var station = template is BaseWorkspace.Station or BaseWorkspace.Pirate;
        var plan = BasePlans.Create(session, new BaseSpec(New, "Ol01", template, "Harbor Rock")
        {
            Dock = station ? new DockSpec { Position = new Vector3(5000, 0, -3000) } : null,
            Rooms = rooms,
            Text = Texts(session),
        });
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    /// <summary>Plans a change of the rooms, checks that it can run and that each text of the plan is STE, and runs
    /// it.</summary>
    private static BasePlan Run(EditSession session, RoomSpec spec)
    {
        var plan = BasePlans.SetRooms(session, spec with { Text = Texts(session) });
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        BasePlansDeleteTests.AssertSte(plan);
        session.Execute(plan.Command!);
        return plan;
    }

    private static RoomSpec Add(string room, string from) => new(New) { Add = [new RoomRow(room, from)] };

    /// <summary>The sections of a room file as "type name", with the name of a hotspot and its door target.</summary>
    private static string[] Hotspots(EditSession session, string path) =>
        session.WorkingSections(path)!.Select(s => s.Name == "Hotspot"
                ? $"{BaseTemplate.Last(s, "name")} > {BaseTemplate.Last(s, "room_switch")}" +
                  (BaseTemplate.Last(s, "set_virtual_room") is { } v ? $" ({v})" : "")
                : s.Name)
            .ToArray();

    private static SectionRef Room(string room) => new(NewFile, new SectionIdentity("Room", room));

    private static string? FileOf(EditSession session, string room) => SceneSections.Last(session.Get(Room(room))!, "file");

    /// <summary>The problems of the base checks of the new base that tell a door or an error.</summary>
    private static string[] DoorProblems(EditSession session) =>
        BaseChecks.Problems(session, New)
            .Where(p => p.Severity == DiagnosticSeverity.Error || p.Message.StartsWith("The door", StringComparison.Ordinal))
            .Select(p => p.Message)
            .ToArray();

    /// <summary>
    /// The example A4 of the design. The ship dealer room of another station comes to a base with a deck and a bar. Its
    /// doors lead to rooms of the base, so the room keeps the room file of the other base. The deck of the base is a
    /// file of the game, so it gets a copy with a door to the new room. The door is a copy of the door of the deck of
    /// the other base, and it goes after the last door or virtual room. The ship dealer comes with the room, before the
    /// rooms of the block, with a name of three lines and without its bribe.
    /// </summary>
    [Fact]
    public void ANewRoomGetsADoorFromTheStartRoomAndItsDealer()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);

        var plan = Run(session, Add("shipdealer", Station2));

        Assert.Equal("Set rooms of Ol01_05_Base", plan.Label);
        Assert.Equal([DeckCopy], plan.Files);
        Assert.Equal(["Room Deck", "Room Bar", "Room ShipDealer"],
            session.Sections(NewFile).Skip(1).Select(s => $"{s.Id.Type} {s.Id.Key}"));
        Assert.Equal(ShipDealerValue, FileOf(session, "ShipDealer"));
        Assert.Equal(@"MODS\act\BASES\ROOMS\Ol01_05_Base_Deck.ini", FileOf(session, "Deck"));
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_BAR > Bar", "IDS_HOTSPOT_COMMODITYTRADER_ROOM > Trader",
                "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM > Equipment", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_COMMODITYTRADER > ", "IDS_HOTSPOT_EQUIPMENTDEALER > "],
            Hotspots(session, DeckCopy));
        var fix = Assert.Single(plan.Fixes);
        Assert.Equal((Room("Deck"), "file"), (fix.Section, fix.Key));
        Assert.Equal($"The room Deck uses a copy of its room file at {DeckCopy}. It gets a door to ShipDealer.", fix.Text);

        var view = session.Base(New)!;
        Assert.Equal(["Deck", "Bar", "ShipDealer"], view.Rooms.Select(r => r.Nickname));
        Assert.True(view.Rooms[2].Shared);
        Assert.Equal(["MVendor", "BaseFaction", "GF_NPC Ol01_05_Base_bartender", "GF_NPC Ol01_05_Base_trader",
                "GF_NPC Ol01_05_Base_npc_1", "GF_NPC Ol01_05_Base_shipdealer", "MRoom Bar", "MRoom Deck", "MRoom ShipDealer"],
            view.MBaseParts.Select(p => p.Id.Key == null ? p.Id.Type : $"{p.Id.Type} {p.Id.Key}"));
        var dealer = BaseWorkspace.MBasePart(session, New, "GF_NPC", "Ol01_05_Base_shipdealer");
        Assert.Equal(["nickname", "body", "head", "lefthand", "righthand", "individual_name", "affiliation", "voice"],
            session.Get(dealer)!.Entries.Select(e => e.Name));
        Assert.True(StringPlaceholder.TryParse(SceneSections.Last(session.Get(dealer)!, "individual_name")!, out var name));
        Assert.Equal("Red Hand\nHarbor Rock Ship Dealer\nIvo Keel", session.Text(name));
        var room = BaseWorkspace.MBasePart(session, New, "MRoom", "ShipDealer");
        Assert.Equal(["nickname = ShipDealer", "character_density = 1",
                @"fixture = Ol01_05_Base_shipdealer, Zs/NPC/ShipDealer/01/A/Stand, scripts\vendors\ol_shipdealer_fidget.thn, ShipDealer"],
            session.Get(room)!.Entries.Select(e => $"{e.Name} = {string.Join(", ", e.Values)}"));
        Assert.Equal(new[] { dealer, room }, plan.Characters.Append(room));
        Assert.Contains(Room("ShipDealer"), plan.Adds);
        Assert.Equal(Room("ShipDealer"), plan.SelectAfter);
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// The new room has a door to a room that the base does not have. So it gets a copy of its room file without that
    /// door. The deck of the base is a copy of the active mod that only this base uses. So the door to the new room goes
    /// into that file in its place.
    /// </summary>
    [Fact]
    public void ADoorToARoomThatTheBaseDoesNotHaveGoesInACopyOfTheNewRoom()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, rooms: ["Deck"]);

        var plan = Run(session, Add("ShipDealer", Station2));

        Assert.Equal([ShipDealerCopy], plan.Files);
        Assert.Equal(@"MODS\act\BASES\ROOMS\Ol01_05_Base_ShipDealer.ini", FileOf(session, "ShipDealer"));
        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "IDS_HOTSPOT_DECK > Deck",
                "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM > Deck (Equipment)", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_SHIPDEALER > "],
            Hotspots(session, ShipDealerCopy));
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_COMMODITYTRADER_ROOM > Trader",
                "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM > Equipment", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_COMMODITYTRADER > ", "IDS_HOTSPOT_EQUIPMENTDEALER > "],
            Hotspots(session, DeckCopy));
        Assert.Contains(new SectionRef(DeckCopy, new SectionIdentity("Hotspot", null, null, 2)), plan.Adds);
        Assert.Equal([$"The room ShipDealer uses a copy of the room file of Ol02_02_Base at {ShipDealerCopy}. It has no " +
                      "door to Bar, because the base has no such room.",
                $"The room file {DeckCopy} of the room Deck changes. It gets a door to ShipDealer."],
            plan.Fixes.Select(f => f.Text));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// A planet base whose start room is Planetscape gets the ship dealer room of a planet base whose start room is
    /// Cityscape. In the copy of the new room, the door to Cityscape leads to Planetscape, and its virtual room follows.
    /// The planetscape gets a copy of the door to the ship dealer room of the cityscape of the other base.
    /// </summary>
    [Fact]
    public void TheDoorToTheStartRoomOfTheOtherBaseLeadsToTheStartRoomOfTheBase()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, Planet2);
        var planetscape = ContentPaths.NewRoomFile("act", New, "Planetscape");

        var plan = Run(session, Add("ShipDealer", BaseWorkspace.Planet));

        Assert.Equal([planetscape, ShipDealerCopy], plan.Files.Order(StringComparer.Ordinal));
        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "ForSaleShipPlacement",
                "IDS_HOTSPOT_PLANETSCAPE > Planetscape (Planetscape)",
                "IDS_HOTSPOT_SHIPDEALER > "],
            Hotspots(session, ShipDealerCopy));
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer"],
            Hotspots(session, planetscape));
        Assert.Contains(plan.Fixes, f => f.Text == $"The room ShipDealer uses a copy of the room file of Ol01_02_Base at " +
                                                  $"{ShipDealerCopy}. Its door to Cityscape leads to Planetscape.");
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// The cityscape of a planet base is its start room, so no room of that base has a door to it. The new door gets the
    /// usual retail name of a door to a cityscape. The copy of the cityscape loses its door to the ship dealer room, so
    /// it gets a door back to the planetscape with the usual name. The scene of the cityscape shows the small terrain, so
    /// the base gets the terrain line of the other base.
    /// </summary>
    [Fact]
    public void ARoomWithATerrainSceneBringsTheTerrainLineAndGetsTheUsualDoorName()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, Planet2);
        var entry = BasePlansDeleteTests.Entry;

        var plan = Run(session, Add("Cityscape", BaseWorkspace.Planet));

        Assert.Equal("ol_rock_tiny", SceneSections.Last(session.Get(entry)!, "terrain_tiny"));
        Assert.Null(SceneSections.Last(session.Get(entry)!, "terrain_sml"));
        Assert.Contains(plan.Fixes, f => f.Section == entry && f.Key == "terrain_tiny" &&
                                         f.Text == "The base gets the line terrain_tiny of Ol01_02_Base, because a scene " +
                                                   "of the room Cityscape shows the template $terrain_tiny.");
        Assert.Contains(entry, plan.Changes);
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_EXIT > Cityscape"],
            Hotspots(session, ContentPaths.NewRoomFile("act", New, "Planetscape")));
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_PLANETSCAPE > Planetscape"],
            Hotspots(session, ContentPaths.NewRoomFile("act", New, "Cityscape")));
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Message.Contains("$terrain_", StringComparison.Ordinal));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>A terrain line that the base already has stays. The room brings only the terrain lines that the base
    /// does not have, so the plan lists no terrain fix.</summary>
    [Fact]
    public void ATerrainLineThatTheBaseHasStays()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, Planet2);
        var entry = BasePlansDeleteTests.Entry;
        session.Execute(EditCommand.SetLines(entry, "terrain_tiny", [[new LibreLancer.Data.Ini.StringValue("ol_rock_own")]]));

        var plan = Run(session, Add("Cityscape", BaseWorkspace.Planet));

        Assert.Equal(["ol_rock_own"], EditSessionTests.Values(session, entry, "terrain_tiny"));
        Assert.DoesNotContain(plan.Fixes, f => f.Key.StartsWith("terrain_", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A door that sets a virtual room goes when its room of the base has no such virtual room. The deck of the
    /// pirate base has no equipment dealer as a virtual room.</summary>
    [Fact]
    public void ADoorThatSetsAVirtualRoomThatItsRoomDoesNotHaveGoes()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, BaseWorkspace.Pirate);

        var plan = Run(session, Add("ShipDealer", Station2));

        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "IDS_HOTSPOT_DECK > Deck", "IDS_HOTSPOT_BAR > Bar",
                "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer", "IDS_HOTSPOT_SHIPDEALER > "],
            Hotspots(session, ShipDealerCopy));
        Assert.Contains(plan.Fixes, f => f.Text.EndsWith("It has no door to the Equipment of Deck, because that room of " +
                                                         "the base has no Equipment.", StringComparison.Ordinal));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// A removed room goes with its [MRoom], the bartender of the bar and the character of the crowd of the bar. The npc
    /// line of that character goes as a safe fix, and the name text of the bartender goes. The deck of the base is a file
    /// of the game, so it gets a copy without the door to the bar.
    /// </summary>
    [Fact]
    public void ARemovedRoomGoesWithItsCharactersAndTheDoorsToIt()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var bartender = BaseWorkspace.MBasePart(session, New, "GF_NPC", "Ol01_05_Base_bartender");
        Assert.True(StringPlaceholder.TryParse(SceneSections.Last(session.Get(bartender)!, "individual_name")!, out var name));

        var plan = Run(session, new RoomSpec(New) { Remove = ["bar"] });

        Assert.Equal(["Room Deck"], session.Sections(NewFile).Skip(1).Select(s => $"{s.Id.Type} {s.Id.Key}"));
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_COMMODITYTRADER_ROOM > Trader",
                "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM > Equipment", "IDS_HOTSPOT_COMMODITYTRADER > ",
                "IDS_HOTSPOT_EQUIPMENTDEALER > "],
            Hotspots(session, DeckCopy));
        var view = session.Base(New)!;
        Assert.Equal(["Ol01_05_Base_trader"], view.Characters.Select(c => c.Nickname));
        Assert.Equal(["MVendor", "BaseFaction", "GF_NPC", "MRoom"], view.MBaseParts.Select(p => p.Id.Type));
        Assert.Empty(EditSessionTests.Values(session, BaseWorkspace.MBasePart(session, New, "BaseFaction"), "npc"));
        Assert.Null(session.Text(name));
        Assert.Equal((Room("Bar"), DeleteReason.Target), (plan.Deletes[0].Section, plan.Deletes[0].Why));
        Assert.Equal(["fixture = Ol01_05_Base_bartender", "nickname = Bar", "room = Bar"],
            plan.Deletes.Skip(1).Select(d => d.Cause!).Order(StringComparer.Ordinal));
        Assert.Contains(plan.Fixes, f => f.Key == "npc" && f.Part);
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// A character goes only when each of its rooms goes. The character of the crowd stands in the bar by its room line
    /// and in the deck by a fixture. So a remove of the bar keeps the character, its name and its npc line.
    /// </summary>
    [Fact]
    public void ACharacterThatAlsoStandsInAKeptRoomStays()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        const string crowd = "Ol01_05_Base_npc_1";
        var deck = BaseWorkspace.MBasePart(session, New, "MRoom", "Deck");
        var fixtures = session.Get(deck)!.Lines("fixture").Select(l => string.Join(", ", l.Values.Select(v => v.ToString())))
            .Append($"{crowd}, Zs/NPC/Trader/02/A/Stand, scripts\\vendors\\ol_trader_fidget.thn, trader")
            .ToList();
        session.Execute(EditCommand.SetLinesFromText(deck, "fixture", fixtures));
        var character = BaseWorkspace.MBasePart(session, New, "GF_NPC", crowd);
        var name = SceneSections.Last(session.Get(character)!, "individual_name");

        Run(session, new RoomSpec(New) { Remove = ["bar"] });

        Assert.Contains(crowd, session.Base(New)!.Characters.Select(c => c.Nickname));
        Assert.DoesNotContain("Ol01_05_Base_bartender", session.Base(New)!.Characters.Select(c => c.Nickname));
        Assert.Equal([crowd], EditSessionTests.Values(session, BaseWorkspace.MBasePart(session, New, "BaseFaction"), "npc"));
        Assert.Equal(name, SceneSections.Last(session.Get(character)!, "individual_name"));
    }

    /// <summary>
    /// A room of the active mod goes with its room file, when no other room uses the file. The deck of the base is a copy
    /// of the active mod, so its door to the room goes in its place.
    /// </summary>
    [Fact]
    public void ARemovedRoomOfTheModTakesItsFileAndTheDoorGoesInItsPlace()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, rooms: ["Deck"]);
        Run(session, Add("ShipDealer", Station2));

        var plan = Run(session, new RoomSpec(New) { Remove = ["ShipDealer"] });

        Assert.Equal([ShipDealerCopy.ToUpperInvariant()], plan.RemovedFiles.Select(f => f.ToUpperInvariant()));
        Assert.False(session.HasFile(ShipDealerCopy));
        Assert.DoesNotContain("IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer", Hotspots(session, DeckCopy));
        Assert.Contains(plan.Deletes, d => d.Section.Path.Equals(DeckCopy, StringComparison.OrdinalIgnoreCase) &&
                                           d.Cause == "room_switch = ShipDealer");
        Assert.Equal(["Ol01_05_Base_trader"], session.Base(New)!.Characters.Select(c => c.Nickname));
        Assert.Empty(plan.Files);
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>The start room goes only with a new start room. The bar then becomes the start room, and its file gets
    /// a copy without the door to the deck. The base is then of another kind, so the plan warns.</summary>
    [Fact]
    public void TheStartRoomGoesOnlyWithANewStartRoom()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var info = new SectionRef(NewFile, new SectionIdentity("BaseInfo", New));

        var refused = BasePlans.SetRooms(session, new RoomSpec(New) { Remove = ["Deck"] });
        var plan = Run(session, new RoomSpec(New) { Remove = ["Deck"], StartRoom = "bar" });

        Assert.Equal((BasePlans.StartRoomGoes, "remove[0]"), (refused.Refusals[0].Rule, refused.RefusedPart));
        Assert.Equal("The start room Deck cannot go. Give another start room in start_room, or replace the room with a " +
                     "room Deck of another base.", refused.Refusals[0].Message);
        Assert.Equal("The start room Bar makes Ol01_05_Base a base of another kind. Before, it was a station base. A new " +
                     "room must come from a base of the same kind.", Assert.Single(plan.Warnings).Message);
        Assert.Equal("Bar", SceneSections.Last(session.Get(info)!, "start_room"));
        Assert.Contains(info, plan.Changes);
        Assert.Equal(["Room_Info"], Hotspots(session, ContentPaths.NewRoomFile("act", New, "Bar")));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// A new room becomes the start room, and the old start room stays. The door of the bar to the deck stays a door to
    /// the deck, because the base keeps its deck. The deck gets a door to the bar, so the player can walk back to the
    /// start room. The kind of the base changes, so the plan warns.
    /// </summary>
    [Fact]
    public void ANewStartRoomKeepsTheDoorToTheOldStartRoomAndGetsADoorBack()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, rooms: ["Deck"]);

        var plan = Run(session, Add("Bar", Station2) with { StartRoom = "Bar" });

        Assert.Equal("Bar", SceneSections.Last(session.Get(new SectionRef(NewFile, new SectionIdentity("BaseInfo", New)))!,
            "start_room"));
        Assert.Empty(plan.Files);
        Assert.Equal(@"Universe\Systems\Ol01\Bases\Rooms\ol_shared_bar.ini", FileOf(session, "Bar"));
        Assert.Equal(["Room_Info", "IDS_HOTSPOT_DECK > Deck"], Hotspots(session, BaseWorkspace.BarPath));
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_COMMODITYTRADER_ROOM > Trader",
                "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM > Equipment", "IDS_HOTSPOT_BAR > Bar", "IDS_HOTSPOT_COMMODITYTRADER > ",
                "IDS_HOTSPOT_EQUIPMENTDEALER > "],
            Hotspots(session, DeckCopy));
        Assert.Equal([$"The room file {DeckCopy} of the room Deck changes. It gets a door to Bar."],
            plan.Fixes.Select(f => f.Text));
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal("The start room Bar makes Ol01_05_Base a base of another kind. Before, it was a station base. A new " +
                     "room must come from a base of the same kind.", warning.Message);
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>A change of the start room to a room that the base keeps, with a new room. The new room keeps its door
    /// to the deck, because the base keeps its deck. The new start room gets the door to the new room.</summary>
    [Fact]
    public void ANewRoomGetsItsDoorFromAKeptRoomThatBecomesTheStartRoom()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var barCopy = ContentPaths.NewRoomFile("act", New, "Bar");

        var plan = Run(session, Add("ShipDealer", Station2) with { StartRoom = "Bar" });

        Assert.Equal([barCopy], plan.Files);
        Assert.Equal(ShipDealerValue, FileOf(session, "ShipDealer"));
        Assert.Equal(@"Universe\Systems\Ol01\Bases\Rooms\ol01_01_deck.ini", FileOf(session, "Deck"));
        Assert.Equal(["Room_Info", "IDS_HOTSPOT_DECK > Deck", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer"],
            Hotspots(session, barCopy));
        Assert.Equal([$"The room Bar uses a copy of its room file at {barCopy}. It gets a door to ShipDealer."],
            plan.Fixes.Select(f => f.Text));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// The deck goes, the bar becomes the start room, and the ship dealer room of another station comes. The door of the
    /// new room to the deck of the other station goes. It does not lead to the bar, because a bar and a deck are start
    /// rooms of two kinds, and the door has the name of a deck. The door of the new room to the bar stays.
    /// </summary>
    [Fact]
    public void ADoorToTheStartRoomOfTheOtherBaseGoesWhenTheStartRoomsAreOfTwoKinds()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);

        var plan = Run(session, Add("ShipDealer", Station2) with { Remove = ["Deck"], StartRoom = "Bar" });

        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "IDS_HOTSPOT_BAR > Bar", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_SHIPDEALER > "],
            Hotspots(session, ShipDealerCopy));
        Assert.Equal(["Room_Info", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer"],
            Hotspots(session, ContentPaths.NewRoomFile("act", New, "Bar")));
        Assert.Contains($"The room ShipDealer uses a copy of the room file of Ol02_02_Base at {ShipDealerCopy}. It has no " +
                        "door to Deck, because the base has no such room.", plan.Fixes.Select(f => f.Text));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// The cityscape of a planet base goes, and the planetscape of the template becomes the start room. Its door to the
    /// cityscape goes and does not lead to the planetscape itself. The planetscape gets the door of the old cityscape to
    /// the ship dealer room, and the ship dealer room gets a door back with the usual name.
    /// </summary>
    [Fact]
    public void ADoorOfANewStartRoomNeverLeadsToItself()
    {
        using var ws = Workspace();
        ws.WriteBase(BaseWorkspace.PlanetPath, """
            [BaseInfo]
            nickname = Ol01_02_Base
            start_room = Cityscape
            [Room]
            nickname = Cityscape
            file = Universe\Systems\Ol01\Bases\Rooms\ol01_02_cityscape.ini
            [Room]
            nickname = ShipDealer
            file = Universe\Systems\Ol01\Bases\Rooms\ol01_02_shipdealer.ini
            [Room]
            nickname = Planetscape
            file = Universe\Systems\Ol01\Bases\Rooms\ol01_02_planetscape.ini
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\OL01\BASES\ROOMS\ol01_02_planetscape.ini", """
            [Room_Info]
            set_script = Scripts\Bases\ol_city_set.thn
            [Hotspot]
            name = IDS_HOTSPOT_EXIT
            behavior = ExitDoor
            room_switch = Cityscape
            """);
        var session = ws.Session("act");
        Create(session, BaseWorkspace.Planet, ["Cityscape", "ShipDealer"]);

        var plan = Run(session, new RoomSpec(New)
        {
            Remove = ["Cityscape"], Add = [new("Planetscape", BaseWorkspace.Planet)], StartRoom = "Planetscape",
        });

        Assert.Equal(["Room_Info", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer"],
            Hotspots(session, ContentPaths.NewRoomFile("act", New, "Planetscape")));
        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "ForSaleShipPlacement", "IDS_HOTSPOT_SHIPDEALER > ",
                "IDS_HOTSPOT_PLANETSCAPE > Planetscape"],
            Hotspots(session, ContentPaths.NewRoomFile("act", New, "ShipDealer")));
        Assert.Empty(plan.Warnings);
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// The start room goes, and a kept room becomes the start room. The rooms that only the old start room opened get a
    /// door from the new start room, as a copy of the door of the old start room. A room whose only door led to the old
    /// start room gets a door to the new start room. A room that no door opened before the change stays without a door to
    /// it.
    /// </summary>
    [Fact]
    public void TheNewStartRoomOpensTheRoomsOfTheOldStartRoomAndEachRoomLeadsBack()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, Station2);
        string Copy(string room) => ContentPaths.NewRoomFile("act", New, room);

        var plan = Run(session, new RoomSpec(New) { Remove = ["Deck"], StartRoom = "Bar" });

        Assert.Equal(["Bar", "ShipDealer", "Trader", "Deck2"], session.Base(New)!.Rooms.Select(r => r.Nickname));
        Assert.Equal(["Room_Info", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer", "IDS_HOTSPOT_COMMODITYTRADER_ROOM > Trader"],
            Hotspots(session, Copy("Bar")));
        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "IDS_HOTSPOT_BAR > Bar", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_SHIPDEALER > "],
            Hotspots(session, Copy("ShipDealer")));
        Assert.Equal(["Room_Info", "IDS_HOTSPOT_COMMODITYTRADER > ", "IDS_HOTSPOT_BAR > Bar"], Hotspots(session, Copy("Trader")));
        Assert.Equal(["Room_Info"], Hotspots(session, Copy("Deck2")));
        Assert.Contains($"The room Bar uses a copy of its room file at {Copy("Bar")}. It gets doors to ShipDealer, Trader. " +
                        "It has no door to Deck, because the base has no such room.", plan.Fixes.Select(f => f.Text));
        Assert.Contains($"The room Trader uses a copy of its room file at {Copy("Trader")}. It gets a door to Bar. It has " +
                        "no door to Deck, because the base has no such room.", plan.Fixes.Select(f => f.Text));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// One call replaces the start room: the deck is in remove and in add. The [Room] of the deck stays in its place and
    /// names the copy of the deck of the other station. The trader of the old deck goes with the old deck. The kind of the
    /// base does not change, so the plan does not warn.
    /// </summary>
    [Fact]
    public void OneCallReplacesTheStartRoom()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var deckRoom = Room("Deck");

        var plan = Run(session, new RoomSpec(New) { Remove = ["Deck"], Add = [new("Deck", Station2)] });

        Assert.Equal(["Room Deck", "Room Bar"], session.Sections(NewFile).Skip(1).Select(s => $"{s.Id.Type} {s.Id.Key}"));
        Assert.Equal("Deck", session.Base(New)!.StartRoom);
        Assert.Equal(@"MODS\act\BASES\ROOMS\Ol01_05_Base_Deck.ini", FileOf(session, "Deck"));
        Assert.Equal(["Room_Info", "IDS_HOTSPOT_BAR > Bar"], Hotspots(session, DeckCopy));
        Assert.Equal(["Ol01_05_Base_bartender", "Ol01_05_Base_npc_1"], session.Base(New)!.Characters.Select(c => c.Nickname));
        Assert.Contains(deckRoom, plan.Changes);
        Assert.DoesNotContain(plan.Deletes, d => d.Section == deckRoom);
        Assert.DoesNotContain(deckRoom, plan.Adds);
        Assert.Equal(deckRoom, plan.SelectAfter);
        Assert.Contains($"The room Deck uses a copy of the room file of Ol02_02_Base at {DeckCopy}. It has no door to " +
                        "Trader, ShipDealer, because the base has no such room.", plan.Fixes.Select(f => f.Text));
        Assert.Empty(plan.Warnings);
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>
    /// A replace of the deck with a deck without an equipment dealer. The door of the ship dealer room to the equipment
    /// dealer of the deck goes. The ship dealer room was a room of the old deck only, so the new deck gets the door of the
    /// old deck to it. The room copy of the old deck goes, and the new copy takes a free name.
    /// </summary>
    [Fact]
    public void AReplaceDropsTheDoorsToAVirtualRoomThatTheNewRoomDoesNotHave()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        Run(session, Add("ShipDealer", Station2));
        var newDeck = ContentPaths.NewRoomFile("act", New, "Deck_2");

        var plan = Run(session, new RoomSpec(New) { Remove = ["Deck"], Add = [new("Deck", BaseWorkspace.Pirate)] });

        Assert.Equal([DeckCopy.ToUpperInvariant()], plan.RemovedFiles.Select(f => f.ToUpperInvariant()));
        Assert.False(session.HasFile(DeckCopy));
        Assert.Equal(["Room_Info", "IDS_HOTSPOT_BAR > Bar", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_EQUIPMENTDEALER > "],
            Hotspots(session, newDeck));
        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "IDS_HOTSPOT_DECK > Deck", "IDS_HOTSPOT_BAR > Bar",
                "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer", "IDS_HOTSPOT_SHIPDEALER > "],
            Hotspots(session, ShipDealerCopy));
        Assert.Contains($"The room ShipDealer uses a copy of its room file at {ShipDealerCopy}. It has no door to the " +
                        "Equipment of Deck, because that room of the base has no Equipment.", plan.Fixes.Select(f => f.Text));
        Assert.Empty(DoorProblems(session));
    }

    /// <summary>A new start room that no door of the base opens, and that has no usual door name, refuses. The player
    /// could not walk back to it from the other rooms. Nothing changes.</summary>
    [Fact]
    public void AStartRoomWithoutAWayBackRefuses()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, Station2);
        var before = BasePlansDeleteTests.State(session, NewFile);

        var plan = BasePlans.SetRooms(session, new RoomSpec(New) { StartRoom = "Deck2", Text = Texts(session) });

        Assert.False(plan.CanRun);
        Assert.Equal((BasePlans.NoDoor, "start_room",
                "No door of the rooms of Ol01_05_Base leads to the start room Deck2, and the room has no usual door name. " +
                "After the change, the player cannot walk back from the room Deck to the start room."),
            (plan.Refusals[0].Rule, plan.RefusedPart, plan.Refusals[0].Message));
        Assert.Empty(SteLint.Problems(plan.Refusals[0].Message));
        Assert.Equal(before, BasePlansDeleteTests.State(session, NewFile));
    }

    /// <summary>Two rows of one call cannot add a room and another room that shows it as a virtual room, in either
    /// order.</summary>
    [Theory]
    [InlineData(false, "The new room Deck of Ol01_01_Base has the commodity trader inside it, so Ol01_05_Base cannot have " +
                       "a room Trader too.")]
    [InlineData(true, "The room Deck of Ol01_01_Base has the commodity trader inside it, so Ol01_05_Base cannot also have " +
                      "a room Trader.")]
    public void TwoNewRoomsCannotGiveOneDealerTwice(bool traderFirst, string message)
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, BaseWorkspace.Pirate);
        RoomRow deck = new("Deck", BaseWorkspace.Station), trader = new("Trader", Station2);

        var plan = BasePlans.SetRooms(session, new RoomSpec(New)
        {
            Remove = ["Deck"], Add = traderFirst ? [trader, deck] : [deck, trader], Text = Texts(session),
        });

        Assert.False(plan.CanRun);
        Assert.Equal((BasePlans.VirtualRoomExists, "add[1].room", message),
            (plan.Refusals[0].Rule, plan.RefusedPart, plan.Refusals[0].Message));
        Assert.Empty(SteLint.Problems(message));
    }

    public static IEnumerable<object?[]> Refusals()
    {
        object?[] Row(RoomSpec spec, string? detail, string? part, string message) => [spec, detail, part, message];
        yield return Row(new RoomSpec(BaseWorkspace.Station) { StartRoom = "Bar" }, BasePlans.LowerBase, null,
            "The active mod does not add the base Ol01_01_Base. In this version, the editor changes the rooms only of a base " +
            "that the active mod adds.");
        yield return Row(new RoomSpec(New), MarketPlans.NoChange, null,
            "The request changes nothing. Give add, remove or start_room.");
        yield return Row(new RoomSpec(New) { StartRoom = "Deck" }, MarketPlans.NoChange, null,
            "The request changes nothing. The base Ol01_05_Base already has these rooms.");
        yield return Row(new RoomSpec(New) { Remove = ["Cargo"] }, BasePlans.RoomUnknown, "remove[0]",
            "The base Ol01_05_Base has no room Cargo. Its rooms are Deck, Bar.");
        yield return Row(Add("Cargo", Station2), BasePlans.RoomUnknown, "add[0].room",
            "The base Ol02_02_Base has no room Cargo. Its rooms are Deck, Bar, ShipDealer, Trader, Deck2.");
        yield return Row(new RoomSpec(New) { StartRoom = "Cargo" }, BasePlans.RoomUnknown, "start_room",
            "The start room Cargo is not a room of Ol01_05_Base after the change. Its rooms are Deck, Bar.");
        yield return Row(Add("Bar", Station2), BasePlans.RoomExists, "add[0].room", "The base Ol01_05_Base already has a room Bar.");
        yield return Row(new RoomSpec(New) { Add = [new("ShipDealer", Station2), new("ShipDealer", Station2)] },
            BasePlans.RepeatedRoom, "add[1].room", "Two rows add the room ShipDealer. A base has one room with a nickname.");
        yield return Row(new RoomSpec(New) { Add = [new("Bar", New)], Remove = ["Bar"] }, BasePlans.RoomExists,
            "add[0].from", "The room Bar is a room of Ol01_05_Base itself. Take the room from another base.");
        yield return Row(Add("ShipDealer", BaseWorkspace.Planet), BasePlans.KindMismatch, "add[0].from",
            "Ol01_05_Base is a station base, and Ol01_02_Base is a planet base. Take the room from a base of the same kind.");
        yield return Row(Add("Trader", Station2), BasePlans.VirtualRoomExists, "add[0].room",
            "Ol01_05_Base already has the commodity trader inside the room Deck, so it cannot have a room Trader too.");
        yield return Row(Add("Deck2", Station2), BasePlans.NoDoor, "add[0].room",
            "No door of the start room of Ol02_02_Base leads to the room Deck2, and the room has no usual door name. The " +
            "player cannot walk to the room. Pick another room.");
        yield return Row(Add("ShipDealer", "Ol09_09_Base"), MissionErrors.ItemNotFound, "add[0].from",
            "No [Base] of universe.ini has the nickname Ol09_09_Base. Get the bases from list_bases.");
    }

    /// <summary>Each refusal of the plan has its detail code, the part of the request of its cause and a text in STE.
    /// Nothing changes.</summary>
    [Theory]
    [MemberData(nameof(Refusals))]
    public void ABadRequestGivesTheRefusalOfItsCause(RoomSpec spec, string? detail, string? part, string message)
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var before = BasePlansDeleteTests.State(session, NewFile);

        var plan = BasePlans.SetRooms(session, spec with { Text = Texts(session) });

        Assert.False(plan.CanRun);
        var refusal = Assert.Single(plan.Refusals);
        Assert.Equal((detail, part, message), (refusal.Rule, plan.RefusedPart, refusal.Message));
        Assert.Empty(SteLint.Problems(refusal.Message));
        Assert.Equal(before, BasePlansDeleteTests.State(session, NewFile));
    }

    /// <summary>One Undo takes back a change with a room copy, a new room, its dealer, its name text and a terrain line.
    /// Each file is as before, and the room copies are gone.</summary>
    [Fact]
    public void OneUndoGivesBackEachFileAndRemovesEachRoomCopy()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, rooms: ["Deck"]);
        var before = BasePlansDeleteTests.State(session, NewFile, DeckCopy);
        var texts = session.TextUses().Count;

        var plan = Run(session, Add("ShipDealer", Station2));
        Assert.True(session.HasFile(ShipDealerCopy));
        session.Undo();

        Assert.Equal("Set rooms of Ol01_05_Base", plan.Command!.Label);
        Assert.Equal(before, BasePlansDeleteTests.State(session, NewFile, DeckCopy));
        Assert.False(session.HasFile(ShipDealerCopy));
        Assert.Equal(texts, session.TextUses().Count);
    }

    /// <summary>A save writes the room copies and the new [Room], and a new session reads the base with its three
    /// rooms.</summary>
    [Fact]
    public void ASaveWritesTheRoomCopiesAndANewSessionReadsTheRooms()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, rooms: ["Deck"]);
        Run(session, new RoomSpec(New) { Add = [new("ShipDealer", Station2), new("Bar", Station2)] });

        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        session.Dispose();
        var reopened = ws.Session("act");

        Assert.Equal(["Deck", "ShipDealer", "Bar"], reopened.Base(New)!.Rooms.Select(r => r.Nickname));
        Assert.Equal(["Room_Info", "ForSaleShipPlacement", "IDS_HOTSPOT_DECK > Deck", "IDS_HOTSPOT_BAR > Bar",
                "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM > Deck (Equipment)", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_SHIPDEALER > "],
            Hotspots(reopened, ShipDealerPath));
        Assert.Equal(["Room_Info", "PlayerShipPlacement", "IDS_HOTSPOT_COMMODITYTRADER_ROOM > Trader",
                "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM > Equipment", "IDS_HOTSPOT_SHIPDEALER_ROOM > ShipDealer",
                "IDS_HOTSPOT_BAR > Bar", "IDS_HOTSPOT_COMMODITYTRADER > ", "IDS_HOTSPOT_EQUIPMENTDEALER > "],
            Hotspots(reopened, DeckCopy));
        Assert.DoesNotContain(BaseChecks.Problems(reopened, New), p => p.Message.StartsWith("The door", StringComparison.Ordinal));
    }

    /// <summary>A mod in the OpenLancer repo gets no room copy (decision D70). The plan refuses with the reason before
    /// it changes a file.</summary>
    [Fact]
    public void AModInTheRepoGetsNoRoomCopy()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        System.IO.File.WriteAllText(System.IO.Path.Combine(ws.Root, OpenLancer.Data.Mods.RepoCheck.MarkerFile), "");

        var plan = BasePlans.SetRooms(session, Add("ShipDealer", Station2) with { Text = Texts(session) });

        Assert.False(plan.CanRun);
        Assert.StartsWith("The mod 'act' is in the OpenLancer repo", plan.Refusals[0].Message, StringComparison.Ordinal);
        Assert.Equal(DeckCopy, plan.Refusals[0].Source);
    }
}
