using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Export;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Validation;
using OpenLancer.Runtime.Play;
using OpenLancer.Runtime.Scene;
using OpenLancer.Runtime.Strings;
using OpenLancer.Runtime.Thn;
using Xunit;
using SchemaField = LibreLancer.Data.Schema.Universe.AsteroidField;
using SchemaNebula = LibreLancer.Data.Schema.Universe.Nebula;

namespace OpenLancer.DataTests;

/// <summary>
/// The spike of the volume files on the retail data (content phase C6, step 1). The tests record what the engine and
/// the editor do today with the volume edits of the later steps. They change nothing in the product. Each test that
/// writes files writes them in a <see cref="RetailWorkspace"/> below the temporary folder. The tests only read the
/// game data, and they hold no retail text.
/// </summary>
public sealed class VolumeSpikeRetailTests(ITestOutputHelper output)
{
    private const string Li01 = "li01";
    private const string BadlandsNebula = @"DATA\SOLAR\NEBULA\Li01_Badlands_Nebula.ini";
    private const string BadlandsNebulaZone = "Zone_Li01_Badlands_Nebula";
    private const string BadlandsField = @"DATA\SOLAR\ASTEROIDS\Li01_Badlands_Asteroids.ini";
    private const string BadlandsFieldZone = "Zone_Li01_Badlands_Asteroids";

    /// <summary>A Li01 field file with <c>[AsteroidBillboards]</c> before other sections.</summary>
    private const string DetroitField = @"DATA\SOLAR\ASTEROIDS\Li01_Detroit_high_density_debris.ini";

    /// <summary>A Li01 zone that holds an asteroid field and no nebula.</summary>
    private const string DetroitZone = "Zone_Li01_Detroit_debris_001";

    /// <summary>The size of the cube array of the fork renderer of the asteroid fields.</summary>
    private const int CubeArray = AsteroidFieldShared.MaxDrawnCubes;

