using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Overlay;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// Milestone M25: the key rules of the section types of the nebula and asteroid field files, and the exclusion line
/// group. A patch section finds its target by these rules, in the merge and in the editor.
/// </summary>
public sealed class NebulaFieldPatchTests
{
    private const string NebulaPath = @"DATA\SOLAR\NEBULA\crow.ini";
    private const string FieldPath = @"DATA\SOLAR\ASTEROIDS\field.ini";

    private static readonly string Nebula = """
        [TexturePanels]
        file = solar\nebula\crow_shapes.ini

        [Fog]
        fog_enabled = 1
        near = 0
        distance = 1600
        color = 0, 100, 160

        [properties]
        flag = nebula

        [Exclusion Zones]
        exclusion = Zone_a
        fog_far = 5000
        zone_shell = solar\nebula\crow_exclusion.3db
        shell_scalar = 1
        max_alpha = 0.5
        exclusion_tint = 255, 255, 255
        exclusion = Zone_b
        fog_far = 2000
        exclusion = Zone_c

        [NebulaLight]
        ambient = 50, 80, 100

        [Clouds]
        puff_count = 20
        """.ReplaceLineEndings("\n");

    private static readonly string Field = """
        [Field]
        cube_size = 500
        fill_dist = 1200

        [Cube]
        asteroid = rock1, 0.1, 0.2, 0.3, 10, 20, 30

        [Band]
        render_parts = 8

        [Exclusion Zones]
        exclusion = Zone_x
        exclude_billboards = 1
        exclusion = Zone_y

        [DynamicAsteroids]
        asteroid = dasteroid_a
        count = 10

        [DynamicAsteroids]
        asteroid = dasteroid_b
        count = 5

        [LootableZone]
        zone = Zone_mine
        dynamic_loot_count = 1, 2

        [LootableZone]
        dynamic_loot_count = 3, 4
        """.ReplaceLineEndings("\n");

    [Theory]
    [InlineData("Fog")]
    [InlineData("Exterior")]
    [InlineData("NebulaLight")]
    [InlineData("Clouds")]
    [InlineData("BackgroundLightning")]
    [InlineData("DynamicLightning")]
    [InlineData("Cube")]
    [InlineData("Field")]
    [InlineData("Band")]
    [InlineData("ExclusionBand")]
    [InlineData("AsteroidBillboards")]
    [InlineData("properties")]
    [InlineData("Exclusion Zones")]
    [InlineData("TexturePanels")]
    public void EachTypeThatTheEngineReadsOnceIsASingleton(string type) =>
        Assert.Equal(SectionMatchKind.Singleton, SectionKeys.For(type).Kind);

    /// <summary>No section of a nebula or a field file has a nickname. So each section type of the rule data has its own
    /// rule, and a patch can find and add each section. The engine does not read [Lightning], but the retail games read one
    /// such section of a file.</summary>
    [Fact]
    public void EachSectionTypeOfTheRuleDataHasARule() =>
        Assert.All(VolumeSections.Nebula.Concat(VolumeSections.Field),
            s => Assert.NotEqual(SectionKeys.DefaultKey, SectionKeys.For(s.Type).KeyEntry));

    [Fact]
    public void TheRepeatedTypesHaveAKey()
    {
        Assert.Equal(new SectionMatch(SectionMatchKind.Keyed, "asteroid"), SectionKeys.For("dynamicasteroids"));
        Assert.Equal(new SectionMatch(SectionMatchKind.Keyed, "zone", KeyOptional: true), SectionKeys.For("LootableZone"));
        Assert.Equal(["exclusion", "exclude", "fog_far", "fog_near", "zone_shell", "shell_scalar", "max_alpha", "color",
                "exclusion_tint", "exclude_billboards", "exclude_dynamic_asteroids", "empty_cube_frequency", "billboard_count"],
            Assert.Single(SectionKeys.LinkedGroups("exclusion zones")));
    }

