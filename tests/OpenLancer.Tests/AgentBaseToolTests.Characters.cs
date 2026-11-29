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
/// The agent tool <c>base_set_characters</c> (section E.3 of the bases design). It adds, replaces and removes the
/// characters of a base that the active mod adds, and sets the faction that owns the base.
/// </summary>
public sealed partial class AgentBaseToolTests
{
    /// <summary>A row of a bartender without look_from.</summary>
    private const string Bartender = """
        { "role": "bartender", "room": "Bar", "head": "ol_head", "body": "ol_body", "voice": "ol_voice", "name": "Kim Vale" }
        """;

    private static SectionRef Character(EditSession session, string nickname, string baseNickname = NewBase) =>
        BaseWorkspace.MBasePart(session, baseNickname, "GF_NPC", nickname);

    /// <summary>
    /// base_set_characters adds a character of the crowd with the look of another character. It also replaces the
    /// bartender, removes the trader and sets the faction that owns the base. The call is one entry with the edit origin Agent. Its
    /// result names the new characters, the characters that go and the fixes of their lines. One undo of the agent takes
    /// the change back.
    /// </summary>
    [Fact]
    public void BaseSetCharactersAddsReplacesRemovesAndSetsTheFactionInOneUndoStep()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var before = BasePlansDeleteTests.State(session);
        // A sec: reference holds backslashes, which JSON writes twice.
        var look = ItemRefs.Canonical(session, Character(session, "Ol01_05_Base_npc_1")).Replace(@"\", @"\\");
        var revision = session.Revision;

        var result = Ok(host, "base_set_characters", $$"""
            { "base": "base:Ol01_05_Base", "local_faction": "ol_pirates", "remove": ["Ol01_05_Base_trader"],
              "add": [ {{Bartender}},
                { "role": "crowd", "room": "Bar", "faction": "ol_pirates", "look_from": "{{look}}",
                  "name": "Lee Hart" } ] }
            """);

        Assert.Equal(("applied", "Agent: Set characters of Ol01_05_Base"),
            ((string?)result["status"], (string?)result["undo_label"]));
        var adds = Texts(result["adds"]);
        Assert.Equal(3, adds.Length);
        Assert.Contains(adds, a => a.EndsWith("GF_NPC/Ol01_05_Base_bartender_2"));
        Assert.Contains(adds, a => a.EndsWith("GF_NPC/Ol01_05_Base_npc_2"));
        Assert.Equal(2, result["deletes"]!.AsArray().Count);
        Assert.Contains(result["fixes"]!.AsArray(), f => (string?)f!["key"] == "fixture");
        Assert.Contains("obj:ol01_station_1", Texts(result["changes"]));
        Assert.Equal("ol_pirates", SceneSections.Last(session.Get(NewStation)!, "reputation"));
        var bartender = session.Get(Character(session, "Ol01_05_Base_bartender_2"))!;
        Assert.True(StringPlaceholder.TryParse(SceneSections.Last(bartender, "individual_name")!, out var name));
        Assert.EndsWith("Harbor Rock Bartender\nKim Vale", session.Text(name));
        Assert.Equal(["Ol01_05_Base_npc_1", "Ol01_05_Base_bartender_2", "Ol01_05_Base_npc_2"],
            session.Base(NewBase)!.Characters.Select(c => c.Nickname));
        Assert.Equal(revision + 1, session.Revision);

        var undo = Ok(host, "undo");

        Assert.Equal("Agent: Set characters of Ol01_05_Base", (string?)undo["label"]);
        Assert.Equal(before, BasePlansDeleteTests.State(session));
    }

    /// <summary>A preview with with_patch changes nothing. Its patch of mBases.ini has the new character before the
    /// rooms of the block.</summary>
    [Fact]
    public void ABaseSetCharactersPreviewWithThePatchShowsTheNewCharacter()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var revision = session.Revision;

        var preview = Ok(host, "base_set_characters", $$"""
            { "base": "Ol01_05_Base", "add": [ {{Bartender}} ], "preview": true, "with_patch": true }
            """);

