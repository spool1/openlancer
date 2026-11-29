using System;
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
/// The change of the characters of a base that the active mod adds (section C.5 of the bases design, owner decision
/// O29). The base is a new base Ol01_05_Base from the station of <see cref="BaseWorkspace"/>. It has the deck, the
/// bar, the bartender, the trader and one character of the crowd. The factions have names, so a new character gets the name
/// of its faction. The data is made up.
/// </summary>
public sealed class BasePlansSetCharactersTests
{
    private const string New = BasePlansDeleteTests.New;

    /// <summary>The texts of the game for the tests. These are the texts of the create tests, a character of the crowd
    /// with three lines, the two dealers of <see cref="DealerBases"/>, and the names of the three factions.</summary>
    private static readonly Dictionary<string, string> Names = new(BasePlansCreateTests.GameTexts)
    {
        ["1102"] = "Old Guild\nDock Worker\nRay Moss",
        ["1103"] = "Red Hand\nTest Pirate Equipment Dealer\nRoy Gear",
        ["1104"] = "Old Guild\nTest Planet Ship Dealer\nUma Hull",
        ["3002"] = "Red Hand",
        ["3003"] = "Stone Union",
    };

    /// <summary>
    /// The bar data of <see cref="BaseWorkspace.MBases"/> with two more dealers. Ol02_01_Base gets an equipment dealer
    /// on its deck, whose scene is the scene of the deck of the station. The planet gets an [MBase] with a ship dealer.
    /// </summary>
    private const string DealerBases = BaseWorkspace.MBases + """

        [GF_NPC]
        nickname = ol02_01_equipment
        body = ol_body
        head = ol_head
        lefthand = ol_left
        righthand = ol_right
        individual_name = 1103
        affiliation = ol_pirates
        voice = ol_voice
        [MRoom]
        nickname = Deck
        fixture = ol02_01_equipment, Zs/NPC/Equipment/01/A/Stand, scripts\vendors\ol_equipment_fidget.thn, Equipment
        [MBase]
        nickname = Ol01_02_Base
        local_faction = ol_grp
        [MVendor]
        num_offers = 1, 2
        [GF_NPC]
        nickname = ol01_02_shipdealer
        body = ol_body
        head = ol_head
        lefthand = ol_left
        righthand = ol_right
        individual_name = 1104
        affiliation = ol_grp
        voice = ol_voice
        [MRoom]
        nickname = ShipDealer
        fixture = ol01_02_shipdealer, Zs/NPC/ShipDealer/01/A/Stand, scripts\vendors\ol_shipdealer_fidget.thn, ShipDealer
        """;

    /// <summary>The station workspace of the create tests with the full system file and a name for each faction.</summary>
    private static TestWorkspace Workspace()
    {
        var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        ws.WriteBase(@"DATA\initialworld.ini", """
            [Group]
            nickname = ol_grp
            ids_name = 3001
            [Group]
            nickname = ol_pirates
            ids_name = 3002
            [Group]
            nickname = ol_miners
            ids_name = 3003
            """);
        return ws;
    }

    /// <summary>A text source of the host that knows <see cref="Names"/>.</summary>
    private static Func<SectionRef, string, string?> Texts(EditSession session) => (section, key) =>
        session.Get(section) is { } view && SceneSections.Last(view, key) is { } value &&
        Names.TryGetValue(value, out var text)
            ? text
            : null;

