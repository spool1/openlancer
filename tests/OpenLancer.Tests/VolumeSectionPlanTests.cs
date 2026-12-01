using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The scene workspace for the plans of the sections, the asteroids and the mining loot (content phase C7, step 5). Li01
/// has the nebula and the field of <see cref="SceneWorkspace"/>, a second nebula that uses the cloud file, and a nebula
/// and a field with whole files of the active mod. The cloud file has two <c>[NebulaLight]</c> sections. The rocks
/// file has no <c>[TexturePanels]</c>, and its far asteroids name a shape. The data has asteroids, mines, moving
/// asteroids, commodities, loot crates and a shape file. The data is invented.
/// </summary>
internal static class SectionWorkspace
{
    public const string CloudPath = SceneWorkspace.CloudPath;
    public const string RocksPath = SceneWorkspace.RocksPath;
    public const string OwnCloudPath = @"DATA\MODS\act\SOLAR\NEBULA\own_cloud.ini";
    public const string OwnRocksPath = @"DATA\MODS\act\SOLAR\ASTEROIDS\own_rocks.ini";

    public static readonly SectionRef CloudNebula = SceneWorkspace.Li01("Nebula", "Zone_cloud");
    public static readonly SectionRef CloudField = SceneWorkspace.Li01("Asteroids", "Zone_cloud");
    public static readonly SectionRef TwinNebula = SceneWorkspace.Li01("Nebula", "Zone_twin");
    public static readonly SectionRef OwnNebula = SceneWorkspace.Li01("Nebula", "Zone_own_cloud");
    public static readonly SectionRef OwnField = SceneWorkspace.Li01("Asteroids", "Zone_own_rocks");

    public static readonly string Li01Text = SceneWorkspace.Li01Text.ReplaceLineEndings("\n")
        .Replace("nickname = Zone_cloud\npos = 0, 0, 0\n",
            "nickname = Zone_cloud\npos = 0, 0, 0\nproperty_flags = 32768\nproperty_fog_color = 10, 20, 30\n") + """

        [zone]
        nickname = Zone_twin
        pos = 20000, 0, 0
        shape = SPHERE
        size = 3000
        property_flags = 32768
        property_fog_color = 1, 1, 1
        [zone]
        nickname = Zone_own_cloud
        pos = 30000, 0, 0
        shape = SPHERE
        size = 4000
        property_flags = 32768
        property_fog_color = 40, 50, 60
        [zone]
        nickname = Zone_own_rocks
        pos = -30000, 0, 0
        shape = SPHERE
        size = 4000
        [Nebula]
        file = solar\nebula\cloud.ini
        zone = Zone_twin
        [Nebula]
        file = mods\act\solar\nebula\own_cloud.ini
        zone = Zone_own_cloud
        [Asteroids]
        file = mods\act\solar\asteroids\own_rocks.ini
        zone = Zone_own_rocks
        """;

    public const string Cloud = """
        [Fog]
        fog_enabled = 1
        distance = 1500
        color = 10, 20, 30
        [NebulaLight]
        ambient = 1, 1, 1
        [NebulaLight]
        ambient = 2, 2, 2
        [Exclusion Zones]
        exclusion = Zone_hole
        fog_far = 100
        zone_shell = solar\x.cmp
        """;

    public const string Rocks = """
        [Field]
        cube_size = 500
        fill_dist = 1250
        [Cube]
        asteroid = rock_a, 0.5, 0, 0, 0, 0, 0
        [AsteroidBillboards]
        count = 10
        start_dist = 600
        fade_dist_percent = 0.3
        shape = puff_b
        size = 20, 40
        [Exclusion Zones]
        exclusion = Zone_hole
        [DynamicAsteroids]
        asteroid = mover
        count = 5
        [LootableZone]
        zone = Zone_hole
        asteroid_loot_container = crate_a
        asteroid_loot_commodity = ore_a
        dynamic_loot_container = crate_a
        dynamic_loot_commodity = ore_a
        asteroid_loot_count = 0, 0
        dynamic_loot_count = 1, 2
        asteroid_loot_difficulty = 20
        dynamic_loot_difficulty = 4
        [LootableZone]
        dynamic_loot_count = 3, 4
        """;

