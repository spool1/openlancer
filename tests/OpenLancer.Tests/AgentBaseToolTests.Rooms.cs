using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The agent tool <c>base_set_rooms</c> (section E.4 of the bases design). It adds rooms of other bases to a base that
/// the active mod adds, removes rooms and sets the start room. The workspace has the two more bases of
/// <see cref="BasePlansSetRoomsTests"/>.
/// </summary>
public sealed partial class AgentBaseToolTests
{
    private static readonly string DeckCopy = ContentPaths.NewRoomFile("act", NewBase, "Deck");

    /// <summary>The workspace of the base tools with the two more bases of the room tests. The host knows the name of
    /// the ship dealer of Ol02_02_Base and of its faction.</summary>
    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) RoomBases()
    {
        var (ws, session, host) = Bases(setup: BasePlansSetRoomsTests.AddBases);
        foreach (var (id, text) in BasePlansSetRoomsTests.Names)
            host.Names[int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)] = text;
        return (ws, session, host);
    }

    /// <summary>
    /// base_set_rooms adds the ship dealer room of another station and removes the bar in one call. The call is one entry
    /// with the edit origin Agent. Its result names the new room, the new dealer, the sections that go and the copy of
    /// the deck with the new door. The base checks find no door to a missing room. One undo of the agent takes the change
    /// back, and the copy of the deck is gone.
    /// </summary>
    [Fact]
    public void BaseSetRoomsAddsAndRemovesRoomsInOneUndoStep()
    {
        var (ws, session, host) = RoomBases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var before = BasePlansDeleteTests.State(session, NewFile);
        var revision = session.Revision;

        var result = Ok(host, "base_set_rooms", """
            { "base": "base:Ol01_05_Base", "add": [ { "room": "ShipDealer", "from": "base:Ol02_02_Base" } ],
              "remove": ["Bar"] }
            """);

        Assert.Equal(("applied", "Agent: Set rooms of Ol01_05_Base"),
            ((string?)result["status"], (string?)result["undo_label"]));
        var adds = Texts(result["adds"]);
        Assert.Contains(adds, a => a.EndsWith("#Room/ShipDealer", System.StringComparison.Ordinal));
        Assert.Contains(adds, a => a.EndsWith("GF_NPC/Ol01_05_Base_shipdealer", System.StringComparison.Ordinal));
        Assert.Contains(result["deletes"]!.AsArray(), d => ((string)d!["ref"]!).EndsWith("#Room/Bar", System.StringComparison.Ordinal));
        Assert.Contains(result["fixes"]!.AsArray(), f => (string?)f!["text"] ==
            $"The room Deck uses a copy of its room file at {DeckCopy}. It gets a door to ShipDealer. It has no door to " +
            "Bar, because the base has no such room.");
        Assert.DoesNotContain(Messages(result["new_problems"]), m => m.StartsWith("The door", System.StringComparison.Ordinal));
        Assert.Equal(["Deck", "ShipDealer"], session.Base(NewBase)!.Rooms.Select(r => r.Nickname));
        var dealer = session.Get(BaseWorkspace.MBasePart(session, NewBase, "GF_NPC", "Ol01_05_Base_shipdealer"))!;
        Assert.True(StringPlaceholder.TryParse(SceneSections.Last(dealer, "individual_name")!, out var name));
        Assert.Equal("Red Hand\nHarbor Rock Ship Dealer\nIvo Keel", session.Text(name));
        Assert.Equal(revision + 1, session.Revision);

        var undo = Ok(host, "undo");

        Assert.Equal("Agent: Set rooms of Ol01_05_Base", (string?)undo["label"]);
        Assert.Equal(before, BasePlansDeleteTests.State(session, NewFile));
        Assert.False(session.HasFile(DeckCopy));
    }

    /// <summary>A preview with with_patch changes nothing. Its patch has the whole copy of the deck with the new door,
    /// and the base file with the new room.</summary>
    [Fact]
    public void ABaseSetRoomsPreviewWithThePatchShowsTheCopyOfTheDeck()
    {
        var (ws, session, host) = RoomBases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var revision = session.Revision;

        var preview = Ok(host, "base_set_rooms", """
            { "base": "Ol01_05_Base", "add": [ { "room": "ShipDealer", "from": "Ol02_02_Base" } ], "preview": true,
              "with_patch": true }
            """);

        Assert.Equal("previewed", (string?)preview["status"]);
        Assert.Equal(revision, session.Revision);
        Assert.False(session.HasFile(DeckCopy));
        var patch = preview["patch"]!.AsObject();
        string Text(string path) => (string)patch.Single(p => p.Key.EndsWith(path, System.StringComparison.OrdinalIgnoreCase)).Value!;
        Assert.Contains("name = IDS_HOTSPOT_SHIPDEALER_ROOM", Text("Ol01_05_Base_Deck.ini"));
        Assert.Contains("nickname = ShipDealer", Text("Ol01_05_Base.ini"));
    }

    /// <summary>
    /// One call of base_set_rooms replaces the deck with the deck of another station: the deck is in remove and in add.
    /// The kind of the base stays, so a second call can still add a room of a station. A later call that makes the bar
    /// the start room gives a warning, because the base is then of another kind.
    /// </summary>
    [Fact]
    public void BaseSetRoomsReplacesTheStartRoomInOneCall()
    {
        var (ws, session, host) = RoomBases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");

        var replaced = Ok(host, "base_set_rooms", """
            { "base": "Ol01_05_Base", "remove": ["Deck"], "add": [ { "room": "Deck", "from": "Ol02_02_Base" } ] }
            """);
        var added = Ok(host, "base_set_rooms", """
            { "base": "Ol01_05_Base", "add": [ { "room": "ShipDealer", "from": "Ol02_02_Base" } ] }
            """);
        var moved = Ok(host, "base_set_rooms", """{ "base": "Ol01_05_Base", "start_room": "Bar" }""");

        Assert.Equal("applied", (string?)replaced["status"]);
        Assert.Contains(Texts(replaced["changes"]), c => c.EndsWith("#Room/Deck", System.StringComparison.Ordinal));
        Assert.Equal("applied", (string?)added["status"]);
        Assert.Equal(["Deck", "Bar", "ShipDealer"], session.Base(NewBase)!.Rooms.Select(r => r.Nickname));
        Assert.Equal("The start room Bar makes Ol01_05_Base a base of another kind. Before, it was a station base. A new " +
                     "room must come from a base of the same kind.", (string?)moved["warnings"]![0]!["message"]);
    }

    public static IEnumerable<object?[]> RoomRefusals()
    {
        object?[] Row(string arguments, string code, string? detail, string? field) => [arguments, code, detail, field];
        const string Dealer = """ "room": "ShipDealer", "from": "Ol02_02_Base" """;
        yield return Row("""{ "base": "Ol01_01_Base", "start_room": "Bar" }""", "refused", BasePlans.LowerBase, null);
        yield return Row("""{ "base": "Ol01_05_Base", "remove": ["Cargo"] }""",
            "invalid_value", BasePlans.RoomUnknown, "remove[0]");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "room": "Cargo", "from": "Ol02_02_Base" } ] }""",
            "invalid_value", BasePlans.RoomUnknown, "add[0].room");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "room": "Bar", "from": "Ol02_02_Base" } ] }""",
            "invalid_value", BasePlans.RoomExists, "add[0].room");
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ { {{Dealer}} }, { {{Dealer}} } ] }""",
            "invalid_argument", BasePlans.RepeatedRoom, "add[1].room");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "room": "ShipDealer", "from": "Ol01_02_Base" } ] }""",
            "refused", BasePlans.KindMismatch, "add[0].from");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "room": "Trader", "from": "Ol02_02_Base" } ] }""",
            "refused", BasePlans.VirtualRoomExists, "add[0].room");
        yield return Row("""{ "base": "Ol01_05_Base", "remove": ["Deck"] }""", "refused", BasePlans.StartRoomGoes, "remove[0]");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "room": "Deck2", "from": "Ol02_02_Base" } ] }""",
            "refused", BasePlans.NoDoor, "add[0].room");
        yield return Row("""{ "base": "Ol01_05_Base", "start_room": "Cargo" }""",
            "invalid_value", BasePlans.RoomUnknown, "start_room");
        yield return Row("""{ "base": "Ol01_05_Base" }""", "refused", MarketPlans.NoChange, null);
        yield return Row("""{ "base": "Ol09_09_Base", "start_room": "Bar" }""", "not_found", ItemRefs.NotFound, "base");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "room": "ShipDealer", "from": "Ol09_09_Base" } ] }""",
            "not_found", ItemRefs.NotFound, "add[0].from");
    }

    /// <summary>Each refusal of base_set_rooms has its error kind, its detail and the argument of its cause. The message
    /// is in STE. Nothing changes.</summary>
    [Theory]
    [MemberData(nameof(RoomRefusals))]
    public void ABadRoomRequestGivesTheErrorOfItsCause(string arguments, string code, string? detail, string? field)
    {
        var (ws, session, host) = RoomBases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var before = BasePlansDeleteTests.State(session, NewFile);

        var result = Call(host, "base_set_rooms", arguments);

        Assert.True(result.IsError, result.Text);
        Assert.Equal((code, detail, field),
            ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]));
        Assert.Empty(SteLint.Problems((string)result.Content["message"]!));
        Assert.Equal(before, BasePlansDeleteTests.State(session, NewFile));
    }

    /// <summary>A call can give more rows in add, or more rooms in remove, than the item limit of the host. It then gives
    /// limit before the tool reads a row.</summary>
    [Fact]
    public void MoreRoomsThanTheItemLimitGiveLimit()
    {
        var (ws, session, host) = RoomBases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        host.TestLimits = new AgentLimits { EditItems = 1 };

        var add = Call(host, "base_set_rooms", """
            { "base": "Ol01_05_Base", "add": [ { "room": "a", "from": "b" }, { "room": "c", "from": "d" } ] }
            """);
        var remove = Call(host, "base_set_rooms", """{ "base": "Ol01_05_Base", "remove": ["a", "b"] }""");

        Assert.Equal(("limit", "EditItems", "add"),
            ((string?)add.Content["code"], (string?)add.Content["detail"], (string?)add.Content["field"]));
        Assert.Equal("One call can give at most 1 rows in add and at most 1 rooms in remove. Split the call.",
            (string?)add.Content["message"]);
        Assert.Equal(("limit", "remove"), ((string?)remove.Content["code"], (string?)remove.Content["field"]));
    }

    /// <summary>edit_batch runs base_create and then base_set_rooms on the new base. The batch is one undo step of the
    /// agent, so one undo takes back the base, its rooms and the room copy.</summary>
    [Fact]
    public void ABatchMakesABaseAndAddsARoomWithOneUndo()
    {
        var (ws, session, host) = RoomBases();
        using var _ = ws;

        var result = Ok(host, "edit_batch", $$"""
            { "label": "Harbor with a ship dealer", "steps": [
              { "tool": "base_create", "arguments": { {{Harbor}} } },
              { "tool": "base_set_rooms", "arguments": { "base": "Ol01_05_Base",
                "add": [ { "room": "ShipDealer", "from": "Ol02_02_Base" } ] } }
            ] }
            """);

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal(["Deck", "Bar", "ShipDealer"], session.Base(NewBase)!.Rooms.Select(r => r.Nickname));
        Assert.True(session.HasFile(DeckCopy));
        Assert.Single(host.Edits);

        Ok(host, "undo");

        Assert.Null(session.Get(Entry(NewBase)));
        Assert.False(session.HasFile(DeckCopy));
        Assert.False(session.CanUndo);
    }
}
