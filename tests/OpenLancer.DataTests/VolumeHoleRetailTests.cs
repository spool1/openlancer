using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Validation;
using OpenLancer.Runtime.Play;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The hole plans on the retail data (content phase C7, step 4). A hole with a wall goes into the Crow nebula of Bw05,
/// and a hole around Buffalo Base goes into the nebula and the field of the Badlands of Li01. After the save, a new
/// session reads each file with its old holes and the new hole at the end. The data of OpenLancer Play has the same
/// holes. A wall opacity without a wall refuses, because the retail games give it to the wall of an earlier hole of the
/// Crow nebula. Each test writes its files in a <see cref="RetailWorkspace"/> below the temporary folder. The tests only
/// read the game data, and they hold no retail text.
/// </summary>
public sealed class VolumeHoleRetailTests(ITestOutputHelper output)
{
    static VolumeHoleRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>Result on vanilla 1.1: the Crow nebula has 12 holes before and 13 after. The nebula of the Badlands has
    /// 3 and 4, and its field 14 and 15.</summary>
    [Fact]
    public void TheNewHolesOfVanillaSaveAndMerge()
    {
        var baseFolder = GameDataPaths.RequireBase();
        Cut(baseFolder, "c7holes");
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1, with the same counts.</summary>
    [Fact]
    public void TheNewHolesOfHdEditionSaveAndMerge() => Cut(GameDataPaths.RequireHde(), "c7holeshd");

    private void Cut(string baseFolder, string modId)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var bw05 = session.SystemPath("Bw05")!;
        var li01 = session.SystemPath("Li01")!;
        var crow = Section(session, bw05, "Nebula", "Zone_Bw05_Crow_nebula");
        var badlands = Section(session, li01, "Nebula", "Zone_Li01_Badlands_Nebula");
        var rocks = Section(session, li01, "Asteroids", "Zone_Li01_Badlands_Asteroids");
        var buffalo = Section(session, li01, "Object", "Li01_12");
        var crowFile = File(session, crow);
        var files = new[] { crowFile, File(session, badlands), File(session, rocks) };
        var before = files.Select(f => Holes(session, f)).ToList();
        var wall = session.WorkingSections(crowFile)!.First(s => Is(s.Name, ExclusionHoles.SectionType))
            .First(e => Is(e.Name, "zone_shell"))[0].ToString()!;
        var center = SceneSections.Position(session.Get(ScenePlans.ZoneOf(session, crow)!)!)!.Value;

        var place = new HoleZone(Position: center + new Vector3(0, 0, 20000), Size: [2000]);
        var loose = VolumePlans.CutHole(session, [crow], place, new HoleValues(WallOpacity: 0.2f));
        Assert.Equal(VolumePlans.WallValueNeedsWall, Assert.Single(loose.Refusals).Rule);
        var crowHole = VolumePlans.CutHole(session, [crow], place,
            new HoleValues(FogFar: 4000, Wall: wall, WallScale: 1, WallOpacity: 0.5f));
        Assert.True(crowHole.CanRun, string.Join("\n", crowHole.Refusals.Select(r => r.Message)));
        session.Execute(crowHole.Command!);
        var buffaloHole = VolumePlans.CutHole(session, [badlands, rocks], new HoleZone(Around: buffalo), HoleValues.None);
        Assert.True(buffaloHole.CanRun, string.Join("\n", buffaloHole.Refusals.Select(r => r.Message)));
        session.Execute(buffaloHole.Command!);
        var names = new[] { crowHole.Zone!.Id.Key!, buffaloHole.Zone!.Id.Key!, buffaloHole.Zone!.Id.Key! };
        output.WriteLine($"New holes: {names[0]} in the Crow nebula, {names[1]} around Buffalo Base.");
        foreach (var note in crowHole.Notes.Concat(buffaloHole.Notes))
            output.WriteLine(note);
        Assert.Contains("property_flags = 196608", Lines(session, buffaloHole.Zone));
        Assert.Contains("size = 3000", Lines(session, buffaloHole.Zone));
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));

        // A new session reads the merge of the patches with the game data.
        var merged = workspace.Open();
        for (var i = 0; i < files.Length; i++)
        {
            var holes = Holes(merged, files[i]);
            output.WriteLine($"{files[i]}: {before[i].Count} holes before, {holes.Count} after.");
            Assert.Equal([.. before[i], names[i]], holes);
        }
        Assert.Equal(["exclusion", "fog_far", "zone_shell", "shell_scalar", "max_alpha"],
            merged.WorkingSections(crowFile)!.First(s => Is(s.Name, ExclusionHoles.SectionType))
                .SkipWhile(e => !(Is(e.Name, "exclusion") && Is(e[0].ToString(), names[0]))).Select(e => e.Name));

        // The data of OpenLancer Play: the play view of the active mod, loaded by the engine.
        var view = PlayView.Build(ModProfile.Load(workspace.ProfilePath), workspace.ModId);
        var items = EngineDataLoader.Load(view.CreateFileSystem()).RequireComplete();
        var playCrow = items.Systems.Get("Bw05")!.Nebulae.Single(n => Is(n.Zone!.Nickname, "Zone_Bw05_Crow_nebula"));
        var playBadlands = items.Systems.Get("Li01")!.Nebulae.Single(n => Is(n.Zone!.Nickname, "Zone_Li01_Badlands_Nebula"));
        var playRocks = items.Systems.Get("Li01")!.AsteroidFields
            .Single(f => Is(f.Zone!.Nickname, "Zone_Li01_Badlands_Asteroids"));
        var newCrow = playCrow.ExclusionZones!.Last();
        Assert.Equal((names[0], 4000f, 0.5f), (newCrow.Zone!.Nickname, newCrow.FogFar, newCrow.ShellMaxAlpha));
        Assert.Equal(names[1], playBadlands.ExclusionZones!.Last().Zone!.Nickname, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(names[2], playRocks.ExclusionZones.Last().Zone!.Nickname, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(before[2].Count + 1, playRocks.ExclusionZones.Count);
    }

    private static SectionRef Section(EditSession session, string path, string type, string key) =>
        session.Sections(path).Single(s => Is(s.Id.Type, type) && Is(s.Id.Key, key));

    /// <summary>The install path of the file of a nebula or a field in W.</summary>
    private static string File(EditSession session, SectionRef volume) =>
        session.StoredPath(session.DataPath(SceneSections.Last(session.Get(volume)!, "file")!)!);

    /// <summary>The zones of the holes of a file in W, in file order.</summary>
    private static List<string> Holes(EditSession session, string path) =>
        session.WorkingSections(path)!.Where(s => Is(s.Name, ExclusionHoles.SectionType))
            .SelectMany(s => ExclusionHoles.All(OpenLancer.Data.Editing.SectionRuns.Lines(s)).Select(h => h.Zone)).ToList();

    private static List<string> Lines(EditSession session, SectionRef section) =>
        session.Get(section)!.Entries.Select(e => $"{e.Name} = {string.Join(", ", e.Values.Select(v => v.ToString()))}")
            .ToList();

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
