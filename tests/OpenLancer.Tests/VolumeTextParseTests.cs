using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using Xunit;
using SchemaNebula = LibreLancer.Data.Schema.Universe.Nebula;

namespace OpenLancer.Tests;

/// <summary>
/// The spike of the volume files (content phase C6, step 1). The save text path writes the sections of a nebula file or
/// an asteroid field file in W to text. The generated parser of the engine then reads that text. The parser gets a
/// stream and a path, and no file system, so it reads no other file. The data is invented.
/// </summary>
/// <remarks>
/// <para>Results: the save text keeps each line of <c>[Exclusion Zones]</c> in order. The parser splits the section at
/// each <c>exclusion</c> and <c>exclude</c> line, so each hole keeps its own lines. A changed fog color reads back. The
/// working sections of a lower file give the same parse through the same text writer. So the scene builder of the
/// volumes can parse W text. It does not need <see cref="SectionChecks.ParserCopy"/>, which keeps only the last line
/// of a key that the engine reads once.</para>
/// <para>The engine reads <c>near</c> and <c>distance</c> of <c>[Fog]</c> as integers. A value with a fraction gives
/// its integer part: 1600.5 gives 1600. Before OL-0085 and OL-0087, the engine also read
/// <c>bit_radius_random_variation</c> of <c>[Exterior]</c>, and <c>max_velocity</c> and <c>max_angular_velocity</c>
/// of <c>[DynamicAsteroids]</c>, as integers. So 0.2 gave 0. Now it reads these three keys as decimal values.</para>
/// </remarks>
public sealed class VolumeTextParseTests
{
    private const string NebulaPath = @"DATA\MODS\act\SOLAR\NEBULA\ol01_spike_nebula.ini";
    private const string FieldPath = @"DATA\MODS\act\SOLAR\ASTEROIDS\ol01_spike_field.ini";
    private const string LowerNebulaPath = @"DATA\SOLAR\NEBULA\ol01_lower_nebula.ini";

    /// <summary>A nebula with three holes. The first hole has a wall.</summary>
    private const string NebulaText = """
        [TexturePanels]
        file = solar\nebula\ol_spike_shapes.ini

        [Fog]
        fog_enabled = 1
        near = 0
        distance = 1600
        color = 30, 60, 90

        [Exclusion Zones]
        exclusion = Zone_Ol01_hole_a
        fog_far = 4000
        zone_shell = solar\nebula\ol_spike_shell.3db
        shell_scalar = 1.5
        max_alpha = 0.4
        exclusion_tint = 200, 100, 50
        exclusion = Zone_Ol01_hole_b
        fog_far = 2500
        exclusion = Zone_Ol01_hole_c
        fog_near = 100
        fog_far = 900

        [NebulaLight]
        ambient = 20, 30, 40
        """;

    /// <summary>A field with three hole runs. The last run starts with <c>exclude</c>.</summary>
    private const string FieldText = """
        [TexturePanels]
        file = solar\asteroids\ol_spike_shapes.ini

        [Field]
        cube_size = 400
        fill_dist = 1200
        empty_cube_frequency = 0.3

        [Exclusion Zones]
        exclusion = Zone_Ol01_hole_a
        exclude_billboards = 1
        empty_cube_frequency = 0.5
        exclusion = Zone_Ol01_hole_b
        billboard_count = 10
        exclude_dynamic_asteroids = 1
        exclude = Zone_Ol01_hole_c

        [DynamicAsteroids]
        asteroid = ol_spike_rock
        count = 4
        """;

    private static readonly SectionRef Fog = new(NebulaPath, new SectionIdentity("Fog", null));

