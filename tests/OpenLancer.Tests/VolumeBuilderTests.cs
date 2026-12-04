using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.IO;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Runtime.Scene;
using Xunit;
using Universe = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Tests;

/// <summary>
/// A workspace with the volumes of the Scene tests of content phase C7. Li01 has a nebula with three holes, two
/// asteroid fields that share one file, and a second nebula file that no section names. The game data object of the
/// tests reads the base folder, so it has the shape file and one cube asteroid. The data is invented.
/// </summary>
internal static class VolumeSceneWorkspace
{
    public const string CloudPath = @"DATA\SOLAR\NEBULA\ol01_cloud.ini";
    public const string MistPath = @"DATA\SOLAR\NEBULA\ol01_mist.ini";
    public const string RocksPath = @"DATA\SOLAR\ASTEROIDS\ol01_rocks.ini";
    public const string ShapesPath = @"DATA\SOLAR\ol01_shapes.ini";

    /// <summary>The path of a new nebula file of the active mod, and its <c>file</c> value.</summary>
    public const string NewNebulaPath = @"DATA\MODS\act\SOLAR\NEBULA\ol01_new_cloud.ini";
    public const string NewNebulaValue = @"MODS\act\SOLAR\NEBULA\ol01_new_cloud.ini";

    /// <summary>The path of a new asteroid field file of the active mod, and its <c>file</c> value.</summary>
    public const string NewFieldPath = @"DATA\MODS\act\SOLAR\ASTEROIDS\ol01_new_rocks.ini";
    public const string NewFieldValue = @"MODS\act\SOLAR\ASTEROIDS\ol01_new_rocks.ini";

    /// <summary>The cube asteroid that the game data object of the tests has.</summary>
    public const string Rock = "ol_rock";

    public const string Li01Text = """
        [zone]
        nickname = Zone_Ol01_cloud
        pos = 0, 0, 0
        shape = SPHERE
        size = 5000
        [zone]
        nickname = Zone_Ol01_hole_a
        pos = 1000, 0, 0
        shape = SPHERE
        size = 500
        [zone]
        nickname = Zone_Ol01_hole_b
        pos = -1000, 0, 0
        shape = SPHERE
        size = 400
        [zone]
        nickname = Zone_Ol01_hole_c
        pos = 0, 0, 1000
        shape = SPHERE
        size = 300
        [zone]
        nickname = Zone_Ol01_rocks
        pos = 20000, 0, 0
        shape = SPHERE
        size = 3000
        [zone]
        nickname = Zone_Ol01_stones
        pos = -20000, 0, 0
        shape = SPHERE
        size = 3000
        [Nebula]
        file = solar\nebula\ol01_cloud.ini
        zone = Zone_Ol01_cloud
        [Asteroids]
        file = solar\asteroids\ol01_rocks.ini
        zone = Zone_Ol01_rocks
        [Asteroids]
        file = solar\asteroids\ol01_rocks.ini
        zone = Zone_Ol01_stones
        """;

    /// <summary>A nebula with three holes. The first hole has a wall.</summary>
    public const string CloudText = """
        [TexturePanels]
        file = solar\ol01_shapes.ini
        [Fog]
        fog_enabled = 1
        near = 100
        distance = 1600
        color = 30, 60, 90
        [Exterior]
        shape = ol_puff
        shape_weights = 2
        fill_shape = ol_puff
        min_bits = 2
        max_bits = 6
        bit_radius = 900
        bit_radius_random_variation = 0.2
        move_bit_percent = 0.1
        color = 200, 210, 220
        [Exclusion Zones]
        exclusion = Zone_Ol01_hole_a
        fog_far = 4000
        zone_shell = solar\ol01_shell.3db
        shell_scalar = 1.5
        max_alpha = 0.4
        exclusion_tint = 200, 100, 50
        exclusion = Zone_Ol01_hole_b
        fog_far = 2500
        exclusion = Zone_Ol01_hole_c
        fog_far = 900
        [NebulaLight]
        ambient = 20, 30, 40
        sun_burnthrough_intensity = 0.5
        sun_burnthrough_scaler = 2
        """;

    /// <summary>A nebula without holes and with another fog.</summary>
    public const string MistText = """
        [Fog]
        fog_enabled = 1
        near = 50
        distance = 800
        color = 120, 10, 10
        """;