    [Fact]
    public void APatchChangesTheFogAndTheLightOfANebula()
    {
        var merged = Merge(NebulaPath, Nebula, "[Fog]\ndistance = 2400\n[NebulaLight]\nambient = 10, 20, 30\n", out var problems);

        Assert.Empty(problems);
        var fog = merged.Single(s => s.Name == "Fog");
        Assert.Equal(["fog_enabled", "near", "distance", "color"], fog.Select(e => e.Name));
        Assert.Equal(2400, fog["distance"]![0].ToInt32());
        Assert.Equal("10, 20, 30", Values(merged.Single(s => s.Name == "NebulaLight")["ambient"]!));
    }

    /// <summary>The engine reads only the first [NebulaLight]. Two retail files have two, so a patch cannot find
    /// one of them.</summary>
    [Fact]
    public void APatchCannotFindOneOfTwoSectionsOfASingletonType()
    {
        Merge(NebulaPath, Nebula + "\n[NebulaLight]\nambient = 1, 1, 1\n", "[NebulaLight]\nambient = 10, 20, 30\n",
            out var problems);

        Assert.Contains(problems, p => p.Severity == DiagnosticSeverity.Error &&
                                       p.Message.Contains("[NebulaLight]: matches 2 sections"));
    }

    /// <summary>The exclusion line group: a patch that changes one line of an excluded zone lists all lines of the
    /// section, so each line stays with its zone. The merge writes the lines in the order of the patch.</summary>
    [Fact]
    public void AnExclusionPatchListsTheWholeGroup()
    {
        Merge(NebulaPath, Nebula, "[Exclusion Zones]\nexclusion = Zone_b\nfog_far = 2500\n", out var partial);
        var merged = Merge(NebulaPath, Nebula, """
            [Exclusion Zones]
            exclusion = Zone_a
            fog_far = 5000
            zone_shell = solar\nebula\crow_exclusion.3db
            shell_scalar = 1.2
            max_alpha = 0.5
            exclusion_tint = 255, 255, 255
            exclusion = Zone_c
            fog_far = 3000
            """, out var problems);

        var error = Assert.Single(partial);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("the exclusion, exclude, fog_far, fog_near, zone_shell, shell_scalar, max_alpha, color, " +
                        "exclusion_tint, exclude_billboards, exclude_dynamic_asteroids, empty_cube_frequency, " +
                        "billboard_count lines belong together. The patch changes exclusion, fog_far, so it must also " +
                        "list zone_shell, shell_scalar, max_alpha, exclusion_tint.", error.Message);
        Assert.Empty(problems);
        // Zone_b and its line go, and Zone_c gets a fog_far line.
        Assert.Equal(["exclusion = Zone_a", "fog_far = 5000", @"zone_shell = solar\nebula\crow_exclusion.3db",
                "shell_scalar = 1.2", "max_alpha = 0.5", "exclusion_tint = 255, 255, 255", "exclusion = Zone_c",
                "fog_far = 3000"],
            merged.Single(s => s.Name == "Exclusion Zones").Select(e => $"{e.Name} = {Values(e)}"));
    }

    [Fact]
    public void APatchFindsADynamicAsteroidsSectionByItsAsteroid()
    {
        var merged = Merge(FieldPath, Field, "[DynamicAsteroids]\nasteroid = DASTEROID_B\ncount = 7\n", out var problems);

        Assert.Empty(problems);
        Assert.Equal([10, 7], merged.Where(s => s.Name == "DynamicAsteroids").Select(s => s["count"]![0].ToInt32()));
    }

    /// <summary>A [LootableZone] without a zone line gives the loot of the whole field. A patch section without a zone
    /// line finds it, and a patch section with a zone line finds the section of that zone.</summary>
    [Fact]
    public void APatchFindsTheLootOfTheWholeFieldWithoutAZoneLine()
    {
        var merged = Merge(FieldPath, Field,
            "[LootableZone]\ndynamic_loot_count = 5, 6\n[LootableZone]\nzone = zone_MINE\ndynamic_loot_count = 7, 8\n",
            out var problems);

        Assert.Empty(problems);
        Assert.Equal(["7, 8", "5, 6"],
            merged.Where(s => s.Name == "LootableZone").Select(s => Values(s["dynamic_loot_count"]!)));
    }

