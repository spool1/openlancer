using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using LibreLancer;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Export;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Validation;
using OpenLancer.Runtime.Play;
using OpenLancer.Runtime.Strings;
using OpenLancer.Runtime.Thn;
using Xunit;
using SchemaField = LibreLancer.Data.Schema.Universe.AsteroidField;
using SchemaNebula = LibreLancer.Data.Schema.Universe.Nebula;

namespace OpenLancer.DataTests;

/// <summary>
/// The plans of new nebulae and asteroid fields on the retail data (content phase C6, step 5). Each test writes its
/// files in a <see cref="RetailWorkspace"/> below the temporary folder. The tests only read the game data, and they hold
/// no retail text.
/// </summary>
public sealed class VolumeCreateRetailTests(ITestOutputHelper output)
{
    private const string Li01 = "li01";
    private const string BadlandsNebulaZone = "Zone_Li01_Badlands_Nebula";

    static VolumeCreateRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>A copy of each nebula file and each asteroid field file of vanilla 1.1 has the sections of its file. The
    /// copy has no holes and no loot of the hole zones.</summary>
    /// <remarks>Result: vanilla 1.1 has 57 nebula files and 151 field files. Their copies leave out 635 holes and 18
    /// loot sections of a zone. HD Edition 0.7.1 has 57 and 150 files, and the copies leave out 637 holes and 19 loot
    /// sections.</remarks>
    [Fact]
    public void ACopyOfEachVanillaVolumeFileHasTheSectionsOfItsFile()
    {
        var baseFolder = GameDataPaths.RequireBase();
        CopyEach(baseFolder, "c6copies", "vanilla 1.1");
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    [Fact]
    public void ACopyOfEachHdEditionVolumeFileHasTheSectionsOfItsFile() =>
        CopyEach(GameDataPaths.RequireHde(), "c6copieshd", "HD Edition 0.7.1");

    /// <summary>
    /// A new nebula in Li01 with a copy of the Badlands file, a new zone and a name. The patch of Li01 holds only the new
    /// zone and the new [Nebula]. After the save, the data of OpenLancer Play has the new nebula in Li01 with its zone and
    /// the fog of the template. The merge of Play in the game holds the new file at its install path, and the merged Li01
    /// names it.
    /// </summary>
    [Fact]
    public void ANewNebulaOfLi01SavesAsNewSectionsAndLoadsInPlay()
    {
        var baseFolder = GameDataPaths.RequireBase();
        using var workspace = new RetailWorkspace(baseFolder, "c6create");
        var session = workspace.Open();
        var system = session.SystemPath(Li01)!;
        var template = session.Sections(system).Single(s => Is(s.Id.Type, "Nebula") && Is(s.Id.Key!, BadlandsNebulaZone));

        var plan = VolumePlans.Create(session, Li01, VolumeKind.Nebula, template, VolumeFileMode.Copy, "li01_blue_cloud",
            new VolumeZone(Position: new Vector3(-30000, 0, 30000), Name: "Blue Cloud"));
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
        var patch = session.SaveText(VfsPath.Normalize(system)!)!;
        output.WriteLine($"Patch of Li01:\n{patch}");
        foreach (var warning in plan.Warnings)
            output.WriteLine(warning.Message);
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));

