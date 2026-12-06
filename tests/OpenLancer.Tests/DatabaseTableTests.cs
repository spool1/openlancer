using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.GameData.World;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Universe;
using OpenLancer.Editor;
using OpenLancer.Editor.Database;
using OpenLancer.Editor.Inspector;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

public sealed class DatabaseTableTests
{
    // The data columns: nickname, name, type and price. Only the price is numeric.
    private static readonly bool[] Numeric = [false, false, false, true];

    private static readonly ObjectKind Gun = new("Gun", EditorIcons.Bullseye, EditorTheme.Text);

    private static DatabaseRow Row(int index, string nickname, string name, string type, double price) =>
        new(index, nickname, type == "Gun" ? Gun : ObjectKinds.AnyEquipment,
            [nickname, name, type, price.ToString(System.Globalization.CultureInfo.InvariantCulture)], [0, 0, 0, price]);

    private static List<DatabaseRow> Rows() =>
    [
        Row(0, "li_gun01", "Justice", "Gun", 500),
        Row(1, "br_gun01", "Ripper", "Gun", 3710),
        Row(2, "li_shield01", "Shield", "Shield", 500),
        Row(3, "Ku_gun01", "Kunai", "Gun", 1200),
        Row(4, "no_price", "", "Commodity", double.NaN),
    ];

    private static string[] Nicknames(IEnumerable<DatabaseRow> rows) => rows.Select(r => r.Nickname).ToArray();

    [Fact]
    public void SortsATextColumnWithoutCase()
    {
        var rows = Rows();
        DatabaseTable.Sort(rows, [new SortKey(0, false)], Numeric);
        Assert.Equal(["br_gun01", "Ku_gun01", "li_gun01", "li_shield01", "no_price"], Nicknames(rows));
    }

    [Fact]
    public void SortsANumericColumnByItsNumberAndPutsAMissingNumberLastWhenDescending()
    {
        var rows = Rows();
        DatabaseTable.Sort(rows, [new SortKey(3, true)], Numeric);
        // "3710" sorts before "500" as text, and after it as a number. The ties keep the order of the game data.
        Assert.Equal(["br_gun01", "Ku_gun01", "li_gun01", "li_shield01", "no_price"], Nicknames(rows));
    }

    [Fact]
    public void UsesTheSecondKeyOnlyForRowsWithTheSameFirstKey()
    {
        var rows = Rows();
        DatabaseTable.Sort(rows, [new SortKey(2, false), new SortKey(3, true)], Numeric);
        Assert.Equal(["no_price", "br_gun01", "Ku_gun01", "li_gun01", "li_shield01"], Nicknames(rows));
    }

    [Fact]
    public void KeepsTheGameDataOrderForRowsWithTheSameKeys()
    {
        var rows = Rows();
        rows.Reverse();
        DatabaseTable.Sort(rows, [new SortKey(3, false)], Numeric);
        // The two rows with price 500 are in the order of their index, not in the order of the list.
        Assert.Equal(["no_price", "li_gun01", "li_shield01", "Ku_gun01", "br_gun01"], Nicknames(rows));
    }

    [Fact]
    public void FilterMatchesTheNicknameOrTheNameWithoutCase()
    {
        Assert.Equal(["li_gun01", "li_shield01"], Nicknames(DatabaseTable.Filter(Rows(), "LI_", null)));
        Assert.Equal(["br_gun01"], Nicknames(DatabaseTable.Filter(Rows(), "ripp", null)));
        Assert.Equal(5, DatabaseTable.Filter(Rows(), "", null).Count());
        Assert.Empty(DatabaseTable.Filter(Rows(), "xyz", null));
    }

    [Fact]
    public void FilterKeepsOnlyTheRowsOfTheKind()
    {
        var any = ObjectKinds.AnyEquipment;
        Assert.Equal(["li_shield01", "no_price"], Nicknames(DatabaseTable.Filter(Rows(), "", any)));
        Assert.Equal(["no_price"], Nicknames(DatabaseTable.Filter(Rows(), "price", any)));
    }