    public const string OwnCloud = """
        [TexturePanels]
        file = solar\shapes.ini
        [Fog]
        fog_enabled = 1
        distance = 2000
        color = 40, 50, 60
        [Exterior]
        shape = puff_a
        shape_weights = 1
        fill_shape = puff_b
        bit_radius = 300
        min_bits = 2
        max_bits = 4
        [NebulaLight]
        ambient = 1, 1, 1
        [NebulaLight]
        ambient = 2, 2, 2
        [Exclusion Zones]
        exclusion = Zone_hole
        """;

    public const string OwnRocks = """
        [TexturePanels]
        file = solar\shapes.ini
        [Field]
        cube_size = 400
        fill_dist = 1000
        [Cube]
        xaxis_rotation = 0, 90, 180, 270
        asteroid = rock_a, 0.5, 0.5, 0.5, 0, 0, 0
        [AsteroidBillboards]
        count = 10
        start_dist = 600
        fade_dist_percent = 0.3
        shape = puff_a
        size = 20, 40
        [Exclusion Zones]
        exclusion = Zone_hole
        """;

    public static TestWorkspace Create()
    {
        var ws = SceneWorkspace.Create(activeFiles: new()
        {
            [@"files\" + OwnCloudPath] = OwnCloud,
            [@"files\" + OwnRocksPath] = OwnRocks,
        });
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni +
                                             "\nasteroids = solar\\asteroidarch.ini\nequipment = equipment\\select_equip.ini\n");
        ws.WriteBase(SceneWorkspace.Li01Path, Li01Text);
        ws.WriteBase(CloudPath, Cloud);
        ws.WriteBase(RocksPath, Rocks);
        ws.WriteBase(@"DATA\SOLAR\asteroidarch.ini", """
            [Asteroid]
            nickname = rock_a
            [Asteroid]
            nickname = rock_b
            [AsteroidMine]
            nickname = mine_a
            [DynamicAsteroid]
            nickname = mover
            [DynamicAsteroid]
            nickname = mover_b
            """);
        ws.WriteBase(@"DATA\EQUIPMENT\select_equip.ini", """
            [Commodity]
            nickname = ore_a
            [Commodity]
            nickname = ore_b
            [LootCrate]
            nickname = crate_a
            [LootCrate]
            nickname = crate_b
            """);
        ws.WriteBase(@"DATA\SOLAR\shapes.ini", """
            [Texture]
            file = solar\shapes.txm
            texture_name = puffs
            shape_name = puff_a
            dim = 0, 0, 1, 1
            shape_name = puff_b
            dim = 0, 0, 1, 1
            """);
        return ws;
    }

    /// <summary>The section types of a file in W, in order.</summary>
    public static List<string> Types(EditSession session, string path) => VolumePlanWorkspace.Types(session, path);

    /// <summary>The lines of the section of a type of a file in W as "key = values", from 0.</summary>
    public static List<string> Lines(EditSession session, string path, string type, int index = 0) =>
        session.WorkingSections(path)!.Where(s => s.Name == type).ElementAt(index)
            .Select(e => $"{e.Name} = {FieldEdit.FormatLine(e.ToArray())}").ToList();

    /// <summary>A change of the values of a section.</summary>
    public static VolumeSectionEdit Set(string section, params (string Key, string? Text)[] values) =>
        new(section) { Values = values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Text)).ToList() };
}

/// <summary>
/// <see cref="VolumePlans.SetSection"/> (content phase C7, step 5). A set changes keys of one section of a volume file and
/// adds the section with the keys that OpenLancer Play needs. A remove keeps the sections that the file needs. One Undo
/// takes each change back.
/// </summary>
public sealed class VolumeSectionPlanTests
{
    private const string CloudPath = SectionWorkspace.CloudPath;
    private const string RocksPath = SectionWorkspace.RocksPath;
    private const string OwnCloudPath = SectionWorkspace.OwnCloudPath;
    private const string OwnRocksPath = SectionWorkspace.OwnRocksPath;
    private static readonly SectionRef OwnNebula = SectionWorkspace.OwnNebula;
    private static readonly SectionRef OwnField = SectionWorkspace.OwnField;

    private static VolumeSectionEdit Set(string section, params (string Key, string? Text)[] values) =>
        SectionWorkspace.Set(section, values);

