using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using LibreLancer;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The read tools, the resource and the market tool of the bases on the vanilla data (section H.2 of the bases
/// design). Each result fits the output schema of its tool and the size limit of a result. The tests count and write the time of
/// each call to the log, without a gate. The frame gate of list_bases and get_base is in <see cref="AgentRetailTests"/>.
/// The tests hold no retail text: the goods of the calls come from the data at run time.
/// </summary>
public sealed class AgentBaseRetailTests(ITestOutputHelper output)
{
    static AgentBaseRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>The bases of vanilla 1.1 without the three intro bases.</summary>
    private const int Bases = 194;

    /// <summary>
    /// list_bases gives the 194 bases that are not intro bases, in pages. get_base gives each part of the first station
    /// with its seven steps. The catalog of the template bases has the same 194 bases. A base of the game has no error of
    /// the base checks.
    /// </summary>
    [Fact]
    public void TheBaseToolsReadTheVanillaBases()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c4agentbases");
        using var host = HeadlessHost.OpenReadOnly(workspace.ProfilePath, workspace.ModId);
        JsonObject Ok(string tool, string arguments)
        {
            var start = Stopwatch.GetTimestamp();
            var result = AgentTools.Run(host, tool, JsonNode.Parse(arguments)!.AsObject()).Result!;
            output.WriteLine($"{Stopwatch.GetElapsedTime(start).TotalMilliseconds,8:0.00} ms  {tool} {arguments}");
            Assert.False(result.IsError, result.Text);
            Assert.False(result.Limited(host.Limits).IsError, $"{tool}: {result.Bytes} bytes");
            Assert.Empty(OpenLancer.Tests.SchemaCheck.Problems(AgentTools.Find(tool)!.OutputSchema, result.Content));
            return result.Content;
        }

        Ok("list_bases", """{ "limit": 50 }""");
        // The second call reads the caches of the session that the first call filled.
        var page = Ok("list_bases", """{ "limit": 50 }""");
        var stations = Ok("list_bases", """{ "kind": "station", "has_rooms": ["Deck", "Bar"], "limit": 50 }""");
        var station = (string)stations["rows"]![0]!["ref"]!;
        Ok("get_base", $$"""{ "base": "{{station}}" }""");
        var view = Ok("get_base", $$"""{ "base": "{{station}}" }""");
        var start = Stopwatch.GetTimestamp();
        var catalog = JsonNode.Parse(AgentResources.Find("openlancer://catalog/base-templates")!.Read(host))!["templates"]!
            .AsArray();
        output.WriteLine($"{Stopwatch.GetElapsedTime(start).TotalMilliseconds,8:0.00} ms  catalog/base-templates");

        Assert.Equal(Bases, (int)page["total"]!);
        Assert.DoesNotContain(page["rows"]!.AsArray(), r => ((string)r!["nickname"]!).StartsWith("intro", System.StringComparison.OrdinalIgnoreCase));
        Assert.True((int)stations["total"]! > 0);
        Assert.Equal(7, (int)view["completeness"]!["total"]!);
        Assert.NotEmpty(view["rooms"]!.AsArray());
        Assert.NotEmpty(view["characters"]!.AsArray());
        Assert.NotEmpty(view["market"]!.AsArray());
        Assert.DoesNotContain(view["problems"]!.AsArray(), p => (string?)p!["severity"] == "error");
        Assert.Equal(Bases, catalog.Count);
        output.WriteLine($"{station}: {view["rooms"]!.AsArray().Count} rooms, {view["characters"]!.AsArray().Count} " +
                         $"characters, {view["market"]!.AsArray().Count} market lines");
    }

    /// <summary>
    /// base_set_market copies the market of Li01_01_Base to a new base from Li01_13_Base, with two times the prices of
    /// the commodities. Each copied line goes into the market file of the line that it copies. The new base has no error
    /// of the base checks, and the save gate passes. One undo of the agent takes back the market, and the base stays.
    /// </summary>
    [Fact]
    public void BaseSetMarketCopiesTheMarketOfLi0101ToANewBase()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c5agentmarket");
        using var host = OpenToEdit(workspace);
        var session = host.Session!;
        Run(host, "base_create", """
            { "nickname": "Li01_50_Base", "system": "Li01", "template": "Li01_13_Base", "name": "Harbor Rock",
              "market": "none", "dock_object": { "position": [-20000, 0, -45000] } }
            """);
        Assert.Empty(session.Base(New)!.Market);

        var result = Run(host, "base_set_market", """
            { "base": "Li01_50_Base", "copy_from": "Li01_01_Base", "price_scale": { "factor": 2, "category": "commodity" } }
            """);

        var source = Kept(session, "Li01_01_Base");
        var copy = Kept(session, New);
        output.WriteLine($"{copy.Count} market lines, {Messages(result["new_problems"]).Length} new problems");
        Assert.Equal(source.Keys.Order(StringComparer.OrdinalIgnoreCase), copy.Keys.Order(StringComparer.OrdinalIgnoreCase));
        var commodities = 0;
        foreach (var (good, line) in source)
        {
            var category = MarketPlans.Category(session, good);
            var factor = BaseMarkets.Commodity.Equals(category, StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            commodities += factor == 2 ? 1 : 0;
            Assert.Equal(line.Section.Path, copy[good].Section.Path, ignoreCase: true);
            Assert.Equal(Price(line) * factor, Price(copy[good]), 4);
        }
        Assert.True(commodities > 0);
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Empty(session.SaveProblems());

        var undo = Run(host, "undo", "{}");

        Assert.Equal("Agent: Set market of Li01_50_Base", (string?)undo["label"]);
        Assert.Empty(session.Base(New)!.Market);
        Assert.NotNull(session.Base(New));
    }

    /// <summary>
    /// base_set_market changes a base of the game: one price of a commodity and the remove of one equipment good at
    /// Li01_01_Base. Each change is a later line of the active mod in the market file of the line of the game, so the
    /// games keep it. The remove writes the buy-only form. The base has no error, and the save gate passes. One undo
    /// gives back each market file. The goods come from the data at run time.
    /// </summary>
    [Fact]
    public void BaseSetMarketChangesAPriceAndRemovesAGoodAtLi0101()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c5agentmarketgame");
        using var host = OpenToEdit(workspace);
        var session = host.Session!;
        var lines = Kept(session, "Li01_01_Base");
        var (commodity, price) = lines.Where(l => Is(session, l.Key, BaseMarkets.Commodity) &&
                                                  BaseMarkets.Sells(l.Value.Values, ship: false))
            .Select(l => (l.Key, l.Value)).First();
        var (equipment, removed) = lines.Where(l => Is(session, l.Key, BaseMarkets.Equipment) &&
                                                    BaseMarkets.Sells(l.Value.Values, ship: false))
            .Select(l => (l.Key, l.Value)).First();
        var paths = session.Items.List(ItemFileKind.Markets).Select(m => m.Path).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var before = paths.Select(p => Dump(session, p)).ToList();

        var result = Run(host, "base_set_market", $$"""
            { "base": "Li01_01_Base", "goods": [ { "good": "{{commodity}}", "price_multiplier": 1.5 } ],
              "remove": ["{{equipment}}"] }
            """);

        var after = Kept(session, "Li01_01_Base");
        output.WriteLine($"{commodity}: {Price(price)} to {Price(after[commodity])}, {equipment} removed");
        Assert.Equal(1.5, Price(after[commodity]), 4);
        Assert.True(BaseMarkets.IsBuyOnly(after[equipment].Values));
        Assert.Equal((price.Section.Path, removed.Section.Path), (after[commodity].Section.Path, after[equipment].Section.Path));
        Assert.All([after[commodity], after[equipment]], l => Assert.True(session.Get(l.Section)!.IsNew));
        Assert.NotEmpty(Texts(result["adds"]));
        Assert.DoesNotContain(BaseChecks.Problems(session, "Li01_01_Base"), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Empty(session.SaveProblems());

        Run(host, "undo", "{}");

        Assert.Equal(before, paths.Select(p => Dump(session, p)));
        Assert.False(session.IsDirty);
    }

    /// <summary>
    /// rename_item and delete_items on a new base from Li01_13_Base. The rename moves the base file and changes each
    /// line that names the base. The renamed base has no error of the base checks, and the save gate passes. One undo of
    /// the agent gives back each file. The delete removes the base with its files, and the save gate passes. One undo of
    /// the agent gives back each file again.
    /// </summary>
    [Fact]
    public void RenameAndDeleteOfANewBaseFromLi0113PassTheGateAndUndo()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c5agentbaseedit");
        using var host = OpenToEdit(workspace);
        var session = host.Session!;
        var created = Run(host, "base_create", """
            { "nickname": "Li01_50_Base", "system": "Li01", "template": "Li01_13_Base", "name": "Harbor Rock",
              "dock_object": { "position": [-20000, 0, -45000] } }
            """);
        var view = session.Base(New)!;
        string[] files = [view.File!, .. view.Rooms.Where(r => r.Own).Select(r => r.File!)];
        string[] paths =
        [
            session.UniversePath!, session.Bases.MBasesPath!, session.Bases.NewsPath!, session.SystemPath("Li01")!,
            .. session.Items.List(ItemFileKind.Markets).Select(m => m.Path).Distinct(StringComparer.OrdinalIgnoreCase),
            .. files,
        ];
        var before = paths.Select(p => Dump(session, p)).ToList();
        output.WriteLine($"{(string?)created["file"]}: {files.Length} files, {view.Characters.Count} characters, " +
                         $"{view.Market.Count} market lines");

        var renamed = Run(host, "rename_item", """{ "ref": "base:Li01_50_Base", "new_name": "Li01_51_Base", "confirm": true }""");

        Assert.Equal("base:Li01_51_Base", (string?)renamed["renames"]![0]!["to"]);
        Assert.Null(session.Base(New));
        Assert.Equal(view.Market.Count, session.Base("Li01_51_Base")!.Market.Count);
        Assert.NotNull(session.Base("Li01_51_Base")!.NamedObject);
        Assert.All(files, f => Assert.False(session.HasFile(f)));
        Assert.DoesNotContain(BaseChecks.Problems(session, "Li01_51_Base"), p => p.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Run(host, "undo", "{}");
        Assert.Equal(before, paths.Select(p => Dump(session, p)));

        var deleted = Run(host, "delete_items", """{ "refs": ["base:Li01_50_Base"], "confirm": true }""");

        output.WriteLine($"{Texts(deleted["changes"]).Length} changes, {deleted["deletes"]!.AsArray().Count} deletes, " +
                         $"{deleted["fixes"]!.AsArray().Count} fixes");
        Assert.Null(session.Base(New));
        Assert.All(files, f => Assert.False(session.HasFile(f)));
        Assert.Empty(session.Items.BaseMarketLines(New));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Run(host, "undo", "{}");
        Assert.Equal(before, paths.Select(p => Dump(session, p)));
        Assert.All(files, f => Assert.True(session.HasFile(f)));
    }

    /// <summary>
    /// base_set_characters on a new base from Li01_13_Base: two characters of the crowd of another faction, and that
    /// faction as the faction that owns the base. The look and the faction come from a character of the crowd of
    /// Li01_01_Base at run time. The two characters go before the rooms of the block and join one faction row. The base
    /// has no error of the base checks, and the save gate passes. One undo of the agent gives back each file.
    /// </summary>
    [Fact]
    public void BaseSetCharactersPutsTwoCharactersOfAnotherFactionInANewBase()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c5agentcharacters");
        using var host = OpenToEdit(workspace);
        var session = host.Session!;
        Run(host, "base_create", """
            { "nickname": "Li01_50_Base", "system": "Li01", "template": "Li01_13_Base", "name": "Harbor Rock",
              "dock_object": { "position": [-20000, 0, -45000] } }
            """);
        var view = session.Base(New)!;
        var owner = SceneSections.Last(session.Get(view.MBase!)!, "local_faction");
        var rows = FactionRows(session, view);
        var other = session.Base("Li01_01_Base")!.Characters.First(c =>
            c.Role == null && c.Affiliation != null && !rows.Any(r => Same(SceneSections.Last(r, "faction"), c.Affiliation)));
        var faction = other.Affiliation!;
        var room = view.Rooms.First(r => view.Characters.Any(c => c.Role == null &&
            string.Equals(c.Room, r.Nickname, StringComparison.OrdinalIgnoreCase))).Nickname;
        var look = ItemRefs.Canonical(session, other.Section).Replace(@"\", @"\\");
        string[] paths =
        [
            session.UniversePath!, session.Bases.MBasesPath!, session.SystemPath("Li01")!,
        ];
        var before = paths.Select(p => Dump(session, p)).ToList();

        var result = Run(host, "base_set_characters", $$"""
            { "base": "Li01_50_Base", "local_faction": "{{faction}}", "add": [
              { "role": "crowd", "room": "{{room}}", "look_from": "{{look}}", "name": "Ada Vance" },
              { "role": "crowd", "room": "{{room}}", "look_from": "{{look}}", "name": "Lee Hart" } ] }
            """);

        var after = session.Base(New)!;
        var added = after.Characters.Where(c => !view.Characters.Any(v => v.Nickname == c.Nickname)).ToList();
        var row = FactionRows(session, after).Single(r => Same(SceneSections.Last(r, "faction"), faction));
        output.WriteLine($"{owner} to {faction}, {added.Count} characters in {room}, {Texts(result["adds"]).Length} adds, " +
                         $"{Messages(result["new_problems"]).Length} new problems, weight {SceneSections.Last(row, "weight")} " +
                         $"of the new faction row");
        Assert.Equal(2, added.Count);
        Assert.All(added, c => Assert.Equal((faction, faction, room), (c.Faction, c.Affiliation, c.Room)));
        var parts = after.MBaseParts.ToList();
        Assert.True(parts.IndexOf(added[^1].Section) <
                    parts.FindIndex(p => p.Id.Type.Equals("MRoom", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(faction, SceneSections.Last(session.Get(after.MBase!)!, "local_faction"));
        // The new faction row gets the largest weight of the template rows, so its characters show in the games.
        Assert.Equal(rows.Max(Weight), Weight(row));
        Assert.All(after.DockObjects, d => Assert.Equal(faction, SceneSections.Last(session.Get(d.Section)!, "reputation")));
        var texts = new ItemTexts(session, host.NameText, host.InfoText);
        Assert.Equal(["Ada Vance", "Lee Hart"],
            added.Select(c => texts.TextOf(c.Section, "individual_name").Split('\n')[^1]));
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);

        Run(host, "undo", "{}");

        Assert.Equal(before, paths.Select(p => Dump(session, p)));
    }

    /// <summary>
    /// base_set_rooms on a new base from Li01_14_Base, which has a deck and a bar: the ship dealer room of Li01_13_Base
    /// comes (example A4 of the bases design). The doors of that room lead to rooms of the new base, so the room keeps its
    /// room file. The deck of the new base gets a copy with the door of the deck of Li01_13_Base to the ship dealer
    /// room. The dealers of the room come with it. The base has no door to a missing room and no error, and the save
    /// gate passes. One undo of the agent gives back each file. A base from Li01_03_Base shows the ship dealer inside
    /// its deck, so the same room refuses with VirtualRoomExists.
    /// </summary>
    [Fact]
    public void BaseSetRoomsAddsTheShipDealerRoomOfLi0113ToANewBaseFromLi0114()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c5agentrooms");
        using var host = OpenToEdit(workspace);
        var session = host.Session!;
        Run(host, "base_create", """
            { "nickname": "Li01_50_Base", "system": "Li01", "template": "Li01_14_Base", "name": "Harbor Rock",
              "dock_object": { "position": [-20000, 0, -45000] } }
            """);
        var view = session.Base(New)!;
        var source = session.Base("Li01_13_Base")!;
        var dealerRoom = source.Rooms.Single(r => Same(r.Nickname, "ShipDealer"));
        var dealers = source.Characters.Count(c => c.Role != null && Same(c.Room, "ShipDealer"));
        string[] paths =
        [
            session.UniversePath!, session.Bases.MBasesPath!, session.SystemPath("Li01")!, view.File!,
        ];
        var before = paths.Select(p => Dump(session, p)).ToList();

        var result = Run(host, "base_set_rooms",
            """{ "base": "Li01_50_Base", "add": [ { "room": "ShipDealer", "from": "Li01_13_Base" } ] }""");

        var after = session.Base(New)!;
        var deck = after.Rooms.Single(r => Same(r.Nickname, "Deck"));
        var room = after.Rooms.Single(r => Same(r.Nickname, "ShipDealer"));
        foreach (var problem in Messages(result["new_problems"]))
            output.WriteLine(problem);
        output.WriteLine($"{Texts(result["adds"]).Length} adds, {result["fixes"]!.AsArray().Count} fixes, " +
                         $"{Messages(result["new_problems"]).Length} new problems, {dealers} dealers, deck {deck.File}");
        Assert.True(deck.Own);
        Assert.Contains(deck.Doors, d => d.Name == "IDS_HOTSPOT_SHIPDEALER_ROOM" && Same(d.Target, "ShipDealer"));
        Assert.Equal(dealerRoom.File, room.File);
        Assert.True(room.Shared);
        Assert.Equal(dealers, after.Characters.Count(c => c.Role != null && Same(c.Room, "ShipDealer")));
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error ||
                                                                     p.Message.StartsWith("The door", StringComparison.Ordinal));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);

        Run(host, "undo", "{}");

        Assert.Equal(before, paths.Select(p => Dump(session, p)));
        Assert.False(session.HasFile(deck.File!));

        Run(host, "base_create", """
            { "nickname": "Li01_51_Base", "system": "Li01", "template": "Li01_03_Base", "name": "Hold Fast" }
            """);
        var refused = AgentTools.Run(host, "base_set_rooms", JsonNode.Parse(
            """{ "base": "Li01_51_Base", "add": [ { "room": "ShipDealer", "from": "Li01_12_Base" } ] }""")!.AsObject()).Result!;

        Assert.True(refused.IsError, refused.Text);
        Assert.Equal(("refused", BasePlans.VirtualRoomExists, "add[0].room"),
            ((string?)refused.Content["code"], (string?)refused.Content["detail"], (string?)refused.Content["field"]));
        output.WriteLine((string)refused.Content["message"]!);
    }

    /// <summary>
    /// base_set_rooms on a new base from Li01_14_Base, which has a deck and a bar. One call replaces the deck with the
    /// deck of Li01_13_Base. A second call adds the ship dealer room of Li01_13_Base and makes the bar the start room.
    /// After each call, the player can walk from the start room to each room and back, the base has no door to a missing
    /// room and no error, and the save gate passes. The second call warns, because the base is then of another kind.
    /// One undo of the agent takes back each call.
    /// </summary>
    [Fact]
    public void BaseSetRoomsReplacesTheDeckAndMovesTheStartRoomWithAWayToEachRoom()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c5agentroomsway");
        using var host = OpenToEdit(workspace);
        var session = host.Session!;
        Run(host, "base_create", """
            { "nickname": "Li01_50_Base", "system": "Li01", "template": "Li01_14_Base", "name": "Harbor Rock",
              "dock_object": { "position": [-20000, 0, -45000] } }
            """);
        var file = session.Base(New)!.File!;
        var created = Dump(session, file);
        var order = session.Base(New)!.Rooms.Select(r => r.Nickname).ToList();

        void AssertWays()
        {
            var view = session.Base(New)!;
            var doors = view.Rooms.ToDictionary(r => r.Nickname, r => r.Doors.Select(d => d.Target).OfType<string>().ToList(),
                StringComparer.OrdinalIgnoreCase);
            HashSet<string> Reach(string from)
            {
                var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { from };
                var next = new Queue<string>([from]);
                while (next.TryDequeue(out var room))
                {
                    foreach (var target in doors.GetValueOrDefault(room) ?? [])
                    {
                        if (reached.Add(target))
                            next.Enqueue(target);
                    }
                }
                return reached;
            }
            output.WriteLine($"start {view.StartRoom}: " + string.Join("; ", doors.Select(d => $"{d.Key} > {string.Join(", ", d.Value)}")));
            Assert.Equal(view.Rooms.Count, Reach(view.StartRoom!).Count(doors.ContainsKey));
            Assert.All(view.Rooms, r => Assert.Contains(view.StartRoom!, Reach(r.Nickname), StringComparer.OrdinalIgnoreCase));
            Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error ||
                                                                         p.Message.StartsWith("The door", StringComparison.Ordinal));
            Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        }

        var replaced = Run(host, "base_set_rooms",
            """{ "base": "Li01_50_Base", "remove": ["Deck"], "add": [ { "room": "Deck", "from": "Li01_13_Base" } ] }""");

        Assert.Equal(order, session.Base(New)!.Rooms.Select(r => r.Nickname));
        Assert.True(session.Base(New)!.Rooms.Single(r => Same(r.Nickname, "Deck")).Own);
        Assert.Contains(Texts(replaced["changes"]), c => c.EndsWith("#Room/Deck", StringComparison.Ordinal));
        AssertWays();

        var moved = Run(host, "base_set_rooms",
            """{ "base": "Li01_50_Base", "add": [ { "room": "ShipDealer", "from": "Li01_13_Base" } ], "start_room": "Bar" }""");

        Assert.Equal("Bar", session.Base(New)!.StartRoom);
        Assert.Equal([.. order, "ShipDealer"], session.Base(New)!.Rooms.Select(r => r.Nickname));
        Assert.Contains(moved["warnings"]!.AsArray(), w => ((string)w!["message"]!).StartsWith(
            "The start room Bar makes Li01_50_Base a base of another kind.", StringComparison.Ordinal));
        AssertWays();

        Run(host, "undo", "{}");
        Run(host, "undo", "{}");

        Assert.Equal(created, Dump(session, file));
    }

    /// <summary>
    /// The steps 3, 6, 7 and 9 of the prompt build_outpost on the vanilla data. No station has a room Trader, because a
    /// station shows the commodity trader inside its deck. So step 3 picks a station with the rooms Bar and ShipDealer
    /// whose rooms have the commodity trader and the ship dealer. Step 6 makes the base without market lines. Step 7
    /// gives three commodities, one ship package and, for an equipment dealer, one equipment good. Then each step of
    /// the completeness of the base is done (step 9).
    /// </summary>
    [Fact]
    public void TheStepsOfTheOutpostPromptGiveACompleteStation()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c5outpost");
        using var host = OpenToEdit(workspace);
        var withTrader = Run(host, "list_bases", """{ "kind": "station", "has_rooms": ["Bar", "Trader", "ShipDealer"] }""");
        Assert.Equal(0, (int)withTrader["total"]!);

        var stations = Run(host, "list_bases", """{ "kind": "station", "has_rooms": ["Bar", "ShipDealer"], "limit": 50 }""");
        static string[] Dealers(JsonObject view) =>
            view["rooms"]!.AsArray().SelectMany(r => Texts(r!["dealers"])).Distinct().ToArray();
        var picked = stations["rows"]!.AsArray().Select(r => Run(host, "get_base", $$"""{ "base": "{{(string)r!["ref"]!}}" }"""))
            .Where(v => Dealers(v).Contains("commodity_trader") && Dealers(v).Contains("ship_dealer"))
            .ToList();
        output.WriteLine($"{stations["total"]} stations with a bar and a ship dealer room, {picked.Count} with both dealers");
        Assert.NotEmpty(picked);
        var template = picked[0];
        var templateRef = (string)template["ref"]!;
        var sold = template["market"]!.AsArray().Where(g => (bool)g!["kept"]! && (string?)g["transaction"] != "buy_only")
            .ToList();
        IEnumerable<string> Goods(string category, int count) => sold.Where(g => (string?)g!["category"] == category)
            .Select(g => (string)g!["good"]!).Distinct().Take(count);
        var rows = Goods("commodity", 3).Concat(Goods("ship", 1)).ToList();
        var equipment = Dealers(template).Contains("equipment_dealer");
        output.WriteLine($"{templateRef}: {string.Join(", ", rows)}, equipment dealer {equipment}");
        JsonObject Market(IEnumerable<string> goods) => Run(host, "base_set_market", $$"""
            { "base": "Li01_50_Base", "goods": [ {{string.Join(", ", goods.Select(g => $$"""{ "good": "{{g}}" }"""))}} ] }
            """);
        static string? Step(JsonObject view, string name) => (string?)view["completeness"]!["steps"]!.AsArray()
            .Single(s => (string?)s!["name"] == name)!["state"];

        Run(host, "base_create", $$"""
            { "nickname": "Li01_50_Base", "system": "Li01", "template": "{{templateRef}}", "name": "Outpost One",
              "market": "none", "dock_object": { "position": [-20000, 0, -45000] } }
            """);
        if (equipment)
        {
            // Without an equipment good, the equipment dealer shows an empty list, and the Market step is missing.
            Market(rows);
            Assert.Equal("missing", Step(Run(host, "get_base", """{ "base": "Li01_50_Base" }"""), "Market"));
            Run(host, "undo", "{}");
            rows.AddRange(Goods("equipment", 1));
        }
        Market(rows);
        var outpost = Run(host, "get_base", """{ "base": "Li01_50_Base" }""");

        var completeness = outpost["completeness"]!;
        foreach (var step in completeness["steps"]!.AsArray().Where(s => (string?)s!["state"] == "missing"))
            output.WriteLine($"{step!["name"]}: {step["detail"]}");
        Assert.Equal((int)completeness["total"]!, (int)completeness["done"]!);
    }

    /// <summary>The nickname of the new base of the market tests.</summary>
    private const string New = "Li01_50_Base";

    /// <summary>A host without a window that edits the mod of a workspace. It writes no recovery file.</summary>
    private static HeadlessHost OpenToEdit(RetailWorkspace workspace) =>
        HeadlessHost.Open(workspace.ProfilePath, workspace.ModId, new HeadlessOptions { WritesRecovery = false });

    /// <summary>Runs a tool that must not refuse, and checks the result against the output schema of the tool.</summary>
    private JsonObject Run(AgentHost host, string tool, string arguments)
    {
        var start = Stopwatch.GetTimestamp();
        var result = AgentTools.Run(host, tool, JsonNode.Parse(arguments)!.AsObject()).Result!;
        output.WriteLine($"{Stopwatch.GetElapsedTime(start).TotalMilliseconds,8:0.00} ms  {tool}");
        Assert.False(result.IsError, result.Text);
        Assert.Empty(OpenLancer.Tests.SchemaCheck.Problems(AgentTools.Find(tool)!.OutputSchema, result.Content));
        return result.Content;
    }

    /// <summary>The line that the games keep for each good of a base.</summary>
    private static Dictionary<string, MarketLine> Kept(EditSession session, string baseNickname) =>
        BaseMarkets.KeptLines(session.Items.BaseMarketLines(baseNickname), l => l.Values[0].ToString()!.Trim(),
                l => l.Values)
            .ToDictionary(l => l.Values[0].ToString()!.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The price multiplier of a market line.</summary>
    private static double Price(MarketLine line) =>
        line.Values.Count > MarketLine.PriceIndex && line.Values[MarketLine.PriceIndex].TryToSingle(out var price) ? price : 1;

    private static bool Is(EditSession session, string good, string category) =>
        category.Equals(MarketPlans.Category(session, good), StringComparison.OrdinalIgnoreCase);

    /// <summary>The <c>[BaseFaction]</c> sections of the block of a base.</summary>
    private static List<SectionView> FactionRows(EditSession session, BaseView view) =>
        view.MBaseParts.Where(p => p.Id.Type.Equals("BaseFaction", StringComparison.OrdinalIgnoreCase))
            .Select(p => session.Get(p)!).ToList();

    /// <summary>The <c>weight</c> of a faction row, or 0.</summary>
    private static float Weight(SectionView row) =>
        row.Lines("weight").LastOrDefault() is { Values.Count: > 0 } line && line.Values[0].TryToSingle(out var weight)
            ? weight
            : 0;

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string[] Texts(JsonNode? array) => array?.AsArray().Select(t => (string)t!).ToArray() ?? [];

    private static string[] Messages(JsonNode? problems) =>
        problems?.AsArray().Select(p => (string)p!["message"]!).ToArray() ?? [];

    /// <summary>The sections of a file of W with their lines as text, to compare two states.</summary>
    private static string Dump(EditSession session, string path) => string.Join("\n", session.Sections(path).Select(s =>
        $"{s.Id}: " + string.Join("; ", session.Get(s)!.Entries.Select(e => $"{e.Name} = {string.Join(", ", e.Values)}"))));
}