    [Fact]
    public void ARowOfAMarkedItemHasTheMark()
    {
        var table = DatabaseTable.Create("##test", "items", ["a", "b", "c"],
            [new Column<string>("Nickname", t => t, 100), new Column<string>("Name", t => t.ToUpperInvariant(), 100)],
            _ => Gun, marked: t => t == "b");

        Assert.Equal([false, true, false], table.Rows.Select(r => r.Marked));
        Assert.Equal(["A", "B", "C"], table.Rows.Select(r => r.Name));
    }

    /// <summary>A system of the loaded game data of a test, without contents.</summary>
    private static StarSystem Loaded(string nickname) => new() { Nickname = nickname, SourceFile = "" };

    /// <summary>The Systems table of a session, as the Database makes it, with the systems of the loaded game data of a
    /// test.</summary>
    private static DatabaseTable Systems(EditSession session, params StarSystem[] loaded)
    {
        var texts = new ItemTexts(session, _ => "", _ => "");
        return DatabasePanel.SystemsTable(
            SystemEntry.All(session, n => loaded.FirstOrDefault(s => s.Nickname.Equals(n, StringComparison.OrdinalIgnoreCase))),
            texts.NameOf, null);
    }

    /// <summary>
    /// The Systems table reads the <c>[system]</c> sections of the edit view. So a new system shows at once, before
    /// the save, with the dot, the tooltip that tells to save, its name from the text of the mod and empty counts. Its
    /// row selects its <c>[system]</c>. A row of a system of the loaded game data selects that system, so its full page
    /// shows, and it has no dot.
    /// </summary>
    [Fact]
    public void ANewSystemShowsInSystemsWithTheMarkBeforeTheSave()
    {
        using var ws = NewSystemWorkspace.Create();
        var session = ws.Session("act");
        StarSystem[] loaded = [Loaded("Li01"), Loaded("Li02")];
        NewSystemWorkspace.CreateAv01(session);

        var table = Systems(session, loaded);

        Assert.Equal(["Li01", "Li02", "Av01"], table.Rows.Select(r => r.Nickname));
        Assert.Equal([false, false, true], table.Rows.Select(r => r.Marked));
        Assert.Equal(SystemEntry.NewMark, table.MarkTip);
        Assert.Same(loaded[0], table.Rows[0].Item);
        Assert.Equal("0", table.Rows[0].Texts[2]);
        var av01 = table.Rows[2];
        Assert.Equal(NewSystemWorkspace.System("Av01"), av01.Item);
        Assert.Equal("Avalon", av01.Name);
        Assert.Equal(["", "", "", ""], av01.Texts[2..]);
        Assert.All(av01.Values[2..5], v => Assert.True(double.IsNaN(v)));
        Assert.Empty(SteLint.Problems(SystemEntry.NewMark));
    }

    /// <summary>
    /// A Systems table made from the edit view after an edit shows the edit: a second new system, a renamed system and
    /// the rows after an undo. After the save, the loaded game data has the new system, so its row has no dot and selects
    /// the system. The Database makes the table again when the version of the session changes while the table shows. That
    /// check is in the draw code, so this test makes the table itself.
    /// </summary>
    [Fact]
    public void ATableOfTheEditViewShowsEachEditBeforeAndAfterTheSave()
    {
        using var ws = NewSystemWorkspace.Create();
        var session = ws.Session("act");
        StarSystem[] loaded = [Loaded("Li01"), Loaded("Li02")];
        NewSystemWorkspace.CreateAv01(session);
        Assert.Equal(["Li01", "Li02", "Av01"], Systems(session, loaded).Rows.Select(r => r.Nickname));

        var second = SystemPlans.Create(session, "Av02", "Li02", (5, 5), "Bravo", "A second system.");
        session.Execute(second.Command!);
        var table = Systems(session, loaded);
        Assert.Equal(["Li01", "Li02", "Av01", "Av02"], table.Rows.Select(r => r.Nickname));
        Assert.Equal(["", "", "Avalon", "Bravo"], table.Rows.Select(r => r.Name));
        Assert.Equal([false, false, true, true], table.Rows.Select(r => r.Marked));

        session.Execute(SystemPlans.Rename(session, "Av02", "Av03").Command!);
        Assert.Equal(["Li01", "Li02", "Av01", "Av03"], Systems(session, loaded).Rows.Select(r => r.Nickname));
        session.Undo();
        session.Undo();
        Assert.Equal(["Li01", "Li02", "Av01"], Systems(session, loaded).Rows.Select(r => r.Nickname));

        Assert.True(session.Save().Saved);
        var saved = Loaded("Av01");
        table = Systems(session, [.. loaded, saved]);
        Assert.Equal([false, false, false], table.Rows.Select(r => r.Marked));
        Assert.Same(saved, table.Rows[2].Item);
        Assert.Equal("Avalon", table.Rows[2].Name);
    }