    /// <summary>A field with cube asteroids, far asteroids, two holes and the loot of the whole field.</summary>
    public const string RocksText = """
        [TexturePanels]
        file = solar\ol01_shapes.ini
        [Field]
        cube_size = 400
        fill_dist = 1200
        empty_cube_frequency = 0.3
        diffuse_color = 200, 190, 180
        [Cube]
        xaxis_rotation = 0, 90, 180, 270
        asteroid = ol_rock, 0.5, 0.25, -0.5, 0, 90, 0
        asteroid = ol_rock, -0.5, 0, 0.5, 45, 0, 0
        [AsteroidBillboards]
        count = 100
        start_dist = 900
        fade_dist_percent = 0.4
        shape = ol_puff
        color_shift = 1, 0.9, 0.8
        size = 40, 80
        [Exclusion Zones]
        exclusion = Zone_Ol01_hole_a
        exclude_billboards = 1
        exclusion = Zone_Ol01_hole_b
        empty_cube_frequency = 0.5
        billboard_count = 10
        [LootableZone]
        dynamic_loot_count = 1, 3
        dynamic_loot_difficulty = 2
        """;

    private const string ShapesText = """
        [Texture]
        file = solar\ol01_shapes.txm
        [Shape]
        name = ol_puff
        x = 0
        y = 0
        w = 1
        h = 1
        """;

    public static readonly SectionRef CloudNebula = Li01("Nebula", "Zone_Ol01_cloud");
    public static readonly SectionRef RocksField = Li01("Asteroids", "Zone_Ol01_rocks");
    public static readonly SectionRef StonesField = Li01("Asteroids", "Zone_Ol01_stones");

    /// <summary>The list workspace with Li01 of this fixture, the volume files and the shape file.</summary>
    public static TestWorkspace Create()
    {
        var ws = ListWorkspace.Create();
        ws.WriteBase(ListWorkspace.Li01Path, Li01Text);
        ws.WriteBase(CloudPath, CloudText);
        ws.WriteBase(MistPath, MistText);
        ws.WriteBase(RocksPath, RocksText);
        ws.WriteBase(ShapesPath, ShapesText);
        ws.WriteBase(@"DATA\SOLAR\ol01_shell.3db", "model");
        return ws;
    }

    public static SectionRef Li01(string type, string? key) => new(ListWorkspace.Li01Path, new SectionIdentity(type, key));

    /// <summary>A game data object with no data, the shape file, the wall model and the cube asteroid
    /// <see cref="Rock"/>. It reads a game folder of its own, because the resource files of the base folder are not
    /// real.</summary>
    public static GameItemDb Items(TestWorkspace ws)
    {
        var folder = Path.Combine(ws.Root, "game");
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
            File.WriteAllText(Path.Combine(folder, path), text);
        }
        Write(Path.Combine("EXE", "freelancer.ini"), "[Freelancer]\ndata path = ..\\data\n");
        Write(Path.Combine("DATA", "SOLAR", "ol01_shapes.ini"), ShapesText);
        Write(Path.Combine("DATA", "SOLAR", "ol01_shell.3db"), "model");
        var items = new GameItemDb(FileSystem.FromPath(folder));
        items.Asteroids.Add(new Asteroid
        {
            Nickname = Rock,
            CRC = FLHash.CreateID(Rock),
            ModelFile = new ResolvedModel { ModelFile = @"DATA\SOLAR\ol_rock.3db", SourcePath = @"solar\ol_rock.3db" },
        });
        return items;
    }

    /// <summary>A system with the fields, the zones, the nebula and the fields of Li01 that the scene builders build
    /// from W, as a load of the data gives them.</summary>
    public static StarSystem System(EditSession session, GameItemDb items)
    {
        var system = SceneBuild.StarSystem(items, SceneBuild.ParseSystem(session, "Li01")!);
        foreach (var section in session.Sections(ListWorkspace.Li01Path).Where(s => s.Id.Type == "zone"))
        {
            var zone = SceneBuild.Zone(session.Parse<Universe.Zone>(section, Universe.Zone.TryParse)!);
            system.Zones.Add(zone);
            system.ZoneDict[zone.Nickname] = zone;
        }
        system.Nebulae.Add((Nebula)Build(session, items, system, CloudNebula));
        system.AsteroidFields.Add((AsteroidField)Build(session, items, system, RocksField));
        system.AsteroidFields.Add((AsteroidField)Build(session, items, system, StonesField));
        return system;
    }

    /// <summary>The item that the builder builds, or a failed test with the problem.</summary>
    public static object Build(EditSession session, GameItemDb items, StarSystem system, SectionRef section)
    {
        var result = VolumeBuilder.Build(session, items, system, section, shown: true);
        Assert.True(result.Item != null, result.Problem);
        return result.Item!;
    }

    /// <summary>The nebula that the engine builds from a text, with the zone and the file of a <c>[Nebula]</c>
    /// section.</summary>
    public static Nebula EngineNebula(GameItemDb items, StarSystem system, string text, string zone, string file)
    {
        var parsed = new Universe.Nebula();
        parsed.ParseIni(Stream(text), "test.ini");
        parsed.ZoneName = zone;
        parsed.IniFile = file;
        return items.GetNebula(system, parsed);
    }

    /// <summary>The field that the engine builds from a text, with the zone and the file of an <c>[Asteroids]</c>
    /// section.</summary>
    public static AsteroidField EngineField(GameItemDb items, StarSystem system, string text, string zone, string file)
    {
        var parsed = new Universe.AsteroidField();
        parsed.ParseIni(Stream(text), "test.ini");
        parsed.ZoneName = zone;
        parsed.IniFile = file;
        return items.GetAsteroidField(system, parsed)!;
    }

    private static MemoryStream Stream(string text) => new(Encoding.UTF8.GetBytes(text));
}