    [Fact]
    public void AFieldHasOneLootSectionWithoutAZoneLine()
    {
        Merge(FieldPath, Field, "[LootableZone]\nol.new = true\ndynamic_loot_count = 1, 1\n", out var added);
        Merge(FieldPath, Field.Replace("[LootableZone]\nzone = Zone_mine\n", "[LootableZone]\n"),
            "[LootableZone]\ndynamic_loot_count = 1, 1\n", out var ambiguous);
        var deleted = Merge(FieldPath, Field, "[LootableZone]\nol.delete = true\n", out var deleteProblems);

        Assert.Equal("[LootableZone] without zone: ol.new is set, but the section already exists.",
            Assert.Single(added).Message);
        Assert.Contains("[LootableZone] without zone: matches 2 sections", Assert.Single(ambiguous).Message);
        Assert.Empty(deleteProblems);
        Assert.Equal("Zone_mine", Assert.Single(deleted, s => s.Name == "LootableZone")["zone"]![0].ToString());
    }

    [Fact]
    public void ALootPatchWithTwoZoneLinesIsRefused()
    {
        Merge(FieldPath, Field, "[LootableZone]\nzone = a\nzone = b\n", out var problems);

        Assert.Equal("[LootableZone] needs exactly one 'zone' entry with one value to find its target, or no 'zone' " +
                     "entry for the section without one.", Assert.Single(problems).Message);
    }

    // The editor writes these patches.

    [Fact]
    public void TheEditorWritesAFogChange()
    {
        var patch = EditorPatch(Nebula, Nebula.Replace("distance = 1600", "distance = 2000"));

        Assert.Equal(PatchWriterTests.Lines("[Fog]", "distance = 2000"), patch);
    }

    [Fact]
    public void TheEditorWritesTheWholeExclusionGroupForOneChangedLine()
    {
        var patch = EditorPatch(Nebula, Nebula.Replace("fog_far = 2000", "fog_far = 2500"));

        Assert.Equal(PatchWriterTests.Lines("[Exclusion Zones]", "exclusion = Zone_a", "fog_far = 5000",
            @"zone_shell = solar\nebula\crow_exclusion.3db", "shell_scalar = 1", "max_alpha = 0.5",
            "exclusion_tint = 255, 255, 255", "exclusion = Zone_b", "fog_far = 2500", "exclusion = Zone_c"), patch);
    }

    [Fact]
    public void TheEditorWritesTheLootOfTheWholeFieldWithoutAZoneLine()
    {
        var changed = EditorPatch(Field, Field.Replace("dynamic_loot_count = 3, 4", "dynamic_loot_count = 9, 9"));
        var deleted = EditorPatch(Field, Field.Replace("\n[LootableZone]\ndynamic_loot_count = 3, 4", ""));
        var noLoot = Field.Replace("\n[LootableZone]\ndynamic_loot_count = 3, 4", "");
        var added = EditorPatch(noLoot, noLoot + "\n[LootableZone]\ndynamic_loot_count = 2, 2\n");

        Assert.Equal(PatchWriterTests.Lines("[LootableZone]", "dynamic_loot_count = 9, 9"), changed);
        Assert.Equal(PatchWriterTests.Lines("[LootableZone]", "ol.delete = true"), deleted);
        Assert.Equal(PatchWriterTests.Lines("[LootableZone]", "ol.new = true", "dynamic_loot_count = 2, 2"), added);
        Assert.Equal("[LootableZone] without zone",
            new SectionIdentity("LootableZone", null).ToString());
    }

