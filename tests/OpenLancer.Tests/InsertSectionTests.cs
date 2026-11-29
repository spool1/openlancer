using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// <see cref="EditCommand.InsertSection"/> adds a section directly before another section, only in a whole file of the
/// active mod. A patch adds a new section at the end of the file, so the command refuses a patch file. The data is
/// invented.
/// </summary>
public sealed class InsertSectionTests
{
    private static readonly SectionRef Zone =
        new(NewModFileTests.NewPath, new SectionIdentity("zone", "Zone_Ol01_sun_death"));

    private static EditCommand Panels() => EditCommand.InsertSection(NewModFileTests.NewPath, "TexturePanels",
        [ListWorkspace.Line("file", @"solar\nebula\shapes.ini")], NewModFileTests.Sun);

    [Fact]
    public void ASectionGoesDirectlyBeforeTheOtherSectionOfAWholeFile()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(NewModFileTests.New());
        var changes = new List<EditChange>();
        session.Changed += changes.Add;

        session.Execute(Panels());

        Assert.Equal(["SystemInfo", "TexturePanels", "Object", "zone"],
            session.Sections(NewModFileTests.NewPath).Select(s => s.Id.Type));
        Assert.Equal("Add [TexturePanels]", session.UndoLabel);
        var added = session.Sections(NewModFileTests.NewPath)[1];
        Assert.True(changes[^1].Structural);
        Assert.Equal([added], changes[^1].Sections);
        Assert.Equal([@"solar\nebula\shapes.ini"], EditSessionTests.Values(session, added, "file"));

        session.Undo();
        Assert.Equal(["SystemInfo", "Object", "zone"], session.Sections(NewModFileTests.NewPath).Select(s => s.Id.Type));
        session.Redo();
        Assert.Equal(["SystemInfo", "TexturePanels", "Object", "zone"],
            session.Sections(NewModFileTests.NewPath).Select(s => s.Id.Type));

        // The save writes the whole file in the order of W, and a later insert keeps that order.
        Assert.True(session.Save().Saved);
        session.Execute(EditCommand.InsertSection(NewModFileTests.NewPath, "LightSource",
            [ListWorkspace.Line("nickname", "Ol01_light")], Zone));
        Assert.True(session.Save().Saved);
        var text = ws.ReadModFile(@"files\" + NewModFileTests.NewPath);
        var order = new[] { "[SystemInfo]", "[TexturePanels]", "[Object]", "[LightSource]", "[zone]" }
            .Select(h => text.IndexOf(h, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
    }

    /// <summary>A patch of a lower file refuses with the reason. A section in the middle of a patch would move each
    /// later section of the lower file.</summary>
    [Fact]
    public void APatchFileRefusesWithTheReason()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");

        var e = Assert.Throws<InvalidOperationException>(() => session.Execute(EditCommand.InsertSection(
            ListWorkspace.Li01Path, "zone", [ListWorkspace.Line("nickname", "Zone_new")], ListWorkspace.Li01("ring1"))));

        Assert.Equal($"{ListWorkspace.Li01Path} is a patch of a file of the game or of a lower mod. The editor puts a " +
                     "section before another section only in a whole file of the active mod. In a patch, a new section " +
                     "goes at the end of the file, because a section in the middle moves each later section of the lower " +
                     "file.", e.Message);
        Assert.False(session.IsDirty);
        Assert.DoesNotContain(session.Sections(ListWorkspace.Li01Path), s => s.Id.Key == "Zone_new");
    }

    [Fact]
    public void TheCommandRefusesAChildSectionAndAPlaceInsideAParent()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(NewModFileTests.New());
        const string bases = @"DATA\MODS\act\BASES\bases.ini";
        session.Execute(EditCommand.NewFile(bases, ContentPathsTests.Sections("""
            [MBase]
            nickname = ol01_base
            [MRoom]
            nickname = bar
            [MBase]
            nickname = ol02_base
            """)));
        var room = session.Sections(bases)[1];
        void Refused(EditCommand command, string start) =>
            Assert.StartsWith(start, Assert.Throws<InvalidOperationException>(() => session.Execute(command)).Message);

        Refused(EditCommand.InsertSection(bases, "MRoom", [ListWorkspace.Line("nickname", "deck")],
                new SectionRef(bases, new SectionIdentity("MBase", "ol02_base"))),
            "A [MRoom] section belongs to the section before it.");
        Refused(EditCommand.InsertSection(bases, "MBase", [ListWorkspace.Line("nickname", "ol03_base")], room),
            $"{room.Id} is a child section.");
        Refused(EditCommand.InsertSection(bases, "MBase", [ListWorkspace.Line("nickname", "ol03_base")], NewModFileTests.Sun),
            $"{NewModFileTests.Sun.Id} is not in {bases}.");
        Assert.Throws<ArgumentException>(() => session.Execute(EditCommand.InsertSection(bases, "MBase",
            [ListWorkspace.Line("nickname", "ol03_base")], new SectionRef(bases, new SectionIdentity("MBase", "none")))));
        Assert.Throws<ArgumentException>(() => EditCommand.InsertSection(bases, "Bad]", [], room));
        Assert.Equal(["MBase", "MRoom", "MBase"], session.Sections(bases).Select(s => s.Id.Type));
    }

