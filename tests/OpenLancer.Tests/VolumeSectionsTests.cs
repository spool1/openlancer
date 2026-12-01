using System;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Ini;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>The rule data of the sections of the nebula files and the asteroid field files (content phase
/// C6).</summary>
public sealed class VolumeSectionsTests
{
    /// <summary>Each key of the engine schema of each section of a volume file has a plain label and a tooltip, and the
    /// data names no key that the engine does not read. Only <c>[Lightning]</c> has no schema.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EachKeyOfTheEngineSchemaHasALabelAndATooltip(bool nebula)
    {
        var ini = nebula ? typeof(Nebula) : typeof(AsteroidField);
        var schemas = SchemaCatalog.All.Where(s => s.Ini == ini).ToList();

        Assert.NotEmpty(schemas);
        foreach (var (_, name, schema) in schemas)
        {
            var section = VolumeSections.Find(nebula, name);
            Assert.True(section != null, $"[{name}] has no rule data.");
            Assert.False(section!.RetailOnly, name);
            Assert.True(Plain(section.Label) && Plain(section.Tooltip), name);
            foreach (var key in schema.Keys)
            {
                var info = section.Key(key.Name);
                Assert.True(info != null, $"[{name}] {key.Name} has no label.");
                Assert.True(Plain(info!.Label) && Plain(info.Tooltip), $"[{name}] {key.Name}");
                Assert.NotEqual(key.Name, info.Label, StringComparer.OrdinalIgnoreCase);
            }
            Assert.All(section.Keys, k => Assert.NotNull(schema.Key(k.Name)));
        }
        Assert.All(VolumeSections.Of(nebula).Where(s => !s.RetailOnly),
            s => Assert.Contains(schemas, x => x.Section.Equals(s.Type, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(nebula ? ["Lightning"] : [],
            VolumeSections.Of(nebula).Where(s => s.RetailOnly).Select(s => s.Type).ToArray());
    }

    /// <summary>
    /// Each key of a section that only the retail games read has the type that the retail games read, because the
    /// engine has no schema for it. The keys of the other sections have no such type. A key of <c>[Lightning]</c> takes
    /// one line: one number, or three numbers for the color.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EachKeyOfARetailOnlySectionHasTheTypeThatTheRetailGamesRead(bool nebula)
    {
        foreach (var section in VolumeSections.Of(nebula))
        {
            Assert.All(section.Keys, k => Assert.Equal(section.RetailOnly, k.RetailSchema != null));
        }

        var lightning = VolumeSections.Find(true, VolumeSections.LightningType)!;
        Assert.Equal([("gap", typeof(float), 1), ("color", typeof(LibreLancer.Color3f), 3), ("size", typeof(float), 1),
                ("duration", typeof(float), 1)],
            lightning.Keys.Select(k => (k.RetailSchema!.Name, k.RetailSchema.ClrType!, k.RetailSchema.MinComponents)));
        Assert.All(lightning.Keys, k => Assert.False(k.RetailSchema!.Multiline));
    }

    /// <summary>The ids of the sections are unique in each kind, and the ids of the agent tools of the next phase are
    /// there.</summary>
    [Fact]
    public void TheSectionIdsAreTheIdsOfTheTools()
    {
        Assert.Equal(VolumeSections.Nebula.Count, VolumeSections.Nebula.Select(s => s.Id).Distinct().Count());
        Assert.Equal(VolumeSections.Field.Count, VolumeSections.Field.Select(s => s.Id).Distinct().Count());
        Assert.Subset(VolumeSections.Nebula.Select(s => s.Id).ToHashSet(),
            new[] { "fog", "exterior", "clouds", "nebula_light", "background_lightning", "dynamic_lightning", "lightning",
                "texture_panels" }.ToHashSet());
        Assert.Subset(VolumeSections.Field.Select(s => s.Id).ToHashSet(),
            new[] { "field", "cube_rotation", "band", "asteroid_billboards", "texture_panels" }.ToHashSet());
    }

    /// <summary>The order of each list keeps the retail order rules: <c>[TexturePanels]</c> before each section that
    /// names a shape, and <c>[Field]</c> before each section that it tints.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheListOrderKeepsTheRetailOrderRules(bool nebula)
    {
        var list = VolumeSections.Of(nebula).ToList();
        var panels = list.FindIndex(s => s.Type == VolumeSections.PanelsType);
        Assert.All(list.Where(s => s.NamesShapes), s => Assert.True(list.IndexOf(s) > panels, s.Type));
        var field = list.FindIndex(s => s.Type == VolumeSections.FieldType);
        Assert.All(list.Where(s => s.TintedByField), s => Assert.True(field >= 0 && list.IndexOf(s) > field, s.Type));
        Assert.Equal(nebula ? [] : ["Band", "AsteroidBillboards"],
            list.Where(s => s.TintedByField).Select(s => s.Type).ToArray());
    }

    /// <summary>The keys that OpenLancer Play needs follow the engine builders: a band, the far asteroids, the puffs
    /// and the lightning of the clouds, and the outer puffs. A key with a condition names a key of its own
    /// section. Only the fog switch has a value that OpenLancer Play needs.</summary>
    [Fact]
    public void TheKeysThatPlayNeedsNameKeysOfTheirSection()
    {
        var needed = VolumeSections.Nebula.Concat(VolumeSections.Field)
            .SelectMany(s => s.Keys.Where(k => k.PlayNeeds).Select(k => (Section: s, Key: k))).ToList();

        Assert.Equal(["AsteroidBillboards", "Band", "Clouds", "Exterior"],
            needed.Select(n => n.Section.Type).Distinct().Order(StringComparer.Ordinal).ToArray());
        Assert.All(needed.Where(n => n.Key.NeededWith != null),
            n => Assert.NotNull(n.Section.Key(n.Key.NeededWith!)));
        Assert.Equal(4, VolumeSections.Find(false, "Band")!.Key("fade")!.Values);
        // The far asteroids need their keys only with a count: without it, the engine draws none.
        Assert.All(VolumeSections.Find(false, "AsteroidBillboards")!.Keys.Where(k => k.PlayNeeds),
            k => Assert.Equal("count", k.NeededWith));
        // Only the fog switch needs a value that the retail games do not read.
        Assert.Equal([(VolumeSections.FogType, VolumeSections.FogSwitch, "1")], VolumeSections.Nebula.Concat(VolumeSections.Field)
            .SelectMany(s => s.Keys.Where(k => k.PlayValue != null).Select(k => (s.Type, k.Name, k.PlayValue!))).ToArray());
        Assert.False(VolumeSections.Find(false, "ExclusionBand")!.Key("fade")!.PlayNeeds);
        Assert.Equal(VolumeSections.MaxShapes, 8);
        Assert.Equal(["puff_weights", "shape_weights"],
            VolumeSections.Nebula.SelectMany(s => s.Keys).Select(k => k.Weights).OfType<string>().Order().ToArray());
    }

    /// <summary>Some keys have no effect in OpenLancer Play. These are three keys of the outer cloud, each key of the
    /// lightning bolts, of the hole band and of the mining loot, and the flag of <c>[properties]</c>. Of them, the retail
    /// games do not read the loot keys of the cube asteroids and the flag. So no game reads these five keys, and the
    /// Inspector puts them in a closed section.</summary>
    [Fact]
    public void TheKeysWithoutAnEffectInPlayAreKnown()
    {
        var keys = VolumeSections.Nebula.Concat(VolumeSections.Field)
            .SelectMany(s => s.Keys.Where(k => !k.PlayReads).Select(k => (s.Type, k.Name))).Distinct().ToList();

        Assert.Equal(["Exterior", "Lightning", "properties", "ExclusionBand", "LootableZone"],
            keys.Select(k => k.Type).Distinct());
        Assert.Equal(["plane_slices", "equator_bias", "opacity"], keys.Where(k => k.Type == "Exterior").Select(k => k.Name));
        Assert.Equal(["gap", "color", "size", "duration"], keys.Where(k => k.Type == "Lightning").Select(k => k.Name));
        Assert.Equal(VolumeSections.Find(false, "ExclusionBand")!.Keys.Count, keys.Count(k => k.Type == "ExclusionBand"));
        Assert.Equal(VolumeSections.Find(false, VolumeSections.LootType)!.Keys.Count,
            keys.Count(k => k.Type == VolumeSections.LootType));
        Assert.All(VolumeSections.Find(false, "Band")!.Keys, k => Assert.True(k.PlayReads, k.Name));
        var noGame = keys.Where(k => SchemaCatalog.All.Any(s => s.Section.Equals(k.Type, StringComparison.OrdinalIgnoreCase) &&
                                                               s.Schema.Key(k.Name) is { RetailReads: false }))
            .Select(k => k.Name).Distinct().ToList();
        Assert.Equal(["flag", "asteroid_loot_container", "asteroid_loot_commodity", "asteroid_loot_count",
            "asteroid_loot_difficulty"], noGame);
    }

    /// <summary>
    /// Each key that OpenLancer Play needs has a value that a plan writes when a section needs the key: the value of
    /// the fog switch, the retail default, or the most frequent retail value. Only the keys whose retail default is not
    /// known have a most frequent value. The retail tests check each such value (see VolumeSectionRetailTests).
    /// </summary>
    [Fact]
    public void EachKeyThatPlayNeedsHasANewValue()
    {
        var keys = VolumeSections.Nebula.Concat(VolumeSections.Field).SelectMany(s => s.Keys).ToList();

        Assert.All(keys.Where(k => k.PlayNeeds || k.PlayValue != null), k => Assert.NotNull(k.NewValue));
        Assert.All(keys.Where(k => k.CommonValue != null), k => Assert.Null(k.RetailDefault));
        Assert.All(keys.Where(k => k.CommonValue != null), k => Assert.True(k.PlayNeeds, k.Name));
        Assert.Equal("1", VolumeSections.Find(true, VolumeSections.FogType)!.Key(VolumeSections.FogSwitch)!.NewValue);
        Assert.Equal("1500", VolumeSections.Find(true, "Clouds")!.Key("max_distance")!.NewValue);
        Assert.Equal("10000", VolumeSections.Find(true, "Exterior")!.Key("bit_radius")!.NewValue);
        // The retail nebula starts with 4 and 8 outer puffs in each ring, before it reads its file.
        Assert.Equal(("4", "8"), (VolumeSections.Find(true, "Exterior")!.Key("min_bits")!.NewValue,
            VolumeSections.Find(true, "Exterior")!.Key("max_bits")!.NewValue));
        Assert.Equal(7, keys.Count(k => k.CommonValue != null));
    }

    /// <summary>The retail order of each kind gives each section type its place. The panels come before each section
    /// with a line that names a shape, and the field comes before each section that it tints.</summary>
    [Fact]
    public void TheOrderRulesNameTheSectionsThatComeFirst()
    {
        Assert.Equal(0, VolumeSections.OrderOf(true, "texturepanels"));
        Assert.True(VolumeSections.OrderOf(true, "Fog") < VolumeSections.OrderOf(true, "Clouds"));
        Assert.True(VolumeSections.OrderOf(false, "Field") < VolumeSections.OrderOf(false, "Band"));
        Assert.Equal(-1, VolumeSections.OrderOf(false, "Fog"));

        Assert.True(VolumeSections.MustComeBefore(true, "TexturePanels", Sections("[Exterior]\nfill_shape = puff\n")[0]));
        Assert.False(VolumeSections.MustComeBefore(true, "TexturePanels", Sections("[Exterior]\nbit_radius = 10\n")[0]));
        Assert.True(VolumeSections.MustComeBefore(false, "Field", Sections("[AsteroidBillboards]\ncount = 10\n")[0]));
        Assert.False(VolumeSections.MustComeBefore(false, "Field", Sections("[Cube]\n")[0]));
        Assert.False(VolumeSections.MustComeBefore(false, "Fog", Sections("[Band]\nshape = band\n")[0]));
    }

    /// <summary>A nebula file needs <c>[Fog]</c>. A field file needs <c>[Field]</c> while it has cube asteroids or far
    /// asteroids. Each file needs <c>[TexturePanels]</c> while a section names a shape.</summary>
    [Fact]
    public void TheRequiredSectionsFollowTheSectionsOfTheFile()
    {
        var empty = Sections("[Fog]\ndistance = 100\n");
        Assert.True(VolumeSections.IsRequired(true, empty, "Fog"));
        Assert.False(VolumeSections.IsRequired(true, empty, "TexturePanels"));
        Assert.True(VolumeSections.IsRequired(true, Sections("[Exterior]\nfill_shape = puff\n"), "texturepanels"));

        Assert.False(VolumeSections.IsRequired(false, Sections("[Cube]\nxaxis_rotation = 0, 0, 0, 0\n"), "Field"));
        Assert.True(VolumeSections.IsRequired(false, Sections("[Cube]\nasteroid = rock, 0, 0, 0, 0, 0, 0\n"), "Field"));
        Assert.True(VolumeSections.IsRequired(false, Sections("[AsteroidBillboards]\ncount = 10\n"), "Field"));
        Assert.True(VolumeSections.IsRequired(false, Sections("[Band]\nshape = band\n"), "TexturePanels"));
        Assert.False(VolumeSections.IsRequired(false, Sections("[Band]\nheight = 100\n"), "TexturePanels"));
        Assert.False(VolumeSections.IsRequired(false, empty, "Fog"));
    }

    private static System.Collections.Generic.IReadOnlyList<Section> Sections(string text) =>
        IniDocument.Parse("x.ini", IniDocument.TextEncoding.GetBytes(text)).Sections;

    /// <summary>True for a text that starts with a capital letter, ends with a full stop or a letter, and has no
    /// semicolon.</summary>
    private static bool Plain(string text) =>
        text.Length > 0 && char.IsUpper(text[0]) && !text.Contains(';') && !text.Contains("  ");
}
