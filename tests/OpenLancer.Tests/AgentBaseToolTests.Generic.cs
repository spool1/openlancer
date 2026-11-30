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
        Assert.Equal(BaseNameWarning("obj:ol01_station_1"), (string?)result["warnings"]![0]!["message"]);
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
    /// The steps of #96. base_create makes a base with a template, a name and a dock object. Then set_text changes the
    /// dock object with the field ids_name, or the base with the field strid_name. The base and its station keep one
    /// name key. The result and get_base give no warning of the trade lists, and the step "Dock object" is done.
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

    /// <summary>
    /// set_fields with a number in the ids_name of the station of a new base breaks the name link. The result gives the
    /// warning of the base with its fix. set_text on the base with the field name then gives the station the key of the
    /// base again. The result names the station in a warning and gives the fixed warning of the base.
    /// </summary>
    [Fact]
    public void SetTextOnANewBaseLinksItsStationAgainAfterSetFieldsBrokeTheLink()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var entry = Entry(NewBase);
        var key = EditSessionTests.Values(session, entry, "strid_name").Single();

        var broken = Ok(host, "set_fields", """{ "ref": "obj:ol01_station_1", "fields": { "ids_name": 1999 } }""");

        Assert.Equal([StationFix], Messages(broken["new_problems"]).Where(m => m.StartsWith(NameWarning, StringComparison.Ordinal)));
        Assert.Contains(StationFix, DockStep(host).Problems);
        Assert.Equal("missing", DockStep(host).State);

        var mended = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Rock" }""");

        Assert.Equal(["obj:ol01_station_1"], mended["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        Assert.Equal(BaseNameWarning("obj:ol01_station_1"), (string?)mended["warnings"]![0]!["message"]);
        Assert.Contains(StationFix, Messages(mended["fixed_problems"]));
        Assert.Empty(Messages(mended["new_problems"]));
        AssertOneName(session, entry, NewStation, key);
        Assert.Equal(NewStation, session.Base(NewBase)!.NamedObject);
        Assert.Equal("done", DockStep(host).State);
    }

    /// <summary>The Name field of the Inspector (FieldCommands.SetText) links the station of a new base again after a
    /// raw edit of its ids_name broke the link.</summary>
    [Fact]
    public void TheNameFieldOfANewBaseLinksItsStationAgainAfterARawEdit()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var entry = Entry(NewBase);
        var key = EditSessionTests.Values(session, entry, "strid_name").Single();
        session.Execute(EditCommand.SetLinesFromText(NewStation, "ids_name", ["1999"]));
        Assert.Null(session.Base(NewBase)!.NamedObject);
        Assert.Contains(BaseChecks.Problems(session, NewBase), p => p.Message == StationFix);

        FakeCommandHost.Runner(session).Run(s => FieldCommands.SetText(s, entry, "strid_name", "Harbor Haven"));

        AssertOneName(session, entry, NewStation, key);
        Assert.True(StringPlaceholder.TryParse(key, out var placeholder));
        Assert.Equal("Harbor Haven", session.Text(placeholder));
        Assert.DoesNotContain(BaseChecks.Problems(session, NewBase),
            p => p.Message.StartsWith(NameWarning, StringComparison.Ordinal));
    }

    /// <summary>The station of a new base shows the name of the base. A second object with the base line and another
    /// name then keeps its name. Only the station gets the new name of the base.</summary>
    [Fact]
    public void AnObjectWithAnotherNameKeepsItsNameWhileTheStationShowsTheNameOfTheBase()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        session.Execute(EditCommand.AddSection(BaseWorkspace.Ol01Path, "Object",
        [
            ListWorkspace.Line("nickname", "ol01_beacon_1"), ListWorkspace.Line("ids_name", "1003"),
            ListWorkspace.Line("pos", "6000, 0, -3000"), ListWorkspace.Line("archetype", "ol_station"),
            ListWorkspace.Line("base", NewBase),
        ]));
        var beacon = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "ol01_beacon_1"));
        var entry = Entry(NewBase);
        var key = EditSessionTests.Values(session, entry, "strid_name").Single();

        var result = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Haven" }""");

        Assert.Equal(["obj:ol01_station_1"], result["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        AssertOneName(session, entry, NewStation, key);
        Assert.Equal(["1003"], EditSessionTests.Values(session, beacon, "ids_name"));
    }

    /// <summary>
    /// An object of the base game with the base line of a new base keeps the name of the game. The warning of the name
    /// then gives no fix, because a new name of the base does not link that object. A new object with the base line in
    /// the system of the base gets the name. Before the edit, the warning names only that object. A new object of
    /// another system keeps its name.
    /// </summary>
    [Fact]
    public void AnObjectWithTheNameOfTheGameDoesNotGetTheNameOfANewBase()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", """
            { "nickname": "Ol01_05_Base", "system": "Ol01", "template": "Ol01_01_Base", "name": "Harbor Rock" }
            """);
        var planet = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "Ol01_03"));
        Ok(host, "set_fields", """{ "ref": "obj:Ol01_03", "fields": { "base": "Ol01_05_Base" } }""");
        string[] Warnings() => DockStep(host).Problems.Where(p => p.StartsWith(NameWarning, StringComparison.Ordinal)).ToArray();

        Assert.Equal([NameWarning + " The trade lists of the game then skip Ol01_05_Base."], Warnings());
        var lower = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Haven" }""");

        Assert.Empty(Messages(lower["warnings"]));
        Assert.Equal(["1003"], EditSessionTests.Values(session, planet, "ids_name"));
        Assert.Null(session.Base(NewBase)!.NamedObject);

        foreach (var (path, nickname) in new[] { (BaseWorkspace.Ol01Path, "ol01_beacon_1"), (BaseWorkspace.Ol02Path, "ol02_beacon_1") })
        {
            session.Execute(EditCommand.AddSection(path, "Object",
            [
                ListWorkspace.Line("nickname", nickname), ListWorkspace.Line("ids_name", "1004"),
                ListWorkspace.Line("pos", "6000, 0, -3000"), ListWorkspace.Line("archetype", "ol_station"),
                ListWorkspace.Line("base", NewBase),
            ]));
        }
        var beacon = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "ol01_beacon_1"));
        var away = new SectionRef(BaseWorkspace.Ol02Path, new SectionIdentity("Object", "ol02_beacon_1"));
        // Only the object of the active mod in the system of the base gets the name.
        Assert.Equal([StationFix.Replace("ol01_station_1", "ol01_beacon_1")], Warnings());

        var mended = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Rock" }""");

        Assert.Equal(["obj:ol01_beacon_1"], mended["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        var key = EditSessionTests.Values(session, Entry(NewBase), "strid_name").Single();
        Assert.Equal([key], EditSessionTests.Values(session, beacon, "ids_name"));
        Assert.Equal(["1004"], EditSessionTests.Values(session, away, "ids_name"));
        Assert.Equal(["1003"], EditSessionTests.Values(session, planet, "ids_name"));
        Assert.Equal(beacon, session.Base(NewBase)!.NamedObject);
        Assert.Empty(Warnings());
    }

    /// <summary>
    /// base_create on a planet of the game gives the planet the name of the new base. set_fields with a number in the
    /// ids_name of the planet breaks the link. The warning then names the planet in its fix, and set_text on the base
    /// gives the planet the key of the base again.
    /// </summary>
    [Fact]
    public void SetTextOnANewBaseLinksThePlanetOfBaseCreateAgain()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", """
            { "nickname": "Ol01_05_Base", "system": "Ol01", "template": "Ol01_01_Base", "name": "Harbor Rock",
              "dock_object": { "planet": "Ol01_03" } }
            """);
        var planet = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "Ol01_03"));
        var entry = Entry(NewBase);
        var key = EditSessionTests.Values(session, entry, "strid_name").Single();
        Assert.Equal([key], EditSessionTests.Values(session, planet, "ids_name"));
        var planetFix = StationFix.Replace("ol01_station_1", "Ol01_03");

        var broken = Ok(host, "set_fields", """{ "ref": "obj:Ol01_03", "fields": { "ids_name": 1999 } }""");

        Assert.Contains(planetFix, Messages(broken["new_problems"]));
        var mended = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Haven" }""");

        Assert.Equal(["obj:Ol01_03"], mended["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        Assert.Contains(planetFix, Messages(mended["fixed_problems"]));
        AssertOneName(session, entry, planet, key);
        Assert.Equal(planet, session.Base(NewBase)!.NamedObject);
        Assert.DoesNotContain(DockStep(host).Problems, p => p.StartsWith(NameWarning, StringComparison.Ordinal));
    }

    /// <summary>A base of the game does not link a new object with its base line again. set_text on the base gives
    /// the base a new name, and the object keeps its own name.</summary>
    [Fact]
    public void SetTextOnABaseOfTheGameDoesNotGiveItsNameToANewObject()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "set_fields", """{ "ref": "obj:Ol01_01", "fields": { "ids_name": 1998 } }""");
        session.Execute(EditCommand.AddSection(BaseWorkspace.Ol01Path, "Object",
        [
            ListWorkspace.Line("nickname", "ol01_beacon_1"), ListWorkspace.Line("ids_name", "1004"),
            ListWorkspace.Line("pos", "6000, 0, -3000"), ListWorkspace.Line("archetype", "ol_station"),
            ListWorkspace.Line("base", BaseWorkspace.Station),
        ]));
        var beacon = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "ol01_beacon_1"));
        Assert.Null(session.Base(BaseWorkspace.Station)!.NamedObject);

        var result = Ok(host, "set_text", """{ "ref": "base:Ol01_01_Base", "field": "name", "text": "Freeport Nine" }""");

        Assert.Empty(Messages(result["warnings"]));
        Assert.Equal(["1004"], EditSessionTests.Values(session, beacon, "ids_name"));
        Assert.Null(session.Base(BaseWorkspace.Station)!.NamedObject);
    }

    /// <summary>A new object with only the dock_with line of a new base keeps its name, for example a docking ring.
    /// set_text on the base links only the station again.</summary>
    [Fact]
    public void AnObjectThatOnlyDocksWithANewBaseKeepsItsName()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        session.Execute(EditCommand.AddSection(BaseWorkspace.Ol01Path, "Object",
        [
            ListWorkspace.Line("nickname", "ol01_ring_1"), ListWorkspace.Line("ids_name", "1005"),
            ListWorkspace.Line("pos", "6000, 0, -3000"), ListWorkspace.Line("archetype", "ol_ring"),
            ListWorkspace.Line("dock_with", NewBase),
        ]));
        var ring = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "ol01_ring_1"));
        Ok(host, "set_fields", """{ "ref": "obj:ol01_station_1", "fields": { "ids_name": 1999 } }""");
        Assert.Contains(StationFix, DockStep(host).Problems);

        var mended = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Haven" }""");

        Assert.Equal(["obj:ol01_station_1"], mended["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        Assert.Equal(["1005"], EditSessionTests.Values(session, ring, "ids_name"));
        Assert.Equal(NewStation, session.Base(NewBase)!.NamedObject);
    }

    /// <summary>
    /// A new object in a system file that takes no edits does not get the name of a new base. Here a patch of the active
    /// mod with an error adds the object. The warning of the name gives no fix. set_text on the base changes the name of
    /// the base, and the object keeps its name.
    /// </summary>
    [Fact]
    public void ANewObjectThatTakesNoEditsKeepsItsNameAndTheBaseNameChanges()
    {
        var (ws, session, host) = Bases(setup: w => w.Mod("act", new()
        {
            [@"patches\" + BaseWorkspace.Ol01Path] = $"""
                [Object]
                nickname = ol01_beacon_1
                ol.new = true
                ids_name = 1004
                pos = 6000, 0, -3000
                archetype = ol_station
                base = {NewBase}
                [Object]
                ids_name = 1005
                """,
        }));
        using var _ = ws;
        var beacon = new SectionRef(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "ol01_beacon_1"));
        Assert.NotNull(session.Get(beacon)!.ReadOnlyReason);
        Ok(host, "base_create", """
            { "nickname": "Ol01_05_Base", "system": "Ol01", "template": "Ol01_01_Base", "name": "Harbor Rock" }
            """);
        Assert.Contains(NameWarning + " The trade lists of the game then skip Ol01_05_Base.", DockStep(host).Problems);

        var result = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Haven" }""");

        Assert.Empty(Messages(result["warnings"]));
        Assert.Equal(["1004"], EditSessionTests.Values(session, beacon, "ids_name"));
        var key = EditSessionTests.Values(session, Entry(NewBase), "strid_name").Single();
        Assert.True(StringPlaceholder.TryParse(key, out var placeholder));
        Assert.Equal("Harbor Haven", session.Text(placeholder));
    }

    /// <summary>A new base without a strid_name line has no name, so no object shows it. set_text on the base gives the
    /// base a name key, and its station gets the same key.</summary>
    [Fact]
    public void SetTextOnANewBaseWithoutANameLinksItsStation()
    {
        var (ws, session, host) = Bases();
        using var _ = ws;
        Ok(host, "base_create", $$"""{ {{Harbor}} }""");
        var entry = Entry(NewBase);
        session.Execute(EditCommand.SetLinesFromText(entry, "strid_name", []));
        Assert.Null(session.Base(NewBase)!.NamedObject);

        var result = Ok(host, "set_text", """{ "ref": "base:Ol01_05_Base", "field": "name", "text": "Harbor Haven" }""");

        Assert.Equal(["obj:ol01_station_1"], result["warnings"]!.AsArray().Select(w => (string)w!["ref"]!));
        var key = EditSessionTests.Values(session, entry, "strid_name").Single();
        Assert.Equal([key], EditSessionTests.Values(session, NewStation, "ids_name"));
        Assert.Equal(NewStation, session.Base(NewBase)!.NamedObject);
    }

    /// <summary>The warning of the base checks about the name of the new base, with the fix for its station.</summary>
    private const string StationFix = NameWarning + " The trade lists of the game then skip Ol01_05_Base. Change the " +
                                      "text in the Name row of Ol01_05_Base. An agent uses set_text on base:Ol01_05_Base " +
                                      "with the field name. Then ol01_station_1 gets the same name text.";

    private const string NameWarning = "No object with 'base = Ol01_05_Base' shows the name of the base.";

    /// <summary>The warning of set_text about a section that keeps one name key with the base.</summary>
    private static string BaseNameWarning(string reference) =>
        $"{reference} gets the new text too. The game links a base to its object only when both have the same name id.";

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
