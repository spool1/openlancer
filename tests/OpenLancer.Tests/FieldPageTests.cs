using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Editing;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.AgentEditToolTests;
using static OpenLancer.Tests.FieldBindingTests;

namespace OpenLancer.Tests;

/// <summary>
/// The model of the Inspector page of a nebula or an asteroid field (content phase C7, section F of the fields design).
/// The tests check the plain labels and the tooltips of the sections of the file, and the state of the file. They also
/// check the question before the first edit of a shared file and the holes from W. Then they check the closed section of
/// the keys that no game reads. The data is made up.
/// </summary>
public sealed class FieldPageTests
{
    /// <summary>A nebula file with each section that the rule data knows.</summary>
    private const string AllNebulaSections = """
        [TexturePanels]
        [Fog]
        [Exterior]
        [NebulaLight]
        [Clouds]
        [BackgroundLightning]
        [DynamicLightning]
        [Lightning]
        duration = 1
        width = 2
        [properties]
        flag = rock_objects
        [Exclusion Zones]
        exclusion = Zone_hole
        """;

    /// <summary>An asteroid field file with each section that the rule data knows.</summary>
    private const string AllFieldSections = """
        [TexturePanels]
        [Field]
        [Cube]
        [Band]
        [ExclusionBand]
        [AsteroidBillboards]
        [DynamicAsteroids]
        [LootableZone]
        zone = Zone_hole
        [LootableZone]
        dynamic_loot_count = 3, 4
        [properties]
        [Exclusion Zones]
        exclusion = Zone_hole
        """;

    /// <summary>Li01 with five nebulae that use the cloud file.</summary>
    private static readonly string FiveUsers = SceneWorkspace.Li01Text + string.Concat(Enumerable.Range(1, 4).Select(i => $"""

        [zone]
        nickname = Zone_more_{i}
        pos = {i * 10000}, 0, 0
        shape = SPHERE
        size = 1000
        [Nebula]
        file = solar\nebula\cloud.ini
        zone = Zone_more_{i}
        """));

    private static readonly SectionRef Nebula = SceneWorkspace.Li01("Nebula", "Zone_cloud");

    private static SectionRef Section(EditSession session, string path, string type) =>
        session.Sections(path).First(s => s.Id.Type == type);

