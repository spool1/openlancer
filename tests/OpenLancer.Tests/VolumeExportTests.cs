using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Export;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Publishing;
using OpenLancer.Data.Validation;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// <para>The export of nebula and asteroid field files (section G of the fields design). A mod adds a nebula file and
/// an asteroid field file in its folders. New sections of a system file name them. The mod also patches a nebula file
/// of the game. This file is binary, as the retail nebula files are.</para>
/// <para>The files go into the build of a retail target, the play copy, the drop-in zip and the FLMM package. A volume
/// file holds no text, so the FLMM package never refuses it. All data is invented, and each file is in the temporary
/// folder of the test.</para>
/// </summary>
public sealed class VolumeExportTests
{
    private const string SystemPath = @"DATA\UNIVERSE\SYSTEMS\LI01\li01.ini";
    private const string CloudPath = @"DATA\SOLAR\NEBULA\li01_cloud.ini";
    private const string NewCloudPath = @"DATA\MODS\vol\SOLAR\NEBULA\li01_cloud_1.ini";
    private const string NewRocksPath = @"DATA\MODS\vol\SOLAR\ASTEROIDS\li01_rocks_1.ini";

    private const string GameSystem = """
        [SystemInfo]
        name = Li01

        [Object]
        nickname = Li01_sun
        archetype = sun_1000
        pos = 0, 0, 0

        [Zone]
        nickname = Zone_Li01_cloud
        pos = 20000, 0, 0
        shape = SPHERE
        size = 10000
        property_flags = 32768
        property_fog_color = 200, 80, 60

        [Zone]
        nickname = Zone_Li01_hole_a
        pos = 22000, 0, 0
        shape = SPHERE
        size = 1500
        property_flags = 65536
        edge_fraction = 0.2

        [Nebula]
        file = solar\nebula\li01_cloud.ini
        zone = Zone_Li01_cloud
        """;

    private const string GameCloud = """
        [Fog]
        fog_enabled = 1
        near = 100
        distance = 3000
        color = 200, 80, 60

        [Exclusion Zones]
        exclusion = Zone_Li01_hole_a
        fog_far = 2000
        """;

    /// <summary>The new zones and sections of the mod in the system file. The new sections name the new files.</summary>
    private const string SystemPatch = """
        [Zone]
        ol.new = true
        nickname = Zone_Li01_nebula_1
        pos = -20000, 0, 0
        shape = SPHERE
        size = 8000
        property_flags = 32768
        property_fog_color = 40, 60, 120

        [Nebula]
        ol.new = true
        file = MODS\vol\SOLAR\NEBULA\li01_cloud_1.ini
        zone = Zone_Li01_nebula_1

        [Zone]
        ol.new = true
        nickname = Zone_Li01_field_1
        pos = 0, 0, 30000
        shape = SPHERE
        size = 6000

        [Asteroids]
        ol.new = true
        file = MODS\vol\SOLAR\ASTEROIDS\li01_rocks_1.ini
        zone = Zone_Li01_field_1
        """;

    private const string NewCloud = """
        ; A nebula file of the test mod.
        [Fog]
        fog_enabled = 1
        near = 100
        distance = 2500
        color = 40, 60, 120
        """;

    private const string NewRocks = """
        [Field]
        cube_size = 400
        fill_dist = 2000
        empty_cube_frequency = 0.3

        [Cube]
        asteroid = rock_small, 0.5, 0.2, -0.4, 0, 30, 0
        """;

    /// <summary>A patch that changes the fog color of the game nebula file.</summary>
    private const string FogPatch = "[Fog]\ncolor = 40, 60, 120\n";

    /// <summary>A patch that adds a hole with a wall to the game nebula file, and the new zone of the hole.</summary>
    private const string HolePatch = """
        [Exclusion Zones]
        exclusion = Zone_Li01_hole_a
        fog_far = 2000
        exclusion = Zone_Li01_hole_b
        fog_far = 2500
        zone_shell = solar\nebula\generic_exclusion.3db
        shell_scalar = 1.1
        max_alpha = 0.5
        exclusion_tint = 255, 255, 255
        """;

    private const string HoleZone = """

        [Zone]
        ol.new = true
        nickname = Zone_Li01_hole_b
        pos = 18000, 0, 0
        shape = SPHERE
        size = 1500
        property_flags = 65536
        edge_fraction = 0.2
        visit = 128
        sort = 99.5
        """;

    /// <summary>Writes the system file and the binary nebula file of the game.</summary>
    private static void WriteGame(FakeGame game)
    {
        game.Write(SystemPath, GameSystem);
        using var bytes = new MemoryStream();
        IniWriter.WriteBini(bytes, IniFile.ParseFile(CloudPath, new MemoryStream(Encoding.ASCII.GetBytes(GameCloud))).ToArray());
        game.WriteBytes(CloudPath, bytes.ToArray());
    }

