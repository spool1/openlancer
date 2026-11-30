using System;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor;
using OpenLancer.Editor.Hierarchy;
using OpenLancer.Editor.Inspector;
using OpenLancer.Editor.Scene;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The models of the Inspector pages of a base (section F of the bases design). The tests check the label and the
/// tooltip of each key, the parts that take edits and the completeness of the base page. They also check the
/// labels of the market rows and the objects that a selected base outlines. The base is a new base Ol01_05_Base from the station of
/// <see cref="BaseWorkspace"/>. The data is made up.
/// </summary>
public sealed class BasePageTests
{
    private const string New = BasePlansDeleteTests.New;

    /// <summary>The labels that are plain words and also the name of their key, without letter case.</summary>
    private static readonly string[] PlainKeyLabels = ["Nickname", "System", "Head", "Body", "Accessory", "Voice", "Room",
        "Faction", "Rumor", "Bribe", "Weight"];

    /// <summary>The schema of each section type of a base: the [Base] of universe.ini, the base file and
    /// mBases.ini.</summary>
    private static (string Type, string Key)[] SchemaKeys(EditSession session) =>
    [
        .. session.Schema(new SectionRef(BaseWorkspace.UniversePath, new SectionIdentity("Base", BaseWorkspace.Station)))
            .Select(k => ("Base", k.Name)),
        .. BaseKeyRows.BaseFileTypes.SelectMany(t =>
            session.Bases.SchemaOf(BaseWorkspace.StationPath, t)!.Keys.Select(k => (t, k.Name))),
        .. BaseKeyRows.MBasesTypes.SelectMany(t =>
            session.Bases.SchemaOf(BaseWorkspace.MBasesPath, t)!.Keys.Select(k => (t, k.Name))),
    ];

    /// <summary>
    /// Each key of the schemas of a base has a row with a plain label and a tooltip (AGENTS.md UI rules 1 and 9). No
    /// label is the raw INI name of its key in any letter case, except a plain word such as "Head". A label starts with
    /// a capital letter and has no underscore. Each tooltip is STE. The table has no row of a key that the schemas do not
    /// have.
    /// </summary>
    [Fact]
    public void EachKeyOfABaseHasAPlainLabelAndATooltip()
    {
        using var ws = BaseWorkspace.Create();
        var session = ws.Session("act");
        var keys = SchemaKeys(session);

        Assert.Equal(50, keys.Length);
        foreach (var (type, key) in keys)
        {
            var row = BaseKeyRows.Of(type, key);
            Assert.True(row != null, $"[{type}] {key} has no row.");
            Assert.True(!key.Equals(row.Label, StringComparison.OrdinalIgnoreCase) || PlainKeyLabels.Contains(row.Label),
                $"[{type}] {key} has the raw label {row.Label}.");
            Assert.DoesNotContain('_', row.Label);
            Assert.True(char.IsUpper(row.Label[0]), $"[{type}] {key}: {row.Label}");
            Assert.NotEmpty(row.Help);
            Assert.True(SteLint.Problems(row.Help).Count == 0, $"{row.Help}: {string.Join(", ", SteLint.Problems(row.Help))}");
        }

        Assert.All(BaseKeyRows.All, r => Assert.Contains((r.Type, r.Key),
            keys.Select(k => (k.Type, k.Key.ToLowerInvariant()))));
        Assert.Equal(["Nickname", "Name", "Head", "Body", "Left hand", "Right hand", "Accessory", "Costume", "Faction", "Voice",
            "Room"], BaseKeyRows.Of("GF_NPC").Where(r => !r.Advanced).Select(r => r.Label));
        HelpText[] pages = [BasePage.CompletenessHelp, BasePage.BaseHelp, BasePage.RoomsHelp, BasePage.CharactersHelp,
            BasePage.MarketHelp, BasePage.DockHelp, .. BaseSectionPage.Help.Values];
        string[] texts =
        [
            .. pages.SelectMany(h => new[] { h.WhatItIs, h.WhatItWrites }), HierarchyModel.MarketTip, MarketSection.AddGoodTip,
            .. BaseSectionPage.FixtureSpec.Columns.Select(c => c.Help!), BaseSectionPage.NpcSpec.Columns[0].Help!,
            BasePage.KindTip, BaseOutline.NoDockInScene,
        ];
        Assert.All(texts, t => Assert.True(SteLint.Problems(t).Count == 0, $"{t}: {string.Join(", ", SteLint.Problems(t))}"));
    }

