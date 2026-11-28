using System;
using System.Linq;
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
    /// label is the raw INI name of its key. A label starts with a capital letter and has no underscore. Each tooltip is
    /// STE. The table has no row of a key that the schemas do not have.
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
            Assert.NotEqual(key, row.Label);
            Assert.DoesNotContain('_', row.Label);
            Assert.True(char.IsUpper(row.Label[0]), $"[{type}] {key}: {row.Label}");
            Assert.NotEmpty(row.Help);
            Assert.True(SteLint.Problems(row.Help).Count == 0, $"{row.Help}: {string.Join(", ", SteLint.Problems(row.Help))}");
        }

        Assert.All(BaseKeyRows.All, r => Assert.Contains((r.Type, r.Key),
            keys.Select(k => (k.Type, k.Key.ToLowerInvariant()))));
        Assert.Equal(["Nickname", "Name", "Head", "Body", "Left hand", "Right hand", "Accessory", "Look", "Faction", "Voice",
            "Room"], BaseKeyRows.Of("GF_NPC").Where(r => !r.Advanced).Select(r => r.Label));
        HelpText[] pages = [BasePage.CompletenessHelp, BasePage.BaseHelp, BasePage.RoomsHelp, BasePage.CharactersHelp,
            BasePage.MarketHelp, BasePage.DockHelp, .. BaseSectionPage.Help.Values];
        string[] texts =
        [
            .. pages.SelectMany(h => new[] { h.WhatItIs, h.WhatItWrites }), HierarchyModel.MarketTip, MarketSection.AddGoodTip,
            .. BaseSectionPage.FixtureSpec.Columns.Select(c => c.Help!), BaseSectionPage.NpcSpec.Columns[0].Help!,
        ];
        Assert.All(texts, t => Assert.True(SteLint.Problems(t).Count == 0, $"{t}: {string.Join(", ", SteLint.Problems(t))}"));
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
        Assert.Equal([("Job board", "2, 4"), ("Bar faction", "ol_grp"), ("Room characters", "Bar"), ("Room characters", "Deck")],
            harbor.MBaseParts.Where(p => p.Id.Type != "GF_NPC").Select(p => BasePage.BarPart(session, p)));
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
            Assert.StartsWith("The active mod cannot change this section, because ", note);
            Assert.EndsWith(" A patch finds a section of mBases.ini by its nickname.", note);
            Assert.True(SteLint.Problems(note).Count == 0, $"{note}: {string.Join(", ", SteLint.Problems(note))}");
        }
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
        Assert.Equal("own room file, commodity trader, equipment dealer", BasePage.RoomText(harbor.Rooms[0]));
    }
}