    /// <summary>Makes a new base from a template, with a station for a station template.</summary>
    private static void Create(EditSession session, string nickname = New, CharacterCopy characters = CharacterCopy.Template,
        IReadOnlyList<string>? rooms = null, string template = BaseWorkspace.Station, float x = 5000)
    {
        var plan = BasePlans.Create(session, new BaseSpec(nickname, "Ol01", template, "Harbor Rock")
        {
            Dock = template == BaseWorkspace.Station ? new DockSpec { Position = new Vector3(x, 0, -3000) } : null,
            Rooms = rooms,
            Characters = characters,
            Text = Texts(session),
        });
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    /// <summary>Plans a change of the characters, checks that it can run and that each text of the plan is STE, and
    /// runs it.</summary>
    private static BasePlan Run(EditSession session, CharacterSpec spec)
    {
        var plan = BasePlans.SetCharacters(session, spec with { Text = Texts(session) });
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        BasePlansDeleteTests.AssertSte(plan);
        session.Execute(plan.Command!);
        return plan;
    }

    /// <summary>The child sections of the [MBase] of a base, as "type key", or the type alone for a section without a
    /// key.</summary>
    private static string[] Parts(EditSession session, string baseNickname) =>
        session.Base(baseNickname)!.MBaseParts.Select(p => p.Id.Key == null ? p.Id.Type : $"{p.Id.Type} {p.Id.Key}")
            .ToArray();

    /// <summary>The lines of a section as "key = values".</summary>
    private static string[] Lines(EditSession session, SectionRef section) =>
        session.Get(section)!.Entries.Select(e => $"{e.Name} = {string.Join(", ", e.Values)}").ToArray();

    private static SectionRef Part(EditSession session, string type, string? key = null, string baseNickname = New) =>
        BaseWorkspace.MBasePart(session, baseNickname, type, key);

    /// <summary>The text of the name of a character of the active mod.</summary>
    private static string? NameOf(EditSession session, SectionRef character) =>
        StringPlaceholder.TryParse(SceneSections.Last(session.Get(character)!, "individual_name")!, out var name)
            ? session.Text(name)
            : null;

    /// <summary>
    /// Two rows of the crowd of another faction go before the [MRoom] sections of the block. They share one new
    /// [BaseFaction] of their faction after the faction row of the base. The new row has the weight of that row, the
    /// largest weight of the block, so the games show the new characters. A row with look_from copies
    /// the look and the voice of that character, but not its title. A row without look_from gets the hands of a
    /// character with the same head. Each name has two lines: the name of the faction and the name of the person.
    /// </summary>
    [Fact]
    public void TwoRowsOfTheCrowdOfAnotherFactionGoBeforeTheRoomsWithANewFactionRow()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var look = Part(session, "GF_NPC", "Ol01_05_Base_npc_1");

        var plan = Run(session, new CharacterSpec(New)
        {
            Add =
            [
                new CharacterRow(CharacterRole.Crowd, "bar") { Faction = "ol_pirates", LookFrom = look, Name = "Lee Hart" },
                new CharacterRow(CharacterRole.Crowd, "Bar")
                {
                    Faction = "ol_pirates", Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo Rand",
                },
            ],
        });

        Assert.Equal("Set characters of Ol01_05_Base", plan.Label);
        Assert.Equal(["MVendor", "BaseFaction", "BaseFaction", "GF_NPC Ol01_05_Base_bartender", "GF_NPC Ol01_05_Base_trader",
            "GF_NPC Ol01_05_Base_npc_1", "GF_NPC Ol01_05_Base_npc_2", "GF_NPC Ol01_05_Base_npc_3", "MRoom Bar", "MRoom Deck"],
            Parts(session, New));
        var mbase = new SectionIdentity("MBase", New);
        var faction = new SectionRef(BaseWorkspace.MBasesPath, new SectionIdentity("BaseFaction", null, mbase, 1));
        Assert.Equal(["faction = ol_pirates", "weight = 100", "npc = Ol01_05_Base_npc_2", "npc = Ol01_05_Base_npc_3"],
            Lines(session, faction));
        var copy = Part(session, "GF_NPC", "Ol01_05_Base_npc_2");
        var made = Part(session, "GF_NPC", "Ol01_05_Base_npc_3");
        Assert.Equal([faction, copy, made], plan.Adds);
        Assert.Equal([copy, made], plan.Characters);
        Assert.Equal(copy, plan.SelectAfter);
        Assert.Equal(["nickname", "body", "head", "lefthand", "righthand", "individual_name", "affiliation", "voice", "room"],
            session.Get(made)!.Entries.Select(e => e.Name));
        Assert.Equal(["ol_body", "ol_head", "ol_left", "ol_right", "ol_pirates", "ol_voice", "Bar"],
            new[] { "body", "head", "lefthand", "righthand", "affiliation", "voice", "room" }
                .Select(k => SceneSections.Last(session.Get(made)!, k)));
        Assert.Equal("Red Hand\nLee Hart", NameOf(session, copy));
        Assert.Equal("Red Hand\nMo Rand", NameOf(session, made));
        Assert.Equal(["ol_pirates", "ol_pirates"],
            session.Base(New)!.Characters.Where(c => c.Nickname.EndsWith("_2") || c.Nickname.EndsWith("_3"))
                .Select(c => c.Faction));
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>
    /// A dealer row takes the place of the character of the fixture of its role in its room. The old character goes,
    /// because no other line names it, and so does its name text. The first line of the new name is the faction that owns
    /// the base. The next lines are the name of the base with the word of the role, and the name of the person. The new
    /// character goes before the rooms.
    /// </summary>
    [Fact]
    public void ADealerRowTakesThePlaceOfTheFixtureOfItsRole()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var old = Part(session, "GF_NPC", "Ol01_05_Base_bartender");
        var oldName = new StringPlaceholder(StringKind.String, "ol01_05_base_bartender.individual_name");
        Assert.NotNull(session.Text(oldName));

        var plan = Run(session, new CharacterSpec(New)
        {
            Add =
            [
                new CharacterRow(CharacterRole.Bartender, "Bar")
                {
                    Head = "ol_head", Body = "ol_body", Accessory = "ol_hat", Voice = "ol_voice", Name = "Kim Vale",
                },
            ],
        });

        var bar = Part(session, "MRoom", "Bar");
        Assert.Equal(["nickname = Bar", "character_density = 3",
                @"fixture = Ol01_05_Base_bartender_2, Zs/NPC/Bartender/01/A/Stand, scripts\vendors\ol_bartender_fidget.thn, bartender"],
            Lines(session, bar));
        var deleted = Assert.Single(plan.Deletes);
        Assert.Equal((old, DeleteReason.Cascade, "fixture = Ol01_05_Base_bartender_2"),
            (deleted.Section, deleted.Why, deleted.Cause));
        Assert.Null(session.Get(old));
        Assert.Null(session.Text(oldName));
        Assert.Equal([bar], plan.Changes);
        Assert.Empty(plan.Fixes);
        Assert.False(plan.NeedsConfirmation);
        var made = Part(session, "GF_NPC", "Ol01_05_Base_bartender_2");
        Assert.Equal("Order of Tests\nHarbor Rock Bartender\nKim Vale", NameOf(session, made));
        Assert.Equal(["ol_hat", "ol_grp", "ol_left"],
            new[] { "accessory", "affiliation", "lefthand" }.Select(k => SceneSections.Last(session.Get(made)!, k)));
        Assert.Null(SceneSections.Last(session.Get(made)!, "room"));
        Assert.Equal(["MVendor", "BaseFaction", "GF_NPC Ol01_05_Base_trader", "GF_NPC Ol01_05_Base_npc_1",
            "GF_NPC Ol01_05_Base_bartender_2", "MRoom Bar", "MRoom Deck"], Parts(session, New));
        Assert.Equal("bartender", session.Base(New)!.Characters.Single(c => c.Section.Equals(made)).Role);
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>
    /// A base without characters has no fixture in its rooms. A dealer row then takes the place and the idle script of
    /// its role from another base with the same room file: the shared bar. A room file without another base takes them
    /// from a base whose room file has the same scene. So the copy of the deck takes the trader of the deck of the
    /// template.
    /// </summary>
    [Fact]
    public void ADealerRowWithoutAFixtureTakesThePlaceFromABaseWithTheSameRoomFileOrScene()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, characters: CharacterCopy.None);
        Create(session, "Ol01_06_Base", CharacterCopy.None, ["Deck"], x: 9000);