    [Fact]
    public void TheSaveTextOfANewNebulaFileKeepsEachHoleAndTheNewFogColor()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewFile(NebulaPath, ContentPathsTests.Sections(NebulaText)));
        session.Execute(EditCommand.SetLinesFromText(Fog, "color", ["200, 40, 10"]));

        var nebula = new SchemaNebula();
        nebula.ParseIni(Stream(session.SaveText(VfsPath.Normalize(NebulaPath)!)!), NebulaPath);

        Assert.Equal(["Zone_Ol01_hole_a", "Zone_Ol01_hole_b", "Zone_Ol01_hole_c"],
            nebula.ExclusionZones.Select(e => e.ZoneName));
        Assert.Equal([4000f, 2500f, 900f], nebula.ExclusionZones.Select(e => e.FogFar!.Value));
        Assert.Equal(100f, nebula.ExclusionZones[2].FogNear);
        Assert.Equal(@"solar\nebula\ol_spike_shell.3db", nebula.ExclusionZones[0].ZoneShellPath);
        Assert.Equal(1.5f, nebula.ExclusionZones[0].ShellScalar);
        Assert.Null(nebula.ExclusionZones[1].ZoneShellPath);
        AssertColor(nebula.Fog!.Color, 200, 40, 10);
        Assert.Equal([@"solar\nebula\ol_spike_shapes.ini"], nebula.TexturePanels.Files);
        // The parse reads no file of the file system, so no section names the file of the volume.
        Assert.Null(nebula.IniFile);
    }

    [Fact]
    public void TheSaveTextOfANewFieldFileKeepsEachHoleRun()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewFile(FieldPath, ContentPathsTests.Sections(FieldText)));

        var field = new AsteroidField();
        field.ParseIni(Stream(session.SaveText(VfsPath.Normalize(FieldPath)!)!), FieldPath);

        var holes = field.ExclusionZones!;
        Assert.Equal(["Zone_Ol01_hole_a", "Zone_Ol01_hole_b", "Zone_Ol01_hole_c"], holes.Select(e => e.ZoneName));
        Assert.Equal([true, false, false], holes.Select(e => e.ExcludeBillboards));
        Assert.Equal([false, true, false], holes.Select(e => e.ExcludeDynamicAsteroids));
        Assert.Equal([0.5f, null, null], holes.Select(e => e.EmptyCubeFrequency));
        Assert.Equal([null, 10, null], holes.Select(e => e.BillboardCount));
        Assert.Equal(400, field.Field!.CubeSize);
        Assert.Equal("ol_spike_rock", Assert.Single(field.DynamicAsteroids).Asteroid);
    }

    /// <summary>The writer of a whole file writes the working sections of a lower file to text. The parse of that text
    /// is the same as the parse of the save text of a new file.</summary>
    [Fact]
    public void TheWorkingSectionsOfALowerNebulaFileGiveTheSameParse()
    {
        using var ws = ListWorkspace.Create();
        ws.WriteBase(LowerNebulaPath, NebulaText);
        var session = ws.Session("act");
        var fog = new SectionRef(LowerNebulaPath, new SectionIdentity("Fog", null));
        session.Execute(EditCommand.SetLinesFromText(fog, "color", ["200, 40, 10"]));

        var working = session.WorkingSections(LowerNebulaPath)!;
        var nebula = new SchemaNebula();
        nebula.ParseIni(Stream(IniLines.Text(working)), LowerNebulaPath);

        Assert.Equal(["TexturePanels", "Fog", "Exclusion Zones", "NebulaLight"], working.Select(s => s.Name));
        Assert.Equal(3, nebula.ExclusionZones.Count);
        AssertColor(nebula.Fog!.Color, 200, 40, 10);
    }

    /// <summary>The engine reads the fog distances as integers, so a value with a fraction gives its integer part. It
    /// reads the size variation of the outer puffs and the velocities of the moving rocks as decimal values, as retail
    /// does.</summary>
    [Fact]
    public void TheEngineKeepsTheFractionsOfTheDecimalKeysOnly()
    {
        const string text = """
            [Fog]
            near = 10.75
            distance = 1600.5
            color = 30, 60, 90

            [Exterior]
            shape = ol_spike_puff
            bit_radius = 900
            bit_radius_random_variation = 0.2
            """;
        const string moving = """
            [DynamicAsteroids]
            asteroid = ol_spike_rock
            max_velocity = 0.2
            max_angular_velocity = 2.5
            """;

        var nebula = new SchemaNebula();
        nebula.ParseIni(Stream(text), NebulaPath);
        var field = new AsteroidField();
        field.ParseIni(Stream(moving), FieldPath);

        Assert.Equal((10, 1600), (nebula.Fog!.Near, nebula.Fog.Distance));
        Assert.Equal(0.2f, nebula.Exterior!.BitRadiusRandomVariation);
        var rocks = Assert.Single(field.DynamicAsteroids);
        Assert.Equal((0.2f, 2.5f), (rocks.MaxVelocity, rocks.MaxAngularVelocity));
    }

    private static MemoryStream Stream(string text) => new(IniDocument.TextEncoding.GetBytes(text));

    private static void AssertColor(LibreLancer.Color4 color, int r, int g, int b) =>
        Assert.Equal((r / 255f, g / 255f, b / 255f), (color.R, color.G, color.B));
}