        Assert.Equal("previewed", (string?)preview["status"]);
        Assert.Equal(revision, session.Revision);
        Assert.Null(session.Sections(BaseWorkspace.MBasesPath).FirstOrDefault(s => s.Id.Key == "Ol01_05_Base_bartender_2"));
        var text = (string?)preview["patch"]!.AsObject()
            .Single(p => p.Key.EndsWith("mBases.ini", System.StringComparison.OrdinalIgnoreCase)).Value;
        Assert.True(text!.IndexOf("nickname = Ol01_05_Base_bartender_2", System.StringComparison.Ordinal) <
                    text.IndexOf("[MRoom]", System.StringComparison.Ordinal));
        Assert.Contains("fixture = Ol01_05_Base_bartender_2, Zs/NPC/Bartender/01/A/Stand", text);
    }

    public static IEnumerable<object?[]> CharacterRefusals()
    {
        object?[] Row(string arguments, string code, string? detail, string? field) => [arguments, code, detail, field];
        const string Look = """ "head": "ol_head", "body": "ol_body", "voice": "ol_voice" """;
        const string Crowd = $$""" "role": "crowd", "room": "Bar", {{Look}} """;
        yield return Row("""{ "base": "Ol01_01_Base", "local_faction": "ol_pirates" }""",
            "refused", BasePlans.LowerBase, null);
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ { "role": "crowd", "room": "Cargo", {{Look}}, "name": "Mo" } ] }""",
            "invalid_value", BasePlans.RoomUnknown, "add[0].room");
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ { "role": "equipment", "room": "Deck", {{Look}}, "name": "Mo" } ] }""",
            "refused", BasePlans.NoFixturePlace, "add[0].room");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "role": "crowd", "room": "Bar", "head": "ol_head", "name": "Mo" } ] }""",
            "invalid_argument", BasePlans.NoLook, "add[0]");
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ { {{Crowd}} } ] }""",
            "invalid_argument", BasePlans.NoName, "add[0].name");
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ {{Bartender}}, {{Bartender}} ] }""",
            "invalid_argument", BasePlans.RepeatedRole, "add[1].role");
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ { {{Crowd}}, "name": "Mo", "faction": "ol_nobody" } ] }""",
            "invalid_value", MissionErrors.FieldValue, "add[0].faction");
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ { "role": "crowd", "room": "Bar", "head": "ol_nohead", "body": "ol_body", "voice": "ol_voice", "name": "Mo" } ] }""",
            "invalid_value", MissionErrors.FieldValue, "add[0].head");
        yield return Row($$"""{ "base": "Ol01_05_Base", "add": [ { "role": "crowd", "room": "Bar", "look_from": "ol_nobody", "name": "Mo" } ] }""",
            "not_found", ItemRefs.NotFound, "add[0].look_from");
        yield return Row("""{ "base": "Ol01_05_Base", "add": [ { "role": "crowd", "room": "Bar", "look_from": "base:Ol01_01_Base", "name": "Mo" } ] }""",
            "invalid_value", MissionErrors.FieldValue, "add[0].look_from");
        yield return Row("""{ "base": "Ol01_05_Base", "remove": ["Ol01_05_Base_nobody"] }""",
            "invalid_value", MissionErrors.FieldValue, "remove[0]");
        yield return Row("""{ "base": "Ol01_05_Base" }""", "refused", MarketPlans.NoChange, null);
        yield return Row("""{ "base": "Ol09_09_Base", "local_faction": "ol_grp" }""", "not_found", ItemRefs.NotFound, "base");
        yield return Row("""{ "base": "Ol01_05_Base", "local_faction": "ol_nobody" }""",
            "invalid_value", MissionErrors.FieldValue, "local_faction");
    }

    /// <summary>Each refusal of base_set_characters has its error kind, its detail and the argument of its cause. The
    /// message is in STE. Nothing changes.</summary>
    [Theory]
    [MemberData(nameof(CharacterRefusals))]
    public void ABadCharacterRequestGivesTheErrorOfItsCause(string arguments, string code, string? detail, string? field)
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var before = BasePlansDeleteTests.State(session);

        var result = Call(host, "base_set_characters", arguments);

        Assert.True(result.IsError, result.Text);
        Assert.Equal((code, detail, field),
            ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]));
        Assert.Empty(SteLint.Problems((string)result.Content["message"]!));
        Assert.Equal(before, BasePlansDeleteTests.State(session));
    }

    /// <summary>A call can give more rows in add, or more characters in remove, than the item limit of the host. It then
    /// gives limit before the tool reads a row.</summary>
    [Fact]
    public void MoreCharactersThanTheItemLimitGiveLimit()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        host.TestLimits = new AgentLimits { EditItems = 1 };

        var add = Call(host, "base_set_characters", $$"""{ "base": "Ol01_05_Base", "add": [ {{Bartender}}, {{Bartender}} ] }""");
        var remove = Call(host, "base_set_characters", """{ "base": "Ol01_05_Base", "remove": ["a", "b"] }""");

        Assert.Equal(("limit", "EditItems", "add"),
            ((string?)add.Content["code"], (string?)add.Content["detail"], (string?)add.Content["field"]));
        Assert.Equal("One call can give at most 1 rows in add and at most 1 characters in remove. Split the call.",
            (string?)add.Content["message"]);
        Assert.Equal(("limit", "remove"), ((string?)remove.Content["code"], (string?)remove.Content["field"]));
    }

    /// <summary>edit_batch runs base_create and then base_set_characters on the new base. The batch is one undo step of
    /// the agent, so one undo takes back the base and its characters.</summary>
    [Fact]
    public void ABatchMakesABaseAndSetsItsCharactersWithOneUndo()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;

        var result = Ok(host, "edit_batch", $$"""
            { "label": "Junker bar", "steps": [
              { "tool": "base_create", "arguments": { {{Harbor}} } },
              { "tool": "base_set_characters", "arguments": { "base": "Ol01_05_Base", "local_faction": "ol_pirates",
                "add": [ { "role": "crowd", "room": "Bar", "look_from": "ol01_01_npc_1", "name": "Lee Hart" } ] } }
            ] }
            """);

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Contains("Ol01_05_Base_npc_2", session.Base(NewBase)!.Characters.Select(c => c.Nickname));
        Assert.Single(host.Edits);

        Ok(host, "undo");

        Assert.Null(session.Get(Entry(NewBase)));
        Assert.False(session.CanUndo);
    }
}