    /// <summary>A nickname that two <c>[system]</c> sections share gets one row, because the engine uses only one of
    /// them.</summary>
    [Fact]
    public void TwoSystemsWithOneNicknameGiveOneRow()
    {
        using var ws = SystemWorkspace.Create();
        var session = ws.Session("act");

        var rows = SystemEntry.All(session, _ => null);

        Assert.Single(rows, r => r.Nickname == "twice");
        Assert.Equal(session.SystemSections().Select(s => s.Id.Key).Distinct(StringComparer.OrdinalIgnoreCase),
            rows.Select(r => r.Nickname));
        Assert.All(rows, r => Assert.True(r.IsNew));
    }

    /// <summary>
    /// The Bases table reads the bases of the edit view (section F of the bases design). So a new base shows at once,
    /// before the save. It has the dot of a new item, its name from the text of the mod and its counts. Its row selects its
    /// [Base], so the base page shows. An intro base is not in the table. After an undo, the new base is gone.
    /// </summary>
    [Fact]
    public void ANewBaseShowsInBasesWithTheMarkBeforeTheSave()
    {
        using var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        // An intro base of the main menu is not a base of the table.
        ws.WriteBase(BaseWorkspace.UniversePath, BaseWorkspace.Universe.Replace("[system]\nnickname = Ol01",
            "[Base]\nnickname = intro1_base\nsystem = Ol01\nfile = Universe\\Systems\\Ol01\\Bases\\ol01_01_base.ini\n" +
            "[system]\nnickname = Ol01", StringComparison.Ordinal));
        var session = ws.Session("act");
        BasePlansDeleteTests.CreateHarbor(session, deckOnly: false);
        var texts = new ItemTexts(session, _ => "", _ => "");

        var table = DatabasePanel.BasesTable(session, texts.NameOf);

        Assert.Equal(["Ol01_01_Base", "Ol01_02_Base", "Ol02_01_Base", "Ol01_05_Base"], table.Rows.Select(r => r.Nickname));
        Assert.Equal([false, false, false, true], table.Rows.Select(r => r.Marked));
        Assert.Equal(DatabasePanel.NewBaseMark, table.MarkTip);
        Assert.Empty(SteLint.Problems(DatabasePanel.NewBaseMark));
        var harbor = table.Rows[3];
        Assert.Equal(BasePlansDeleteTests.Entry, harbor.Item);
        Assert.Equal(["Ol01_05_Base", "Harbor Rock", "Ol01", "Station", "2", "2", "Active mod act"], harbor.Texts);
        Assert.Equal(["Ol01_02_Base", "", "Ol01", "Planet", "2", "1", "Base data"], table.Rows[1].Texts);
        Assert.Equal(2, harbor.Values[4]);

        session.Undo();
        Assert.Equal(["Ol01_01_Base", "Ol01_02_Base", "Ol02_01_Base"],
            DatabasePanel.BasesTable(session, texts.NameOf).Rows.Select(r => r.Nickname));
    }

