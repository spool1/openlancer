using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>A data set with a nebula and an asteroid field in Li01 for the volume checks. The data is
/// invented.</summary>
internal static class VolumeWorkspace
{
    public const string CloudPath = @"DATA\SOLAR\NEBULA\cloud.ini";
    public const string RocksPath = @"DATA\SOLAR\ASTEROIDS\rocks.ini";
    public const string AsteroidsPath = @"DATA\SOLAR\asteroidarch.ini";
    public static readonly SectionRef Nebula = ListWorkspace.Li01Section("Nebula", "Zone_neb");
    public static readonly SectionRef Asteroids = ListWorkspace.Li01Section("Asteroids", "Zone_rocks");

    /// <summary>The zones of the volumes and their holes, and the two volume sections.</summary>
    public const string Li01Volumes = """

        [Zone]
        nickname = Zone_neb
        pos = 0, 0, 0
        shape = SPHERE
        size = 10000
        [Zone]
        nickname = Zone_hole
        pos = 1000, 0, 0
        shape = SPHERE
        size = 500
        edge_fraction = 0.2
        [Zone]
        nickname = Zone_rocks
        pos = 50000, 0, 0
        shape = ELLIPSOID
        size = 8000, 2000, 8000
        [Zone]
        nickname = Zone_rock_hole
        pos = 50000, 0, 0
        shape = BOX
        size = 1000, 1000, 1000
        [Nebula]
        file = solar\nebula\cloud.ini
        zone = Zone_neb
        [Asteroids]
        file = solar\asteroids\rocks.ini
        zone = Zone_rocks
        """;

    /// <summary>A nebula file without a problem of the volume checks.</summary>
    public const string Cloud = """
        [TexturePanels]
        file = solar\nebula\shapes.ini
        [Fog]
        fog_enabled = 1
        near = 100
        distance = 2000
        color = 10, 7, 30
        [Exterior]
        shape = puff_a
        shape = puff_b
        shape_weights = 1, 1
        min_bits = 4
        max_bits = 6
        bit_radius = 300
        [Clouds]
        max_distance = 1500
        puff_count = 20
        puff_radius = 100
        puff_colora = 100, 100, 100
        puff_colorb = 50, 50, 50
        puff_shape = puff_a
        puff_weights = 1
        puff_drift = 0.1
        near_fade_distance = 50, 100
        [Exclusion Zones]
        exclusion = Zone_hole
        fog_far = 500
        """;

    /// <summary>An asteroid field file without a problem of the volume checks.</summary>
    public const string Rocks = """
        [TexturePanels]
        file = solar\nebula\shapes.ini
        [Field]
        cube_size = 400
        fill_dist = 1000
        [Cube]
        asteroid = rock_a, 0.1, 0.1, 0.1, 0, 0, 0
        [Band]
        render_parts = 4
        shape = puff_a
        height = 1000
        fade = 1500, 2500, 100000, 130000
        [AsteroidBillboards]
        count = 100
        start_dist = 600
        fade_dist_percent = 0.3
        shape = puff_b
        size = 20, 40
        [DynamicAsteroids]
        asteroid = mover
        count = 5
        [LootableZone]
        dynamic_loot_count = 1, 3
        dynamic_loot_difficulty = 4
        [Exclusion Zones]
        exclusion = Zone_rock_hole
        """;

    /// <summary>A workspace with the volumes of Li01 in the base folder.</summary>
    /// <param name="cloud">The text of the nebula file, or null for <see cref="Cloud"/>.</param>
    /// <param name="rocks">The text of the field file, or null for <see cref="Rocks"/>.</param>
    /// <param name="li01">The volume part of Li01, or null for <see cref="Li01Volumes"/>.</param>
    public static TestWorkspace Create(string? cloud = null, string? rocks = null, string? li01 = null,
        Dictionary<string, string>? activeFiles = null)
    {
        var ws = ListWorkspace.Create(activeFiles: activeFiles);
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni + "\nasteroids = solar\\asteroidarch.ini\n");
        ws.WriteBase(ListWorkspace.Li01Path, ListWorkspace.Li01Text + (li01 ?? Li01Volumes));
        ws.WriteBase(AsteroidsPath, """
            [Asteroid]
            nickname = rock_a
            DA_archetype = solar\asteroids\rock_a.3db
            [DynamicAsteroid]
            nickname = mover
            DA_archetype = solar\asteroids\mover.3db
            """);
        ws.WriteBase(@"DATA\SOLAR\NEBULA\shapes.ini", """
            [Texture]
            file = solar\nebula\shapes.txm
            texture_name = puffs
            shape_name = puff_a
            dim = 0, 0, 1, 1
            shape_name = puff_b
            dim = 0, 0, 1, 1
            """);
        ws.WriteBase(CloudPath, cloud ?? Cloud);
        ws.WriteBase(RocksPath, rocks ?? Rocks);
        return ws;
    }

    /// <summary>A section of a volume file without a key.</summary>
    public static SectionRef File(string path, string type) => new(path, new SectionIdentity(type, null));

    /// <summary>The volume problems of each volume section and each section of the two files, also of the base game,
    /// without repeats.</summary>
    public static List<Diagnostic> All(EditSession session) =>
        new[] { Nebula, Asteroids }.Concat(session.Sections(CloudPath)).Concat(session.Sections(RocksPath))
            .Where(s => session.Get(s) != null)
            .SelectMany(s => VolumeChecks.Check(session, s, onlyActiveMod: false)).Distinct().ToList();
}