/// <summary>
/// <see cref="VolumeBuilder"/> (content phase C7, step 2): the builder writes the file of a volume in W to text, parses
/// it with the generated parser of the engine and builds the item with the engine. The result equals the item that the
/// engine builds from the same text. A file that the builder cannot build gives a problem, never an exception. The
/// engine logs a missing file, so the class runs in the collection of the tests that capture the engine log.
/// </summary>
[Collection(nameof(EngineLogCollection))]
public sealed class VolumeBuilderTests
{
    [Fact]
    public void ANewNebulaFileWithThreeHolesBuildsAsTheEngineBuildsItsText()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        var items = VolumeSceneWorkspace.Items(ws);
        var system = VolumeSceneWorkspace.System(session, items);
        session.Execute(EditCommand.NewFile(VolumeSceneWorkspace.NewNebulaPath,
            ContentPathsTests.Sections(VolumeSceneWorkspace.CloudText.Replace("30, 60, 90", "5, 6, 7"))));
        session.Execute(EditCommand.SetLinesFromText(VolumeSceneWorkspace.CloudNebula, "file",
            [VolumeSceneWorkspace.NewNebulaValue]));

        var built = (Nebula)VolumeSceneWorkspace.Build(session, items, system, VolumeSceneWorkspace.CloudNebula);