    /// <summary>A row opens into its child rows. A table that replaces it after an edit keeps the open rows.</summary>
    [Fact]
    public void ARowOpensIntoItsChildRowsAndANewTableKeepsThemOpen()
    {
        DatabaseTable Table() => DatabaseTable.Create<string>("##t", "voices", ["a_voice", "b_voice"],
            [new("Voice", s => s, 100), new("Origin", _ => "Base data", 100)], _ => ObjectKinds.Voice,
            children: s => s == "a_voice"
                ? [new DatabaseChild("a_line_1", ObjectKinds.CommLine, ["a_line_1", ""]),
                   new DatabaseChild("a_line_2", ObjectKinds.CommLine, ["a_line_2", ""])]
                : [],
            named: false);
        var table = Table();
        table.SetView("", null);

        Assert.True(table.Rows[0].HasChildren);
        Assert.False(table.Rows[1].HasChildren);
        Assert.Equal(["a_voice", "b_voice"], Nicknames(table.DrawnRows()));
        table.SetOpen("a_voice", true);
        Assert.Equal(["a_voice", "a_line_1", "a_line_2", "b_voice"], Nicknames(table.DrawnRows()));

        var next = Table();
        next.KeepOpenRows(table);
        next.SetView("", null);
        Assert.True(next.IsOpen("a_voice"));
        Assert.Equal(4, next.DrawnRows().Count);
        next.SetOpen("a_voice", false);
        Assert.Equal(["a_voice", "b_voice"], Nicknames(next.DrawnRows()));
    }

    /// <summary>The filter of a table without names reads only the first column, and a row matches by a child row
    /// too.</summary>
    [Fact]
    public void TheFilterOfATableWithoutNamesMatchesTheFirstColumnAndTheChildRows()
    {
        var parent = new DatabaseRow(0, "a_voice", ObjectKinds.Voice, ["a_voice", "Base data"], [0, 0], false,
            [new DatabaseRow(0, "dock_line", ObjectKinds.CommLine, ["dock_line", ""], [0, 0])]);
        var other = new DatabaseRow(1, "b_voice", ObjectKinds.Voice, ["b_voice", "Base data"], [0, 0]);

        Assert.Empty(DatabaseTable.Filter([parent, other], "base", null, named: false));
        Assert.Equal(["a_voice"], Nicknames(DatabaseTable.Filter([parent, other], "DOCK", null, named: false)));
        Assert.Equal(["b_voice"], Nicknames(DatabaseTable.Filter([parent, other], "b_v", null, named: false)));
        Assert.Equal(2, DatabaseTable.Filter([parent, other], "base", null).Count());
    }

    /// <summary>
    /// The Voices table reads the voices of the edit view (section F.1 of the dialogue design). So a new voice shows at
    /// once, before the save, with the dot of an unsaved edit. A row opens into its comm lines, and a line without audio
    /// says so. A row and a line row select their sections. The robot glyph follows the agent edits.
    /// </summary>
    [Fact]
    public void TheVoicesTableShowsANewVoiceAndOpensIntoItsLines()
    {
        using var ws = VoicePageTests.Workspace();
        var session = ws.Session("act");
        var voice = VoicePageTests.NewVoice(session);
        var import = VoicePage.ImportPlan(session, "act_vane", VoicePageTests.ToneFile(ws), out _)!;
        session.Execute(import.Command!);
        var agent = new HashSet<SectionRef> { voice };

        var table = DatabasePanel.VoicesTable(session, agent.Contains);

        Assert.Equal(["pilot_f", "low_voice", "act_vane"], table.Rows.Select(r => r.Nickname));
        Assert.False(table.Named);
        Assert.Equal(["pilot_f", "Base data", "Other", "1", "1"], table.Rows[0].Texts);
        Assert.Equal(["low_voice", "Mod lower", "No face", "1", "1"], table.Rows[1].Texts);
        var vane = table.Rows[2];
        Assert.Equal(["act_vane", "Active mod act", "Male", "1", "0"], vane.Texts);
        Assert.Equal(voice, vane.Item);
        Assert.Equal([false, false, true], table.Rows.Select(r => r.Marked));
        Assert.Equal(DatabasePanel.UnsavedVoiceMark, table.MarkTip);
        Assert.Empty(SteLint.Problems(DatabasePanel.UnsavedVoiceMark));
        Assert.Equal(1, vane.Values[3]);
        Assert.Equal(0, vane.Values[4]);
        Assert.True(table.IsAgentMarked(vane));
        Assert.False(table.IsAgentMarked(table.Rows[0]));

        var line = Assert.Single(vane.Children!);
        Assert.Equal(("act_vane_01", ObjectKinds.CommLine), (line.Nickname, line.Kind));
        Assert.Equal("Sound", ((SectionRef)line.Item).Id.Type);
        Assert.Equal("", line.Texts[4]);
        Assert.Equal(DatabasePanel.NoAudioText, table.Rows[0].Children![0].Texts[4]);

        Assert.True(session.Save().Saved);
        Assert.False(DatabasePanel.VoicesTable(session, agent.Contains).Rows[2].Marked);
        session.Undo();
        Assert.Empty(DatabasePanel.VoicesTable(session, _ => false).Rows[2].Children ?? []);
    }

