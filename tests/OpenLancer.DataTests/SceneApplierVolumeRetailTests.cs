using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using LibreLancer;
using LibreLancer.Data.GameData.World;
using LibreLancer.World.Components;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Runtime.Scene;
using OpenLancer.Tests;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the live scene of the nebulae and the asteroid fields (content phase C7, step 2), in vanilla 1.1
/// and in HD Edition 0.7.1. Each volume of the retail data builds from W to the item that the load of the data gave.
/// In a headless Li01 scene, a new nebula, a change of its file, a delete and their undo show in the scene, with one
/// rebuild of the renderer for each run. A change of the file of a nebula of the game data shows too. A duplicate of a
/// field with a copy of its file shows at once. The tests only read the game data, and they hold no retail text.
/// </summary>
public sealed class SceneApplierVolumeRetailTests(ITestOutputHelper output)
{
    private const string Li01 = "Li01";
    private const string BadlandsNebula = "Zone_Li01_Badlands_Nebula";
    private const string BadlandsField = "Zone_Li01_Badlands_Asteroids";

    /// <summary>A Li01 zone that holds an asteroid field and no nebula.</summary>
    private const string DetroitField = "Zone_Li01_Detroit_debris_001";

    static SceneApplierVolumeRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>Each nebula and asteroid field of vanilla 1.1 builds from its file in W to the item of the load, value
    /// by value. So the text path of the builder gives the Scene the volumes of the game data.</summary>
    /// <remarks>Result: vanilla 1.1 has 259 volume sections in the system files. The load dropped none of them, and
    /// each builds to its loaded item.</remarks>
    [Fact]
    public void EachVanillaVolumeBuildsFromWToTheItemOfTheLoad()
    {
        var baseFolder = GameDataPaths.RequireBase();
        AssertEachVolumeBuilds(baseFolder, RetailGame.Instance, "vanilla 1.1", 259);
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    /// <remarks>Result: HD Edition 0.7.1 has 258 volume sections. The load dropped none of them, and each builds to its
    /// loaded item.</remarks>
    [Fact]
    public void EachHdEditionVolumeBuildsFromWToTheItemOfTheLoad() =>
        AssertEachVolumeBuilds(GameDataPaths.RequireHde(), RetailGame.HdEdition, "HD Edition 0.7.1", 258);

    /// <summary>A new nebula in Li01 with a copy of the Badlands file shows at once. A change of its file, a delete and
    /// each undo show too. Each run rebuilds the renderer once, and the undo of the add takes the nebula out of the
    /// renderer.</summary>
    [Fact]
    public void ANewNebulaOfVanillaShowsWithItsChangesAndItsUndo()
    {
        var baseFolder = GameDataPaths.RequireBase();
        AssertNewNebula(baseFolder, RetailGame.Instance);
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    [Fact]
    public void ANewNebulaOfHdEditionShowsWithItsChangesAndItsUndo() =>
        AssertNewNebula(GameDataPaths.RequireHde(), RetailGame.HdEdition);

    /// <summary>A change of the fog color of the Badlands nebula of Li01 patches its file of the game data. The Scene
    /// shows the change at once in the same item, with one rebuild of the renderer. The undo gives the loaded color
    /// back.</summary>
    [Fact]
    public void AChangeOfAVanillaNebulaFileShowsWithItsUndo()
    {
        var baseFolder = GameDataPaths.RequireBase();
        AssertNebulaFileChange(baseFolder, RetailGame.Instance);
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    [Fact]
    public void AChangeOfAnHdEditionNebulaFileShowsWithItsUndo() =>
        AssertNebulaFileChange(GameDataPaths.RequireHde(), RetailGame.HdEdition);

    /// <summary>A duplicate of a Li01 field with a copy of its file shows at once, with its own world object and the
    /// cube asteroids of the original.</summary>
    [Fact]
    public void ADuplicateOfAVanillaFieldWithAFileCopyShowsAtOnce()
    {
        var baseFolder = GameDataPaths.RequireBase();
        AssertDuplicateField(baseFolder, RetailGame.Instance);
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    [Fact]
    public void ADuplicateOfAnHdEditionFieldWithAFileCopyShowsAtOnce() =>
        AssertDuplicateField(GameDataPaths.RequireHde(), RetailGame.HdEdition);

    /// <summary>
    /// The time of a build of the Badlands nebula and field of Li01 from W: the text of the file, the parse and the
    /// build of the engine. The renderer builds its part again in the editor window, so the owner check of the editor
    /// measures that part. The test prints the times and asserts no limit.
    /// </summary>
    /// <remarks>Result on vanilla 1.1: the first build of the nebula takes about 50 ms, because it reads the file and
    /// starts the code. Each next build of the nebula or the field takes less than 1 ms.</remarks>
    [Fact]
    public void TheBuildTimesOfTheBadlandsVolumes()
    {
        var baseFolder = GameDataPaths.RequireBase();
        using var workspace = new RetailWorkspace(baseFolder, "c7buildtime");
        var session = workspace.Open();
        var data = RetailGame.Instance;
        var system = data.Data.Items.Systems.Get(Li01)!;
        var path = session.SystemPath(Li01)!;
        foreach (var zone in new[] { BadlandsNebula, BadlandsField })
        {
            var section = session.Sections(path).Single(s => VolumeSection(s) && Is(s.Id.Key, zone));
            var first = Stopwatch.StartNew();
            Assert.NotNull(VolumeBuilder.Build(session, data.Data.Items, system, section, shown: true).Item);
            var cold = first.Elapsed.TotalMilliseconds;
            var times = new double[7];
            for (var i = 0; i < times.Length; i++)
            {
                var timer = Stopwatch.StartNew();
                Assert.NotNull(VolumeBuilder.Build(session, data.Data.Items, system, section, shown: true).Item);
                times[i] = timer.Elapsed.TotalMilliseconds;
            }
            output.WriteLine($"{section.Id}: first build {cold:0.0} ms, then {string.Join(", ", times.Select(t =>
                t.ToString("0.0")))} ms, median {times.Order().ElementAt(times.Length / 2):0.0} ms.");
        }
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    private void AssertEachVolumeBuilds(string folder, RetailGame game, string name, int sections)
    {
        using var workspace = new RetailWorkspace(folder, "c7volumes");
        var session = workspace.Open();
        var items = game.Data.Items;
        var count = 0;
        var notLoaded = new List<string>();
        var clock = Stopwatch.StartNew();
        foreach (var system in items.Systems)
        {
            if (session.SystemPath(system.Nickname) is not { } path)
                continue;
            var loaded = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in system.Nebulae.Select(n => (n.Zone!.Nickname, (object)n))
                         .Concat(system.AsteroidFields.Select(f => (f.Zone!.Nickname, (object)f))))
            {
                var key = (item.Item2 is Nebula ? "n:" : "f:") + item.Nickname;
                if (!loaded.TryGetValue(key, out var list))
                    loaded[key] = list = [];
                list.Add(item.Item2);
            }
            foreach (var section in session.Sections(path).Where(VolumeSection))
            {
                count++;
                var key = (Is(section.Id.Type, "Nebula") ? "n:" : "f:") + section.Id.Key;
                var built = VolumeBuilder.Build(session, items, system, section, shown: true);
                if (!loaded.TryGetValue(key, out var list) || section.Id.Ordinal >= list.Count)
                {
                    // The load dropped the volume, so the builder must give a problem too.
                    notLoaded.Add($"{system.Nickname} {section.Id}: {built.Problem}");
                    Assert.Null(built.Item);
                    continue;
                }
                Assert.True(built.Item != null, $"{system.Nickname} {section.Id}: {built.Problem}");
                VolumeAssert.Same(list[section.Id.Ordinal], built.Item, $"{system.Nickname} {section.Id}");
            }
        }
        output.WriteLine($"{name}: {count} volume sections built in {clock.Elapsed.TotalSeconds:0.0} s. Not in the " +
                         $"loaded data: {notLoaded.Count}.");
        foreach (var line in notLoaded)
            output.WriteLine($"  {line}");
        Assert.Equal(sections, count);
        Assert.Empty(notLoaded);
    }

    private static void AssertNewNebula(string folder, RetailGame game)
    {
        using var workspace = new RetailWorkspace(folder, "c7newnebula");
        var session = workspace.Open();
        using var scene = new HeadlessScene(session, Li01, game.Data, game.Resources);
        Assert.Equal(0, scene.Applier.CatchUp());
        var path = scene.Applier.SystemPath!;
        var template = session.Sections(path).Single(s => Is(s.Id.Type, "Nebula") && Is(s.Id.Key, BadlandsNebula));
        var plan = VolumePlans.Create(session, Li01, VolumeKind.Nebula, template, VolumeFileMode.Copy,
            "li01_c7_cloud", new VolumeZone(Position: new Vector3(30000, 0, 30000)));
        Assert.True(plan.Command != null, string.Join(" ", plan.Refusals.Select(r => r.Message)));
        var badlands = scene.System.Nebulae.Single(n => n.Zone!.Nickname == BadlandsNebula);

        session.Execute(plan.Command!);
        scene.Applier.Run();

        var added = scene.System.Nebulae.Single(n => Is(n.Zone!.Nickname, plan.Zone!.Id.Key));
        Assert.Equal(plan.Volume, scene.Applier.SectionOf(added));
        Assert.Empty(scene.Applier.Problems(plan.Volume!));
        Assert.Equal(badlands.FogColor, added.FogColor);
        Assert.Equal(badlands.ExteriorBitRadius, added.ExteriorBitRadius);
        // A copy has no holes, because each hole names a zone at the place of the template.
        Assert.Empty(added.ExclusionZones!);
        Assert.Equal(1, scene.Host.VolumeLoads);

        var fog = session.Sections(plan.File!).Single(s => Is(s.Id.Type, "Fog"));
        session.Execute(EditCommand.SetLinesFromText(fog, "color", ["200, 40, 10"]));
        scene.Applier.Run();
        Assert.Same(added, scene.System.Nebulae.Single(n => Is(n.Zone!.Nickname, plan.Zone!.Id.Key)));
        Assert.Equal(200 / 255f, added.FogColor.R);
        Assert.NotEqual(badlands.FogColor, added.FogColor);
        Assert.Equal(2, scene.Host.VolumeLoads);

        session.Execute(EditCommand.DeleteSection(plan.Volume!));
        scene.Applier.Run();
        Assert.DoesNotContain(added, scene.System.Nebulae);
        Assert.Equal(3, scene.Host.VolumeLoads);
        session.Undo();
        scene.Applier.Run();
        Assert.Contains(added, scene.System.Nebulae);
        Assert.Equal(4, scene.Host.VolumeLoads);

        // The undo of the color and of the add: the renderer then builds the volumes without the new nebula.
        session.Undo();
        scene.Applier.Run();
        Assert.Equal(badlands.FogColor, added.FogColor);
        session.Undo();
        scene.Applier.Run();
        Assert.DoesNotContain(added, scene.System.Nebulae);
        Assert.Null(scene.Applier.SectionOf(added));
        Assert.Equal(6, scene.Host.VolumeLoads);
        Assert.False(scene.Applier.HasPending);
    }

    private static void AssertNebulaFileChange(string folder, RetailGame game)
    {
        using var workspace = new RetailWorkspace(folder, "c7filechange");
        var session = workspace.Open();
        using var scene = new HeadlessScene(session, Li01, game.Data, game.Resources);
        Assert.Equal(0, scene.Applier.CatchUp());
        var badlands = scene.System.Nebulae.Single(n => n.Zone!.Nickname == BadlandsNebula);
        var section = scene.SectionOf(badlands);
        var loaded = badlands.FogColor;
        Assert.NotEqual(200 / 255f, loaded.R);
        var fog = session.Sections(session.DataPath(badlands.SourceFile!)!).Single(s => Is(s.Id.Type, "Fog"));

        session.Execute(EditCommand.SetLinesFromText(fog, "color", ["200, 40, 10"]));
        scene.Applier.Run();

        Assert.Same(badlands, scene.System.Nebulae.Single(n => n.Zone!.Nickname == BadlandsNebula));
        Assert.Equal((200 / 255f, 40 / 255f, 10 / 255f),
            (badlands.FogColor.R, badlands.FogColor.G, badlands.FogColor.B));
        Assert.Empty(scene.Applier.Problems(section));
        Assert.Equal(1, scene.Host.VolumeLoads);

        session.Undo();
        scene.Applier.Run();
        Assert.Equal(loaded, badlands.FogColor);
        Assert.Equal(2, scene.Host.VolumeLoads);
        Assert.False(scene.Applier.HasPending);
    }

    private static void AssertDuplicateField(string folder, RetailGame game)
    {
        using var workspace = new RetailWorkspace(folder, "c7duplicate");
        var session = workspace.Open();
        using var scene = new HeadlessScene(session, Li01, game.Data, game.Resources);
        scene.Applier.CatchUp();
        var original = scene.System.AsteroidFields.Single(f => f.Zone!.Nickname == DetroitField);
        var section = scene.SectionOf(original);
        var before = scene.System.AsteroidFields.ToList();
        var fields = before.Count;
        var plan = ScenePlans.Duplicate(session, [section], VolumeFileMode.Copy);
        Assert.True(plan.Command != null, string.Join(" ", plan.Refusals.Select(r => r.Message)));

        session.Execute(plan.Command!);
        scene.Applier.Run();

        Assert.Equal(fields + 1, scene.System.AsteroidFields.Count);
        var copy = scene.System.AsteroidFields.Single(f => !before.Contains(f));
        var copySection = scene.SectionOf(copy);
        Assert.Empty(scene.Applier.Problems(copySection));
        Assert.StartsWith(@"MODS\", copy.SourceFile, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(original.SourceFile, copy.SourceFile);
        Assert.Equal(original.Cube!.Count, copy.Cube!.Count);
        Assert.Equal((original.CubeSize, original.FillDist), (copy.CubeSize, copy.FillDist));
        Assert.Same(scene.System.ZoneDict[copy.Zone!.Nickname], copy.Zone);
        Assert.Contains(scene.World.Objects, o => o.TryGetComponent<AsteroidFieldComponent>(out var c) &&
                                                  ReferenceEquals(c.Field, copy));
        Assert.Equal(1, scene.Host.VolumeLoads);

        session.Undo();
        scene.Applier.Run();
        Assert.Equal(fields, scene.System.AsteroidFields.Count);
        Assert.DoesNotContain(scene.World.Objects, o => o.TryGetComponent<AsteroidFieldComponent>(out var c) &&
                                                        ReferenceEquals(c.Field, copy));
    }

    private static bool VolumeSection(SectionRef section) =>
        Is(section.Id.Type, "Nebula") || Is(section.Id.Type, "Asteroids");

    private static bool Is(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