        var expected = VolumeSceneWorkspace.EngineNebula(items, system,
            VolumeSceneWorkspace.CloudText.Replace("30, 60, 90", "5, 6, 7"), "Zone_Ol01_cloud",
            VolumeSceneWorkspace.NewNebulaValue);
        VolumeAssert.Same(expected, built);
        Assert.Equal(VolumeSceneWorkspace.NewNebulaValue, built.SourceFile);
        Assert.Equal(["Zone_Ol01_hole_a", "Zone_Ol01_hole_b", "Zone_Ol01_hole_c"],
            built.ExclusionZones!.Select(e => e.Zone!.Nickname));
        Assert.All(built.ExclusionZones!, e => Assert.Same(system.ZoneDict[e.Zone!.Nickname], e.Zone));
        Assert.Same(system.ZoneDict["Zone_Ol01_cloud"], built.Zone);
        Assert.Equal((5 / 255f, 6 / 255f, 7 / 255f), (built.FogColor.R, built.FogColor.G, built.FogColor.B));
        Assert.NotNull(built.ExclusionZones![0].Shell!.ModelFile);
        Assert.Single(built.TexturePanels);
    }

    [Fact]
    public void ANewFieldFileBuildsAsTheEngineBuildsItsText()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        var items = VolumeSceneWorkspace.Items(ws);
        var system = VolumeSceneWorkspace.System(session, items);
        var text = VolumeSceneWorkspace.RocksText.Replace("cube_size = 400", "cube_size = 700");
        session.Execute(EditCommand.NewFile(VolumeSceneWorkspace.NewFieldPath, ContentPathsTests.Sections(text)));
        session.Execute(EditCommand.SetLinesFromText(VolumeSceneWorkspace.RocksField, "file",
            [VolumeSceneWorkspace.NewFieldValue]));

        var built = (AsteroidField)VolumeSceneWorkspace.Build(session, items, system, VolumeSceneWorkspace.RocksField);

        VolumeAssert.Same(VolumeSceneWorkspace.EngineField(items, system, text, "Zone_Ol01_rocks",
            VolumeSceneWorkspace.NewFieldValue), built);
        Assert.Equal(700, built.CubeSize);
        Assert.Equal(2, built.Cube!.Count);
        Assert.All(built.Cube, a => Assert.Same(items.Asteroids.Get(VolumeSceneWorkspace.Rock), a.Archetype));
        Assert.Equal(["Zone_Ol01_hole_a", "Zone_Ol01_hole_b"], built.ExclusionZones.Select(e => e.Zone!.Nickname));
        Assert.Equal((100, 10), (built.BillboardCount, built.ExclusionZones[1].BillboardCount));
        Assert.NotNull(built.FieldLoot);
    }

    /// <summary>W of a lower file is the lower file with the edits of the active mod. The builder reads that text, not
    /// the patch text of the save.</summary>
    [Fact]
    public void APatchedLowerFileBuildsWithItsEdits()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        var items = VolumeSceneWorkspace.Items(ws);
        var system = VolumeSceneWorkspace.System(session, items);
        session.Execute(EditCommand.SetLinesFromText(new SectionRef(VolumeSceneWorkspace.CloudPath,
            new SectionIdentity("Fog", null)), "color", ["200, 40, 10"]));
        session.Execute(EditCommand.SetLinesFromText(new SectionRef(VolumeSceneWorkspace.RocksPath,
            new SectionIdentity("Field", null)), "fill_dist", ["2500"]));

        var nebula = (Nebula)VolumeSceneWorkspace.Build(session, items, system, VolumeSceneWorkspace.CloudNebula);
        var field = (AsteroidField)VolumeSceneWorkspace.Build(session, items, system, VolumeSceneWorkspace.RocksField);

        VolumeAssert.Same(VolumeSceneWorkspace.EngineNebula(items, system,
            VolumeSceneWorkspace.CloudText.Replace("30, 60, 90", "200, 40, 10"), "Zone_Ol01_cloud",
            @"solar\nebula\ol01_cloud.ini"), nebula);
        VolumeAssert.Same(VolumeSceneWorkspace.EngineField(items, system,
            VolumeSceneWorkspace.RocksText.Replace("fill_dist = 1200", "fill_dist = 2500"), "Zone_Ol01_rocks",
            @"solar\asteroids\ol01_rocks.ini"), field);
        Assert.Equal(3, nebula.ExclusionZones!.Count);
        Assert.Equal(2500, field.FillDist);
    }

    /// <summary>A file that the engine cannot build, a check error of a changed line, a zone or a file that does not
    /// exist, a shape file and a cube asteroid that the loaded data does not have: each gives a problem with the key of
    /// the volume section that it is about, and no exception.</summary>
    [Fact]
    public void AVolumeThatTheEngineCannotBuildGivesAProblem()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        var items = VolumeSceneWorkspace.Items(ws);
        var system = VolumeSceneWorkspace.System(session, items);
        var cloud = VolumeSceneWorkspace.CloudNebula;
        var fog = new SectionRef(VolumeSceneWorkspace.CloudPath, new SectionIdentity("Fog", null));
        VolumeBuild Build(SectionRef section) => VolumeBuilder.Build(session, items, system, section, shown: true);
        void AssertProblem(SectionRef section, string? key, string end)
        {
            var result = Build(section);
            Assert.Null(result.Item);
            Assert.Equal(key, result.Key);
            Assert.EndsWith(end, result.Problem);
        }

        session.Execute(EditCommand.SetLinesFromText(fog, "color", ["abc"]));
        AssertProblem(cloud, "file", "Correct the error of 'color' of [Fog] in the file solar\\nebula\\ol01_cloud.ini first.");
        Assert.StartsWith("The Scene shows the last valid state of this nebula.", Build(cloud).Problem);
        Assert.Equal("The Scene does not show this new nebula yet. Correct the error of 'color' of [Fog] in the file " +
                     "solar\\nebula\\ol01_cloud.ini first.",
            VolumeBuilder.Build(session, items, system, cloud, shown: false).Problem);
        session.Undo();

        // A nebula file without [Fog]: the engine reads the fog without a check.
        session.Execute(EditCommand.DeleteSection(fog));
        AssertProblem(cloud, "file", "has no [Fog] section. The engine needs it.");
        session.Undo();

        session.Execute(EditCommand.SetLinesFromText(cloud, "file", [@"solar\nebula\ol01_none.ini"]));
        AssertProblem(cloud, "file", "because the file solar\\nebula\\ol01_none.ini does not exist.");
        session.Undo();

        session.Execute(EditCommand.Rename(VolumeSceneWorkspace.RocksField, "Zone_Ol01_none"));
        AssertProblem(VolumeSceneWorkspace.Li01("Asteroids", "Zone_Ol01_none"), "zone",
            "because the system has no zone Zone_Ol01_none.");
        session.Undo();

        // The renderer would stop on a cube asteroid without a model.
        var cube = new SectionRef(VolumeSceneWorkspace.RocksPath, new SectionIdentity("Cube", null));
        session.Execute(EditCommand.SetLinesFromText(cube, "asteroid", ["ol_none, 0, 0, 0, 0, 0, 0"]));
        AssertProblem(VolumeSceneWorkspace.RocksField, "file", "has no model of the asteroid ol_none.");
        session.Undo();

        // A new shape file of the active mod is in W and not in the loaded data, so it waits for the reload.
        session.Execute(EditCommand.NewFile(@"DATA\MODS\act\SOLAR\ol01_new_shapes.ini",
            ContentPathsTests.Sections("[Texture]\nfile = solar\\ol01_shapes.txm\n")));
        var panels = new SectionRef(VolumeSceneWorkspace.CloudPath, new SectionIdentity("TexturePanels", null));
        session.Execute(EditCommand.SetLinesFromText(panels, "file", [@"MODS\act\SOLAR\ol01_new_shapes.ini"]));
        AssertProblem(cloud, "file", "after the save and the game data reload.");
        session.Execute(EditCommand.SetLinesFromText(panels, "file", [@"solar\ol01_none.ini"]));
        AssertProblem(cloud, "file", "because its shape file solar\\ol01_none.ini does not exist.");
    }

    /// <summary>A check error in a section of a file of the base game that the active mod does not change does not stop
    /// the build. The engine ignores a line with too few values, and the Scene shows the volume as the game does.</summary>
    [Fact]
    public void AnErrorOfAnUnchangedLowerSectionDoesNotStopTheBuild()
    {
        using var ws = VolumeSceneWorkspace.Create();
        ws.WriteBase(VolumeSceneWorkspace.CloudPath,
            VolumeSceneWorkspace.CloudText.Replace("ambient = 20, 30, 40", "ambient = 20, 30"));
        var session = ws.Session("act");
        var items = VolumeSceneWorkspace.Items(ws);
        var system = VolumeSceneWorkspace.System(session, items);
        var light = new SectionRef(VolumeSceneWorkspace.CloudPath, new SectionIdentity("NebulaLight", null));
        Assert.Contains(session.Check(light), p => p.Severity == DiagnosticSeverity.Error && p.Key == "ambient");
        Assert.False(session.Get(light)!.IsChanged);

        var result = VolumeBuilder.Build(session, items, system, VolumeSceneWorkspace.CloudNebula, shown: true);

        Assert.True(result.Item != null, result.Problem);
        Assert.Equal(new Vector2(100, 1600), ((Nebula)result.Item).FogRange);
    }

    /// <summary>The copy into a scene nebula takes each field. A new upstream field fails this test until the copy
    /// covers it.</summary>
    [Fact]
    public void CopyNebulaCopiesEachField() =>
        AssertCopiesEachField(new Nebula { SourceFile = "" }, new Nebula { SourceFile = "" }, VolumeBuilder.CopyNebula);

    /// <summary>The copy into a scene field takes each field. A new upstream field fails this test until the copy
    /// covers it.</summary>
    [Fact]
    public void CopyFieldCopiesEachField() =>
        AssertCopiesEachField(new AsteroidField { SourceFile = "" }, new AsteroidField { SourceFile = "" },
            VolumeBuilder.CopyField);

    private static void AssertCopiesEachField<T>(T built, T scene, Action<T, T> copy)
    {
        var fields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance);
        foreach (var field in fields)
            field.SetValue(built, Distinct(field.FieldType));

        copy(built, scene);

        foreach (var field in fields)
            Assert.True(Equals(field.GetValue(built), field.GetValue(scene)), field.Name);
    }

    /// <summary>A value of a field type that is not its default: a new object for a reference type. A new field type
    /// throws, so the test names the field that needs a rule.</summary>
    private static object Distinct(Type type) =>
        Nullable.GetUnderlyingType(type) is { } inner ? Distinct(inner)
        : type == typeof(string) ? "x"
        : type == typeof(bool) ? true
        : type == typeof(int) ? 7
        : type == typeof(float) ? 7f
        : type == typeof(Vector2) ? new Vector2(1, 2)
        : type == typeof(Color3f) ? new Color3f(0.1f, 0.2f, 0.3f)
        : type == typeof(Color4) ? new Color4(0.1f, 0.2f, 0.3f, 0.4f)
        : type.IsEnum ? Enum.ToObject(type, 1)
        : !type.IsValueType ? type.GetConstructor(Type.EmptyTypes) is { } constructor ? constructor.Invoke(null)
            : RuntimeHelpers.GetUninitializedObject(type)
        : throw new NotSupportedException($"No value for {type.Name}.");
}