    /// <summary>
    /// In a whole file of the active mod, a new section goes to its retail place: the inner clouds after the last light
    /// and before the holes, the band after the cube and before the far asteroids. The new section gets each key that
    /// OpenLancer Play needs with the value of the rule data, in the order of the keys. The shapes give one line for each
    /// row and one weights line. One Undo takes the section back.
    /// </summary>
    [Fact]
    public void ANewSectionGoesToItsRetailPlaceWithTheKeysThatPlayNeeds()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var clouds = VolumePlans.SetSection(session, OwnNebula, Set("clouds", ("puff_count", "20")) with
        {
            Shapes = [new ShapeRow("puff_a"), new ShapeRow("puff_b", 2)],
        });
        session.Execute(clouds.Command!);

        Assert.Equal("Set [Clouds] of the nebula of Zone_own_cloud", clouds.Label);
        Assert.Equal(["TexturePanels", "Fog", "Exterior", "NebulaLight", "NebulaLight", "Clouds", "Exclusion Zones"],
            SectionWorkspace.Types(session, OwnCloudPath));
        Assert.Equal(
        [
            "max_distance = 1500", "puff_count = 20", "puff_radius = 50", "puff_colora = 100, 100, 100",
            "puff_colorb = 20, 20, 20", "puff_shape = puff_a", "puff_shape = puff_b", "puff_weights = 1, 2",
            "puff_drift = 0", "near_fade_distance = 50, 100",
        ], SectionWorkspace.Lines(session, OwnCloudPath, "Clouds"));
        Assert.Equal(["max_distance", "puff_radius", "puff_colora", "puff_colorb", "puff_drift", "near_fade_distance"],
            clouds.DefaultsWritten);
        Assert.Equal([OwnNebula], clouds.Changes);
        Assert.Equal([OwnCloudPath], clouds.ChangedFiles);
        Assert.Equal((OwnNebula, OwnCloudPath, OwnNebula), (clouds.Volume, clouds.File, clouds.SelectAfter));
        Assert.False(clouds.NeedsConfirmation);
        Assert.Empty(clouds.Fixes);

        var band = VolumePlans.SetSection(session, OwnField, Set("band", ("shape", "puff_b")));
        session.Execute(band.Command!);
        Assert.Equal(["TexturePanels", "Field", "Cube", "Band", "AsteroidBillboards", "Exclusion Zones"],
            SectionWorkspace.Types(session, OwnRocksPath));
        Assert.Equal(["render_parts = 1", "shape = puff_b", "height = 1000", "fade = 1500, 2500, 100000, 130000"],
            SectionWorkspace.Lines(session, OwnRocksPath, "Band"));
        Assert.Equal(["render_parts", "height", "fade"], band.DefaultsWritten);

