using System;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Strings;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The generic edit tools on bases (section E.5 of the bases design). These are <c>delete_items</c> and
/// <c>rename_item</c> on a <c>base:</c> reference, and <c>delete_items</c> on a character. They are also
/// <c>set_text</c> on the shared name of a base and its station, and <c>set_fields</c> with the locked file of a
/// base.
/// </summary>
public sealed partial class AgentBaseToolTests
{
    private static readonly SectionRef NewStation =
        new(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "ol01_station_1"));

    private const string MissionPath = @"DATA\MISSIONS\OL_TEST\ol_test.ini";

    /// <summary>A mission script whose trigger names the new base.</summary>
    private static void Mission(TestWorkspace ws) => ws.WriteBase(MissionPath, $"""
        [Mission]
        mission_title = 0
        [Trigger]
        nickname = ol_start
        InitState = ACTIVE
        Cnd_BaseEnter = {NewBase}
        Act_ChangeState = SUCCEED
        """);

    /// <summary>
    /// delete_items on a base always needs confirm: true. The question and the preview name the side effects: the
    /// sections that go and the dock lines of the station. With confirm: true, the base goes in one entry with the edit
    /// origin Agent, and one undo of the agent gives it back.
    /// </summary>
    [Fact]
    public void DeleteItemsOnABaseAsksAndPreviewsTheSideEffects()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var before = BasePlansDeleteTests.State(session, NewFile);

        var asked = Error(host, "delete_items", """{ "refs": ["base:Ol01_05_Base"] }""");
        var preview = Ok(host, "delete_items", """{ "refs": ["base:Ol01_05_Base"], "preview": true }""");
        var deleted = Ok(host, "delete_items", """{ "refs": ["base:Ol01_05_Base"], "confirm": true }""");

        Assert.Equal("needs_confirmation", asked.Code);
        Assert.StartsWith("The edit 'Delete base Ol01_05_Base' changes more than its targets.", asked.Message);
        Assert.Contains("obj:ol01_station_1", asked.Message);
        Assert.Contains("A save game that ended at Ol01_05_Base does not find the base after the delete.", asked.Message);
        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Equal("base:Ol01_05_Base", (string?)preview["deletes"]![0]!["ref"]);
        Assert.Equal(2, preview["fixes"]!.AsArray().Count);
        Assert.Equal("Agent: Delete base Ol01_05_Base", (string?)deleted["undo_label"]);
        Assert.Null(session.Base(NewBase));
        Assert.False(session.HasFile(NewFile));
        Assert.NotNull(session.Get(NewStation));

        Ok(host, "undo");

        Assert.Equal(before, BasePlansDeleteTests.State(session, NewFile));
        Assert.True(session.HasFile(NewFile));
    }

    /// <summary>delete_items on a base of the game refuses with the detail LowerBase.</summary>
    [Fact]
    public void DeleteItemsRefusesABaseOfTheGame()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;

        var (code, detail, message) = Error(host, "delete_items", """{ "refs": ["base:Ol01_01_Base"], "confirm": true }""");

        Assert.Equal(("refused", BasePlans.LowerBase), (code, detail));
        Assert.Equal("The active mod does not add the base Ol01_01_Base. In this version, the editor deletes only a base " +
                     "that the active mod adds.", message);
        Assert.False(session.IsDirty);
    }

    /// <summary>delete_items on a character of a new base removes the character with its fixture line. The line is a
    /// part of the character, so the call needs no confirm: true.</summary>
    [Fact]
    public void DeleteItemsOnACharacterRemovesItsFixtureLine()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var trader = BaseWorkspace.MBasePart(session, NewBase, "GF_NPC", "Ol01_05_Base_trader");
        var reference = ItemRefs.Canonical(session, trader);

        var result = Ok(host, "delete_items", $$"""{ "refs": [{{Json(reference)}}] }""");

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal(reference, (string?)result["deletes"]![0]!["ref"]);
        Assert.Null(session.Get(trader));
        Assert.Empty(EditSessionTests.Values(session, BaseWorkspace.MBasePart(session, NewBase, "MRoom", "Deck"), "fixture"));
        Assert.Equal(2, session.Base(NewBase)!.Characters.Count);
    }

    /// <summary>
    /// rename_item on a base needs confirm: true when it changes mission lines, and the question names the script. With
    /// confirm: true, the result gives the old and the new base reference, and the base file moves.
    /// </summary>
    [Fact]
    public void RenameItemOnABaseAsksForTheMissionLinesAndMovesTheFile()
    {
        var (ws, session, host) = Bases(setup: Mission);
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        const string arguments = """ "ref": "base:Ol01_05_Base", "new_name": "Ol01_09_Base" """;

        var asked = Error(host, "rename_item", $$"""{ {{arguments}} }""");
        var renamed = Ok(host, "rename_item", $$"""{ {{arguments}}, "confirm": true }""");

        Assert.Equal("needs_confirmation", asked.Code);
        Assert.Contains("ol_test.ini", asked.Message);
        Assert.Equal("""[{"from":"base:Ol01_05_Base","to":"base:Ol01_09_Base"}]""", renamed["renames"]!.ToJsonString());
        Assert.Equal("base:Ol01_09_Base", (string?)renamed["select"]);
        Assert.False(session.HasFile(NewFile));
        Assert.True(session.HasFile(ContentPaths.NewBaseFile("act", "Ol01_09_Base")));
        Assert.Equal(["Ol01_09_Base"], EditSessionTests.Values(session, NewStation, "dock_with"));
    }

    /// <summary>
    /// set_text on a base changes the name of the base and of its station with one key. The game links the base to its
    /// object only when both have the same name id. The result names the station in a warning. set_text on
    /// the station keeps the key of the base too.
    /// </summary>
    [Fact]
    public void SetTextOnABaseChangesTheSharedNameOfItsStation()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var entry = Entry(NewBase);
        var key = EditSessionTests.Values(session, entry, "strid_name").Single();

        var result = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Haven" }""");

        Assert.Equal(["obj:ol01_station_1"], result["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        Assert.Equal("obj:ol01_station_1 shows the same name and gets the new text too. The game links a base to its " +
                     "object only when both have the same name id.", (string?)result["warnings"]![0]!["message"]);
        Assert.Empty(Messages(result["new_problems"]));
        AssertOneName(session, entry, NewStation, key);
        Assert.True(StringPlaceholder.TryParse(key, out var placeholder));
        Assert.Equal("Harbor Haven", session.Text(placeholder));
        Assert.NotNull(session.Base(NewBase)!.NamedObject);

        var fromStation = Ok(host, "set_text", """{ "ref": "obj:ol01_station_1", "field": "name", "text": "Haven Rock" }""");

        Assert.Empty(Messages(fromStation["new_problems"]));
        AssertOneName(session, entry, NewStation, key);
        Assert.Equal("Haven Rock", session.Text(placeholder));
    }

    /// <summary>
    /// The steps of #96: base_create with a template, a name and a dock object, then set_text on the dock object with
    /// the field ids_name, or on the base with the field strid_name. The base and its station keep one name key. The
    /// result and get_base give no warning of the trade lists, and the step "Dock object" is done.
    /// </summary>
    [Theory]
    [InlineData("obj:ol01_station_1", "ids_name")]
    [InlineData("base:Ol01_05_Base", "strid_name")]
    public void ANewNameOfANewBaseOrOfItsStationKeepsOneNameKey(string reference, string field)
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Assert.Equal("obj:ol01_station_1", (string?)Ok(host, "base_create", $$"""{ {{Harbor}} }""")["dock_object"]);
        var entry = Entry(NewBase);
        var key = EditSessionTests.Values(session, entry, "strid_name").Single();

        var result = Ok(host, "set_text", $$"""{ "ref": "{{reference}}", "field": "{{field}}", "text": "Harbor Rock Two" }""");

        Assert.Empty(Messages(result["new_problems"]));
        AssertOneName(session, entry, NewStation, key);
        Assert.True(StringPlaceholder.TryParse(key, out var placeholder));
        Assert.Equal("Harbor Rock Two", session.Text(placeholder));
        var (state, problems) = DockStep(host);
        Assert.Equal("done", state);
        Assert.DoesNotContain(problems, p => p.StartsWith(NameWarning, StringComparison.Ordinal));
    }

    private const string NameWarning = "No object with 'base = Ol01_05_Base' shows the name of the base.";

    /// <summary>The state of the step "Dock object" of the new base in get_base, and the problems of the base.</summary>
    private static (string State, string[] Problems) DockStep(TestAgentHost host)
    {
        var view = Ok(host, "get_base", """{ "base": "Ol01_05_Base" }""");
        var step = view["completeness"]!["steps"]!.AsArray().Single(s => (string?)s!["name"] == "Dock object")!;
        return ((string)step["state"]!, Messages(view["problems"]));
    }

    /// <summary>
    /// set_text on a base of the game, whose name is a number that its station shares, gives the [Base] and the
    /// station one new placeholder. The [Base] gets no ids_name line, and the station gets no strid_name line. A second
    /// call on the station keeps the key.
    /// </summary>
    [Fact]
    public void SetTextOnABaseOfTheGameGivesItsStationTheSamePlaceholder()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        var entry = Entry(BaseWorkspace.Station);
        var station = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "Ol01_01"));

        var result = Ok(host, "set_text", """{ "ref": "base:Ol01_01_Base", "field": "name", "text": "Freeport Nine" }""");

        Assert.Equal(["obj:Ol01_01"], result["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        Assert.Empty(Messages(result["new_problems"]));
        AssertOneName(session, entry, station, "$str:ol01_01_base");
        Assert.Equal("Freeport Nine", session.Text(new StringPlaceholder(StringKind.String, "ol01_01_base")));
        Assert.NotNull(session.Base(BaseWorkspace.Station)!.NamedObject);

        var fromStation = Ok(host, "set_text", """{ "ref": "obj:Ol01_01", "field": "name", "text": "Freeport Ten" }""");

        Assert.Equal(["base:Ol01_01_Base"], fromStation["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        Assert.Empty(Messages(fromStation["new_problems"]));
        AssertOneName(session, entry, station, "$str:ol01_01_base");
        Assert.Equal("Freeport Ten", session.Text(new StringPlaceholder(StringKind.String, "ol01_01_base")));
    }

    /// <summary>
    /// set_text on the station of a base of the game gives the [Base] the placeholder of the station. The editor field
    /// path (FieldCommands.SetText with the sections of the "same text" dialog) does the same for the [Base].
    /// </summary>
    [Fact]
    public void SetTextOnTheStationOfABaseOfTheGameGivesTheBaseTheSamePlaceholder()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        var entry = Entry(BaseWorkspace.Station);
        var station = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "Ol01_01"));

        var result = Ok(host, "set_text", """{ "ref": "obj:Ol01_01", "field": "name", "text": "Freeport Nine" }""");

        Assert.Equal(["base:Ol01_01_Base"], result["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        Assert.Empty(Messages(result["new_problems"]));
        AssertOneName(session, entry, station, "$str:ol01_01");

        Ok(host, "undo");
        FakeCommandHost.Runner(session).Run(s => FieldCommands.SetText(s, entry, "strid_name", "Freeport Ten", []));

        AssertOneName(session, entry, station, "$str:ol01_01_base");
        Assert.Equal("Freeport Ten", session.Text(new StringPlaceholder(StringKind.String, "ol01_01_base")));
    }

    /// <summary>The [Base] and its station have one placeholder in their own name keys, and no line of the other
    /// key.</summary>
    private static void AssertOneName(EditSession session, SectionRef entry, SectionRef station, string placeholder)
    {
        Assert.Equal([placeholder], EditSessionTests.Values(session, entry, "strid_name"));
        Assert.Equal([placeholder], EditSessionTests.Values(session, station, "ids_name"));
        Assert.Empty(EditSessionTests.Values(session, entry, "ids_name"));
        Assert.Empty(EditSessionTests.Values(session, station, "strid_name"));
    }

    /// <summary>set_fields on a base sets the lines of its [Base]. The file line is locked, as the file of a system is,
    /// because a change moves all rooms of the base.</summary>
    [Fact]
    public void SetFieldsOnABaseLocksItsFile()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");

        var (code, _, message) = Error(host, "set_fields", """{ "ref": "base:Ol01_05_Base", "fields": { "file": "x.ini" } }""");
        Ok(host, "set_fields", """{ "ref": "base:Ol01_05_Base", "fields": { "BGCS_base_run_by": "ol_run_by_b" } }""");

        Assert.Equal("refused", code);
        Assert.Equal($"'file': {FieldBinding.BaseFileReason}", message);
        Assert.Equal(["ol_run_by_b"], EditSessionTests.Values(session, Entry(NewBase), "BGCS_base_run_by"));
        Assert.Equal([ContentPaths.DataValue(NewFile)!], EditSessionTests.Values(session, Entry(NewBase), "file"));
    }

    /// <summary>delete_items with a system and a base in it runs the delete of the system, which takes the base. The
    /// plan of the bases then has no base to delete.</summary>
    [Fact]
    public void DeleteItemsWithASystemAndItsBaseDeletesBoth()
    {
        var (ws, session, host) = Bases(fullSystem: false, setup: w => w.WriteBase(BaseWorkspace.Ol01Path,
            BaseWorkspace.Ol01 + "\n[Object]\nnickname = Ol01_sun\npos = 0, 0, 0\narchetype = ol_sun\nstar = ol_star\n"));
        using var _ = ws;
        Ok(host, "edit_batch", """
            { "label": "New system with a base", "steps": [
              { "tool": "system_create", "arguments": { "nickname": "Ol07", "name": "Haven", "like": "Ol01", "map_pos": [6, 6] } },
              { "tool": "base_create", "arguments": { "nickname": "Ol07_01_Base", "system": "Ol07",
                "template": "Ol01_01_Base", "name": "Haven Dock", "dock_object": { "position": [3000, 0, 0] } } }
            ] }
            """);

        var result = Ok(host, "delete_items", """{ "refs": ["system:Ol07", "base:Ol07_01_Base"], "confirm": true }""");

        Assert.Equal("Agent: Delete 2 items", (string?)result["undo_label"]);
        Assert.Contains(result["deletes"]!.AsArray(), d => (string?)d!["ref"] == "base:Ol07_01_Base" &&
                                                           (string?)d["cause"] == "system = Ol07");
        Assert.Null(session.Base("Ol07_01_Base"));
        Assert.Null(session.SystemSection("Ol07"));
    }
}