    [Fact]
    public void TheEditorCannotChangeOneOfTwoLootSectionsWithoutAZoneLine()
    {
        var twice = Field.Replace("[LootableZone]\nzone = Zone_mine\n", "[LootableZone]\n");

        var result = PatchWriter.Write(FieldPath, PatchWriterTests.Text(twice),
            PatchWriterTests.Text(twice.Replace("dynamic_loot_count = 3, 4", "dynamic_loot_count = 9, 9")).Sections, _ => []);

        Assert.Equal("[LootableZone] without zone #2: a patch cannot change this section, because the file has more " +
                     "than one [LootableZone] section without a 'zone' entry.", Assert.Single(result.Problems).Message);
    }

    // The patches of the hole plans and of the nav map look (content phase C7, step 4).

    /// <summary>
    /// The patches of each hole plan and of the nav map look round trip through the merge. After the save, a new session
    /// of the profile reads the system file and each changed volume file as W had them. The plans are a cut with a new
    /// zone in a nebula and a field, a cut with a zone of the system, a set with a clear, a remove, the hole look and the
    /// nebula look with a color.
    /// </summary>
    [Fact]
    public void ThePatchesOfTheHolePlansRoundTripThroughTheMerge()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        void Run(VolumePlan plan) => session.Execute(plan.Command!);
        Run(VolumePlans.CutHole(session, [HoleWorkspace.CloudNebula, HoleWorkspace.CloudField],
            new HoleZone(Position: new Vector3(100, 0, 0), Size: [300]), HoleValues.None));
        Run(VolumePlans.CutHole(session, [HoleWorkspace.CloudField],
            new HoleZone(Existing: SceneWorkspace.Zone("Zone_plain")), new HoleValues(RemoveBillboards: true)));
        Run(VolumePlans.SetHole(session, HoleWorkspace.CloudNebula, SceneWorkspace.Zone("Zone_hole"),
            new HoleValues(FogFar: 50, Wall: @"solar\x.cmp", WallTint: new Vector3(1, 2, 3)), [HoleValue.WallOpacity]));
        Run(VolumePlans.RemoveHole(session, HoleWorkspace.CloudNebula, SceneWorkspace.Zone("Zone_ring")));
        Run(VolumePlans.SetMapLook(session, SceneWorkspace.Zone("Zone_bare"), "hole", null));
        Run(VolumePlans.SetMapLook(session, HoleWorkspace.CloudNebula, "nebula", new Vector3(4, 5, 6)));
        var files = new[] { SceneWorkspace.Li01Path, SceneWorkspace.CloudPath, SceneWorkspace.RocksPath };
        var expected = files.Select(f => IniLines.Text(session.WorkingSections(f)!)).ToList();
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join(", ", saved.Problems));

        var merged = ws.SecondSession("act");
        Assert.Equal(expected, files.Select(f => IniLines.Text(merged.WorkingSections(f)!)));
        Assert.Contains("exclusion = Zone_Li01_hole_1", ws.ReadModPatch(SceneWorkspace.CloudPath));
        Assert.Contains("exclusion = Zone_plain", ws.ReadModPatch(SceneWorkspace.RocksPath));
    }

    // The patches of the plans of the sections, the asteroids and the mining loot (content phase C7, step 5).

    /// <summary>
    /// The patches of the plans of the sections, the asteroids and the mining loot round trip through the merge. After
    /// the save, a new session of the profile reads the system file and each changed volume file with the sections of W
    /// in their order, and each section with the lines of W. The plans are a fog color with the map color and a removed
    /// key, a new section at the end of a patch, new texture panels that move the lower far asteroids, the cube and
    /// moving asteroids, the loot of a zone and of the whole field, and a new section of a whole file of the active mod.
    /// </summary>
    /// <remarks>The merge writes the changed lines of a patch section as one block at the first line that they replace.
    /// So the lines of two keys of one section can change their order, for example the loot lines of the cube asteroids
    /// after the changed loot lines. The games read most keys by name, so the test compares the lines of each key. The
    /// retail games read the order of the two puff colors, and of the shapes and their weights. So the test compares
    /// the lines of each such group in their order (see <see cref="KeyLines"/>).</remarks>
    [Fact]
    public void ThePatchesOfTheSectionPlansRoundTripThroughTheMerge()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        void Run(VolumePlan plan)
        {
            Assert.True(plan.CanRun, string.Join(", ", plan.Refusals.Select(r => r.Message)));
            session.Execute(plan.Command!);
        }
        var nebula = SectionWorkspace.CloudNebula;
        var field = SectionWorkspace.CloudField;
        Run(VolumePlans.SetSection(session, nebula, SectionWorkspace.Set("fog", ("color", "200, 40, 10"), ("distance", null))));
        Run(VolumePlans.SetSection(session, nebula, SectionWorkspace.Set("clouds", ("puff_count", "12"))));
        Run(VolumePlans.SetSection(session, field, new VolumeSectionEdit("texture_panels") { Files = [@"solar\shapes.ini"] }));
        Run(VolumePlans.SetSection(session, field, SectionWorkspace.Set("field", ("cube_size", "600"),
            ("empty_cube_frequency", "0.2"))));
        Run(VolumePlans.SetAsteroids(session, field,
        [
            new CubeRow("rock_b", new Vector3(0.2f, 0.3f, 0.4f), new Vector3(1, 2, 3)),
            new CubeRow("mine_a", Vector3.Zero, Vector3.Zero, CubeAsteroidKind.Mine),
        ], [new MovingRow("mover", 7) { PlacementRadius = 100 }, new MovingRow("mover_b", 2)]));
        Run(VolumePlans.SetLoot(session, field,
            [new LootRow(SceneWorkspace.Zone("Zone_hole"), "ore_b", "crate_b", (2, 4), 8), new LootRow(null, "ore_a", "crate_a")]));
        Run(VolumePlans.SetSection(session, SectionWorkspace.OwnNebula, SectionWorkspace.Set("dynamic_lightning", ("gap", "3"))));
        var files = new[]
        {
            SceneWorkspace.Li01Path, SectionWorkspace.CloudPath, SectionWorkspace.RocksPath, SectionWorkspace.OwnCloudPath,
        };
        var expected = files.Select(f => KeyLines(session.WorkingSections(f)!)).ToList();
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join(", ", saved.Problems));

        var merged = ws.SecondSession("act");
        Assert.Equal(expected, files.Select(f => KeyLines(merged.WorkingSections(f)!)));
        Assert.Equal(["Field", "Cube", "Exclusion Zones", "DynamicAsteroids", "LootableZone", "LootableZone",
            "TexturePanels", "AsteroidBillboards", "DynamicAsteroids"], SectionWorkspace.Types(merged, SectionWorkspace.RocksPath));
        Assert.Contains("ol.delete = true", ws.ReadModPatch(SectionWorkspace.RocksPath));
        Assert.Contains("property_fog_color = 200, 40, 10", ws.ReadModPatch(SceneWorkspace.Li01Path));
    }

    // The lines whose order the retail games read: the two puff colors, and the shapes before their weights.

    private const string LowerClouds = """
        [Clouds]
        max_distance = 1500
        puff_count = 10
        puff_radius = 40
        puff_colora = 100, 100, 100
        puff_colorb = 20, 20, 20
        puff_shape = puff_a
        puff_shape = puff_b
        puff_weights = 1, 1
        puff_drift = 0
        near_fade_distance = 50, 100
        """;

    /// <summary>
    /// The retail games fill the first puff color from the first color line, and read a weights line only for the shape
    /// lines before it. The merge writes the changed lines as one block at the first line that they replace. So a
    /// change of the puff distance, of the second color and of the weights also writes the first color and the shapes.
    /// The merge then keeps both orders.
    /// </summary>
    [Fact]
    public void APatchKeepsTheOrderOfThePuffColorsAndOfTheShapesAndTheirWeights()
    {
        var w = LowerClouds.Replace("max_distance = 1500", "max_distance = 1600")
            .Replace("puff_colorb = 20, 20, 20", "puff_colorb = 1, 2, 3").Replace("puff_weights = 1, 1", "puff_weights = 1, 2");

        var patch = EditorPatch(LowerClouds, w);

        Assert.Equal(PatchWriterTests.Lines("[Clouds]", "max_distance = 1600", "puff_colora = 100, 100, 100",
            "puff_colorb = 1, 2, 3", "puff_shape = puff_a", "puff_shape = puff_b", "puff_weights = 1, 2"), patch);
        var merged = Merge(NebulaPath, LowerClouds, patch, out var problems);
        Assert.Empty(problems);
        Assert.Equal(["max_distance", "puff_colora", "puff_colorb", "puff_shape", "puff_shape", "puff_weights", "puff_count",
            "puff_radius", "puff_drift", "near_fade_distance"], merged.Single().Select(e => e.Name));
        // A change of the second color alone keeps its place, so the patch writes only its line.
        Assert.Equal(PatchWriterTests.Lines("[Clouds]", "puff_colorb = 1, 2, 3"),
            EditorPatch(LowerClouds, LowerClouds.Replace("puff_colorb = 20, 20, 20", "puff_colorb = 1, 2, 3")));
    }

    /// <summary>The comparer of the patch check reads the two puff colors and the shapes with their weights in their
    /// order, and the other keys by name.</summary>
    [Fact]
    public void TheOrderOfThePuffColorsCountsAndTheOrderOfOtherKeysDoesNot()
    {
        var clouds = PatchWriterTests.Text(LowerClouds).Sections.Single();
        Section Other(string text) => PatchWriterTests.Text(text).Sections.Single();

        Assert.False(SectionComparer.Equivalent(clouds, Other(LowerClouds.Replace(
            "puff_colora = 100, 100, 100\npuff_colorb = 20, 20, 20", "puff_colorb = 20, 20, 20\npuff_colora = 100, 100, 100")),
            false, NebulaPath));
        Assert.False(SectionComparer.Equivalent(clouds, Other(LowerClouds.Replace(
            "puff_shape = puff_b\npuff_weights = 1, 1", "puff_weights = 1, 1\npuff_shape = puff_b")), false, NebulaPath));
        Assert.True(SectionComparer.Equivalent(clouds, Other(LowerClouds.Replace(
            "max_distance = 1500\npuff_count = 10", "puff_count = 10\nmax_distance = 1500")), false, NebulaPath));
        Assert.Equal([["puff_colora", "puff_colorb"], ["puff_shape", "puff_weights"]], SectionKeys.OrderedGroups("clouds"));
        Assert.Equal([["shape", "shape_weights"]], SectionKeys.OrderedGroups("Exterior"));
    }

    /// <summary>A new first puff color goes before the second color, and new shapes go before their weights. Other new
    /// keys go at the end of the section.</summary>
    [Fact]
    public void ANewNameOfAnOrderGroupGoesBeforeTheLaterNames()
    {
        var clouds = PatchWriterTests.Text("[Clouds]\npuff_colorb = 20, 20, 20\npuff_weights = 1\npuff_drift = 0").Sections.Single();
        IReadOnlyList<IReadOnlyList<ValueBase>> One(string text) => [[new StringValue(text)]];

        var color = SectionEdits.WithLines(clouds, "puff_colora", One("a"));
        var shape = SectionEdits.WithLines(clouds, "puff_shape", One("puff_a"));
        var count = SectionEdits.WithLines(clouds, "puff_count", One("5"));

        Assert.Equal(["puff_colora", "puff_colorb", "puff_weights", "puff_drift"], color.Select(e => e.Name));
        Assert.Equal(["puff_colorb", "puff_shape", "puff_weights", "puff_drift"], shape.Select(e => e.Name));
        Assert.Equal(["puff_colorb", "puff_weights", "puff_drift", "puff_count"], count.Select(e => e.Name));
    }

    /// <summary>
    /// The section plan writes the lines of the puff colors and of the shapes in the order that the retail games read.
    /// After the save, a new session reads the lower clouds with the same order. The patch writes the first color and
    /// the shapes too, because the merge would move the changed lines before them.
    /// </summary>
    [Fact]
    public void TheSectionPlanKeepsTheOrderOfThePuffColorsAndTheWeightsThroughTheMerge()
    {
        using var ws = SectionWorkspace.Create();
        ws.WriteBase(SectionWorkspace.CloudPath, "[TexturePanels]\nfile = solar\\shapes.ini\n" + SectionWorkspace.Cloud + "\n" +
                                                LowerClouds);
        var session = ws.Session("act");
        var plan = VolumePlans.SetSection(session, SectionWorkspace.CloudNebula,
            SectionWorkspace.Set("clouds", ("max_distance", "1600"), ("puff_colorb", "1, 2, 3")) with
            {
                Shapes = [new ShapeRow("puff_a"), new ShapeRow("puff_b", 2)],
            });
        Assert.True(plan.CanRun, string.Join(", ", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
        List<string> expected =
        [
            "max_distance = 1600", "puff_count = 10", "puff_radius = 40", "puff_colora = 100, 100, 100",
            "puff_colorb = 1, 2, 3", "puff_shape = puff_a", "puff_shape = puff_b", "puff_weights = 1, 2", "puff_drift = 0",
            "near_fade_distance = 50, 100",
        ];
        Assert.Equal(expected, SectionWorkspace.Lines(session, SectionWorkspace.CloudPath, "Clouds"));
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join(", ", saved.Problems));

        var merged = ws.SecondSession("act");
        var lines = SectionWorkspace.Lines(merged, SectionWorkspace.CloudPath, "Clouds");
        static bool Ordered(string line) => SectionKeys.OrderedGroups("Clouds").Any(g => g.Contains(line[..line.IndexOf(' ')]));
        Assert.Equal(expected.Where(Ordered), lines.Where(Ordered));
        Assert.Equal(expected.Order(), lines.Order());
        Assert.Contains("puff_colora = 100, 100, 100", ws.ReadModPatch(SectionWorkspace.CloudPath));
    }

    /// <summary>
    /// The sections of a file in their order, each with its lines as text in units. A unit is the lines of one key, or
    /// of one group whose order the retail games read (see <see cref="SectionKeys.OrderedGroups"/>), in their file
    /// order. The units are in the order of their first key.
    /// </summary>
    private static List<string> KeyLines(IReadOnlyList<Section> sections) =>
        sections.Select(s => $"[{s.Name}] " + string.Join(" | ", s
                .Select(e => (Unit: Unit(s.Name, e.Name), Line: $"{e.Name} = {Values(e)}"))
                .OrderBy(l => l.Unit, System.StringComparer.OrdinalIgnoreCase).Select(l => l.Line)))
            .ToList();

    /// <summary>The first key of the order group of a key, or the key.</summary>
    private static string Unit(string type, string key) =>
        SectionKeys.OrderedGroups(type).FirstOrDefault(g => g.Contains(key, System.StringComparer.OrdinalIgnoreCase))?[0] ?? key;

    private static string EditorPatch(string b, string w)
    {
        var result = PatchWriter.Write(FieldOrNebula(b), PatchWriterTests.Text(b), PatchWriterTests.Text(w).Sections, _ => []);
        Assert.True(result.Succeeded, string.Join("\n", result.Problems));
        return result.Text;
    }

    private static string FieldOrNebula(string text) => text.Contains("[Fog]") ? NebulaPath : FieldPath;

    /// <summary>The merged sections of a file of the base data with one patch.</summary>
    private static List<Section> Merge(string path, string baseText, string patch, out List<Diagnostic> problems)
    {
        using var ws = new TestWorkspace();
        ws.WriteBase(path, baseText);
        var overlay = ws.Build(ws.Mod("m", new() { [@"patches\" + path] = patch }));
        problems = overlay.Diagnostics.ToList();
        return TestWorkspace.Sections(overlay, path);
    }

    private static string Values(Entry entry) => string.Join(", ", entry.Select(v => v.ToString()));
}