        session.Undo();
        session.Undo();
        Assert.Equal(["TexturePanels", "Fog", "Exterior", "NebulaLight", "NebulaLight", "Exclusion Zones"],
            SectionWorkspace.Types(session, OwnCloudPath));
        Assert.DoesNotContain("Band", SectionWorkspace.Types(session, OwnRocksPath));
        Assert.False(session.CanUndo);
    }

    /// <summary>
    /// A new fog gets the fog switch, because OpenLancer Play shows no fog without it. A new section without the line
    /// that makes a key necessary gets no default: the far asteroids without a count need no start distance. A key of the
    /// request wins over the value of the rule data, also a key that the request removes.
    /// </summary>
    [Fact]
    public void ANewSectionGetsOnlyTheKeysThatItNeeds()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.DeleteSection(new SectionRef(OwnCloudPath, new SectionIdentity("Fog", null))));
        session.Execute(VolumePlans.SetSection(session, OwnField, new VolumeSectionEdit("asteroid_billboards")
        {
            Remove = true,
        }).Command!);

        var fog = VolumePlans.SetSection(session, OwnNebula, Set("fog", ("distance", "900")));
        session.Execute(fog.Command!);
        var billboards = VolumePlans.SetSection(session, OwnField, Set("asteroid_billboards", ("shape", "puff_a")));
        session.Execute(billboards.Command!);
        var counted = VolumePlans.SetSection(session, OwnField,
            Set("asteroid_billboards", ("count", "20"), ("size", "5, 10"), ("start_dist", null)));
        session.Execute(counted.Command!);

        Assert.Equal(["fog_enabled = 1", "distance = 900"], SectionWorkspace.Lines(session, OwnCloudPath, "Fog"));
        Assert.Equal(["fog_enabled"], fog.DefaultsWritten);
        Assert.Equal(["TexturePanels", "Fog", "Exterior", "NebulaLight", "NebulaLight", "Exclusion Zones"],
            SectionWorkspace.Types(session, OwnCloudPath));
        Assert.Empty(billboards.DefaultsWritten);
        // The count makes the fade share necessary. The request gives the size and removes the start distance.
        Assert.Equal(["fade_dist_percent"], counted.DefaultsWritten);
        Assert.Equal(["shape = puff_a", "count = 20", "size = 5, 10", "fade_dist_percent = 0.3"],
            SectionWorkspace.Lines(session, OwnRocksPath, "AsteroidBillboards"));
    }

    /// <summary>
    /// In a patch of a lower file, a new section goes at the end of the file. The lower far asteroids name a shape, so
    /// they move after the new texture panels as a delete and a new section, and a fix tells it. The other sections keep
    /// their places. One Undo takes the panels and the move back.
    /// </summary>
    [Fact]
    public void APatchMovesALowerBillboardsSectionAfterNewTexturePanels()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        var before = SectionWorkspace.Types(session, RocksPath);
        var lines = SectionWorkspace.Lines(session, RocksPath, "AsteroidBillboards");

        var plan = VolumePlans.SetSection(session, SectionWorkspace.CloudField,
            new VolumeSectionEdit("texture_panels") { Files = [@"solar\shapes.ini"] });
        session.Execute(plan.Command!);

        Assert.Equal([.. before.Where(t => t != "AsteroidBillboards"), "TexturePanels", "AsteroidBillboards"],
            SectionWorkspace.Types(session, RocksPath));
        Assert.Equal(lines, SectionWorkspace.Lines(session, RocksPath, "AsteroidBillboards"));
        Assert.Equal([@"file = solar\shapes.ini"], SectionWorkspace.Lines(session, RocksPath, "TexturePanels"));
        var fix = Assert.Single(plan.Fixes);
        Assert.Equal(new SectionRef(RocksPath, new SectionIdentity("AsteroidBillboards", null)), fix.Section);
        Assert.Equal("shape", fix.Key);
        Assert.Equal("The edit moved [AsteroidBillboards] after the new [TexturePanels], so that the retail games find its " +
                     "shape.", fix.Text);

        session.Undo();
        Assert.Equal(before, SectionWorkspace.Types(session, RocksPath));
    }

    /// <summary>
    /// The retail games tint the far asteroids while they read them, so a new field section in a patch moves the far
    /// asteroids after it. The cube does not move, because the field does not tint it.
    /// </summary>
    [Fact]
    public void APatchMovesTheSectionsThatTheFieldTintsAfterANewField()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.DeleteSection(new SectionRef(RocksPath, new SectionIdentity("Field", null))));

        var plan = VolumePlans.SetSection(session, SectionWorkspace.CloudField, Set("field", ("cube_size", "800")));
        session.Execute(plan.Command!);

        Assert.Equal(["Cube", "Exclusion Zones", "DynamicAsteroids", "LootableZone", "LootableZone", "Field",
            "AsteroidBillboards"], SectionWorkspace.Types(session, RocksPath));
        var fix = Assert.Single(plan.Fixes);
        Assert.Equal(("count", "The edit moved [AsteroidBillboards] after the new [Field], so that the retail games tint " +
                               "it with the colors of the field."), (fix.Key, fix.Text));
    }

    /// <summary>
    /// A lower band without a shape stays before new texture panels at the end of a patch. When a later set gives the
    /// band its first shape, the band moves after the panels as a delete and a new section, and a fix tells it. A set
    /// that does not give a shape keeps the band at its place. The merge of the patch gives the same order.
    /// </summary>
    [Fact]
    public void ABandThatGetsItsFirstShapeMovesAfterNewTexturePanels()
    {
        using var ws = SectionWorkspace.Create();
        ws.WriteBase(RocksPath, SectionWorkspace.Rocks.Replace("[AsteroidBillboards]",
            "[Band]\nrender_parts = 1\nheight = 1000\nfade = 1500, 2500, 100000, 130000\n[AsteroidBillboards]"));
        var session = ws.Session("act");
        session.Execute(VolumePlans.SetSection(session, SectionWorkspace.CloudField,
            new VolumeSectionEdit("texture_panels") { Files = [@"solar\shapes.ini"] }).Command!);
        var height = VolumePlans.SetSection(session, SectionWorkspace.CloudField, Set("band", ("height", "900")));
        session.Execute(height.Command!);
        Assert.Empty(height.Fixes);
        Assert.Equal(["Field", "Cube", "Band", "Exclusion Zones", "DynamicAsteroids", "LootableZone", "LootableZone",
            "TexturePanels", "AsteroidBillboards"], SectionWorkspace.Types(session, RocksPath));

        var plan = VolumePlans.SetSection(session, SectionWorkspace.CloudField, Set("band", ("shape", "puff_b")));
        session.Execute(plan.Command!);

        List<string> types = ["Field", "Cube", "Exclusion Zones", "DynamicAsteroids", "LootableZone", "LootableZone",
            "TexturePanels", "AsteroidBillboards", "Band"];
        Assert.Equal(types, SectionWorkspace.Types(session, RocksPath));
        Assert.Equal(["render_parts = 1", "height = 900", "fade = 1500, 2500, 100000, 130000", "shape = puff_b"],
            SectionWorkspace.Lines(session, RocksPath, "Band"));
        var fix = Assert.Single(plan.Fixes);
        Assert.Equal((new SectionRef(RocksPath, new SectionIdentity("Band", null)), "shape",
                "The edit moved [Band] after [TexturePanels], so that the retail games find its shape."),
            (fix.Section, fix.Key, fix.Text));
        session.Undo();
        Assert.Equal("Band", SectionWorkspace.Types(session, RocksPath)[2]);
        session.Redo();

        var saved = session.Save();
        Assert.True(saved.Saved, string.Join(", ", saved.Problems));
        Assert.Equal(types, SectionWorkspace.Types(ws.SecondSession("act"), RocksPath));
    }

    /// <summary>
    /// The shapes of the outer cloud give one shape line for each row and the weights line. A section that gets its
    /// first shape also gets the keys that the shapes make necessary. More than 8 shapes refuse, and so do shape lines in
    /// the values and shapes for a section without them.
    /// </summary>
    [Fact]
    public void TheShapeRowsWriteTheShapesAndTheirWeights()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var shapes = VolumePlans.SetSection(session, OwnNebula,
            new VolumeSectionEdit("exterior") { Shapes = [new ShapeRow("puff_b", 3), new ShapeRow("puff_a", 0)] });
        session.Execute(shapes.Command!);
        Assert.Equal(["shape = puff_b", "shape = puff_a", "shape_weights = 3, 0", "fill_shape = puff_b", "bit_radius = 300",
            "min_bits = 2", "max_bits = 4"], SectionWorkspace.Lines(session, OwnCloudPath, "Exterior"));
        Assert.Empty(shapes.DefaultsWritten);

        var none = VolumePlans.SetSection(session, OwnNebula, new VolumeSectionEdit("exterior") { Shapes = [] } with
        {
            Values = [new("bit_radius", null), new("min_bits", null), new("max_bits", null)],
        });
        session.Execute(none.Command!);
        Assert.Equal(["fill_shape = puff_b"], SectionWorkspace.Lines(session, OwnCloudPath, "Exterior"));
        var first = VolumePlans.SetSection(session, OwnNebula,
            new VolumeSectionEdit("exterior") { Shapes = [new ShapeRow("puff_a")] });
        session.Execute(first.Command!);
        Assert.Equal(["bit_radius", "min_bits", "max_bits"], first.DefaultsWritten);
        Assert.Equal(["fill_shape = puff_b", "shape = puff_a", "shape_weights = 1", "bit_radius = 10000", "min_bits = 4",
            "max_bits = 8"], SectionWorkspace.Lines(session, OwnCloudPath, "Exterior"));

        var nine = VolumePlans.SetSection(session, OwnNebula, new VolumeSectionEdit("exterior")
        {
            Shapes = Enumerable.Range(0, 9).Select(_ => new ShapeRow("puff_a")).ToList(),
        });
        Assert.Equal((VolumePlans.ShapesLimit, "The game uses at most 8 shapes. Give 8 rows or fewer."),
            (nine.Refusals[0].Rule, nine.Refusals[0].Message));
        var rows = VolumePlans.SetSection(session, OwnNebula, Set("exterior", ("shape_weights", "1")));
        Assert.Equal((VolumePlans.UseRows, "Give the shapes and their weights in the argument shapes, not in the values."),
            (rows.Refusals[0].Rule, rows.Refusals[0].Message));
        var files = VolumePlans.SetSection(session, OwnNebula, Set("texture_panels", ("file", "a.ini")));
        Assert.Equal(VolumePlans.UseRows, files.Refusals[0].Rule);
        var cube = VolumePlans.SetSection(session, OwnField, Set("cube_rotation", ("asteroid", "rock_a, 0, 0, 0, 0, 0, 0")));
        Assert.Equal("Give the cube asteroids with scene_set_field_asteroids, not in the values.", cube.Refusals[0].Message);
        var fog = VolumePlans.SetSection(session, OwnNebula, new VolumeSectionEdit("fog") { Shapes = [] });
        Assert.Equal(MissionErrors.FieldValue, fog.Refusals[0].Rule);
    }

    /// <summary>
    /// The retail games fill the first puff color from the first color line. So the first color that the plan writes as
    /// a default goes before the second color of the section, not at the end. The shapes go before their weights.
    /// </summary>
    [Fact]
    public void ADefaultFirstPuffColorGoesBeforeTheSecondColor()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(VolumePlans.SetSection(session, OwnNebula, Set("clouds", ("puff_colorb", "9, 9, 9"))).Command!);
        Assert.Equal(["puff_colorb = 9, 9, 9"], SectionWorkspace.Lines(session, OwnCloudPath, "Clouds"));

        var plan = VolumePlans.SetSection(session, OwnNebula, Set("clouds", ("puff_colorb", "1, 2, 3")) with
        {
            Shapes = [new ShapeRow("puff_a")],
        });
        session.Execute(plan.Command!);

        Assert.Contains("puff_colora", plan.DefaultsWritten);
        Assert.Equal(
        [
            "puff_colora = 100, 100, 100", "puff_colorb = 1, 2, 3", "puff_shape = puff_a", "puff_weights = 1",
            "max_distance = 1500", "puff_count = 0", "puff_radius = 50", "puff_drift = 0", "near_fade_distance = 50, 100",
        ], SectionWorkspace.Lines(session, OwnCloudPath, "Clouds"));
    }

    /// <summary>
    /// A remove keeps a section that the file needs, as Unity keeps a component that another component requires: the
    /// fog of a nebula, the field while the cube has asteroids, and the panels while a section names a shape. Each other
    /// section can go. A remove of a section that the file does not have changes nothing.
    /// </summary>
    [Fact]
    public void ARemoveKeepsTheSectionsThatTheFileNeeds()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        VolumeSectionEdit Remove(string id) => new(id) { Remove = true };

        var fog = VolumePlans.SetSection(session, OwnNebula, Remove("fog"));
        var field = VolumePlans.SetSection(session, OwnField, Remove("field"));
        var panels = VolumePlans.SetSection(session, OwnNebula, Remove("texture_panels"));

        Assert.Equal((VolumePlans.FogRequired, "OpenLancer Play drops a nebula without fog, so the fog section cannot go. " +
                                               "Set the fog distance, or set fog_far in the holes."),
            (fog.Refusals[0].Rule, fog.Refusals[0].Message));
        Assert.Equal((VolumePlans.FieldRequired, "The cube asteroids and the far asteroids need the field section. Remove " +
                                                 "them first with scene_set_field_asteroids and scene_set_volume_section."),
            (field.Refusals[0].Rule, field.Refusals[0].Message));
        Assert.Equal((VolumePlans.PanelsRequired, "The section [Exterior] names shapes of the shape files. Remove the " +
                                                  "shapes first."), (panels.Refusals[0].Rule, panels.Refusals[0].Message));

        var exterior = VolumePlans.SetSection(session, OwnNebula, Remove("exterior"));
        session.Execute(exterior.Command!);
        Assert.Equal("Remove [Exterior] of the nebula of Zone_own_cloud", exterior.Label);
        Assert.DoesNotContain("Exterior", SectionWorkspace.Types(session, OwnCloudPath));
        Assert.True(VolumePlans.SetSection(session, OwnNebula, Remove("texture_panels")).CanRun);

        var missing = VolumePlans.SetSection(session, OwnNebula, Remove("clouds"));
        Assert.True(missing.CanRun);
        Assert.Empty(missing.Changes);
        Assert.Equal(["The file DATA\\MODS\\act\\SOLAR\\NEBULA\\own_cloud.ini has no [Clouds] section. The edit did not " +
                      "change the nebula of Zone_own_cloud."], missing.Notes);
        var values = VolumePlans.SetSection(session, OwnNebula, Remove("fog") with { Values = [new("near", "1")] });
        Assert.Equal(MissionErrors.ValueKind, values.Refusals[0].Rule);
    }

    /// <summary>
    /// The index picks one of the two lights of a whole file. An index that the file does not have refuses. A patch
    /// cannot find one of two sections of a type, so a change of a light of the lower cloud file refuses.
    /// </summary>
    [Fact]
    public void TheIndexPicksOneOfTwoLightsOfAWholeFile()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var second = VolumePlans.SetSection(session, OwnNebula, Set("nebula_light", ("ambient", "9, 9, 9")) with { Index = 1 });
        session.Execute(second.Command!);
        var third = VolumePlans.SetSection(session, OwnNebula, Set("nebula_light", ("ambient", "9, 9, 9")) with { Index = 2 });
        var patch = VolumePlans.SetSection(session, SectionWorkspace.CloudNebula, Set("nebula_light", ("ambient", "9, 9, 9")));

        Assert.Equal(["ambient = 1, 1, 1"], SectionWorkspace.Lines(session, OwnCloudPath, "NebulaLight"));
        Assert.Equal(["ambient = 9, 9, 9"], SectionWorkspace.Lines(session, OwnCloudPath, "NebulaLight", 1));
        Assert.Equal((VolumePlans.NoSuchIndex, @"The file DATA\MODS\act\SOLAR\NEBULA\own_cloud.ini has 2 [NebulaLight] " +
                                               "sections. Give an index from 0 to 1."),
            (third.Refusals[0].Rule, third.Refusals[0].Message));
        Assert.Equal((VolumePlans.NotPatchable, @"The file DATA\SOLAR\NEBULA\cloud.ini has 2 [NebulaLight] sections, so a " +
                                                "patch cannot change one. Call scene_make_volume_unique first."),
            (patch.Refusals[0].Rule, patch.Refusals[0].Message));
        Assert.Equal(VolumePlans.NoSuchIndex,
            VolumePlans.SetSection(session, OwnNebula, Set("clouds") with { Index = 1 }).Refusals[0].Rule);
    }

    /// <summary>
    /// A new fog color also sets the nav map color of the zone of the item, in the same Undo step. The cloud file has a
    /// second user, so the plan asks first, and a warning names the zone of the other user, which keeps its color. With
    /// the map color off, the zone keeps its color.
    /// </summary>
    [Fact]
    public void ANewFogColorAlsoSetsTheMapColorOfTheZone()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        var zone = SceneWorkspace.Zone("Zone_cloud");

        var plan = VolumePlans.SetSection(session, SectionWorkspace.CloudNebula,
            Set("fog", ("color", "200, 40, 10"), ("distance", "900")));
        session.Execute(plan.Command!);

        Assert.Equal(["fog_enabled = 1", "distance = 900", "color = 200, 40, 10"],
            SectionWorkspace.Lines(session, CloudPath, "Fog"));
        Assert.Contains("property_fog_color = 200, 40, 10", VolumePlanWorkspace.Lines(session, zone));
        Assert.Equal([SectionWorkspace.CloudNebula, SectionWorkspace.TwinNebula, zone], plan.Changes);
        Assert.True(plan.NeedsConfirmation);
        Assert.Equal("The zone Zone_twin of the other user of the file keeps its nav map color.",
            Assert.Single(plan.Warnings).Message);
        Assert.Contains("property_fog_color = 1, 1, 1", VolumePlanWorkspace.Lines(session, SceneWorkspace.Zone("Zone_twin")));
        session.Undo();
        Assert.Contains("property_fog_color = 10, 20, 30", VolumePlanWorkspace.Lines(session, zone));
        Assert.Equal(["fog_enabled = 1", "distance = 1500", "color = 10, 20, 30"],
            SectionWorkspace.Lines(session, CloudPath, "Fog"));

        var own = VolumePlans.SetSection(session, OwnNebula, Set("fog", ("color", "7, 8, 9")) with { MapColor = false });
        session.Execute(own.Command!);
        Assert.Contains("property_fog_color = 40, 50, 60", VolumePlanWorkspace.Lines(session, SceneWorkspace.Zone("Zone_own_cloud")));
        Assert.Equal([OwnNebula], own.Changes);
        Assert.False(own.NeedsConfirmation);
        Assert.Empty(own.Warnings);
    }

    /// <summary>A set without a change changes nothing. A set of a section of the other kind, an unknown key, a key named
    /// two times and a section that another plan sets refuse, each with its text.</summary>
    [Fact]
    public void EachRefusalOfASectionHasItsText()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var same = VolumePlans.SetSection(session, OwnNebula, Set("fog", ("distance", "2000")));
        Assert.True(same.CanRun);
        Assert.Empty(same.Changes);
        Assert.Empty(same.ChangedFiles);

        var other = VolumePlans.SetSection(session, OwnNebula, Set("band"));
        Assert.Equal((VolumePlans.SectionOfOtherKind, "The section band belongs to an asteroid field. The nebula of " +
                                                      "Zone_own_cloud is a nebula."),
            (other.Refusals[0].Rule, other.Refusals[0].Message));
        var key = VolumePlans.SetSection(session, OwnNebula, Set("fog", ("thickness", "2")));
        Assert.Equal((VolumePlans.KeyUnknown, "The section fog has no key 'thickness'. Its keys are: fog_enabled, near, " +
                                              "distance, color."), (key.Refusals[0].Rule, key.Refusals[0].Message));
        var twice = VolumePlans.SetSection(session, OwnNebula, Set("fog", ("near", "1"), ("NEAR", "2")));
        Assert.Equal(MissionErrors.ValueKind, twice.Refusals[0].Rule);
        var holes = VolumePlans.SetSection(session, OwnNebula, Set("holes"));
        Assert.Equal((MissionErrors.WordNotInSet, "The edit does not set the section 'holes' of the nebula of " +
                                                  "Zone_own_cloud. Use scene_cut_hole and scene_set_hole for the holes. " +
                                                  "Give one of: texture_panels, fog, exterior, nebula_light, clouds, " +
                                                  "background_lightning, dynamic_lightning, lightning."),
            (holes.Refusals[0].Rule, holes.Refusals[0].Message));
        var text = VolumePlans.SetSection(session, OwnNebula, Set("fog", ("near", "1; 2")));
        Assert.Equal(MissionErrors.FieldValue, text.Refusals[0].Rule);
        Assert.Equal(["texture_panels", "field", "cube_rotation", "band", "asteroid_billboards"],
            VolumePlans.SectionIds(VolumeKind.AsteroidField));
    }

    /// <summary>
    /// The lightning bolts have no schema, because only the retail games read them. A set adds the section with the
    /// keys of the rule data, and an unknown key refuses. The result tells that a gap above 0 shows no bolt.
    /// </summary>
    [Fact]
    public void TheLightningBoltsTakeTheKeysOfTheRuleData()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.SetSection(session, OwnNebula, Set("lightning", ("gap", "4"), ("duration", "0.5")));
        session.Execute(plan.Command!);

        Assert.Equal(["gap = 4", "duration = 0.5"], SectionWorkspace.Lines(session, OwnCloudPath, "Lightning"));
        Assert.Equal(["With a gap above 0, the retail games show no lightning bolt. OpenLancer Play does not read " +
                      "[Lightning]."], plan.Notes);
        Assert.Equal(["TexturePanels", "Fog", "Exterior", "NebulaLight", "NebulaLight", "Lightning", "Exclusion Zones"],
            SectionWorkspace.Types(session, OwnCloudPath));
        Assert.Equal(VolumePlans.KeyUnknown,
            VolumePlans.SetSection(session, OwnNebula, Set("lightning", ("width", "4"))).Refusals[0].Rule);
    }
}