    /// <summary>
    /// <see cref="EditCommand.InsertChild"/> puts a child section directly before another child of the same parent. In a
    /// patch, it takes a place before a child that the active mod adds. The save writes the new block in the order of
    /// W. Undo takes the child back.
    /// </summary>
    [Fact]
    public void AChildGoesBeforeAChildOfTheActiveModAlsoInAPatch()
    {
        using var ws = BaseWorkspace.Create();
        var session = ws.Session("act");
        const string path = BaseWorkspace.MBasesPath;
        // The planet of the workspace has no bar data, so a new [MBase] can name it.
        var mbase = new SectionRef(path, new SectionIdentity("MBase", BaseWorkspace.Planet));
        session.Execute(EditCommand.AddSection(path, "MBase", [ListWorkspace.Line("nickname", BaseWorkspace.Planet)]));
        session.Execute(EditCommand.AddSection(path, "MRoom", [ListWorkspace.Line("nickname", "Bar")], mbase));
        var bar = new SectionRef(path, new SectionIdentity("MRoom", "Bar", mbase.Id));
        string[] Block() => session.Sections(path).Where(s => s.Equals(mbase) || s.Id.Parent == mbase.Id)
            .Select(s => s.Id.Type).ToArray();

        session.Execute(EditCommand.InsertChild("GF_NPC", [ListWorkspace.Line("nickname", "ol09_01_npc")], bar));

        Assert.Equal(["MBase", "GF_NPC", "MRoom"], Block());
        Assert.NotNull(session.Get(bar));
        Assert.Equal("Add [GF_NPC]", session.UndoLabel);
        session.Undo();
        Assert.Equal(["MBase", "MRoom"], Block());
        session.Redo();
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        var text = ws.ReadModFile(@"patches\" + path);
        var order = new[] { $"nickname = {BaseWorkspace.Planet}", "[GF_NPC]", "nickname = ol09_01_npc", "[MRoom]" }
            .Select(h => text.IndexOf(h, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
    }

    /// <summary>The child insert refuses a type that is not a child type and a place before a section that is not a
    /// child. It also refuses a place in a patch before a child of the lower layer. Nothing changes.</summary>
    [Fact]
    public void TheChildInsertRefusesAPlaceThatAPatchCannotKeep()
    {
        using var ws = BaseWorkspace.Create();
        var session = ws.Session("act");
        const string path = BaseWorkspace.MBasesPath;
        // The trader is a child of the base data. Its key is unique, so a patch can change it.
        var trader = BaseWorkspace.MBasePart(session, BaseWorkspace.Station, "GF_NPC", "ol01_01_trader");
        var mbase = BaseWorkspace.Section(session, path, "MBase", BaseWorkspace.Station);
        string Refused(EditCommand command) =>
            Assert.Throws<InvalidOperationException>(() => session.Execute(command)).Message;

        Assert.StartsWith("A [MBase] section is not a child section.",
            Refused(EditCommand.InsertChild("MBase", [ListWorkspace.Line("nickname", "Ol09_01_Base")], trader)));
        Assert.StartsWith($"{mbase.Id} is not a child section.",
            Refused(EditCommand.InsertChild("GF_NPC", [ListWorkspace.Line("nickname", "ol09_01_npc")], mbase)));
        Assert.Equal($"{trader.Id} is a section of the game or of a lower mod. In a patch, a new child section goes before a " +
                     "child section of the active mod only, because a section in the middle moves each later child of " +
                     "the lower file.",
            Refused(EditCommand.InsertChild("GF_NPC", [ListWorkspace.Line("nickname", "ol09_01_npc")], trader)));
        Assert.False(session.IsDirty);
    }
}