    /// <summary>
    /// The Database target of follow mode (section F.1 of the dialogue design). A voice has the row of its
    /// <c>[Voice]</c>, and a comm line has a row under the row of its voice. A reveal of a line opens the row of its
    /// voice and gives the position of the line row for the scroll. The filter can hide a row, and then the reveal
    /// fails. A row whose section has a running pulse gives its age, so the row draws the pulse ring.
    /// </summary>
    [Fact]
    public void ARevealOpensTheRowOfTheVoiceAndScrollsToTheRowOfTheLine()
    {
        using var ws = VoicePageTests.Workspace();
        var session = ws.Session("act");
        var voice = VoicePageTests.NewVoice(session);
        var import = VoicePage.ImportPlan(session, "act_vane", VoicePageTests.ToneFile(ws), out _)!;
        session.Execute(import.Command!);
        var line = session.Voices.Voices.Single(v => v.Nickname == "act_vane").Lines.Single().Section;
        var pulse = TimeSpan.FromSeconds(1);

        Assert.Equal((voice, (SectionRef?)null), VoiceViews.RowOf(session, voice));
        Assert.Equal((voice, (SectionRef?)line), VoiceViews.RowOf(session, line));
        var other = new SectionRef(ListWorkspace.Li01Path, new SectionIdentity("Object", "Li01_01"));
        Assert.Null(VoiceViews.RowOf(session, other));
        var table = DatabasePanel.VoicesTable(session, _ => false, s => s.Equals(line) ? pulse : null);
        table.SetView("", null);
        Assert.Equal(-1, table.RevealPosition);

        Assert.True(table.Reveal(line, voice));
        Assert.True(table.IsOpen(voice));
        Assert.Equal(3, table.RevealPosition);
        Assert.Equal(line, table.DrawnRows()[3].Item);
        Assert.Equal(pulse, table.PulseOf(table.DrawnRows()[3]));
        Assert.Null(table.PulseOf(table.DrawnRows()[2]));

        table.SetView("pilot", null);
        Assert.False(table.Reveal(line, voice));
        Assert.Equal(-1, table.RevealPosition);
        table.SetView("", null);
        Assert.True(table.Reveal(voice, null));
        Assert.Equal(2, table.RevealPosition);

        // The reveal with the filter of the panel: a filter that hides a row of the table goes. A row that the table
        // does not have keeps the filter.
        Assert.Equal("", table.Reveal(line, voice, "pilot", null));
        Assert.Equal(3, table.RevealPosition);
        Assert.Equal("act_", table.Reveal(line, voice, "act_", null));
        Assert.Equal(line, table.DrawnRows()[table.RevealPosition].Item);
        Assert.Equal("pilot", table.Reveal(other, null, "pilot", null));
        Assert.Equal(-1, table.RevealPosition);
    }
}