    /// <summary>The Role column of the fixed characters shows the plain names that the Hierarchy shows, and it keeps the
    /// role words of the game for the save. A word that the column does not know shows as it is.</summary>
    [Fact]
    public void TheRoleColumnShowsThePlainNamesOfTheRoles()
    {
        var role = BaseSectionPage.FixtureSpec.Columns.Single(c => c.Name == "Role");

        Assert.Equal(["bartender", "trader", "Equipment", "ShipDealer"], role.Tokens);
        Assert.Equal(["Bartender", "Commodity trader", "Equipment dealer", "Ship dealer"], role.Tokens!.Select(role.TokenText));
        Assert.Equal("Ship dealer", role.TokenText("shipdealer"));
        Assert.Equal("guard", role.TokenText("guard"));
        Assert.Equal("guard", BaseSectionPage.FixtureSpec.Columns[0].TokenText("guard"));
    }

    /// <summary>
    /// Each part of the bar data of a base that the active mod adds takes edits, also its [MVendor], its [BaseFaction] and
    /// its [MRoom] Bar. In the block of a base of the game, a patch cannot find the [MVendor] and the [BaseFaction],
    /// which have no nickname. It also cannot find an [MRoom] whose nickname another block has. Each of these shows the
    /// reason.
    /// </summary>
    [Fact]
    public void ThePartsOfANewBaseTakeEditsAndAPartOfALowerBaseThatAPatchCannotFindGivesTheReason()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session, deckOnly: false);
        var harbor = session.Base(New)!;

        Assert.Equal(["MVendor", "BaseFaction", "GF_NPC", "GF_NPC", "GF_NPC", "MRoom", "MRoom"],
            harbor.MBaseParts.Select(p => p.Id.Type));
        Assert.All(harbor.MBaseParts.Prepend(harbor.MBase!), p => Assert.Null(BaseSectionPage.ReadOnlyNote(session, p)));
        Assert.All(harbor.Rooms.Select(r => r.Section).Prepend(harbor.Info!),
            p => Assert.Null(BaseSectionPage.ReadOnlyNote(session, p)));
        // The base page has a row for each part of the bar data that is no character.
        Assert.Equal([("Job board", "2 to 4 mission offers", null), ("Bar faction", "ol_grp", "Name of ol_grp"),
                ("Room characters", "Bar", null), ("Room characters", "Deck", null)],
            harbor.MBaseParts.Where(p => p.Id.Type != "GF_NPC")
                .Select(p => BasePage.BarPart(session, p, s => $"Name of {s.Id.Key}")));
        var faction = harbor.MBaseParts.Single(p => p.Id.Type == "BaseFaction");
        session.Execute(FieldCommands.SetLines(session, faction, "weight", ["50"]).Command!);
        Assert.Equal("50", Assert.Single(EditSessionTests.Values(session, faction, "weight")));

        var station = session.Base(BaseWorkspace.Station)!;
        var notes = station.MBaseParts.Prepend(station.MBase!)
            .Select(p => (Part: p.Id.Key ?? p.Id.Type, Note: BaseSectionPage.ReadOnlyNote(session, p)))
            .ToList();
        Assert.Equal(["Ol01_01_Base", "MVendor", "BaseFaction", "ol01_01_bartender", "ol01_01_trader", "ol01_01_npc_1",
            "Bar", "Deck"], notes.Select(n => n.Part));
        // The new base has an [MRoom] Deck too, so a patch cannot find the [MRoom] Deck of the station any more.
        Assert.Equal([false, true, true, false, false, false, true, true], notes.Select(n => n.Note != null));
        foreach (var note in notes.Select(n => n.Note).OfType<string>())
        {
            Assert.StartsWith(FieldBinding.PatchLockStart, note);
            Assert.EndsWith(" A patch finds a section of mBases.ini by its nickname.", note);
            Assert.True(SteLint.Problems(note).Count == 0, $"{note}: {string.Join(", ", SteLint.Problems(note))}");
        }

        // The lock comes from the patch layer as a clause, and the chip of the page gives the same sentence as the note.
        foreach (var part in station.MBaseParts.Prepend(station.MBase!))
        {
            var view = session.Get(part)!;
            Assert.Equal(view.ReadOnlyReason, view.PatchLock);
            if (view.PatchLock is { } clause)
            {
                Assert.True(char.IsLower(clause[0]), clause);
                Assert.Equal(FieldBinding.PatchLockStart + clause, FieldBinding.SectionLockText(session, part, view));
                Assert.StartsWith(FieldBinding.SectionLockText(session, part, view)!, BaseSectionPage.ReadOnlyNote(session, part));
            }
        }
    }

    /// <summary>
    /// A session that takes no edits gives its own sentence. It is no lock of the patch layer, so the chip shows the
    /// sentence as it is, and a part of a base shows no note.
    /// </summary>
    [Fact]
    public void ASessionThatTakesNoEditsGivesItsSentenceAndNoLockOfThePatchLayer()
    {
        using var ws = BaseWorkspace.Create();
        var session = ws.Session(null);
        var vendor = BaseWorkspace.MBasePart(session, BaseWorkspace.Station, "MVendor");
        var view = session.Get(vendor)!;

        Assert.NotNull(session.ReadOnlyReason);
        Assert.Equal(session.ReadOnlyReason, view.ReadOnlyReason);
        Assert.Null(view.PatchLock);
        Assert.Equal(session.ReadOnlyReason, FieldBinding.SectionLockText(session, vendor, view));
        Assert.Null(BaseSectionPage.ReadOnlyNote(session, vendor));
    }

    /// <summary>
    /// The mission offers of a job board have one whole-number field for each value, named "Least" and "Most" (AGENTS.md
    /// UI rules 1 and 3). The line "2, 4" of a new base fills both fields. No other key of a base has named values.
    /// </summary>
    [Fact]
    public void TheMissionOffersOfAJobBoardHaveALeastAndAMostField()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session, deckOnly: false);
        var vendor = session.Base(New)!.MBaseParts.Single(p => p.Id.Type == "MVendor");
        var row = BaseKeyRows.Of("MVendor", "num_offers")!;

        var values = Assert.IsType<BaseKeyRows.WholeValues>(row.Values);
        Assert.Equal(["Least", "Most"], BaseSectionPage.ValueLabels(values).Select(l => l.Text));
        var line = Assert.Single(EditSessionTests.Values(session, vendor, "num_offers"));
        var numbers = PropertyGrid.WholeValues(line, values.Names.Count, (values.Min, values.Max));
        Assert.NotNull(numbers);
        Assert.Equal([2, 4], numbers);
        Assert.Equal(["num_offers"], BaseKeyRows.All.Where(r => r.Values != null).Select(r => r.Key));
    }

    /// <summary>
    /// The idle script of a fixture picks a cutscene file (UI rule 2). A script that the game data has is no error, and a
    /// script that it does not have is an error of its cell. The character column keeps the characters of the bar data.
    /// </summary>
    [Fact]
    public void TheIdleScriptOfAFixturePicksACutsceneFile()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session, deckOnly: false);
        var characters = BaseView.PartsOf(session, New, BaseView.CharacterList)!;
        var bartender = characters.Entries[0].Value;
        var column = BaseSectionPage.FixtureSpec.Columns[2];

        Assert.Equal(("Idle script", ListColumnKind.Reference), (column.Name, column.Kind));
        Assert.Same(session.Lists.List(column.List!), BaseSectionPage.ListOf(session, characters, column.List!));
        Assert.Same(characters, BaseSectionPage.ListOf(session, characters, BaseView.CharacterList));
        var model = ListFieldModel.Read(BaseSectionPage.FixtureSpec,
        [
            Fixture(bartender, @"Scripts\Bases\ol_bar_set.thn"),
            Fixture(bartender, @"scriptsendors\ol_no_fidget.thn"),
            Fixture("ol01_05_nobody", @"Scripts\Bases\ol_bar_set.thn"),
        ]);

        var problems = model.Check((list, value) => BaseSectionPage.ListOf(session, characters, list)?.Find(value) != null,
            list => BaseSectionPage.ListOf(session, characters, list)?.Label ?? list);

        Assert.Equal([(1, 2), (2, 0)], problems.Select(p => (p.Row, p.Column)));
        Assert.Contains("cutscene", problems[0].Message);
    }

    private static ListFieldLine Fixture(string character, string script) =>
        new(BaseKeyRows.FixtureKey, [new StringValue(character), new StringValue("Zs/NPC/Bartender/01/A/Stand"),
            new StringValue(script), new StringValue("bartender")]);

    /// <summary>
    /// The base page reads a base by its nickname. A later [Base] with the nickname of an earlier one, and a [Base]
    /// without a nickname, get a note and no base page, so no row binds to the keys of another section. The first [Base]
    /// of a nickname has its base page.
    /// </summary>
    [Fact]
    public void ALaterBaseWithTheSameNicknameOrABaseWithoutANicknameHasNoBasePage()
    {
        using var ws = BaseWorkspace.Create();
        ws.WriteBase(BaseWorkspace.UniversePath, BaseWorkspace.Universe + """

            [Base]
            nickname = Ol01_01_Base
            system = Ol02
            [Base]
            system = Ol01
            """);
        var session = ws.Session("act");
        var first = session.Base(BaseWorkspace.Station)!.Entry;
        var later = first with { Id = first.Id with { Ordinal = 1 } };
        var keyless = session.Sections(BaseWorkspace.UniversePath).Single(s => s.Id.Type == "Base" && s.Id.Key == null);

        Assert.Null(BasePage.NoPageReason(first, session.Base(BaseWorkspace.Station)!.Entry));
        Assert.NotNull(session.Get(later));
        var notes = new[] { BasePage.NoPageReason(later, first)!, BasePage.NoPageReason(keyless, null)! };
        Assert.Contains("also has the nickname Ol01_01_Base", notes[0]);
        Assert.Contains("has no nickname", notes[1]);
        Assert.All(notes, n => Assert.True(SteLint.Problems(n).Count == 0, $"{n}: {string.Join(", ", SteLint.Problems(n))}"));
    }

    /// <summary>
    /// The completeness panel of the base page has the seven steps of the base. A new base without a dock object misses
    /// only the dock object, and "Go to" opens its system. After a dock object docks with it, each step is done.
    /// </summary>
    [Fact]
    public void TheBasePageHasTheSevenStepsOfTheBaseWithAGoToForAMissingStep()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        var create = BasePlans.Create(session, new BaseSpec(New, "Ol01", BaseWorkspace.Station, "Harbor Rock")
        {
            Rooms = ["Deck"],
            Text = BasePlansCreateTests.Texts(session),
        });
        session.Execute(create.Command!);

        var page = BasePage.Page.Of(session, New)!;

        var report = page.Completeness;
        Assert.Equal(["Universe entry", "Base file", "Start room", "Rooms", "Characters", "Market", "Dock object"],
            report.Steps.Select(s => s.Name));
        Assert.Equal(7, report.Total);
        Assert.Equal(6, report.Done);
        var dock = Assert.Single(report.Missing);
        Assert.Equal("Dock object", dock.Name);
        Assert.Equal(session.SystemSection("Ol01"), dock.GoTo);
        Assert.NotEmpty(dock.Reason);
        Assert.Null(BasePage.Page.Of(session, "Ol09_01_Base"));
    }

    /// <summary>A new base with its station, its rooms, its characters and its market has each step done.</summary>
    [Fact]
    public void ANewBaseWithAStationHasEachStepDone()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session);

        var report = BasePage.Page.Of(session, New)!.Completeness;

        Assert.True(report.Complete, string.Join(" | ", report.Missing.Select(s => $"{s.Name}: {s.Detail}")));
        Assert.Equal("All 7 steps complete.", report.Summary);
    }

    /// <summary>
    /// A base row of the Markets section of a good names the base by its name with the nickname in brackets. The Play
    /// menu names a system in the same way. A new base has its name before the save. A base without a name shows its nickname. A row of
    /// the market of a base names the good in the same way. The market of a base keeps the last line of each good.
    /// </summary>
    [Fact]
    public void AMarketRowNamesTheBaseOrTheGoodWithTheNicknameInBrackets()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session);
        var texts = new ItemTexts(session, id => id == 1001 ? "Station Prime" : "", _ => "");

        Assert.Equal("Harbor Rock (Ol01_05_Base)", MarketSection.BaseLabel(session, texts.NameOf, "Ol01_05_Base"));
        Assert.Equal("Station Prime (Ol01_01_Base)", MarketSection.BaseLabel(session, texts.NameOf, " ol01_01_base "));
        Assert.Equal("Ol02_01_Base", MarketSection.BaseLabel(session, texts.NameOf, "Ol02_01_Base"));
        Assert.Equal("ol_water", MarketSection.GoodLabel(session, texts.NameOf, "ol_water"));
        Assert.Equal("Ol09_01_Base", MarketSection.BaseLabel(session, texts.NameOf, "Ol09_01_Base"));

        var lines = session.Base(New)!.Market.Select(r => r.Line).ToList();
        Assert.Equal(["ol_gun", "ol_water"], MarketSection.GoodLines(lines).Select(l => l.Values[0].ToString()).Order());

        // The Markets section of a good and the market of a base draw these rows.
        var water = MarketSection.BaseRows(session, texts.NameOf, session.MarketLines("ol_water"));
        Assert.Contains(("Harbor Rock (Ol01_05_Base)"), water.Select(r => r.Label));
        Assert.Contains(("Station Prime (Ol01_01_Base)"), water.Select(r => r.Label));
        Assert.All(water, r => Assert.Equal(MarketSection.BaseLabel(session, texts.NameOf, r.Line.Base), r.Label));
        Assert.Equal(["ol_gun", "ol_water"], MarketSection.GoodRows(session, texts.NameOf, lines).Select(r => r.Label).Order());
    }

    /// <summary>
    /// "Add good" of the market of a base offers only the goods that the base does not buy or sell. A good of the market
    /// would make the add fail, so the picker leaves it out. A pick of an offered good adds its line.
    /// </summary>
    [Fact]
    public void AddGoodOffersOnlyTheGoodsThatTheBaseDoesNotSell()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session);
        var goods = session.Lists.List("good")!;
        var lines = session.Base(New)!.Market.Select(r => r.Line).ToList();

        var offered = MarketSection.GoodsToAdd(goods, lines).Select(e => e.Value).ToList();

        Assert.Equal(goods.Entries.Select(e => e.Value).Except(["ol_gun", "ol_water"], StringComparer.OrdinalIgnoreCase),
            offered);
        Assert.NotEmpty(offered);
        Assert.Throws<InvalidOperationException>(() => MarketPlans.AddToBase(session, "ol_gun", New,
            MarketPlans.DefaultValues(MarketPlans.Category(session, "ol_gun"))));
        var good = offered[0];
        session.Execute(MarketPlans.AddToBase(session, good, New, MarketPlans.DefaultValues(MarketPlans.Category(session, good))));
        Assert.DoesNotContain(good, MarketSection.GoodsToAdd(goods, session.Base(New)!.Market.Select(r => r.Line).ToList())
            .Select(e => e.Value));
    }

    /// <summary>
    /// The base workspace with the new base Ol01_05_Base and a line of ol_gun at the planet that the games skip. The
    /// market of the new base is a copy of the market of the station: ol_gun and ol_water.
    /// </summary>
    private static TestWorkspace SkippedLineWorkspace(out EditSession session)
    {
        var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        ws.Mod("act", new()
        {
            [@"patches\" + BaseWorkspace.MiscMarketPath] =
                $"[BaseGood]\nol.new = true\nbase = {BaseWorkspace.Planet}\nmarketgood = ol_gun, 0, -1, 0, 0, 0, 1\n",
        });
        session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session);
        return ws;
    }

    /// <summary>The bases that "Add to base" of the Markets section of a good offers, sorted.</summary>
    private static string[] BasesToAdd(EditSession session, string good) =>
        [.. MarketSection.BasesToAdd(session.Lists.List("base"), session.MarketLines(good)).Select(e => e.Value).Order()];

    /// <summary>
    /// Issue #101: "Add to base" of the Markets section of a good offers only the bases that do not buy or sell the good.
    /// The planet has only a line of ol_gun that the games skip, so it stays in the list. The new base of the active mod
    /// is in the list before the save, but its market has ol_gun and ol_water. Each text of the list is STE.
    /// </summary>
    [Fact]
    public void AddToBaseOffersOnlyTheBasesThatDoNotBuyOrSellTheGood()
    {
        using var ws = SkippedLineWorkspace(out var session);

        Assert.Equal([BaseWorkspace.Planet], BasesToAdd(session, "ol_gun"));
        Assert.Equal([BaseWorkspace.Planet, BaseWorkspace.Pirate], BasesToAdd(session, "ol_water"));
        Assert.Equal(new[] { New, BaseWorkspace.Station, BaseWorkspace.Pirate }.Order(),
            BasesToAdd(session, "ol_ship_package"));
        Assert.Equal(session.Lists.List("base")!.Entries.Select(e => e.Value).Order(), BasesToAdd(session, "ol_ship_hull"));
        Assert.Empty(MarketSection.BasesToAdd(null, session.MarketLines("ol_gun")));
        Assert.All(new[] { MarketSection.AddToBaseTip, MarketSection.NoBaseToAddTip },
            t => Assert.True(SteLint.Problems(t).Count == 0, $"{t}: {string.Join(", ", SteLint.Problems(t))}"));
    }

    /// <summary>
    /// The refusal of <see cref="MarketPlans.AddToBase"/> and the "Add to base" list use the same rule. The list offers
    /// a base exactly when the add of the good at that base has no refusal. So a pick of the list never fails.
    /// </summary>
    [Fact]
    public void TheRefusalOfAddToBaseAndTheListUseTheSameRule()
    {
        using var ws = SkippedLineWorkspace(out var session);
        var bases = session.Lists.List("base")!;

        foreach (var good in new[] { "ol_gun", "ol_water", "ol_ship_package", "ol_ship_hull" })
        {
            var offered = BasesToAdd(session, good);
            var values = MarketPlans.DefaultValues(MarketPlans.Category(session, good));
            foreach (var entry in bases.Entries)
            {
                var refusals = MarketCommands.AddToBase(session, good, entry.Value, values).Refusals;
                Assert.True(offered.Contains(entry.Value) == (refusals.Count == 0),
                    $"{good} at {entry.Value}: {string.Join(" ", refusals.Select(r => r.Message))}");
                Assert.All(refusals, r => Assert.Equal($"The base {entry.Value} already buys or sells {good}.", r.Message));
            }
        }
    }

    /// <summary>
    /// The rows of the "Add to base" list renew when a base gets a new line of the good, and after an undo. They also
    /// renew when the good or the list of the bases changes. Without such a change, they do not renew. When each base
    /// buys or sells the good, the list has no rows.
    /// </summary>
    [Fact]
    public void TheAddToBaseListFollowsTheMarketLinesOfTheGood()
    {
        using var ws = SkippedLineWorkspace(out var session);
        var bases = session.Lists.List("base")!;
        var choices = new MarketSection.BaseChoices();
        string[] Rows() => [.. choices.Rows(Key).Entries.Select(e => e.Item).Order()];
        bool Update(string good) =>
            choices.Update(Key, session.Lists.List("base"), good, session.MarketLines(good), e => e.Value);

        Assert.True(Update("ol_water"));
        Assert.Equal([BaseWorkspace.Planet, BaseWorkspace.Pirate], Rows());
        Assert.False(Update("ol_water"));

        session.Execute(MarketPlans.AddToBase(session, "ol_water", BaseWorkspace.Pirate,
            MarketPlans.DefaultValues("commodity")));
        Assert.True(Update("ol_water"));
        Assert.Equal([BaseWorkspace.Planet], Rows());
        // A change of the values of a line keeps the bases that buy or sell the good, so the rows stay.
        var line = session.MarketLines("ol_water").Single(l => l.Base == BaseWorkspace.Pirate);
        session.Execute(MarketPlans.SetLine(session, line, "0, -1, 20, 20, 0, 1"));
        Assert.False(Update("ol_water"));

        session.Execute(MarketPlans.AddToBase(session, "ol_water", BaseWorkspace.Planet,
            MarketPlans.DefaultValues("commodity")));
        Assert.True(Update("ol_water"));
        Assert.Empty(choices.Rows(Key).Entries);

        session.Undo();
        Assert.True(Update("ol_water"));
        Assert.Equal([BaseWorkspace.Planet], Rows());

        Assert.True(Update("ol_gun"));
        Assert.Equal([BaseWorkspace.Planet], Rows());
        Assert.True(Update("ol_water"));
        Assert.True(choices.Update(Key, null, "ol_water", session.MarketLines("ol_water"), e => e.Value));
        Assert.Empty(choices.Rows(Key).Entries);
        Assert.True(choices.Update(Key, bases, "ol_water", session.MarketLines("ol_water"), e => e.Value));
        Assert.Equal([BaseWorkspace.Planet], Rows());
    }

    /// <summary>The key of the Markets section of a good in the tests of the "Add to base" list.</summary>
    private const string Key = "Good.Markets";

    /// <summary>
    /// A ship page has a Markets section for each of its ship packages. Each section keeps its own "Add to base" rows.
    /// So the draw of two sections with two goods in each frame does not renew the rows. A section without an update has
    /// no rows.
    /// </summary>
    [Fact]
    public void EachMarketsSectionKeepsItsOwnAddToBaseRows()
    {
        using var ws = SkippedLineWorkspace(out var session);
        var choices = new MarketSection.BaseChoices();
        bool Update(string key, string good) =>
            choices.Update(key, session.Lists.List("base"), good, session.MarketLines(good), e => e.Value);
        string[] Rows(string key) => [.. choices.Rows(key).Entries.Select(e => e.Item).Order()];

        Assert.Empty(choices.Rows("Ship.SoldAt").Entries);
        Assert.True(Update("Ship.SoldAt", "ol_water"));
        Assert.True(Update("Ship.SoldAt2", "ol_gun"));
        // The next frame draws the same two sections. Their rows stay.
        Assert.False(Update("Ship.SoldAt", "ol_water"));
        Assert.False(Update("Ship.SoldAt2", "ol_gun"));
        Assert.Equal([BaseWorkspace.Planet, BaseWorkspace.Pirate], Rows("Ship.SoldAt"));
        Assert.Equal([BaseWorkspace.Planet], Rows("Ship.SoldAt2"));
    }

    /// <summary>
    /// The station sells ol_gun in a lower layer, and the active mod adds a later line of ol_gun at the station that the
    /// games skip. So the games keep the lower line, and the station sells ol_gun. The planet gets a line of ol_gun with
    /// its nickname in other letter cases. The list does not show the two bases. The agent tools refuse an add with other
    /// values at each of them. The rows of the Markets section show the same bases.
    /// </summary>
    [Fact]
    public void ABaseWithALowerLineAndALaterSkippedLineStillSellsTheGood()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        ws.Mod("act", new()
        {
            [@"patches\" + BaseWorkspace.MiscMarketPath] =
                $"[BaseGood]\nol.new = true\nbase = {BaseWorkspace.Station}\nmarketgood = ol_gun, 0, -1, 0, 0, 0, 1\n" +
                $"[BaseGood]\nol.new = true\nbase = {BaseWorkspace.Planet.ToUpperInvariant()}\n" +
                "marketgood = ol_gun, 0, -1, 10, 10, 0, 1\n",
        });
        var session = ws.Session("act");
        var lines = session.MarketLines("ol_gun");

        var rows = MarketSection.BaseRows(session, _ => "", lines).Select(r => r.Line.Base.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(rows.SetEquals([BaseWorkspace.Station, BaseWorkspace.Planet, BaseWorkspace.Pirate]));
        Assert.True(MarketPlans.BasesWithLine(lines).SetEquals(rows));
        var offered = BasesToAdd(session, "ol_gun");
        Assert.DoesNotContain(BaseWorkspace.Station, offered);
        Assert.DoesNotContain(BaseWorkspace.Planet, offered);
        foreach (var nickname in new[] { BaseWorkspace.Station, BaseWorkspace.Planet })
        {
            Assert.Equal($"The base {nickname} already buys or sells ol_gun.",
                Assert.Single(MarketCommands.AddToBase(session, "ol_gun", nickname, "0, -1, 3, 3, 0, 1").Refusals).Message);
        }
    }

    /// <summary>A selected base outlines its dock objects in the Scene (UI rule 6). So do its market and a part of its
    /// base file or of its bar data. Another selection outlines nothing.</summary>
    [Fact]
    public void ASelectedBaseOrAPartOfItOutlinesItsDockObjects()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session);
        var harbor = session.Base(New)!;
        SectionRef[] station = [BasePlansDeleteTests.Station];

        Assert.Equal(station, BaseOutline.DockObjects(session, harbor.Entry));
        Assert.Equal(station, BaseOutline.DockObjects(session, new BaseMarket(harbor.Entry)));
        Assert.Equal(station, BaseOutline.DockObjects(session, harbor.Info));
        Assert.Equal(station, BaseOutline.DockObjects(session, harbor.Characters[0].Section));
        Assert.Empty(BaseOutline.DockObjects(session, BasePlansDeleteTests.Station));
        Assert.Empty(BaseOutline.DockObjects(session, "Ol01"));
        Assert.Equal("Docks and links", BasePage.DockLabel(harbor.DockObjects.Single()));
        // "Frame dock object in Scene" frames the item of the first dock object that the Scene shows, else it is off.
        Assert.Equal("station item", BaseOutline.FrameTarget(session, harbor.Entry,
            s => s.Equals(BasePlansDeleteTests.Station) ? "station item" : null));
        Assert.Null(BaseOutline.FrameTarget(session, harbor.Entry, _ => null));
        Assert.Null(BaseOutline.FrameTarget(session, BasePlansDeleteTests.Station, _ => "item"));
        Assert.Equal("own room file, commodity trader, equipment dealer", BasePage.RoomText(harbor.Rooms[0]));
    }
}