    /// <summary>The mod with the two new files, the new sections of the system file and a patch of the game nebula
    /// file.</summary>
    private static Mod VolumeMod(ExportGame game, string cloudPatch = FogPatch, string systemPatch = SystemPatch) =>
        game.Mod("vol", new()
        {
            [@"patches\" + SystemPath] = systemPatch,
            [@"patches\" + CloudPath] = cloudPatch,
            [@"files\" + NewCloudPath] = NewCloud,
            [@"files\" + NewRocksPath] = NewRocks,
        });

    /// <summary>The text of a mod file as the mod folder has it: ASCII with CR LF line ends.</summary>
    private static string ModText(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n");

    /// <summary>The lines of a key of the first section of a type in a parsed file.</summary>
    private static string[] Lines(IniDocument document, string type, string key) =>
    [
        .. document.Sections.First(s => s.Name.Equals(type, StringComparison.OrdinalIgnoreCase))
            .Where(e => e.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(e => string.Join(", ", e.Select(v => v.ToString()))),
    ];

    /// <summary>
    /// The build of each retail target holds the two new files with the bytes of the mod, as whole files of the mod. It
    /// merges the patch on the binary nebula file of the game and keeps the hole of the game. The merged system file
    /// names the new files, and the content checks of the target find no problem.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBuildOfATargetHasTheNewFilesAndTheMergedNebulaFile(bool hd)
    {
        using var game = new ExportGame(hd);
        WriteGame(game.Game);
        var files = game.Build(VolumeMod(game));

        Assert.DoesNotContain(files.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        foreach (var (path, text) in new[] { (NewCloudPath, NewCloud), (NewRocksPath, NewRocks) })
        {
            var file = files.File(path)!;
            Assert.Equal(TargetFileKind.Ini, file.Kind);
            Assert.True(file.IsModFile, path);
            Assert.False(file.HasBase, path);
            Assert.Equal(ModText(text), ExportGame.Text(file.Bytes));
        }
        var cloud = files.File(CloudPath)!;
        Assert.True(cloud.HasBase);
        Assert.False(cloud.IsModFile);
        var merged = ExportGame.Parse(ExportGame.Text(cloud.Bytes), CloudPath);
        Assert.Equal(["40, 60, 120"], Lines(merged, "Fog", "color"));
        Assert.Equal(["3000"], Lines(merged, "Fog", "distance"));
        Assert.Equal(["Zone_Li01_hole_a"], Lines(merged, "Exclusion Zones", "exclusion"));
        var system = ExportGame.Text(files.File(SystemPath)!.Bytes);
        Assert.Contains(@"file = MODS\vol\SOLAR\NEBULA\li01_cloud_1.ini", system);
        Assert.Contains(@"file = MODS\vol\SOLAR\ASTEROIDS\li01_rocks_1.ini", system);
        Assert.Empty(TargetChecks.Run(files));
    }

    /// <summary>
    /// The install of Play in the game writes the new files at their install paths in the play copy. It writes the
    /// merged files in place of the links to the game files. The files of the game keep their bytes, attributes and
    /// times.
    /// </summary>
    [Fact]
    public void APlayCopyGetsTheNewFilesAndTheMergedNebulaFile()
    {
        using var game = new PlayGame();
        WriteGame(game.Game);
        var mod = VolumeMod(game.Export);
        using var copy = game.Make();
        var before = PlayGame.Stamps(game.Root);

        var result = copy.Install(game.Build(mod), "test.json");

        Assert.Empty(result.Problems);
        Assert.Equal(ModText(NewCloud), File.ReadAllText(game.CopyPath(NewCloudPath)));
        Assert.Equal(ModText(NewRocks), File.ReadAllText(game.CopyPath(NewRocksPath)));
        var cloud = ExportGame.Parse(File.ReadAllText(game.CopyPath(CloudPath)), CloudPath);
        Assert.False(cloud.IsBinary);
        Assert.Equal(["40, 60, 120"], Lines(cloud, "Fog", "color"));
        Assert.Contains(@"file = MODS\vol\SOLAR\NEBULA\li01_cloud_1.ini", File.ReadAllText(game.CopyPath(SystemPath)));
        Assert.False(PlayGame.SameFile(game.Game.PathOf(CloudPath), game.CopyPath(CloudPath)));
        Assert.Equal(before, PlayGame.Stamps(game.Root));
    }

    /// <summary>The drop-in zip holds the two new files with the bytes of the mod. It also holds the merged nebula file
    /// and the merged system file. Each file is at its install path, and the README lists it.</summary>
    [Fact]
    public void TheDropInZipHasTheNewFilesAndTheMergedFiles()
    {
        using var game = new ExportGame();
        WriteGame(game.Game);
        var mod = VolumeMod(game);
        var files = game.Build(mod);

        var package = DropInPackage.Write(files, mod.Manifest, game.Target);

        using var zip = new ZipArchive(new MemoryStream(package.Bytes!));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Equal(5, names.Count);
        foreach (var path in new[] { NewCloudPath, NewRocksPath, CloudPath, SystemPath })
        {
            var entry = Assert.Single(zip.Entries,
                e => e.FullName.Equals(path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
            using var bytes = new MemoryStream();
            using (var stream = entry.Open())
                stream.CopyTo(bytes);
            Assert.Equal(files.File(path)!.Bytes, bytes.ToArray());
        }
        Assert.Contains("vol README.txt", names);
        using var reader = new StreamReader(zip.GetEntry("vol README.txt")!.Open(), Encoding.UTF8);
        var readme = reader.ReadToEnd();
        Assert.Contains($"- {NewCloudPath}\r\n", readme, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"- {NewRocksPath}\r\n", readme, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The FLMM package copies the two new files as whole files with the bytes of the build. The fog color of the
    /// game nebula file is a <c>sectionreplace</c> on the text form that FLMM makes of the binary file. The new
    /// sections of the system file are appends. The only problem is the warning about the binary file, so the package
    /// is not refused.
    /// </summary>
    [Fact]
    public void TheFlmmPackageCopiesTheNewFilesAndPatchesTheNebulaFile()
    {
        using var game = new ExportGame();
        WriteGame(game.Game);
        var mod = VolumeMod(game);
        var files = game.Build(mod, keepPlaceholders: true);

        var script = Script(game, mod);

        var problem = Assert.Single(script.Problems);
        Assert.Equal(DiagnosticSeverity.Warning, problem.Severity);
        Assert.StartsWith($"{CloudPath} is a binary INI file.", problem.Message, StringComparison.Ordinal);
        Assert.Equal([NewRocksPath, NewCloudPath], script.Files.Select(f => f.Path));
        foreach (var (path, bytes) in script.Files)
            Assert.Equal(files.File(path)!.Bytes, bytes);
        Assert.Contains($"<data file=\"{CloudPath}\" method=\"sectionreplace\">\r\n<section>\r\n[Fog]\r\n</section>\r\n" +
                        "<dest>\r\ncolor = 200, 80, 60\r\n</dest>\r\n<source>\r\ncolor = 40, 60, 120\r\n</source>\r\n" +
                        "</data>\r\n", script.Xml);
        Assert.Contains($"<data file=\"{SystemPath}\" method=\"append\">\r\n<source>\r\n\r\n[Nebula]\r\n" +
                        "file = MODS\\vol\\SOLAR\\NEBULA\\li01_cloud_1.ini\r\nzone = Zone_Li01_nebula_1\r\n</source>\r\n" +
                        "</data>\r\n", script.Xml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain($"<data file=\"{NewCloudPath}\"", script.Xml);
        Assert.DoesNotContain($"<data file=\"{NewRocksPath}\"", script.Xml);
    }

    /// <summary>
    /// A new hole changes the lines of <c>[Exclusion Zones]</c>, which belong together. FLMM has no operation for
    /// them, so the package holds the whole merged nebula file with a warning. The file holds no text, so this is not a
    /// refusal. The merged file has both holes, and the new hole keeps its wall lines.
    /// </summary>
    [Fact]
    public void ANewHoleGivesTheWholeMergedNebulaFileAndNoRefusal()
    {
        using var game = new ExportGame();
        WriteGame(game.Game);
        var mod = VolumeMod(game, HolePatch, SystemPatch + HoleZone);
        var files = game.Build(mod, keepPlaceholders: true);

        var script = Script(game, mod);

        Assert.All(script.Problems, p => Assert.Equal(DiagnosticSeverity.Warning, p.Severity));
        Assert.Contains(script.Problems, p => p.Message ==
            $"The FLMM package holds the whole merged file {CloudPath}, because the mod changes lines of " +
            "[Exclusion Zones] that belong together. The file undoes the changes of other mods in it.");
        var (_, bytes) = Assert.Single(script.Files, f => f.Path.Equals(CloudPath, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(files.File(CloudPath)!.Bytes, bytes);
        var merged = ExportGame.Parse(ExportGame.Text(bytes), CloudPath);
        Assert.Equal(["Zone_Li01_hole_a", "Zone_Li01_hole_b"], Lines(merged, "Exclusion Zones", "exclusion"));
        Assert.Equal([@"solar\nebula\generic_exclusion.3db"], Lines(merged, "Exclusion Zones", "zone_shell"));
        Assert.DoesNotContain($"<data file=\"{CloudPath}\"", script.Xml);
        Assert.DoesNotContain(TargetChecks.Run(game.Build(mod)), d => d.Severity == DiagnosticSeverity.Error);
    }

    private static FlmmScript Script(ExportGame game, Mod mod) =>
        FlmmScript.Build(game.Build(mod, keepPlaceholders: true), mod,
            FlmmHeader.Of(PublishTexts.Of(mod.Manifest), game.Target), probe: false);
}