    /// <summary>
    /// Each section of a volume file has a plain label, a tooltip and the text of its info icon (UI rules 1, 9 and 10).
    /// Each key of the engine schema of a section has a row with a plain label and a tooltip. No label is its raw INI
    /// key. Each text is STE. The holes are not a section of the list, because the Holes section shows
    /// them. A repeated section type gets its key or its number in its label. <c>[Lightning]</c> has no schema, because
    /// OpenLancer does not read it. So its rows are the keys of the rule data, and a line of another key has no row.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EachSectionAndKeyOfAVolumeFileHasAPlainLabelAndATooltip(bool nebula)
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.CloudPath, AllNebulaSections);
        ws.WriteBase(SceneWorkspace.RocksPath, AllFieldSections);
        var session = ws.Session("act");
        var path = nebula ? SceneWorkspace.CloudPath : SceneWorkspace.RocksPath;

        var sections = VolumeCommands.FileSections(session, path, nebula);

        Assert.DoesNotContain(sections, s => s.Section.Id.Type == ExclusionHoles.SectionType);
        Assert.Equal(VolumeSections.Of(nebula).Where(s => s.Type != ExclusionHoles.SectionType).Sum(s =>
            s.Type == VolumeSections.LootType ? 2 : 1), sections.Count);
        foreach (var section in sections)
        {
            var type = section.Section.Id.Type;
            Assert.True(char.IsUpper(section.Label[0]), section.Label);
            Assert.Equal(section.Label, section.Help.Title);
            Assert.Equal(section.Tooltip, section.Help.WhatItIs);
            Assert.Contains($"[{type}]", section.Help.WhatItWrites);
            Assert.Contains(Data.Editing.Scene.SceneSections.FileName(path), section.Help.WhatItWrites);
            foreach (var text in new[] { section.Tooltip, section.Help.WhatItWrites })
                Assert.True(SteLint.Problems(text).Count == 0, $"{text}: {string.Join(", ", SteLint.Problems(text))}");
            var rows = section.Keys.Concat(section.NotRead).ToList();
            var keys = VolumeSections.Find(nebula, type) is { RetailOnly: true } retailOnly
                ? retailOnly.Keys.Select(k => k.Name)
                : session.Schema(section.Section).Select(k => k.Name);
            Assert.Equal(keys.Select(k => k.ToLowerInvariant()).Order(), rows.Select(r => r.Key.ToLowerInvariant()).Order());
            foreach (var row in rows)
            {
                Assert.NotEqual(row.Key, row.Label, StringComparer.OrdinalIgnoreCase);
                Assert.DoesNotContain('_', row.Label);
                Assert.True(char.IsUpper(row.Label[0]), $"[{type}] {row.Key}: {row.Label}");
                Assert.True(SteLint.Problems(row.Tooltip).Count == 0,
                    $"[{type}] {row.Key}: {string.Join(", ", SteLint.Problems(row.Tooltip))}");
            }
        }

        Assert.DoesNotContain(sections, s => s.Keys.Count + s.NotRead.Count == 0);
        Assert.Equal(nebula ? 1 : 0, sections.Sum(s => s.OtherLines));
        Assert.Equal(nebula ? [] : ["Mining loot: Zone_hole", "Mining loot 2"],
            sections.Where(s => s.Section.Id.Type == VolumeSections.LootType).Select(s => s.Label));
        Assert.Equal("1 line has a key that OpenLancer does not read. The Raw INI section shows it.",
            FieldPage.OtherLinesNote(1));
        string[] texts = [FieldPage.HolesHelp.WhatItIs, FieldPage.HolesHelp.WhatItWrites, FieldPage.NotReadHelp.WhatItIs,
            FieldPage.NotReadHelp.WhatItWrites, FieldPage.FileStateTip, FieldPage.OtherLinesNote(2), FieldPage.NoHolesNote,
            FieldPage.LowerFileText,
            VolumeCommands.OtherLineTooltip, VolumeCommands.OtherSectionTooltip, AskFirstGesture.NoQuestion];
        Assert.All(texts, t => Assert.True(SteLint.Problems(t).Count == 0, $"{t}: {string.Join(", ", SteLint.Problems(t))}"));
    }

    /// <summary>
    /// A section whose keys no game reads has no section of its own on the page, because its rows show only in the
    /// closed section "Not read by the games" (UI rule 4). An example is <c>[properties]</c>, whose only key is the flag.
    /// A section with a line of a key that OpenLancer does not read keeps its section for the note of the line.
    /// </summary>
    [Fact]
    public void ASectionWhoseKeysNoGameReadsHasNoMainSection()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.CloudPath, AllNebulaSections + "\n[properties]\nflag = x\nother = 1\n");
        var session = ws.Session("act");

        var sections = VolumeCommands.FileSections(session, SceneWorkspace.CloudPath, true);
        var main = FieldPage.MainSections(sections).ToList();

        Assert.Equal(2, sections.Count(s => s.Section.Id.Type == "properties"));
        var shown = Assert.Single(main, s => s.Section.Id.Type == "properties");
        Assert.Equal(1, shown.OtherLines);
        Assert.Empty(shown.Keys);
        Assert.Equal(sections.Count - 1, main.Count);
        Assert.Contains(main, s => s.Section.Id.Type == "Fog");
    }

    /// <summary>
    /// The keys that no game reads go into the closed section "Not read by the games" (UI rule 4). These are the flag
    /// of <c>[properties]</c> and the four loot keys of the cube asteroids. The retail games do not read them, and they
    /// have no effect in OpenLancer Play. A key that only one game reads, for example the fog switch or the plane
    /// slices, keeps its row.
    /// </summary>
    [Fact]
    public void TheKeysThatNoGameReadsGoIntoTheClosedSection()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.CloudPath, AllNebulaSections);
        ws.WriteBase(SceneWorkspace.RocksPath, AllFieldSections);
        var session = ws.Session("act");

        var nebula = VolumeCommands.FileSections(session, SceneWorkspace.CloudPath, true);
        var field = VolumeCommands.FileSections(session, SceneWorkspace.RocksPath, false);

        Assert.Equal([("properties", "flag")],
            nebula.SelectMany(s => s.NotRead.Select(k => (s.Section.Id.Type, k.Key))));
        Assert.Equal([("LootableZone", "asteroid_loot_container"), ("LootableZone", "asteroid_loot_commodity"),
                ("LootableZone", "asteroid_loot_count"), ("LootableZone", "asteroid_loot_difficulty"),
                ("LootableZone", "asteroid_loot_container"), ("LootableZone", "asteroid_loot_commodity"),
                ("LootableZone", "asteroid_loot_count"), ("LootableZone", "asteroid_loot_difficulty"),
                ("properties", "flag")],
            field.SelectMany(s => s.NotRead.Select(k => (s.Section.Id.Type, k.Key))));
        Assert.Contains(nebula.Single(s => s.Section.Id.Type == "Fog").Keys, k => k.Key == VolumeSections.FogSwitch);
        Assert.Contains(nebula.Single(s => s.Section.Id.Type == "Exterior").Keys, k => k.Key == "plane_slices");
        Assert.Equal("Not read by the games", FieldPage.NotReadHelp.Title);
    }

    /// <summary>
    /// The row of the state of the file says that an edit goes into a patch for a file of the base game with one user.
    /// The text is true before the first edit, when no patch exists. It says "Shared by {n} items" for a file with more
    /// users. It says "Own file of the active mod" for a new file of the active mod. A file that the edit view does not
    /// have gives no row. The info icon of a section of a lower file says that the rows write a patch in the active mod.
    /// </summary>
    [Fact]
    public void TheStateOfTheFileIsAPatchAnOwnFileOrShared()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var share = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Share, null, new VolumeZone(Position: new Vector3(0, 0, 9000)));
        session.Execute(share.Command!);
        var copy = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Copy, null, new VolumeZone(Position: new Vector3(0, 0, 19000)));
        session.Execute(copy.Command!);

        var patch = FieldPage.ViewOf(session, @"solar\nebula\cloud.ini", true);
        var shared = FieldPage.ViewOf(session, @"solar\nebula\Li02_mist.ini", true);
        var own = FieldPage.ViewOf(session, @"MODS\act\SOLAR\NEBULA\li01_li02_mist_1.ini", true);

        Assert.Equal((VolumeFileKind.Patch, "File of the base game or of a lower mod. An edit goes into a patch."),
            (patch.State!.Kind, FieldPage.FileStateText(patch.State)));
        Assert.False(session.HasUnsavedEdits(SceneWorkspace.CloudPath));
        Assert.Equal("The rows write a patch of the [Fog] section of the file cloud.ini in the active mod.",
            patch.Sections.Single(s => s.Section.Id.Type == "Fog").Help.WhatItWrites);
        Assert.Equal((VolumeFileKind.Shared, "Shared by 2 items"),
            (shared.State!.Kind, FieldPage.FileStateText(shared.State)));
        Assert.Equal([share.Volume!, VolumePlanWorkspace.MistNebula], shared.State.Users);
        Assert.Equal("the nebula of Zone_Li01_nebula_1", VolumeCommands.UserName(share.Volume!));
        Assert.Equal((VolumeFileKind.Own, "Own file of the active mod"),
            (own.State!.Kind, FieldPage.FileStateText(own.State)));
        Assert.Equal("The rows write the lines of the [Fog] section of the file li01_li02_mist_1.ini.",
            own.Sections.Single(s => s.Section.Id.Type == "Fog").Help.WhatItWrites);
        Assert.Equal(["Fog", "Exterior"], own.Sections.Select(s => s.Section.Id.Type));
        Assert.Null(FieldPage.ViewOf(session, @"solar\nebula\nothing.ini", true).State);
        Assert.Null(FieldPage.FileStateText(null));
        Assert.Same(FieldPage.FileView.None, FieldPage.ViewOf(session, null, true));
    }

    /// <summary>
    /// The first edit of a file with five users asks, with the text of the agent confirmation in plain words. The
    /// question does not name the selected nebula. The question holds the edit: Cancel leaves W as it was, and the next
    /// edit asks again. Yes runs the edit. Then later edits of the same file in the same selection do not ask. Another
    /// selection asks again. A file with one user never asks.
    /// </summary>
    [Fact]
    public void TheFirstEditOfASharedFileAsksOnceInEachSelection()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li01Path, FiveUsers);
        var session = ws.Session("act");
        var fog = Section(session, SceneWorkspace.CloudPath, "Fog");
        var holes = Section(session, SceneWorkspace.CloudPath, ExclusionHoles.SectionType);
        object? selection = Nebula;
        var shown = new List<(string Title, string Message, IReadOnlyList<Choice> Choices)>();
        var question = new SharedFileQuestion(() => selection, item => item as SectionRef,
            (title, message, choices, _) => shown.Add((title, message, choices)));
        void Near(string value) => session.Execute(EditCommand.SetLinesFromText(fog, "near", [value]));

        var text = question.QuestionOf(session, fog);
        Assert.Equal(@"The file DATA\SOLAR\NEBULA\cloud.ini is also the file of the nebula of Zone_more_1, the nebula " +
                     "of Zone_more_2, the nebula of Zone_more_3, the nebula of Zone_more_4. This change changes them " +
                     "too.\n\nChange the shared file?", text);
        question.Show(fog, text!, () => Near("10"));
        var (title, message, choices) = Assert.Single(shown);
        Assert.Equal((SharedFileQuestion.Title, text), (title, message));
        Assert.Equal(["Yes", "Cancel"], choices.Select(c => c.Label));
        Assert.Null(Line(session, fog, "near"));

        choices[1].Action();
        Assert.Null(Line(session, fog, "near"));
        Assert.False(session.CanUndo);
        Assert.NotNull(question.QuestionOf(session, fog));

        question.Show(fog, text!, () => Near("10"));
        shown[^1].Choices[0].Action();
        Assert.Equal("10", Line(session, fog, "near"));
        Assert.Null(question.QuestionOf(session, fog));
        Assert.Null(question.QuestionOf(session, holes));

        selection = SceneWorkspace.Li01("Nebula", "Zone_more_1");
        var again = question.QuestionOf(session, fog);
        Assert.Contains("the nebula of Zone_cloud,", again);
        Assert.DoesNotContain("Zone_more_1,", again);
        Assert.Null(question.QuestionOf(session, Section(session, SceneWorkspace.RocksPath, "Field")));
    }

    /// <summary>
    /// An edit of a text field that must ask holds its text. W does not change while the user types, and the end of the
    /// field asks. Yes runs the edit of the field with the last text as one entry of the history. Escape asks nothing.
    /// An edit that ends when the editor cannot ask, for example when the window closes, keeps nothing and tells why.
    /// </summary>
    [Fact]
    public void AnEditThatAsksFirstHoldsItsTextUntilTheAnswer()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li01Path, FiveUsers);
        var session = ws.Session("act");
        var fog = Section(session, SceneWorkspace.CloudPath, "Fog");
        var asks = new List<Action>();
        var warnings = new List<string>();
        var router = new FieldEditRouter(warnings.Add);
        FieldBinding Near() => Bind(session, fog, "near");
        void Route(FieldEvents events, string text, int frame)
        {
            var field = Near();
            router.Route(1, field.FieldKey, events,
                () => new AskFirstGesture(field.FieldKey, field.Text, () => TestGestures.Line(session, field), asks.Add,
                    warnings.Add), _ => text, frame);
        }

        Route(new FieldEvents(true, true, false, false, false), "", 1);
        Route(new FieldEvents(false, true, true, false, false), "25", 2);
        Assert.Null(Line(session, fog, "near"));
        Route(new FieldEvents(false, false, false, true, false), "25", 3);
        Assert.Null(Line(session, fog, "near"));
        var yes = Assert.Single(asks);
        yes();
        Assert.Equal("25", Line(session, fog, "near"));
        session.Undo();
        Assert.Null(Line(session, fog, "near"));
        Assert.False(session.CanUndo);

        Route(new FieldEvents(true, true, false, false, false), "", 4);
        Route(new FieldEvents(false, true, true, false, false), "30", 5);
        Route(new FieldEvents(false, false, true, true, true), "", 6);
        Assert.Single(asks);

        Route(new FieldEvents(true, true, false, false, false), "", 7);
        Route(new FieldEvents(false, true, true, false, false), "30", 8);
        router.EndAtClose();
        Assert.Single(asks);
        Assert.Null(Line(session, fog, "near"));
        Assert.Equal([$"'near' did not change: {AskFirstGesture.NoQuestion}"], warnings);
    }

    /// <summary>
    /// The Holes section reads W. It shows each hole of <c>[Exclusion Zones]</c> with its zone, and the plain label, the
    /// tooltip and the value of each line after the first. A delete of a hole zone takes its hole away before the save.
    /// A line of a key that the rule data does not know shows the whole line.
    /// </summary>
    [Fact]
    public void TheHolesComeFromW()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.CloudPath, """
            [Fog]
            fog_enabled = 1
            [Exclusion Zones]
            exclusion = Zone_hole
            fog_far = 100
            zone_shell = solar\x.cmp
            exclusion = Zone_ring
            fog_far = 200
            exclusion = Zone_Tradelane_a
            shell_scalar = 1.5
            glow = 2
            """);
        var session = ws.Session("act");

        var before = FieldPage.ViewOf(session, @"solar\nebula\cloud.ini", true).Holes;
        session.Execute(SceneCommands.Delete(session, [SceneWorkspace.Zone("Zone_ring")]).Command!);
        var after = FieldPage.ViewOf(session, @"solar\nebula\cloud.ini", true).Holes;

        Assert.Equal(["Zone_hole", "Zone_ring", "Zone_Tradelane_a"], before.Select(h => h.Zone));
        Assert.Equal([("Fog distance in the hole", "100"), ("Wall model", @"solar\x.cmp")],
            before[0].Values.Select(v => (v.Label, v.Value)));
        Assert.Equal("The fog distance in meters inside the hole.", before[0].Values[0].Tooltip);
        Assert.Equal([("Wall size", "1.5"), (VolumeCommands.OtherLineLabel, "glow = 2")],
            before[2].Values.Select(v => (v.Label, v.Value)));
        Assert.Equal(["Zone_hole", "Zone_Tradelane_a"], after.Select(h => h.Zone));
        Assert.Equal(["Zone_hole"], FieldPage.ViewOf(session, @"solar\asteroids\rocks.ini", false).Holes.Select(h => h.Zone));
    }

    /// <summary>
    /// The decision of the Inspector rows before an edit of a key. A key of a file with one user gets the live edit. A
    /// key of a shared file gets an edit that holds its text and asks at its end. Yes runs the edit, and then the next
    /// edit of the same selection is live. A button, a checkbox and the raw INI block run at once for a file with one
    /// user. For a shared file they ask first, and Cancel runs nothing. When the editor cannot ask, the edit keeps
    /// nothing. Without an open profile, each edit runs at once.
    /// </summary>
    [Fact]
    public void TheRowsOfASharedFileGetAnEditThatAsksFirst()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li01Path, FiveUsers);
        var session = ws.Session("act");
        var fog = Section(session, SceneWorkspace.CloudPath, "Fog");
        var field = Section(session, SceneWorkspace.RocksPath, "Field");
        object? selection = Nebula;
        var shown = new List<IReadOnlyList<Choice>>();
        var question = new SharedFileQuestion(() => selection, item => item as SectionRef,
            (_, _, choices, _) => shown.Add(choices));
        var warnings = new List<string>();
        var near = Bind(session, fog, "near");
        var fill = Bind(session, field, "fill_dist");
        FieldGesture Sentinel(FieldBinding binding) => new CommitGesture(binding.FieldKey, binding.Text, (_, _) => null);

        var live = Sentinel(fill);
        Assert.Same(live, question.Gesture(session, fill, fill.Text, () => live, warnings.Add));
        var held = Assert.IsType<AskFirstGesture>(question.Gesture(session, near, near.Text,
            () => TestGestures.Line(session, Bind(session, fog, "near")), warnings.Add));
        held.Change("25");
        Assert.Null(held.End(keep: true, interactive: true));
        Assert.Null(Line(session, fog, "near"));
        Assert.Single(shown)[0].Action();
        Assert.Equal("25", Line(session, fog, "near"));
        var after = Sentinel(near);
        Assert.Same(after, question.Gesture(session, near, near.Text, () => after, warnings.Add));
        Assert.Empty(warnings);

        selection = SceneWorkspace.Li01("Nebula", "Zone_more_1");
        var runs = 0;
        Assert.Null(question.Run(session, field, interactive: true, () => runs++));
        Assert.Equal(1, runs);
        Assert.Equal(AskFirstGesture.NoQuestion, question.Run(session, fog, interactive: false, () => runs++));
        Assert.Null(question.Run(session, fog, interactive: true, () => runs++));
        Assert.Equal((1, 2), (runs, shown.Count));
        shown[^1][1].Action();
        Assert.Equal(1, runs);
        Assert.Null(question.Run(session, fog, interactive: true, () => runs++));
        shown[^1][0].Action();
        Assert.Equal(2, runs);
        Assert.Null(question.Run(session, fog, interactive: true, () => runs++));
        Assert.Equal((3, 3), (runs, shown.Count));
        Assert.Null(question.Run(null, fog, interactive: true, () => runs++));
        Assert.Equal(4, runs);
    }

    /// <summary>
    /// A section of a nebula file or an asteroid field file that the user selects alone shows the plain rows of the page
    /// of its volume, not the raw keys. Examples are a click on a problem in the Console and the follow mode of an agent
    /// edit of a <c>sec:</c> reference. A repeated section keeps its number, and the keys that no game reads go into the
    /// closed section. An <c>[Exclusion Zones]</c> section shows its holes. A section of another file shows the plain
    /// section page. Only a system that uses the file can miss the zone of a hole.
    /// </summary>
    [Fact]
    public void ASelectedSectionOfAVolumeFileHasPlainLabels()
    {
        using var ws = SceneWorkspace.Create();
        var session = ws.Session("act");
        var fog = Section(session, SceneWorkspace.CloudPath, "Fog");
        var holes = Section(session, SceneWorkspace.CloudPath, ExclusionHoles.SectionType);
        var loot = session.Sections(SceneWorkspace.RocksPath).Last(s => s.Id.Type == VolumeSections.LootType);

        var fogView = FieldPage.SectionViewOf(session, fog)!;
        var lootView = FieldPage.SectionViewOf(session, loot)!;
        var holesView = FieldPage.SectionViewOf(session, holes)!;

        var section = Assert.Single(fogView.Sections);
        Assert.Equal(fog, section.Section);
        Assert.Equal(VolumeSections.Find(true, "Fog")!.Label, section.Label);
        Assert.Contains(section.Keys, k => k.Key == VolumeSections.FogSwitch);
        Assert.All(section.Keys, k => Assert.NotEqual(k.Key, k.Label, StringComparer.OrdinalIgnoreCase));
        Assert.Empty(fogView.Holes);
        Assert.Equal(VolumeFileKind.Patch, fogView.State!.Kind);
        Assert.Equal("Mining loot 2", Assert.Single(lootView.Sections).Label);
        Assert.Contains(lootView.Sections[0].NotRead, k => k.Key == "asteroid_loot_count");
        Assert.Empty(holesView.Sections);
        Assert.Equal(["Zone_hole", "Zone_ring", "Zone_hole"], holesView.Holes.Select(h => h.Zone));
        Assert.True(FieldPage.ShowsSection(session, fog));
        Assert.False(FieldPage.ShowsSection(session, SceneWorkspace.Zone("Zone_cloud")));
        Assert.False(FieldPage.ShowsSection(session,
            new SectionRef(SceneWorkspace.CloudPath, new SectionIdentity("Clouds", null))));
        Assert.True(FieldPage.UsesFile(holesView, SceneWorkspace.Li01Path));
        Assert.False(FieldPage.UsesFile(holesView, SceneWorkspace.Li02Path));
        Assert.False(FieldPage.UsesFile(holesView, null));
    }
}