        var patchSections = IniDocument.Parse(system, Encoding.ASCII.GetBytes(patch)).Sections;
        Assert.Equal(["zone", "Nebula"], patchSections.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        Assert.All(patchSections, s => Assert.Contains(s, e => Is(e.Name, "ol.new")));
        var value = ContentPaths.DataValue(plan.File!)!;
        var zone = plan.Zone!.Id.Key!;

        // The data of OpenLancer Play: the play view of the active mod, loaded by the engine.
        var view = PlayView.Build(ModProfile.Load(workspace.ProfilePath), workspace.ModId);
        var items = EngineDataLoader.Load(view.CreateFileSystem()).RequireComplete();
        var li01 = items.Systems.Get(Li01)!;
        var nebula = li01.Nebulae.Single(n => Is(n.SourceFile, value));
        var badlands = li01.Nebulae.Single(n => Is(n.Zone!.Nickname, BadlandsNebulaZone));
        Assert.Equal(zone, nebula.Zone!.Nickname, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(badlands.FogColor, nebula.FogColor);
        Assert.Empty(nebula.ExclusionZones!);

        // The merge of Play in the game, written at the install paths as a play copy holds them.
        var build = TargetBuild.Run(GameBase.Standard(baseFolder), [Mod.Load(workspace.ModFolder)],
            ModOverlay.StringsDllName, DllStringResourceWriter.Instance, ThornEvaluator.Instance, routeTables: true);
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var play = Path.Combine(workspace.Root, "play");
        string InPlay(string installPath) => Path.Combine(play, installPath.Replace('\\', Path.DirectorySeparatorChar));
        foreach (var target in build.Files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(InPlay(target.Path))!);
            File.WriteAllBytes(InPlay(target.Path), target.Bytes);
        }
        Assert.True(File.Exists(InPlay(build.File(plan.File!)!.Path)), plan.File);
        Assert.Contains(IniDocument.ParseFile(InPlay(build.File(system)!.Path)),
            s => Is(s.Name, "Nebula") && s["file"] is { } line && Is(line[0].ToString()!, value));
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>
    /// Makes a new nebula or field in Li01 with a copy of each volume file of a game. Then it compares the new file with
    /// its source. The expected text is the source without the holes and without the loot sections of a zone. The
    /// engine parser reads the new file without holes. One Undo takes each new item back.
    /// </summary>
    private void CopyEach(string baseFolder, string modId, string game)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var counts = new Dictionary<string, int> { ["Nebula"] = 0, ["Asteroids"] = 0 };
        var (holes, loot) = (0, 0);
        foreach (var type in counts.Keys.ToList())
        {
            foreach (var file in session.FieldFiles.Files(type))
            {
                var template = session.FieldFiles.UsersOf(file)[0];
                var source = session.WorkingSections(file)!;
                var plan = VolumePlans.Create(session, Li01, type == "Nebula" ? VolumeKind.Nebula : VolumeKind.AsteroidField,
                    template, VolumeFileMode.Copy, null,
                    new VolumeZone(Position: Vector3.Zero, Shape: ZoneShape.SPHERE, Size: [1000]));
                Assert.True(plan.CanRun, $"{file}: {string.Join("\n", plan.Refusals.Select(r => r.Message))}");
                session.Execute(plan.Command!);

                var expected = Expected(source, ref holes, ref loot);
                var copy = session.WorkingSections(plan.File!)!;
                Assert.Equal(IniLines.Text(expected), IniLines.Text(copy));
                var text = new MemoryStream(IniDocument.TextEncoding.GetBytes(IniLines.Text(copy)));
                if (type == "Nebula")
                {
                    var parsed = new SchemaNebula();
                    parsed.ParseIni(text, plan.File!);
                    Assert.Empty(parsed.ExclusionZones);
                }
                else
                {
                    var parsed = new SchemaField();
                    parsed.ParseIni(text, plan.File!);
                    Assert.Empty(parsed.ExclusionZones ?? []);
                    Assert.DoesNotContain(parsed.LootableZones, z => z.Zone != null);
                }
                session.Undo();
                Assert.Null(session.WorkingSections(plan.File!));
                counts[type]++;
            }
        }
        output.WriteLine($"{game}: copied {counts["Nebula"]} nebula files and {counts["Asteroids"]} field files. The copies " +
                         $"left out {holes} holes and {loot} loot sections of a zone.");
        Assert.True(counts["Nebula"] > 50 && counts["Asteroids"] > 100, string.Join(", ", counts));
        Assert.False(session.CanUndo);
    }

    /// <summary>The sections of a source file without the holes of <c>[Exclusion Zones]</c> and without each
    /// <c>[LootableZone]</c> with a zone. The lines before the first hole stay.</summary>
    private static List<Section> Expected(IReadOnlyList<Section> source, ref int holes, ref int loot)
    {
        var result = new List<Section>();
        foreach (var section in source)
        {
            if (Is(section.Name, "LootableZone") && section.Any(e => Is(e.Name, "zone") && e.Count > 0 &&
                                                                  e[0].ToString()!.Trim().Length > 0))
            {
                loot++;
                continue;
            }
            if (!Is(section.Name, "Exclusion Zones"))
            {
                result.Add(section);
                continue;
            }
            var kept = new Section(section.Name);
            foreach (var entry in section.TakeWhile(e => !Is(e.Name, "exclusion") && !Is(e.Name, "exclude")))
                kept.Add(entry);
            holes += section.Count(e => Is(e.Name, "exclusion") || Is(e.Name, "exclude"));
            result.Add(kept);
        }
        return result;
    }

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