        Run(session, new CharacterSpec(New)
        {
            Add = [new CharacterRow(CharacterRole.Bartender, "Bar") { LookFrom = Part(session, "GF_NPC", "ol01_01_bartender", BaseWorkspace.Station) }],
        });
        Run(session, new CharacterSpec("Ol01_06_Base")
        {
            Add = [new CharacterRow(CharacterRole.Trader, "Deck") { LookFrom = Part(session, "GF_NPC", "ol01_01_trader", BaseWorkspace.Station) }],
        });

        Assert.Equal(@"fixture = Ol01_05_Base_bartender, Zs/NPC/Bartender/01/A/Stand, scripts\vendors\ol_bartender_fidget.thn, bartender",
            Lines(session, Part(session, "MRoom", "Bar")).Last());
        Assert.True(session.Base("Ol01_06_Base")!.Rooms.Single().Own);
        Assert.Equal(@"fixture = Ol01_06_Base_trader, Zs/NPC/Trader/01/A/Stand, scripts\vendors\ol_trader_fidget.thn, trader",
            Lines(session, Part(session, "MRoom", "Deck", "Ol01_06_Base")).Last());
        // The name of the person comes from the character of look_from.
        Assert.Equal("Order of Tests\nHarbor Rock Bartender\nAda Vance",
            NameOf(session, Part(session, "GF_NPC", "Ol01_05_Base_bartender")));
        Assert.Equal("Order of Tests\nHarbor Rock Commodity Trader\nKim Trader",
            NameOf(session, Part(session, "GF_NPC", "Ol01_06_Base_trader", "Ol01_06_Base")));
    }

    /// <summary>A base without characters keeps its rooms. A row of the crowd of a new faction then puts its faction row
    /// before the new character, and the character before the rooms, as in the retail files.</summary>
    [Fact]
    public void ACrowdRowOfABaseWithoutCharactersPutsItsFactionRowBeforeTheCharacter()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, characters: CharacterCopy.None);

        Run(session, new CharacterSpec(New)
        {
            Add = [new CharacterRow(CharacterRole.Crowd, "Bar") { Faction = "ol_pirates", Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo Rand" }],
        });

        Assert.Equal(["MVendor", "BaseFaction", "BaseFaction", "GF_NPC Ol01_05_Base_npc_1", "MRoom Bar", "MRoom Deck"],
            Parts(session, New));
        Assert.Equal("ol_pirates", session.Base(New)!.Characters.Single().Faction);
    }

    /// <summary>A removed character goes with its fixture lines and its npc lines as safe fixes, and with the texts that
    /// only it uses. The fixes are parts of the characters, so the plan does not ask.</summary>
    [Fact]
    public void ARemoveTakesTheCharacterWithItsFixtureAndCrowdLines()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var crowd = Part(session, "GF_NPC", "Ol01_05_Base_npc_1");
        var trader = Part(session, "GF_NPC", "Ol01_05_Base_trader");
        var deck = Part(session, "MRoom", "Deck");
        var faction = Part(session, "BaseFaction");

        var plan = Run(session, new CharacterSpec(New) { Remove = ["ol01_05_base_npc_1", "Ol01_05_Base_trader"] });

        Assert.Equal([(crowd, DeleteReason.Target), (trader, DeleteReason.Target)],
            plan.Deletes.Select(d => (d.Section, d.Why)));
        Assert.Equal([$"mBases.ini: the 'npc' line of Ol01_05_Base_npc_1 in {faction.Id}",
            $"mBases.ini: the 'fixture' line of Ol01_05_Base_trader in {deck.Id}"], plan.Fixes.Select(f => f.Text));
        Assert.All(plan.Fixes, f => Assert.True(f.Part));
        Assert.False(plan.NeedsConfirmation);
        Assert.Null(session.Get(crowd));
        Assert.Null(session.Get(trader));
        Assert.Empty(session.Get(faction)!.Lines("npc"));
        Assert.Equal(["nickname = Deck"], Lines(session, deck));
        Assert.Null(session.Text(new StringPlaceholder(StringKind.String, "ol01_05_base_trader.individual_name")));
        Assert.Equal(["Ol01_05_Base_bartender"], session.Base(New)!.Characters.Select(c => c.Nickname));
    }

    /// <summary>A new faction that owns the base sets local_faction of the [MBase] and the reputation of each dock
    /// object.</summary>
    [Fact]
    public void ALocalFactionSetsTheMBaseAndTheReputationOfEachDockObject()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var mbase = session.Base(New)!.MBase!;

        var plan = Run(session, new CharacterSpec(New) { LocalFaction = "ol_pirates" });

        Assert.Equal([mbase, BasePlansDeleteTests.Station], plan.Changes);
        Assert.Equal("ol_pirates", SceneSections.Last(session.Get(mbase)!, "local_faction"));
        Assert.Equal("ol_pirates", SceneSections.Last(session.Get(BasePlansDeleteTests.Station)!, "reputation"));
        Assert.Equal("nickname", session.Get(mbase)!.Entries[0].Name);
        Assert.Empty(plan.Adds);
    }

    /// <summary>One Undo after a change of the characters gives back mBases.ini, the system file and the text of the mod.
    /// Redo makes the change again.</summary>
    [Fact]
    public void OneUndoGivesBackMBasesTheSystemFileAndTheText()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var before = BasePlansDeleteTests.State(session);
        var text = session.CurrentText;
        var plan = Run(session, new CharacterSpec(New)
        {
            Add =
            [
                new CharacterRow(CharacterRole.Bartender, "Bar") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Kim Vale" },
                new CharacterRow(CharacterRole.Crowd, "Bar") { Faction = "ol_pirates", Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo Rand" },
            ],
            Remove = ["Ol01_05_Base_trader"],
            LocalFaction = "ol_pirates",
        });
        var after = BasePlansDeleteTests.State(session);
        Assert.NotEqual(before, after);
        Assert.Equal(plan.Label, session.UndoLabel);

        session.Undo();

        Assert.Equal(before, BasePlansDeleteTests.State(session));
        Assert.Same(text, session.CurrentText);
        Assert.Equal("Order of Tests\nHarbor Rock Bartender\nAda Vance",
            NameOf(session, Part(session, "GF_NPC", "Ol01_05_Base_bartender")));
        session.Redo();
        Assert.Equal(after, BasePlansDeleteTests.State(session));
    }

    /// <summary>
    /// Two new bases of one mod both have an [MRoom] Bar. A change of the bartender of the second base changes only the
    /// bar of that base, also after the save and a new session.
    /// </summary>
    [Fact]
    public void TwoNewBasesWithABarKeepTheirOwnBarAfterAChangeAndTheSave()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        Create(session, "Ol01_06_Base", x: 9000);
        var first = Lines(session, Part(session, "MRoom", "Bar"));

        Run(session, new CharacterSpec("Ol01_06_Base")
        {
            Add = [new CharacterRow(CharacterRole.Bartender, "Bar") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Kim Vale" }],
        });

        const string Fixture = @"Zs/NPC/Bartender/01/A/Stand, scripts\vendors\ol_bartender_fidget.thn, bartender";
        void Check(EditSession s)
        {
            Assert.Equal(first, Lines(s, Part(s, "MRoom", "Bar")));
            Assert.Equal($"fixture = Ol01_05_Base_bartender, {Fixture}", Lines(s, Part(s, "MRoom", "Bar")).Last());
            Assert.Equal($"fixture = Ol01_06_Base_bartender_2, {Fixture}",
                Lines(s, Part(s, "MRoom", "Bar", "Ol01_06_Base")).Last());
            Assert.NotNull(s.Get(Part(s, "GF_NPC", "Ol01_05_Base_bartender")));
            Assert.DoesNotContain(s.Sections(BaseWorkspace.MBasesPath), c => c.Id.Key == "Ol01_06_Base_bartender");
        }
        Check(session);
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        session.Dispose();

        Check(ws.Session("act"));
    }

    /// <summary>A base without an [MBase] gets one with the nickname first and the faction that owns the base. Its new
    /// children follow it in the retail order: the faction row, the character and a new [MRoom]. The faction row has the
    /// weight 1, because the block has no other faction row. The new [MRoom] has the crowd density of its
    /// characters.</summary>
    [Fact]
    public void ABaseWithoutBarDataGetsAnMBaseWithItsChildren()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, template: BaseWorkspace.Planet);
        Assert.Null(session.Base(New)!.MBase);
        var look = Part(session, "GF_NPC", "ol01_01_npc_1", BaseWorkspace.Station);

        var plan = Run(session, new CharacterSpec(New)
        {
            Add = [new CharacterRow(CharacterRole.Crowd, "Cityscape") { LookFrom = look, Name = "Lee Hart" }],
            LocalFaction = "ol_grp",
        });

        var view = session.Base(New)!;
        var mbase = new SectionRef(BaseWorkspace.MBasesPath, new SectionIdentity("MBase", New));
        Assert.Equal(mbase, view.MBase);
        Assert.Equal(["nickname = Ol01_05_Base", "local_faction = ol_grp"], Lines(session, mbase));
        Assert.Equal(["BaseFaction", "GF_NPC Ol01_05_Base_npc_1", "MRoom Cityscape"], Parts(session, New));
        Assert.Equal(["faction = ol_grp", "weight = 1", "npc = Ol01_05_Base_npc_1"], Lines(session, Part(session, "BaseFaction")));
        Assert.Equal(["nickname = Cityscape", "character_density = 1"], Lines(session, Part(session, "MRoom", "Cityscape")));
        Assert.Equal(mbase, plan.Adds[0]);
        Assert.Equal(4, plan.Adds.Count);
        Assert.Equal("Cityscape", view.Characters.Single().Room);
    }

    /// <summary>A row of the crowd without a faction gets the faction that owns the base. It joins the faction row of
    /// that faction, so the block keeps one faction row. The bar has a crowd density, so it does not change.</summary>
    [Fact]
    public void ACrowdRowOfTheOwnerFactionJoinsItsFactionRow()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var faction = Part(session, "BaseFaction");
        var bar = Lines(session, Part(session, "MRoom", "Bar"));

        var plan = Run(session, new CharacterSpec(New)
        {
            Add = [new CharacterRow(CharacterRole.Crowd, "Bar") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo Rand" }],
        });

        Assert.Equal(["MVendor", "BaseFaction", "GF_NPC Ol01_05_Base_bartender", "GF_NPC Ol01_05_Base_trader",
            "GF_NPC Ol01_05_Base_npc_1", "GF_NPC Ol01_05_Base_npc_2", "MRoom Bar", "MRoom Deck"], Parts(session, New));
        Assert.Equal(["faction = ol_grp", "weight = 100", "npc = Ol01_05_Base_npc_1", "npc = Ol01_05_Base_npc_2"],
            Lines(session, faction));
        Assert.Equal([faction], plan.Changes);
        Assert.Equal([Part(session, "GF_NPC", "Ol01_05_Base_npc_2")], plan.Adds);
        Assert.Equal(bar, Lines(session, Part(session, "MRoom", "Bar")));
        Assert.Equal("Order of Tests\nMo Rand", NameOf(session, Part(session, "GF_NPC", "Ol01_05_Base_npc_2")));
    }

    /// <summary>A new faction row gets the largest weight of the faction rows of the block, as its line gives it. The
    /// largest row need not be the first row.</summary>
    [Fact]
    public void ANewFactionRowGetsTheLargestWeightOfTheBlock()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var mbase = new SectionIdentity("MBase", New);
        SectionRef Row(int ordinal) => new(BaseWorkspace.MBasesPath, new SectionIdentity("BaseFaction", null, mbase, ordinal));
        CharacterRow Crowd(string faction, string name) =>
            new(CharacterRole.Crowd, "Bar") { Faction = faction, Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = name };
        session.Execute(EditCommand.SetLinesFromText(Row(0), "weight", ["30"]));

        Run(session, new CharacterSpec(New) { Add = [Crowd("ol_pirates", "Mo Rand")] });
        Assert.Equal("weight = 30", Lines(session, Row(1))[1]);
        session.Execute(EditCommand.SetLinesFromText(Row(1), "weight", ["70.5"]));
        Run(session, new CharacterSpec(New) { Add = [Crowd("ol_miners", "Lee Hart")] });

        Assert.Equal(["faction = ol_miners", "weight = 70.5", "npc = Ol01_05_Base_npc_3"], Lines(session, Row(2)));
        Assert.Equal("Stone Union\nLee Hart", NameOf(session, Part(session, "GF_NPC", "Ol01_05_Base_npc_3")));
    }

    /// <summary>
    /// The games show no crowd in a room whose [MRoom] has no crowd density. A row of the crowd for the deck, whose
    /// [MRoom] has only the fixture of the trader, thus sets the density to the crowd of the deck. The bar keeps its
    /// density.
    /// </summary>
    [Fact]
    public void ACrowdRowGivesADensityToARoomWithoutOne()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        var deck = Part(session, "MRoom", "Deck");
        var bar = Lines(session, Part(session, "MRoom", "Bar"));

        var plan = Run(session, new CharacterSpec(New)
        {
            Add =
            [
                new CharacterRow(CharacterRole.Crowd, "Deck") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo Rand" },
                new CharacterRow(CharacterRole.Crowd, "Bar") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Lee Hart" },
            ],
        });

        Assert.Equal(["nickname = Deck",
                @"fixture = Ol01_05_Base_trader, Zs/NPC/Trader/01/A/Stand, scripts\vendors\ol_trader_fidget.thn, trader",
                "character_density = 1"], Lines(session, deck));
        Assert.Equal(bar, Lines(session, Part(session, "MRoom", "Bar")));
        Assert.Equal([Part(session, "BaseFaction"), deck], plan.Changes);
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>The crowd density of a new [MRoom] counts the characters of the crowd that are in the room already, and
    /// the new ones.</summary>
    [Fact]
    public void ANewRoomCountsTheCrowdThatIsInTheRoom()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session);
        session.Execute(EditCommand.DeleteSection(Part(session, "MRoom", "Bar")));

        Run(session, new CharacterSpec(New)
        {
            Add = [new CharacterRow(CharacterRole.Crowd, "Bar") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo Rand" }],
        });

        Assert.Equal(["nickname = Bar", "character_density = 2"], Lines(session, Part(session, "MRoom", "Bar")));
    }

    /// <summary>
    /// An equipment row and a ship dealer row get the fixture of their role, with the title of their role. The deck of
    /// the station has no equipment dealer, so the row takes the place from the deck of Ol02_01_Base, which has the same
    /// scene. The ship dealer row takes the place of the copied ship dealer of the planet, which goes.
    /// </summary>
    [Fact]
    public void AnEquipmentRowAndAShipDealerRowGetTheFixturesOfTheirRoles()
    {
        using var ws = Workspace();
        ws.WriteBase(BaseWorkspace.MBasesPath, DealerBases);
        var session = ws.Session("act");
        Create(session);
        Create(session, "Ol01_06_Base", template: BaseWorkspace.Planet);
        var planet = "Ol01_06_Base";
        var old = Part(session, "GF_NPC", "Ol01_06_Base_shipdealer", planet);

        Run(session, new CharacterSpec(New)
        {
            Add = [new CharacterRow(CharacterRole.Equipment, "Deck") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Ivo Bell" }],
        });
        var plan = Run(session, new CharacterSpec(planet)
        {
            Add = [new CharacterRow(CharacterRole.ShipDealer, "ShipDealer") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Uma Keel" }],
        });

        var equipment = Part(session, "GF_NPC", "Ol01_05_Base_equipment");
        Assert.Equal(@"fixture = Ol01_05_Base_equipment, Zs/NPC/Equipment/01/A/Stand, scripts\vendors\ol_equipment_fidget.thn, Equipment",
            Lines(session, Part(session, "MRoom", "Deck")).Last());
        Assert.Equal("Order of Tests\nHarbor Rock Equipment Dealer\nIvo Bell", NameOf(session, equipment));
        var dealer = Part(session, "GF_NPC", "Ol01_06_Base_shipdealer_2", planet);
        Assert.Equal(["nickname = ShipDealer",
                @"fixture = Ol01_06_Base_shipdealer_2, Zs/NPC/ShipDealer/01/A/Stand, scripts\vendors\ol_shipdealer_fidget.thn, ShipDealer"],
            Lines(session, Part(session, "MRoom", "ShipDealer", planet)));
        Assert.Equal(old, Assert.Single(plan.Deletes).Section);
        Assert.Null(session.Get(old));
        Assert.Equal("Order of Tests\nHarbor Rock Ship Dealer\nUma Keel", NameOf(session, dealer));
        Assert.Equal(["Equipment", "ShipDealer"],
            new[] { (New, equipment), (planet, dealer) }.Select(b => session.Base(b.Item1)!.Characters
                .Single(c => c.Section.Equals(b.Item2)).Role));
        Assert.DoesNotContain(BaseChecks.Problems(session, New), p => p.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(BaseChecks.Problems(session, planet), p => p.Severity == DiagnosticSeverity.Error);
    }

    public static IEnumerable<object?[]> Refusals()
    {
        object?[] Row(string name, string detail, string? part) => [name, detail, part];
        yield return Row("lower base", BasePlans.LowerBase, null);
        yield return Row("room", BasePlans.RoomUnknown, "add[0].room");
        yield return Row("no look", BasePlans.NoLook, "add[0]");
        yield return Row("no voice", BasePlans.NoLook, "add[0]");
        yield return Row("no name", BasePlans.NoName, "add[0].name");
        yield return Row("not a character", MissionErrors.FieldValue, "add[0].look_from");
        yield return Row("two bartenders", BasePlans.RepeatedRole, "add[1].role");
        yield return Row("remove", MissionErrors.FieldValue, "remove[0]");
        yield return Row("empty", MarketPlans.NoChange, null);
        yield return Row("same faction", MarketPlans.NoChange, null);
        yield return Row("no place", BasePlans.NoFixturePlace, "add[0].room");
        yield return Row("no faction", MissionErrors.FieldValue, "add[0].faction");
    }

    /// <summary>Each refusal has its detail, the part of the request and an STE text. Nothing changes.</summary>
    [Theory]
    [MemberData(nameof(Refusals))]
    public void ABadRequestRefusesWithItsDetailAndPart(string name, string detail, string? part)
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, template: name == "no faction" ? BaseWorkspace.Planet : BaseWorkspace.Station,
            rooms: name == "no place" ? ["Deck"] : null);
        var before = BasePlansDeleteTests.State(session);
        var look = new CharacterRow(CharacterRole.Crowd, "Bar") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo" };
        var spec = name switch
        {
            "lower base" => new CharacterSpec(BaseWorkspace.Station) { LocalFaction = "ol_pirates" },
            "room" => new CharacterSpec(New) { Add = [look with { Room = "Cargo" }] },
            "no look" => new CharacterSpec(New) { Add = [look with { Body = null }] },
            "no voice" => new CharacterSpec(New) { Add = [look with { Voice = null }] },
            "no name" => new CharacterSpec(New) { Add = [look with { Name = null }] },
            "not a character" => new CharacterSpec(New) { Add = [look with { LookFrom = BasePlansDeleteTests.Entry }] },
            "two bartenders" => new CharacterSpec(New)
            {
                Add = [look with { Role = CharacterRole.Bartender }, look with { Role = CharacterRole.Bartender, Room = "bar" }],
            },
            "remove" => new CharacterSpec(New) { Remove = ["Ol01_05_Base_nobody"] },
            "empty" => new CharacterSpec(New),
            "same faction" => new CharacterSpec(New) { LocalFaction = "ol_grp" },
            "no place" => new CharacterSpec(New) { Add = [look with { Role = CharacterRole.Equipment, Room = "Deck" }] },
            "no faction" => new CharacterSpec(New) { Add = [look with { Room = "Cityscape" }] },
            _ => throw new ArgumentException(name),
        };

        var plan = BasePlans.SetCharacters(session, spec with { Text = Texts(session) });

        Assert.False(plan.CanRun);
        var refusal = Assert.Single(plan.Refusals);
        Assert.Equal((detail, part), (refusal.Rule, plan.RefusedPart));
        Assert.Empty(SteLint.Problems(refusal.Message));
        Assert.Equal(before, BasePlansDeleteTests.State(session));
    }

    /// <summary>The texts of the refusals that name a room or a role of the base.</summary>
    [Fact]
    public void TheRefusalsOfARoomAndOfAPlaceNameTheRoom()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Create(session, rooms: ["Deck"]);
        var row = new CharacterRow(CharacterRole.Equipment, "Deck") { Head = "ol_head", Body = "ol_body", Voice = "ol_voice", Name = "Mo" };

        var place = BasePlans.SetCharacters(session, new CharacterSpec(New) { Add = [row] });
        var room = BasePlans.SetCharacters(session, new CharacterSpec(New) { Add = [row with { Room = "Bar" }] });
        var lower = BasePlans.SetCharacters(session, new CharacterSpec(BaseWorkspace.Station) { Remove = ["ol01_01_npc_1"] });

        Assert.Equal("No base with the room file of the room Deck has a place for the equipment dealer. Pick a room whose " +
                     "scene has such a place.", place.Refusals[0].Message);
        Assert.Equal("The base Ol01_05_Base has no room Bar. Its rooms are Deck.", room.Refusals[0].Message);
        Assert.Equal("The active mod does not add the base Ol01_01_Base. In this version, the editor changes the characters " +
                     "only of a base that the active mod adds.", lower.Refusals[0].Message);
    }
}