    static VolumeSpikeRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>
    /// The scene builder of a volume (the fields design, section C.2) writes W to text and builds the volume with the
    /// engine. The W text of the Badlands nebula with a new fog color builds through <c>GameItemDb.GetNebula</c> of the
    /// loaded retail data. The nebula keeps its three holes and gets the new color. The W text of the Badlands field
    /// keeps each hole in the parse, and it builds through <c>GameItemDb.GetAsteroidField</c> (public since OL-0084).
    /// The test prints the times, and it asserts no time limit.
    /// </summary>
    /// <remarks>Result on vanilla 1.1: the text, the parse and the build of the nebula each take a few milliseconds.
    /// The built nebula keeps the size variation of its outer puffs (a decimal value since OL-0085). The built field
    /// has the holes, the cube values and the moving rocks of the loaded field.</remarks>
    [Fact]
    public void TheBadlandsNebulaBuildsFromWText()
    {
        var baseFolder = GameDataPaths.RequireBase();
        using var workspace = new RetailWorkspace(baseFolder, "c6spiketext");
        var session = workspace.Open();
        var fog = new SectionRef(BadlandsNebula, new SectionIdentity("Fog", null));
        session.Execute(EditCommand.SetLinesFromText(fog, "color", ["200, 40, 10"]));

        var clock = Stopwatch.StartNew();
        var text = IniLines.Text(session.WorkingSections(BadlandsNebula)!);
        var textTime = clock.Elapsed;
        clock.Restart();
        var parsed = new SchemaNebula();
        parsed.ParseIni(Stream(text), BadlandsNebula);
        parsed.IniFile = ContentPaths.DataValue(BadlandsNebula)!;
        parsed.ZoneName = BadlandsNebulaZone;
        var parseTime = clock.Elapsed;
        var items = RetailGame.Instance.Data.Items;
        var system = items.Systems.Get(Li01)!;
        clock.Restart();
        var built = items.GetNebula(system, parsed);
        var buildTime = clock.Elapsed;
        output.WriteLine($"Badlands nebula from W: text {textTime.TotalMilliseconds:0.0} ms, parse " +
                         $"{parseTime.TotalMilliseconds:0.0} ms, build {buildTime.TotalMilliseconds:0.0} ms.");

        var loaded = system.Nebulae.Single(n => Is(n.Zone!.Nickname, BadlandsNebulaZone));
        Assert.Equal(3, parsed.ExclusionZones.Count);
        Assert.Equal(loaded.ExclusionZones!.Select(e => e.Zone!.Nickname),
            built.ExclusionZones!.Select(e => e.Zone!.Nickname));
        Assert.Equal(loaded.ExclusionZones!.Select(e => e.FogFar), built.ExclusionZones!.Select(e => e.FogFar));
        Assert.Equal((200 / 255f, 40 / 255f, 10 / 255f), (built.FogColor.R, built.FogColor.G, built.FogColor.B));
        Assert.NotEqual(loaded.FogColor, built.FogColor);
        Assert.Equal(loaded.ExteriorBitRadius, built.ExteriorBitRadius);
        // The file has a bit_radius_random_variation with a fraction below 1. Before OL-0085, the engine read it as 0.
        Assert.Equal(parsed.Exterior!.BitRadiusRandomVariation, built.ExteriorBitRandomVariation);
        Assert.Equal(loaded.ExteriorBitRandomVariation, built.ExteriorBitRandomVariation);
        Assert.InRange(built.ExteriorBitRandomVariation, 0.01f, 0.99f);

        var fieldSections = session.WorkingSections(BadlandsField)!;
        var holeLines = fieldSections.Single(s => Is(s.Name, "Exclusion Zones"))
            .Count(e => Is(e.Name, "exclusion") || Is(e.Name, "exclude"));
        var field = new SchemaField();
        field.ParseIni(Stream(IniLines.Text(fieldSections)), BadlandsField);
        field.IniFile = ContentPaths.DataValue(BadlandsField)!;
        field.ZoneName = BadlandsFieldZone;
        var builtField = items.GetAsteroidField(system, field)!;
        var loadedField = system.AsteroidFields.Single(f => Is(f.Zone!.Nickname, BadlandsFieldZone));
        output.WriteLine($"Badlands field from W: {holeLines} hole lines, {field.ExclusionZones!.Count} holes in the " +
                         $"parse, {builtField.ExclusionZones.Count} holes in the built field.");
        Assert.True(holeLines > 3, $"{holeLines} hole lines");
        Assert.Equal(holeLines, field.ExclusionZones.Count);
        Assert.Equal(loadedField.ExclusionZones.Select(e => e.Zone!.Nickname),
            builtField.ExclusionZones.Select(e => e.Zone!.Nickname));
        Assert.Equal((loadedField.CubeSize, loadedField.FillDist, loadedField.Cube!.Count),
            (builtField.CubeSize, builtField.FillDist, builtField.Cube!.Count));
        Assert.Equal(loadedField.DynamicAsteroids.Select(d => (d.Asteroid!.Nickname, d.Count)),
            builtField.DynamicAsteroids.Select(d => (d.Asteroid!.Nickname, d.Count)));
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>
    /// A new <c>[TexturePanels]</c> must come before the sections that name shapes, so an edit moves a lower
    /// <c>[AsteroidBillboards]</c> after it. No retail field file with <c>[AsteroidBillboards]</c> lacks
    /// <c>[TexturePanels]</c>. So a lower mod deletes the <c>[TexturePanels]</c> of a Li01 field file. The active mod
    /// deletes the <c>[AsteroidBillboards]</c>, adds <c>[TexturePanels]</c>, and adds the <c>[AsteroidBillboards]</c>
    /// again. The save writes the patch, and the merge of the play view and of the target build puts
    /// <c>[TexturePanels]</c> before <c>[AsteroidBillboards]</c>.
    /// </summary>
    /// <remarks>Result: the patch moves the lower <c>[AsteroidBillboards]</c> as a delete and a new section after the
    /// new <c>[TexturePanels]</c>. Each other lower section keeps its place.</remarks>
    [Fact]
    public void ALowerBillboardsSectionMovesAfterANewTexturePanels()
    {
        var baseFolder = GameDataPaths.RequireBase();
        var panels = BaseSections(baseFolder, DetroitField).First(s => Is(s.Name, "TexturePanels"));
        var lowerRoot = Path.Combine(Path.GetTempPath(), "openlancer-tests", Guid.NewGuid().ToString("N"));
        RetailWorkspace workspace;
        try
        {
            var lower = ModWorkspace.CreateMod(lowerRoot, "c6lower", "c6lower");
            var patch = Path.Combine(lower, "patches", DetroitField);
            Directory.CreateDirectory(Path.GetDirectoryName(patch)!);
            File.WriteAllText(patch, "[TexturePanels]\r\nol.delete = true\r\n", Encoding.ASCII);
            workspace = new RetailWorkspace(baseFolder, "c6spikemove", lowerMods: [lower]);
        }
        finally
        {
            Directory.Delete(lowerRoot, true);
        }
        using (workspace)
        {
            var session = workspace.Open();
            var before = Types(session, DetroitField);
            Assert.DoesNotContain("TexturePanels", before, StringComparer.OrdinalIgnoreCase);
            var billboards = new SectionRef(DetroitField, new SectionIdentity("AsteroidBillboards", null));
            var lines = session.Get(billboards)!.Entries;

            session.Execute(EditCommand.Group("Move the billboards after the panels",
            [
                EditCommand.DeleteSection(billboards),
                EditCommand.AddSection(DetroitField, "TexturePanels", Entries(panels)),
                EditCommand.AddSection(DetroitField, "AsteroidBillboards", lines),
            ]));
            var working = Types(session, DetroitField);
            var patch = session.SaveText(VfsPath.Normalize(DetroitField)!)!;
            output.WriteLine($"Lower order: {string.Join(", ", before)}");
            output.WriteLine($"W order: {string.Join(", ", working)}");
            output.WriteLine($"Patch:\n{patch}");
            var saved = session.Save();
            Assert.True(saved.Saved, string.Join("\n", saved.Problems));

            var profile = ModProfile.Load(workspace.ProfilePath);
            var view = PlayView.Build(profile, workspace.ModId);
            Assert.DoesNotContain(view.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var merged = Names(IniDocument.Parse(DetroitField, view.CreateFileSystem().ReadAllBytes(DetroitField))
                .Sections);
            var target = TargetBuild.Run(GameBase.Standard(baseFolder), profile.Mods, ModOverlay.StringsDllName,
                DllStringResourceWriter.Instance, ThornEvaluator.Instance, routeTables: true);
            Assert.DoesNotContain(target.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var targetOrder = Names(IniDocument.Parse(DetroitField, target.File(DetroitField)!.Bytes).Sections);
            output.WriteLine($"Merged order: {string.Join(", ", merged)}");

            Assert.Equal(working, merged, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(working, targetOrder, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(["TexturePanels", "AsteroidBillboards"], merged.TakeLast(2), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(before.Where(t => !Is(t, "AsteroidBillboards")), merged.SkipLast(2),
                StringComparer.OrdinalIgnoreCase);
            // The patch form: the lower section goes with a delete, and a new section comes after the new panels.
            var patchSections = IniDocument.Parse(DetroitField, Encoding.ASCII.GetBytes(patch)).Sections;
            Assert.Equal(["AsteroidBillboards", "TexturePanels", "AsteroidBillboards"], Names(patchSections),
                StringComparer.OrdinalIgnoreCase);
            Assert.Equal(["ol.delete"], patchSections[0].Select(e => e.Name));
        }
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>
    /// A whole nebula file of the mod in its own folder, <c>SOLAR\NEBULA</c> below
    /// <c>DATA\MODS\&lt;mod id&gt;</c>, with the sections of the Badlands nebula in W. A new <c>[Nebula]</c> of Li01
    /// names the file. The test records the save gate, the nebula file list and the engine data of the play view. It
    /// also records the files of the target build of Play in the game. The target build files go into a folder of the
    /// workspace at their install paths, as the install of a play copy writes them. The test makes no play copy with
    /// hard links to the game data. A delete of such a folder outside OpenLancer can change the attributes of the game
    /// files.
    /// </summary>
    /// <remarks>Result: the save passes, because the closed rule of <c>[Nebula] file</c> accepts a file that exists in
    /// W. In step 1 the list of the nebula files did not have the new file, because the list read only
    /// <c>DATA\SOLAR\NEBULA</c>. Since step 3 the list also reads the volume folders of the mods, so it has the new
    /// file before the save. The engine loads the new nebula in Li01 with its holes. The target build holds the file
    /// and a Li01 file that names it.</remarks>
    [Fact]
    public void AWholeNebulaFileOfTheModLoadsInPlayAndInTheTargetBuild()
    {
        var baseFolder = GameDataPaths.RequireBase();
        using var workspace = new RetailWorkspace(baseFolder, "c6spikefile");
        var session = workspace.Open();
        var file = ContentPaths.NewVolumeFile(workspace.ModId, "Nebula", "li01_spike_nebula");
        var value = ContentPaths.DataValue(file)!;
        var system = session.SystemPath(Li01)!;
        var sections = session.Sections(BadlandsNebula)
            .Select(s => new SectionEntries(s.Id.Type, session.Get(s)!.Entries)).ToList();

        session.Execute(EditCommand.Group("New nebula",
        [
            EditCommand.NewFile(file, sections),
            EditCommand.AddSection(system, "Nebula",
            [
                new EntryView("file", [new StringValue(value)]),
                new EntryView("zone", [new StringValue(DetroitZone)]),
            ]),
        ]));
        var gate = session.SaveProblems();
        var listed = session.Lists.List("nebula_file")!.Find(value) != null;
        var exists = session.Lists.FileExists(value);
        output.WriteLine($"Save gate: {gate.Count} problems. The nebula_file list has the file: {listed}. " +
                         $"FileExists: {exists}.");
        foreach (var problem in gate)
            output.WriteLine(problem.ToString());
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        Assert.DoesNotContain(gate, p => p.Severity == DiagnosticSeverity.Error);
        Assert.True(listed);
        Assert.True(exists);

        // The data of OpenLancer Play: the play view of the active mod, loaded by the engine.
        var view = PlayView.Build(ModProfile.Load(workspace.ProfilePath), workspace.ModId);
        var items = EngineDataLoader.Load(view.CreateFileSystem()).RequireComplete();
        var li01 = items.Systems.Get(Li01)!;
        var nebula = li01.Nebulae.Single(n => Is(n.SourceFile, value));
        var template = li01.Nebulae.Single(n => Is(n.Zone!.Nickname, BadlandsNebulaZone));
        Assert.Equal(DetroitZone, nebula.Zone!.Nickname, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(template.FogColor, nebula.FogColor);
        Assert.Equal(template.ExclusionZones!.Select(e => e.Zone!.Nickname),
            nebula.ExclusionZones!.Select(e => e.Zone!.Nickname));

        // The merge of Play in the game, written at the install paths as a play copy holds them.
        var build = TargetBuild.Run(GameBase.Standard(baseFolder), [Mod.Load(workspace.ModFolder)],
            ModOverlay.StringsDllName, DllStringResourceWriter.Instance, ThornEvaluator.Instance, routeTables: true);
        foreach (var problem in build.Diagnostics.Concat(TargetChecks.Run(build)))
            output.WriteLine(problem.ToString());
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var play = Path.Combine(workspace.Root, "play");
        string InPlay(string installPath) => Path.Combine(play, installPath.Replace('\\', Path.DirectorySeparatorChar));
        foreach (var target in build.Files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(InPlay(target.Path))!);
            File.WriteAllBytes(InPlay(target.Path), target.Bytes);
        }
        var copied = InPlay(build.File(file)!.Path);
        Assert.True(File.Exists(copied), file);
        Assert.Equal(sections.Select(s => s.Type), Names(IniDocument.ParseFile(copied)),
            StringComparer.OrdinalIgnoreCase);
        Assert.Contains(IniDocument.ParseFile(InPlay(build.File(system)!.Path)),
            s => Is(s.Name, "Nebula") && s["file"] is { } line && Is(line[0].ToString(), value));
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>
    /// The engine reads <c>bit_radius_random_variation</c> of <c>[Exterior]</c> and <c>max_velocity</c> and
    /// <c>max_angular_velocity</c> of <c>[DynamicAsteroids]</c> as decimal values, as retail does. The test finds each
    /// line of these keys with a fraction in the volume files of the retail game. Then it parses the file with the
    /// parser of the engine.
    /// </summary>
    /// <remarks>Result on vanilla 1.1 and on HD Edition 0.7.1: the files have 59 lines of
    /// <c>bit_radius_random_variation</c> with a fraction. They also have 1 such line of <c>max_velocity</c> and 2 of
    /// <c>max_angular_velocity</c>. Each value is below 1. Before OL-0085 and OL-0087, the engine read each of them as
    /// 0. Now it reads each value with its fraction.</remarks>
    [Fact]
    public void TheEngineKeepsTheRetailFractionsOfVolumeFilesForVanilla() =>
        AssertFractions(GameDataPaths.RequireBase());

    /// <inheritdoc cref="TheEngineKeepsTheRetailFractionsOfVolumeFilesForVanilla"/>
    [Fact]
    public void TheEngineKeepsTheRetailFractionsOfVolumeFilesForHdEdition() =>
        AssertFractions(GameDataPaths.RequireHde());

    /// <summary>
    /// The largest count of cube places of a retail field near the player. The count uses the rule of the product,
    /// with the culls of the renderer that need no GPU (see <see cref="FieldCubeCounter.CubePlaces"/>). The count of
    /// each field is the largest count at its camera points (see <see cref="FieldCubeCounter.CameraPoints"/>). The
    /// renderer keeps the cubes of a frame in an array of 4,000 cubes. Since OL-0086, the renderer stops at the end of
    /// the array and logs a warning.
    /// </summary>
    /// <remarks>Result on vanilla 1.1: the largest count is 766, in the Ew06 nomad field (cube size 500, fill distance
    /// 2500, cube mesh radius 329). This is far below 4,000. Without the empty cubes, the field keeps 392 places. No
    /// field of the 201 has a cube mesh radius larger than the half diagonal of the cube. The largest cube mesh
    /// radius is 0.85 times the cube size. Since OL-0088, the engine puts the center of each cube asteroid in its
    /// cube, as in retail.</remarks>
    [Fact]
    public void TheLargestRetailCubeCountOfVanillaIsBelowTheCubeArray()
    {
        var folder = GameDataPaths.RequireBase();
        var largest = AssertCubeCounts("vanilla 1.1", RetailGame.Instance.Data.Items, FileSystem.FromPath(folder));

        Assert.Equal((766, @"solar\asteroids\Ew06_nomad_asteroids.ini", 392, 0, 0), largest);
        Assert.True(largest.Count < CubeArray);
    }

    /// <summary>
    /// The largest count of cube places of an HD Edition field (see
    /// <see cref="TheLargestRetailCubeCountOfVanillaIsBelowTheCubeArray"/>).
    /// </summary>
    /// <remarks>Result on HD Edition 0.7.1: HD Edition gives many fields a larger fill distance than vanilla. The
    /// largest count is 4,896, in the St03b nomad field (cube size 400, fill distance 4000, cube mesh radius 247).
    /// Two fields have more than 4,000 places. At a camera point, the count is an upper bound of the cubes that the
    /// renderer keeps there. The view, the fog, the empty cubes and the holes remove most places. The St03b field
    /// keeps 2,377 places without the empty cubes. So the count rule cannot use 4,000 as its limit for retail data.
    /// The save check of the cube count and the bound checks of the renderer must take this result into
    /// account.</remarks>
    [Fact]
    public void TheLargestRetailCubeCountOfHdEditionPassesTheCubeArray()
    {
        var folder = GameDataPaths.RequireHde();
        var vfs = FileSystem.FromPath(folder);
        var largest = AssertCubeCounts("HD Edition 0.7.1", EngineDataLoader.Load(vfs).RequireComplete(), vfs);

        Assert.Equal((4896, @"solar\asteroids\St03b_nomad_asteroids.ini", 2377, 2, 0), largest);
        Assert.True(largest.Count > CubeArray);
    }

    /// <summary>The cube mesh radius of a field with the rule of the product (see
    /// <see cref="FieldCubeCounter.MeshRadius"/>): the largest radius of its cube asteroids.</summary>
    /// <param name="models">The vertices of the models that the helper read before, by path.</param>
    private static float CubeMeshRadius(AsteroidField field, FileSystem vfs, Dictionary<string, Vector3[]> models) =>
        field.Cube!.Max(asteroid =>
        {
            var path = asteroid.Archetype!.ModelFile!.ModelFile!;
            if (!models.TryGetValue(path, out var vertices))
                models[path] = vertices = FieldCubeCounter.Level0Vertices(vfs, path) ??
                                          throw new InvalidDataException($"{path} does not hold the mesh of its level 0.");
            return FieldCubeCounter.MeshRadius(vertices,
                AsteroidFieldShared.CubeOffset(asteroid.Position, field.CubeSize), asteroid.Rotation);
        });

    /// <summary>
    /// Prints the largest cube counts of the fields of a game. The renderer draws no cubes in a field without
    /// <c>[Cube]</c> asteroids, so the count leaves out such a field. The helper also checks that the cube mesh radius
    /// of each field is not smaller than the distance of its farthest asteroid center.
    /// </summary>
    /// <returns>The largest count and its file, and the count of that field without the empty cubes. Also the number
    /// of fields with more places than the cube array. Last, the number of fields with a cube mesh radius larger than
    /// the half diagonal of the cube.</returns>
    private (int Count, string File, int Filled, int Over, int BeyondHalfDiagonal) AssertCubeCounts(string game,
        GameItemDb items, FileSystem vfs)
    {
        var fields = items.Systems
            .SelectMany(s => s.AsteroidFields.Select(f => (System: s.Nickname, Field: f)))
            .ToList();
        var withCubes = fields.Where(f => f.Field.Cube is { Count: > 0 }).ToList();
        Assert.All(withCubes, f => Assert.True(f.Field.Zone != null && f.Field.CubeSize > 0, f.Field.SourceFile));
        var models = new Dictionary<string, Vector3[]>(StringComparer.OrdinalIgnoreCase);
        var counts = withCubes
            .Select(f => (f.System, f.Field, Radius: CubeMeshRadius(f.Field, vfs, models)))
            .Select(f => (f.System, f.Field, f.Radius, Places: FieldCubeCounter.CameraPoints(f.Field.Zone!)
                .Select(p => FieldCubeCounter.CubePlaces(f.Field.Zone!, f.Field.CubeSize, f.Field.FillDist, f.Radius, p))
                .MaxBy(p => p.Count)!))
            .OrderByDescending(c => c.Places.Count)
            .ToList();
        var largest = counts[0];
        var filled = largest.Places.Count(c =>
            AsteroidFieldShared.CubeExists(c, largest.Field.EmptyCubeFrequency, out _));
        var beyond = counts.Count(c => c.Radius > c.Field.CubeSize * MathF.Sqrt(3) / 2);
        output.WriteLine($"{game}: {fields.Count} fields, {counts.Count} with cube asteroids. Largest cube count " +
                         $"{largest.Places.Count} in {largest.System} {largest.Field.SourceFile} (zone " +
                         $"{largest.Field.Zone!.Nickname}, cube_size {largest.Field.CubeSize}, fill_dist " +
                         $"{largest.Field.FillDist}, cube mesh radius {largest.Radius:0.0}). Without the empty cubes: " +
                         $"{filled}.");
        foreach (var next in counts.Skip(1).Take(5))
        {
            output.WriteLine($"  next: {next.Places.Count} in {next.System} {next.Field.SourceFile} (cube mesh " +
                             $"radius {next.Radius:0.0})");
        }
        var over = counts.Count(c => c.Places.Count > CubeArray);
        output.WriteLine($"  fields with more than {CubeArray} places: {over}");
        output.WriteLine($"  fields with a cube mesh radius larger than the half diagonal: {beyond}, largest ratio " +
                         $"{counts.Max(c => c.Radius / c.Field.CubeSize):0.00} times the cube size");

        Assert.All(counts, c => Assert.True(
            c.Radius >= c.Field.Cube!.Max(a => AsteroidFieldShared.CubeOffset(a.Position, c.Field.CubeSize).Length()),
            c.Field.SourceFile));
        return (largest.Places.Count, largest.Field.SourceFile, filled, over, beyond);
    }

    private void AssertFractions(string root)
    {
        var fs = FileSystem.FromPath(root);
        var found = new List<(string File, string Key, float Raw, float Engine)>();
        foreach (var path in VfsFiles.Find(fs, ".ini", @"DATA\SOLAR\NEBULA")
                     .Concat(VfsFiles.Find(fs, ".ini", @"DATA\SOLAR\ASTEROIDS")))
        {
            List<Section> sections;
            try
            {
                sections = IniDocument.Parse(path, fs.ReadAllBytes(path)).Sections;
            }
            catch (Exception e) when (e is InvalidDataException or FormatException)
            {
                continue;
            }
            var exterior = sections.FirstOrDefault(s => Is(s.Name, "Exterior"));
            var moving = sections.Where(s => Is(s.Name, "DynamicAsteroids")).ToList();
            if (Fraction(exterior, "bit_radius_random_variation") is { } variation)
            {
                var nebula = new SchemaNebula();
                nebula.ParseIni(path, fs);
                found.Add((path, "bit_radius_random_variation", variation,
                    nebula.Exterior!.BitRadiusRandomVariation!.Value));
            }
            var rocks = moving.Select((s, i) => (Section: s, Index: i))
                .SelectMany(m => new[] { "max_velocity", "max_angular_velocity" }
                    .Select(k => (m.Index, Key: k, Raw: Fraction(m.Section, k))))
                .Where(r => r.Raw != null)
                .ToList();
            if (rocks.Count > 0)
            {
                var field = new SchemaField();
                field.ParseIni(path, fs);
                foreach (var (index, key, raw) in rocks)
                {
                    var parsed = field.DynamicAsteroids[index];
                    found.Add((path, key, raw!.Value,
                        (key == "max_velocity" ? parsed.MaxVelocity : parsed.MaxAngularVelocity)!.Value));
                }
            }
        }
        foreach (var group in found.GroupBy(f => f.Key))
        {
            output.WriteLine($"{group.Key}: {group.Count()} lines with a fraction, engine values " +
                             $"{string.Join(", ", group.Select(f => f.Engine).Distinct())}.");
        }
        foreach (var line in found.Where(f => f.Key != "bit_radius_random_variation"))
            output.WriteLine($"  {line.File} {line.Key} = {line.Raw} gives {line.Engine}");

        Assert.All(found, f => Assert.Equal(f.Raw, f.Engine));
        Assert.All(found, f => Assert.InRange(f.Engine, 0.01f, 0.99f));
        Assert.Equal(59, found.Count(f => f.Key == "bit_radius_random_variation"));
        Assert.Equal(1, found.Count(f => f.Key == "max_velocity"));
        Assert.Equal(2, found.Count(f => f.Key == "max_angular_velocity"));
    }

    /// <summary>The value of the first line of a key in a section when it has a fraction, else null.</summary>
    private static float? Fraction(Section? section, string key) =>
        section?.FirstOrDefault(e => Is(e.Name, key)) is { Count: > 0 } line && line[0].ToSingle() is var value &&
        value != MathF.Floor(value)
            ? value
            : null;

    private static List<Section> BaseSections(string baseFolder, string path) =>
        IniDocument.Parse(path, FileSystem.FromPath(baseFolder).ReadAllBytes(path)).Sections;

    private static List<EntryView> Entries(Section section) =>
        section.Select(e => new EntryView(e.Name, e.ToArray())).ToList();

    private static List<string> Types(EditSession session, string path) =>
        session.Sections(path).Select(s => s.Id.Type).ToList();

    private static List<string> Names(IEnumerable<Section> sections) => sections.Select(s => s.Name).ToList();

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static MemoryStream Stream(string text) => new(IniDocument.TextEncoding.GetBytes(text));
}