/// <summary>
/// The save checks of the nebulae and the asteroid fields (content phase C6): one fixture for each check, the severity
/// of a problem of the base game, the place of the layer in the save gate, and the links of the problems. The data is
/// invented.
/// </summary>
public sealed class VolumeChecksTests
{
    private static readonly SectionRef Field = VolumeWorkspace.File(VolumeWorkspace.RocksPath, "Field");

    /// <summary>The messages of the volume problems of a data set whose files have the texts.</summary>
    private static List<Diagnostic> Problems(string? cloud = null, string? rocks = null, string? li01 = null)
    {
        using var ws = VolumeWorkspace.Create(cloud, rocks, li01);
        return VolumeWorkspace.All(ws.Session("act"));
    }

    /// <summary>The one problem whose message holds a text.</summary>
    private static Diagnostic One(IEnumerable<Diagnostic> problems, string text) =>
        Assert.Single(problems, p => p.Message.Contains(text, StringComparison.Ordinal));

    private static string Li01With(string from, string to)
    {
        Assert.Contains(from, VolumeWorkspace.Li01Volumes);
        return VolumeWorkspace.Li01Volumes.Replace(from, to);
    }

    private static string CloudWith(string from, string to)
    {
        Assert.Contains(from, VolumeWorkspace.Cloud);
        return VolumeWorkspace.Cloud.Replace(from, to);
    }

    private static string RocksWith(string from, string to)
    {
        Assert.Contains(from, VolumeWorkspace.Rocks);
        return VolumeWorkspace.Rocks.Replace(from, to);
    }

    /// <summary>The data set has no volume problem. A mod that changes no volume file and no volume section gets no
    /// problem of the save.</summary>
    [Fact]
    public void TheDataSetHasNoProblemAndAnotherEditGivesNone()
    {
        using var ws = VolumeWorkspace.Create();
        var session = ws.Session("act");

        Assert.Empty(VolumeWorkspace.All(session));
        session.Execute(EditCommand.SetLinesFromText(ListWorkspace.Li01("Li01_01"), "pos", ["5, 5, 5"]));
        Assert.Empty(session.SaveProblems());
        Assert.Empty(VolumeChecks.SaveErrors(session));
    }

    /// <summary>The list rule of a cube asteroid gives the error of an asteroid that the data does not have. The game
    /// crashes when it draws the field.</summary>
    [Fact]
    public void ACubeAsteroidThatTheDataDoesNotHaveStopsTheSave()
    {
        using var ws = VolumeWorkspace.Create();
        var session = ws.Session("act");
        var cube = VolumeWorkspace.File(VolumeWorkspace.RocksPath, "Cube");
        session.Execute(EditCommand.SetLinesFromText(cube, "asteroid", ["rock_missing, 0, 0, 0, 0, 0, 0"]));

        var error = Assert.Single(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal((cube, "asteroid"), (error.Target, error.Key));
        Assert.Contains("crashes", error.Message);
    }

    /// <summary>A cube size below 1 of the active mod stops the save. The same value of the base game is a warning in
    /// the checks of the section, and the save continues.</summary>
    [Fact]
    public void ACubeSizeBelowOneOfTheActiveModStopsTheSave()
    {
        using var ws = VolumeWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.SetLinesFromText(Field, "cube_size", ["0.5"]));

        var error = One(session.SaveProblems(), "The cube size 0.5 is below 1.");
        Assert.Equal((DiagnosticSeverity.Error, Field, "cube_size"), (error.Severity, error.Target, error.Key));
        Assert.False(session.Save().Saved);

        using var lower = VolumeWorkspace.Create(rocks: RocksWith("cube_size = 400", "cube_size = 0"));
        var other = lower.Session("act");
        other.Execute(EditCommand.SetLinesFromText(Field, "fill_dist", ["1200"]));
        Assert.DoesNotContain(other.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal(DiagnosticSeverity.Warning, One(VolumeChecks.Check(other, Field), "The cube size 0 is below 1.").Severity);
    }

    /// <summary>A zone name with more than 63 characters in a volume section of the active mod stops the
    /// save.</summary>
    [Fact]
    public void AZoneNameOfMoreThan63CharactersStopsTheSave()
    {
        var name = "Zone_" + new string('x', 59);
        using var ws = VolumeWorkspace.Create(li01: VolumeWorkspace.Li01Volumes +
            $"\n[Zone]\nnickname = {name}\npos = 0, 0, 0\nshape = SPHERE\nsize = 100\n");
        var session = ws.Session("act");
        session.Execute(EditCommand.Rename(VolumeWorkspace.Nebula, name));

        var error = One(session.SaveProblems(), $"The zone name '{name}' has 64 characters.");
        Assert.Equal((DiagnosticSeverity.Error, "zone"), (error.Severity, error.Key));
        Assert.Equal(ListWorkspace.Li01Section("Nebula", name), error.Target);
    }

    /// <summary>A section that names a shape before <c>[TexturePanels]</c> gives a warning.</summary>
    [Fact]
    public void AShapeSectionBeforeTheShapeFilesGivesAWarning()
    {
        var cloud = "[Exterior]\nshape = puff_a\nshape_weights = 1\nmin_bits = 1\nmax_bits = 2\nbit_radius = 3\n" +
                    CloudWith("[Exterior]\nshape = puff_a\nshape = puff_b\nshape_weights = 1, 1\nmin_bits = 4\nmax_bits = 6\nbit_radius = 300\n", "");
        var warning = One(Problems(cloud), "[Exterior] comes before [TexturePanels].");
        Assert.Equal((DiagnosticSeverity.Warning, "shape"), (warning.Severity, warning.Key));
        Assert.Equal(VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Exterior"), warning.Target);
    }

    /// <summary>A section that names a shape in a file without <c>[TexturePanels]</c> gives a warning for each such
    /// section. A file without shapes needs no <c>[TexturePanels]</c>.</summary>
    [Fact]
    public void AShapeSectionInAFileWithoutShapeFilesGivesAWarning()
    {
        var problems = Problems(rocks: RocksWith("[TexturePanels]\nfile = solar\\nebula\\shapes.ini\n", ""));

        var band = One(problems, "[Band] names a shape, but the file has no [TexturePanels].");
        Assert.Equal("[Band] names a shape, but the file has no [TexturePanels]. The retail games find no shape for it, so " +
                     "they draw nothing for it. Add [TexturePanels] with a shape file before [Band].", band.Message);
        Assert.Equal((DiagnosticSeverity.Warning, "shape"), (band.Severity, band.Key));
        Assert.Equal(VolumeWorkspace.File(VolumeWorkspace.RocksPath, "Band"), band.Target);
        One(problems, "[AsteroidBillboards] names a shape, but the file has no [TexturePanels].");

        var plain = RocksWith("[TexturePanels]\nfile = solar\\nebula\\shapes.ini\n", "")
            .Replace("shape = puff_a\n", "").Replace("shape = puff_b\n", "");
        Assert.DoesNotContain(Problems(rocks: plain), p => p.Message.Contains("[TexturePanels]", StringComparison.Ordinal));
    }

    /// <summary><c>[Field]</c> after the band gives a warning on <c>[Field]</c>.</summary>
    [Fact]
    public void TheFieldAfterTheBandGivesAWarning()
    {
        var rocks = RocksWith("[Field]\ncube_size = 400\nfill_dist = 1000\n", "") + "\n[Field]\ncube_size = 400\nfill_dist = 1000\n";
        var problems = Problems(rocks: rocks);
        Assert.Equal(Field, One(problems, "[Field] comes after [Band].").Target);
        One(problems, "[Field] comes after [AsteroidBillboards].");
    }

    /// <summary>A missing key that OpenLancer Play needs, and a line with too few values, give warnings.</summary>
    [Fact]
    public void AKeyThatPlayNeedsGivesAWarningWhenItIsMissing()
    {
        var problems = Problems(CloudWith("max_bits = 6\n", ""), RocksWith("fade = 1500, 2500, 100000, 130000", "fade = 1500, 2500"));
        var bits = One(problems, "[Exterior] has no 'max_bits'.");
        Assert.Contains("OpenLancer Play drops this nebula. The retail games use 8.", bits.Message);
        var fade = One(problems, "'fade' of [Band] has 2 values, and OpenLancer Play needs 4.");
        Assert.Equal("fade", fade.Key);
        // A clouds section without puff shapes needs no puff keys.
        Assert.Empty(Problems(CloudWith("puff_shape = puff_a\npuff_weights = 1\npuff_drift = 0.1\n", "")));
        One(Problems(CloudWith("puff_drift = 0.1\n", "")), "The retail games use 0.");
    }

    /// <summary>A nebula file without <c>[Fog]</c> gives a warning on the nebula.</summary>
    [Fact]
    public void ANebulaFileWithoutFogGivesAWarning()
    {
        var warning = One(Problems(CloudWith("[Fog]\nfog_enabled = 1\nnear = 100\ndistance = 2000\ncolor = 10, 7, 30\n", "")),
            "has no [Fog]. OpenLancer Play drops this nebula.");
        Assert.Equal((VolumeWorkspace.Nebula, "file"), (warning.Target, warning.Key));
    }

    /// <summary>More than 8 shapes give a warning, and so do too few weights or no weights.</summary>
    [Fact]
    public void TheShapesAndTheirWeightsGiveWarnings()
    {
        var nine = string.Concat(Enumerable.Repeat("shape = puff_a\n", 9));
        One(Problems(CloudWith("shape = puff_a\nshape = puff_b\nshape_weights = 1, 1\n", nine + "shape_weights = 1, 1, 1, 1, 1, 1, 1, 1, 1\n")),
            "[Exterior] has 9 shape lines. The retail games use the first 8");
        One(Problems(CloudWith("puff_weights = 1\n", "puff_shape = puff_b\npuff_weights = 1\n")),
            "[Clouds] has 1 weight for 2 shapes.");
        var none = One(Problems(CloudWith("shape_weights = 1, 1\n", "")), "[Exterior] has no shape_weights line.");
        Assert.Equal("shape", none.Key);
    }

    /// <summary>A nebula hole that is not a sphere, a hole without an edge fraction, and a hole whose center is not
    /// deep in the nebula give warnings on the holes of the file.</summary>
    [Fact]
    public void TheZonesOfTheNebulaHolesGiveWarnings()
    {
        var holes = VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Exclusion Zones");
        var box = One(Problems(li01: Li01With("size = 500\n", "size = 500, 500, 500\n").Replace(
            "nickname = Zone_hole\npos = 1000, 0, 0\nshape = SPHERE", "nickname = Zone_hole\npos = 1000, 0, 0\nshape = BOX")),
            "The hole 'Zone_hole' is a box.");
        Assert.Equal((holes, "exclusion", 0), (box.Target, box.Key, box.EntryIndex));
        One(Problems(li01: Li01With("edge_fraction = 0.2\n", "")), "The hole 'Zone_hole' has no edge fraction.");

        var band = Li01With("size = 10000\n", "size = 10000\nedge_fraction = 0.2\n");
        One(Problems(li01: band.Replace("pos = 1000, 0, 0", "pos = 9500, 0, 0")),
            "The center of the hole 'Zone_hole' is in the fade band of the nebula.");
        One(Problems(li01: band.Replace("pos = 1000, 0, 0", "pos = 20000, 0, 0")),
            "The center of the hole 'Zone_hole' is outside the nebula. The retail games skip this hole.");
    }

    /// <summary>Two holes with one wall model and other wall values give a warning on the first hole.</summary>
    [Fact]
    public void TwoHolesWithOneWallAndOtherValuesGiveAWarning()
    {
        var li01 = VolumeWorkspace.Li01Volumes + "\n[Zone]\nnickname = Zone_hole2\npos = -1000, 0, 0\nshape = SPHERE\nsize = 400\nedge_fraction = 0.2\n";
        var cloud = CloudWith("fog_far = 500", "fog_far = 500\nzone_shell = solar\\nebula\\wall.3db\nmax_alpha = 0.5\n" +
                                                 "exclusion = Zone_hole2\nzone_shell = solar\\nebula\\wall.3db\nmax_alpha = 0.9\n");
        var warning = One(Problems(cloud, li01: li01), "The holes 'Zone_hole' and 'Zone_hole2' use the wall solar\\nebula\\wall.3db");
        Assert.Equal(("zone_shell", 2), (warning.Key, warning.EntryIndex));
        Assert.Empty(Problems(cloud.Replace("max_alpha = 0.9", "max_alpha = 0.5"), li01: li01));
    }

    /// <summary>
    /// A wall value without a wall model before it in its hole gives a warning on its line. The retail games give the
    /// value to the wall model of the last earlier zone_shell line, or ignore it without one. A hole with its wall model
    /// before its wall values gives no warning.
    /// </summary>
    [Fact]
    public void AWallValueWithoutAWallModelBeforeItGivesAWarning()
    {
        var li01 = VolumeWorkspace.Li01Volumes + "\n[Zone]\nnickname = Zone_hole2\npos = -1000, 0, 0\nshape = SPHERE\nsize = 400\nedge_fraction = 0.2\n";
        var none = One(Problems(CloudWith("fog_far = 500", "fog_far = 500\nzone_shell = solar\\nebula\\wall.3db\n" +
                                                          "exclusion = Zone_hole2\nmax_alpha = 0.5\n"), li01: li01),
            "The hole 'Zone_hole2' has max_alpha but no wall model. The retail games give the value to the wall " +
            "solar\\nebula\\wall.3db of the hole 'Zone_hole'. OpenLancer Play ignores it. Add a zone_shell line before " +
            "max_alpha, or remove max_alpha.");
        Assert.Equal((VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Exclusion Zones"), "max_alpha", 4),
            (none.Target, none.Key, none.EntryIndex));
        Assert.Equal(DiagnosticSeverity.Warning, none.Severity);
        One(Problems(CloudWith("fog_far = 500", "fog_far = 500\nexclusion_tint = 1, 2, 3\nzone_shell = solar\\nebula\\wall.3db\n")),
            "The hole 'Zone_hole' has exclusion_tint before its wall model. The retail games ignore the value. OpenLancer " +
            "Play gives it to the wall of this hole. Move exclusion_tint after zone_shell.");
        Assert.Empty(Problems(CloudWith("fog_far = 500", "fog_far = 500\nzone_shell = solar\\nebula\\wall.3db\nshell_scalar = 2\n")));
    }

    /// <summary>A nebula zone that is a box, and a field zone that is a box with a band, give warnings. A box field
    /// without a band and far asteroids gives none.</summary>
    [Fact]
    public void TheShapeOfAVolumeZoneGivesAWarning()
    {
        var nebula = One(Problems(li01: Li01With("shape = SPHERE\nsize = 10000\n", "shape = BOX\nsize = 1000, 1000, 1000\n")),
            "The zone 'Zone_neb' of this nebula is a box. No retail nebula has a box zone.");
        Assert.Equal((VolumeWorkspace.Nebula, "zone"), (nebula.Target, nebula.Key));

        var boxField = Li01With("shape = ELLIPSOID\n", "shape = CYLINDER\n").Replace("size = 8000, 2000, 8000", "size = 8000, 2000");
        One(Problems(li01: boxField), "The zone 'Zone_rocks' of this asteroid field is a cylinder. OpenLancer Play draws no band");
        var plain = RocksWith("[Band]\nrender_parts = 4\nshape = puff_a\nheight = 1000\nfade = 1500, 2500, 100000, 130000\n", "");
        plain = plain.Replace("[AsteroidBillboards]\ncount = 100\nstart_dist = 600\nfade_dist_percent = 0.3\nshape = puff_b\nsize = 20, 40\n", "");
        Assert.Empty(Problems(rocks: plain, li01: boxField));
    }

    /// <summary>A size line with fewer values than the shape uses gives a warning, for the zone of a volume and for a
    /// hole.</summary>
    [Fact]
    public void ASizeLineWithTooFewValuesGivesAWarning()
    {
        var warning = One(Problems(li01: Li01With("size = 8000, 2000, 8000", "size = 8000")),
            "The zone 'Zone_rocks' is an ellipsoid with 1 size value, but an ellipsoid uses 3.");
        Assert.Equal((VolumeWorkspace.Asteroids, "zone"), (warning.Target, warning.Key));
        One(Problems(li01: Li01With("size = 1000, 1000, 1000", "size = 1000, 1000")),
            "The zone 'Zone_rock_hole' is a box with 2 size values, but a box uses 3.");
    }

    /// <summary>The cube count comes from the counter of the session. A count above the largest retail count gives
    /// the warning to test the field. A count of cubes with asteroids above the array of the renderer gives the
    /// sentence of OpenLancer Play and the keys that lower the count. A session without a counter gives no
    /// warning and no count.</summary>
    [Fact]
    public void TheCubeCountGivesAWarningAboveTheRetailCountOrTheRendererArray()
    {
        using var ws = VolumeWorkspace.Create();
        var session = ws.Session("act");
        Assert.Empty(VolumeChecks.Check(session, VolumeWorkspace.Asteroids, onlyActiveMod: false));

        var counter = new FakeCounter(new FieldCubeCount(VolumeChecks.RetailMaxCubePlaces + 1, 4001));
        session.CubeCounter = counter;
        var both = Assert.Single(VolumeChecks.Check(session, VolumeWorkspace.Asteroids, onlyActiveMod: false));
        Assert.Equal($"This field fills up to {VolumeChecks.RetailMaxCubePlaces + 1} cubes near the player. No retail " +
                     $"field fills more than {VolumeChecks.RetailMaxCubePlaces}. Up to 4001 of these " +
                     "cubes hold asteroids, and OpenLancer Play draws at most 4000 cubes near the player. Use a larger " +
                     "cube size, a smaller fill distance or a larger empty cube share.", both.Message);
        Assert.Equal(("file", DiagnosticSeverity.Warning), (both.Key, both.Severity));
        var field = Assert.Single(counter.Fields);
        Assert.Equal((400, 1000, 0f), (field.CubeSize, field.FillDist, field.EmptyCubeFrequency));
        Assert.Equal(@"DATA\SOLAR\ASTEROIDS\rock_a.3db", Assert.Single(field.Asteroids).ModelPath, ignoreCase: true);

        session.CubeCounter = new FakeCounter(new FieldCubeCount(VolumeChecks.RetailMaxCubePlaces + 1, 4000));
        Assert.Equal($"This field fills up to {VolumeChecks.RetailMaxCubePlaces + 1} cubes near the player. No retail " +
                     $"field fills more than {VolumeChecks.RetailMaxCubePlaces}. Test the field in the " +
                     "retail games.",
            Assert.Single(VolumeChecks.Check(session, VolumeWorkspace.Asteroids, onlyActiveMod: false)).Message);
        session.CubeCounter = new FakeCounter(new FieldCubeCount(4500, 4100));
        Assert.Equal("This field fills up to 4500 cubes near the player. Up to 4100 of these cubes hold asteroids, and " +
                     "OpenLancer Play draws at most 4000 cubes near the player. Use a larger cube size, a smaller fill " +
                     "distance or a larger empty cube share.",
            Assert.Single(VolumeChecks.Check(session, VolumeWorkspace.Asteroids, onlyActiveMod: false)).Message);
        session.CubeCounter = new FakeCounter(new FieldCubeCount(VolumeChecks.RetailMaxCubePlaces, 4000));
        Assert.Empty(VolumeChecks.Check(session, VolumeWorkspace.Asteroids, onlyActiveMod: false));
        // The agent view reads the same count (content phase C7).
        Assert.Equal(new FieldCubeCount(VolumeChecks.RetailMaxCubePlaces, 4000),
            session.VolumeCheckState.CubeCount(VolumeWorkspace.Asteroids));
        session.CubeCounter = null;
        Assert.Null(session.VolumeCheckState.CubeCount(VolumeWorkspace.Asteroids));
    }

    /// <summary>More than 1000 far asteroids give a warning.</summary>
    [Fact]
    public void MoreThan1000BillboardsGiveAWarning()
    {
        var warning = One(Problems(rocks: RocksWith("count = 100", "count = 1500")), "The field has 1500 far asteroids.");
        Assert.Equal("count", warning.Key);
    }

    /// <summary>The outer puffs of the nebulae of one system above the quad buffer of OpenLancer Play give a warning
    /// on each nebula that adds puffs.</summary>
    [Fact]
    public void TooManyOuterPuffsInOneSystemGiveAWarning()
    {
        var warning = One(Problems(CloudWith("max_bits = 6", "max_bits = 140")), "The nebulae of Li01 draw up to 420 outer puffs.");
        Assert.Equal((VolumeWorkspace.Nebula, "file"), (warning.Target, warning.Key));
        Assert.Empty(Problems(CloudWith("max_bits = 6", "max_bits = 132")));
    }

    /// <summary>
    /// A <c>[Fog]</c> without a <c>fog_enabled</c> line, or with a value that is 0 as an integer, gives a warning. The
    /// engine then shows no fog, and the retail games show it. The engine reads the last <c>[Fog]</c>, and each value
    /// other than 0 shows the fog. The data gives the value that a new <c>[Fog]</c> gets.
    /// </summary>
    [Fact]
    public void AFogWithoutFogEnabledOrWithZeroGivesAWarning()
    {
        var fog = VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Fog");
        var missing = One(Problems(CloudWith("fog_enabled = 1\n", "")), "[Fog] has no fog_enabled line");
        Assert.Equal("[Fog] has no fog_enabled line, so OpenLancer Play shows no fog. The retail games do not read " +
                     "fog_enabled and always show the fog. Add fog_enabled = 1.", missing.Message);
        Assert.Equal((DiagnosticSeverity.Warning, fog, "fog_enabled"), (missing.Severity, missing.Target, missing.Key));

        var zero = One(Problems(CloudWith("fog_enabled = 1", "fog_enabled = 0")), "The retail games do not read fog_enabled");
        Assert.Equal("With fog_enabled = 0, OpenLancer Play shows no fog. The retail games do not read fog_enabled and " +
                     "always show the fog. Set fog_enabled = 1. To thin the fog, set a larger fog distance.", zero.Message);
        Assert.Equal((fog, "fog_enabled"), (zero.Target, zero.Key));
        One(Problems(CloudWith("fog_enabled = 1", "fog_enabled = 0.5")), "With fog_enabled = 0.5, OpenLancer Play shows no fog.");

        Assert.Empty(Problems(CloudWith("fog_enabled = 1", "fog_enabled = 2")));
        Assert.Empty(Problems(CloudWith("fog_enabled = 1", "fog_enabled = 0") + "\n[Fog]\nfog_enabled = 1\n"));
        Assert.Equal("1", VolumeSections.Find(true, "Fog")!.Key("fog_enabled")!.PlayValue);
    }

    /// <summary>The far asteroids need a start distance, a fade share and a size range only with a count line. Without
    /// a count, the engine draws no far asteroids and keeps the field.</summary>
    [Fact]
    public void FarAsteroidsNeedTheirKeysOnlyWithACount()
    {
        var noCount = RocksWith("count = 100\nstart_dist = 600\nfade_dist_percent = 0.3\n", "").Replace("size = 20, 40\n", "");
        Assert.Empty(Problems(rocks: noCount));

        var warning = One(Problems(rocks: RocksWith("start_dist = 600\n", "")), "[AsteroidBillboards] has no 'start_dist'.");
        Assert.Contains("OpenLancer Play drops this asteroid field.", warning.Message);
        Assert.Equal((VolumeWorkspace.File(VolumeWorkspace.RocksPath, "AsteroidBillboards"), "start_dist"),
            (warning.Target, warning.Key));
    }

    /// <summary>A volume file of the active mod that no section names gives a warning of the save. A shape file in the
    /// same folder, and a file that a nebula names, give none.</summary>
    [Fact]
    public void AnUnusedVolumeFileOfTheModGivesAWarningOfTheSave()
    {
        const string spare = @"DATA\MODS\act\SOLAR\NEBULA\spare.ini";
        using var ws = VolumeWorkspace.Create(activeFiles: new()
        {
            [@"files\" + spare] = "[Fog]\nfog_enabled = 1\n",
            [@"files\DATA\MODS\act\SOLAR\NEBULA\spare_shapes.ini"] = "[Texture]\nfile = a.txm\n",
        });
        var session = ws.Session("act");

        var warning = Assert.Single(session.SaveProblems());
        Assert.Equal((DiagnosticSeverity.Warning, VolumeWorkspace.File(spare, "Fog")), (warning.Severity, warning.Target));
        Assert.Equal($"No nebula or asteroid field uses the file {spare}. The export still copies it. Name this file in the " +
                     "file line of a nebula or an asteroid field. Or delete it with the agent tool scene_delete_volume_file, " +
                     "or close the editor and delete it from the files folder of the mod.", warning.Message);
        Assert.Equal([warning.Message], VolumeChecks.Check(session, VolumeWorkspace.File(spare, "Fog"), onlyActiveMod: false)
            .Select(p => p.Message));

        session.Execute(EditCommand.SetLinesFromText(VolumeWorkspace.Nebula, "file", [@"mods\act\solar\nebula\spare.ini"]));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Message.StartsWith("No nebula", StringComparison.Ordinal));
    }

    /// <summary><c>exclude_dynamic_asteroids</c> on a box hole gives a warning.</summary>
    [Fact]
    public void ExcludeDynamicAsteroidsOnABoxHoleGivesAWarning()
    {
        var warning = One(Problems(rocks: RocksWith("exclusion = Zone_rock_hole", "exclusion = Zone_rock_hole\nexclude_dynamic_asteroids = 1")),
            "The hole 'Zone_rock_hole' is a box. The retail games remove moving asteroids only in a sphere or an ellipsoid hole");
        Assert.Equal(("exclude_dynamic_asteroids", 1), (warning.Key, warning.EntryIndex));
    }

    /// <summary>Far asteroids without a fill distance of 1 or more of the active mod stop the save. A base-game field
    /// file without <c>[Field]</c> gives a warning only.</summary>
    [Fact]
    public void BillboardsWithoutAFillDistanceStopTheSave()
    {
        using var ws = VolumeWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.SetLinesFromText(Field, "fill_dist", ["0"]));

        var error = One(session.SaveProblems(), "[AsteroidBillboards] needs [Field] with a fill distance of 1 or more.");
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(VolumeWorkspace.File(VolumeWorkspace.RocksPath, "AsteroidBillboards"), error.Target);
        Assert.EndsWith("OpenLancer Play draws no far asteroids in this field. Set the fill distance of [Field] to 1 or more.",
            error.Message, StringComparison.Ordinal);

        var noField = RocksWith("[Field]\ncube_size = 400\nfill_dist = 1000\n", "")
            .Replace("[Cube]\nasteroid = rock_a, 0.1, 0.1, 0.1, 0, 0, 0\n", "");
        var missing = One(Problems(rocks: noField), "needs [Field]");
        Assert.Equal(DiagnosticSeverity.Warning, missing.Severity);
        Assert.EndsWith("OpenLancer Play draws no far asteroids in this field. Add [Field] with a fill distance of 1 or more.",
            missing.Message, StringComparison.Ordinal);
    }

    /// <summary>Loot in a field without a working moving asteroid gives a warning.</summary>
    [Fact]
    public void LootWithoutMovingAsteroidsGivesAWarning()
    {
        var warning = One(Problems(rocks: RocksWith("asteroid = mover", "asteroid = rock_a")),
            "This field has loot but no moving asteroids.");
        Assert.Equal(VolumeWorkspace.File(VolumeWorkspace.RocksPath, "LootableZone"), warning.Target);
        One(Problems(rocks: RocksWith("count = 5", "count = 0")), "has loot but no moving asteroids");
    }

    /// <summary>The volume errors come directly after the base errors in the save gate.</summary>
    [Fact]
    public void TheVolumeLayerComesAfterTheBaseLayer()
    {
        using var ws = VolumeWorkspace.Create();
        var session = ws.Session("act");
        var baseEntry = new SectionRef(ListWorkspace.UniversePath, new SectionIdentity("Base", "Li01_01_Base"));
        session.Execute(EditCommand.SetLinesFromText(baseEntry, "file", [@"universe\missing.ini"]));
        session.Execute(EditCommand.SetLinesFromText(Field, "cube_size", ["0"]));

        var errors = session.SaveProblems().Where(p => p.Severity == DiagnosticSeverity.Error).ToList();
        var baseError = errors.FindLastIndex(p => p.Message.Contains("does not exist", StringComparison.Ordinal) &&
                                              baseEntry.Equals(p.Target));
        var volumeError = errors.FindIndex(p => p.Message.StartsWith("The cube size 0", StringComparison.Ordinal));
        Assert.True(baseError >= 0 && volumeError == baseError + 1, string.Join("\n", errors.Select(e => e.Message)));
    }

    /// <summary>A volume warning shows in the component checks of the Inspector and in the problems of an agent
    /// row. A warning does not stop the save.</summary>
    [Fact]
    public void AVolumeWarningShowsInTheInspectorAndTheAgentRowsAndDoesNotStopTheSave()
    {
        using var ws = VolumeWorkspace.Create();
        var session = ws.Session("act");
        var fog = VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Fog");
        session.Execute(EditCommand.SetLinesFromText(fog, "fog_enabled", ["0"]));

        const string text = "The retail games do not read fog_enabled";
        One(ComponentChecks.Check(session, fog), text);
        One(ObjectComponents.Checks(session, fog), text);
        One(AgentRows.DiagnosticsOf(session, fog), text);
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Assert.True(session.Save().Saved);
    }

    /// <summary>An agent edit of a hole zone gives the new problem of the holes of the nebula file in
    /// <c>new_problems</c>, because a zone links to the file sections that name it. The fix gives it in
    /// <c>fixed_problems</c>.</summary>
    [Fact]
    public void AnEditOfAHoleZoneGivesTheNewProblemOfTheNebulaFile()
    {
        using var ws = VolumeWorkspace.Create();
        var host = new TestAgentHost(ws.Session("act"));

        var broken = Ok(host, "set_fields", """{ "ref": "zone:Zone_hole", "fields": { "edge_fraction": null } }""");
        Assert.Contains(broken["new_problems"]!.AsArray(),
            p => ((string)p!["message"]!).StartsWith("The hole 'Zone_hole' has no edge fraction.", StringComparison.Ordinal));
        var fixedResult = Ok(host, "set_fields", """{ "ref": "zone:Zone_hole", "fields": { "edge_fraction": 0.2 } }""");
        Assert.Contains(fixedResult["fixed_problems"]!.AsArray(),
            p => ((string)p!["message"]!).StartsWith("The hole 'Zone_hole' has no edge fraction.", StringComparison.Ordinal));

        var links = VolumeChecks.Linked(host.Session!, ListWorkspace.Li01Section("zone", "Zone_hole"));
        Assert.Contains(VolumeWorkspace.Nebula, links);
        Assert.Contains(VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Exclusion Zones"), links);
        Assert.Contains(VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Fog"), VolumeChecks.Linked(host.Session!, VolumeWorkspace.Nebula));
        Assert.Contains(VolumeWorkspace.Asteroids, VolumeChecks.Linked(host.Session!, Field));
    }

    /// <summary>
    /// An agent edit of the zone of a nebula gives the new problem of the nebula in <c>new_problems</c>. The zone is the
    /// Transform of the nebula. The outer puffs of a system read each nebula of the system. So each nebula links to the
    /// other nebulae of its system, and not to a field.
    /// </summary>
    [Fact]
    public void AnEditOfTheZoneOfANebulaGivesItsNewProblem()
    {
        const string second = "\n[Zone]\nnickname = Zone_neb2\npos = -50000, 0, 0\nshape = SPHERE\nsize = 5000\n" +
                              "[Nebula]\nfile = solar\\nebula\\cloud.ini\nzone = Zone_neb2\n";
        using var ws = VolumeWorkspace.Create(li01: VolumeWorkspace.Li01Volumes + second);
        var host = new TestAgentHost(ws.Session("act"));
        var other = ListWorkspace.Li01Section("Nebula", "Zone_neb2");

        var result = Ok(host, "set_fields", """{ "ref": "zone:Zone_neb", "fields": { "shape": "BOX", "size": [10000, 10000, 10000] } }""");

        Assert.Contains(result["new_problems"]!.AsArray(),
            p => ((string)p!["message"]!).StartsWith("The zone 'Zone_neb' of this nebula is a box.", StringComparison.Ordinal));
        var session = host.Session!;
        Assert.Contains(VolumeWorkspace.Nebula, VolumeChecks.Linked(session, ListWorkspace.Li01Section("zone", "Zone_neb")));
        Assert.Contains(other, VolumeChecks.Linked(session, VolumeWorkspace.Nebula));
        Assert.Contains(VolumeWorkspace.Nebula, VolumeChecks.Linked(session, other));
        Assert.DoesNotContain(VolumeWorkspace.Asteroids, VolumeChecks.Linked(session, VolumeWorkspace.Nebula));
    }

    /// <summary>
    /// No volume message holds a check label of the design, and no message names an agent tool that the tools do not
    /// have. The data set triggers most of the checks at the same time.
    /// </summary>
    [Fact]
    public void NoMessageHoldsACheckLabelOrNamesAToolThatDoesNotExist()
    {
        var cloud = "[Exterior]\nshape = puff_a\n" + CloudWith("fog_enabled = 1", "fog_enabled = 0").Replace("max_bits = 6", "max_bits = 200")
            .Replace("puff_weights = 1\n", "") + "\nzone_shell = a.3db\nmax_alpha = 1\nexclusion = Zone_hole\nzone_shell = a.3db\n";
        var rocks = RocksWith("[Field]\ncube_size = 400\nfill_dist = 1000\n", "") + "\n[Field]\ncube_size = 0\nfill_dist = 0.5\n";
        rocks = rocks.Replace("asteroid = mover", "asteroid = none").Replace("count = 100", "count = 2000") +
                "\nexclude_dynamic_asteroids = 1\n";
        var li01 = Li01With("edge_fraction = 0.2\n", "").Replace("size = 8000, 2000, 8000", "size = 8000")
            .Replace("shape = SPHERE\nsize = 10000", "shape = RING\nsize = 10000, 1000, 1000");
        using var ws = VolumeWorkspace.Create(cloud, rocks, li01, new()
        {
            [@"files\DATA\MODS\act\SOLAR\ASTEROIDS\spare.ini"] = "[Field]\n",
        });
        var session = ws.Session("act");
        session.CubeCounter = new FakeCounter(new FieldCubeCount(9000, 9000));
        var messages = VolumeWorkspace.All(session).Concat(VolumeChecks.UnusedFiles(session)).Select(p => p.Message).ToList();

        Assert.True(messages.Count >= 15, string.Join("\n", messages));
        var tools = AgentTools.All.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var message in messages)
        {
            Assert.DoesNotMatch(@"\bVF\d\d\b", message);
            foreach (var word in Regex.Matches(message, @"\b(scene|set|get|list|delete|duplicate|volume)_[a-z_]+\b").Select(m => m.Value))
                Assert.True(tools.Contains(word), $"{word} in: {message}");
        }
    }

    /// <summary>A counter of the cubes that gives one count and keeps each field that it counts.</summary>
    private sealed class FakeCounter(FieldCubeCount count) : IFieldCubeCounter
    {
        public List<FieldCubes> Fields { get; } = [];

        public int MaxDrawnCubes => 4000;

        public FieldCubeCount? Count(FieldCubes field)
        {
            Fields.Add(field);
            return count;
        }
    }
}
