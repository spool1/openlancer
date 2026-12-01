using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Validation;
using OpenLancer.Runtime.Scene;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the save checks of the nebulae and the asteroid fields (content phase C6, step 4). The checks run on
/// each volume section and each section of each volume file of the retail data. The retail data gives no volume error.
/// The known problems of the base game stay warnings: the nebula holes without an edge fraction, the shared wall values
/// of the Crow nebula, the wall values before the wall models of the Tahoe cloud and the loot of the Pittsburgh field
/// without moving asteroids. The output lists each warning with its count, and the largest cube count of the rule of
/// the product.
/// </summary>
public sealed class VolumeChecksRetailTests(ITestOutputHelper output)
{
    /// <summary>The rules that can give an error.</summary>
    private static readonly string[] ErrorStarts =
    [
        "The cube size", "The zone name", "[AsteroidBillboards] needs [Field]",
    ];

    /// <summary>Result on vanilla 1.1: no volume error and 19 warnings. Three holes of the Crow nebula have no edge
    /// fraction. Six holes of the Tahoe cloud have a wall value before their wall model. The largest cube count is 766,
    /// as the spike counts it, and the most cubes with asteroids are 399.</summary>
    [Fact]
    public void TheRetailVolumesOfVanillaHaveNoVolumeError() =>
        CheckAll(GameDataPaths.RequireBase(), "c6checks", 766, holesWithoutEdge: 3);

    /// <summary>Result on HD Edition 0.7.1: no volume error and 16 warnings. HD Edition gives the three holes of the
    /// Crow nebula an edge fraction, and it keeps the six holes of the Tahoe cloud with a wall value before their wall
    /// model. The largest cube count is 4896, the largest retail count of the check, and the most cubes with asteroids
    /// are 2573. So no retail field passes the array of the renderer.</summary>
    [Fact]
    public void TheRetailVolumesOfHdEditionHaveNoVolumeError() =>
        CheckAll(GameDataPaths.RequireHde(), "c6checkshd", VolumeChecks.RetailMaxCubePlaces, holesWithoutEdge: 0);

    /// <summary>The target checks of an empty mod give no volume finding. A mod that changes the Crow nebula file gives
    /// none either. The file has a problem of the base game, and the checks report only what the mods add.</summary>
    [Fact]
    public void TheTargetChecksOfAModGiveNoVolumeFindingOfTheBaseGame()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c6target");
        var session = workspace.Open();
        var view = new EditSession.SessionCheckView(session, session.ActiveMod!);
        Assert.Empty(TargetChecks.Run(view, jumpCount: false));

        const string crow = @"DATA\SOLAR\NEBULA\Bw05_Crow_nebula.ini";
        var fog = session.Sections(crow).Single(s => s.Id.Type.Equals("Fog", StringComparison.OrdinalIgnoreCase));
        session.Execute(EditCommand.SetLinesFromText(fog, "color", ["40, 60, 120"]));
        Assert.Contains(VolumeChecks.Check(session, session.Sections(crow)
            .Single(s => s.Id.Type.Equals("Exclusion Zones", StringComparison.OrdinalIgnoreCase)), onlyActiveMod: false),
            p => p.Message.Contains("use the wall", StringComparison.Ordinal));

        var findings = TargetChecks.Run(new EditSession.SessionCheckView(session, session.ActiveMod!), jumpCount: false);
        Assert.Empty(findings);
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
    }

    private void CheckAll(string baseFolder, string modId, int largestPlaces, int holesWithoutEdge)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var counter = new LargestCounter();
        session.CubeCounter = counter;
        var volumes = session.FieldFiles.Files("Nebula").Concat(session.FieldFiles.Files("Asteroids"))
            .SelectMany(session.FieldFiles.UsersOf).Distinct().ToList();
        var files = volumes.Select(v => session.VolumeCheckState.FilePathOf(v)).OfType<string>()
            .Distinct(OpenLancer.Data.IO.VfsPath.Comparer).ToList();
        var sections = volumes.Concat(files.SelectMany(session.Sections)).ToList();

        var problems = sections.SelectMany(s => VolumeChecks.Check(session, s, onlyActiveMod: false)).Distinct().ToList();
        var groups = problems.GroupBy(p => Regex.Replace(p.Message, @"'[^']*'|\d+(\.\d+)?|\S+\.ini", "…"))
            .OrderByDescending(g => g.Count()).ToList();
        output.WriteLine($"{volumes.Count} volumes, {files.Count} files, {sections.Count} sections, {problems.Count} " +
                         "volume problems");
        foreach (var group in groups)
        {
            output.WriteLine($"  {group.Count()} x {group.Key}");
            foreach (var problem in group)
                output.WriteLine($"      {problem.Target}");
        }
        output.WriteLine($"Largest cube count: {counter.Places} places in {counter.PlacesFile}, {counter.Filled} cubes " +
                         $"with asteroids in {counter.FilledFile}.");

        Assert.True(volumes.Count > 200, $"{volumes.Count}");
        Assert.All(problems, p => Assert.Equal(DiagnosticSeverity.Warning, p.Severity));
        Assert.DoesNotContain(problems, p => ErrorStarts.Any(s => p.Message.StartsWith(s, StringComparison.Ordinal)));
        Assert.Equal(holesWithoutEdge, problems.Count(p => p.Message.Contains("has no edge fraction", StringComparison.Ordinal)));
        Assert.Contains(problems, p => p.Message.Contains("use the wall", StringComparison.Ordinal) &&
                                       p.Target!.Path.Contains("Bw05_Crow_nebula", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(6, problems.Count(p => p.Message.Contains("has max_alpha before its wall model.", StringComparison.Ordinal) &&
                                            p.Target!.Path.Contains("Li02_Tahoe", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(problems, p => p.Message.Contains("but no wall model.", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Message.StartsWith("This field has loot but no moving asteroids.", StringComparison.Ordinal) &&
                                       p.Target!.Path.Contains("Li01_Pittsburgh", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(largestPlaces, counter.Places);
        Assert.True(counter.Filled <= AsteroidFieldMax, $"{counter.Filled}");
        Assert.DoesNotContain(problems, p => p.Message.StartsWith("This field fills", StringComparison.Ordinal));
    }

    /// <summary>The array of the renderer.</summary>
    private static int AsteroidFieldMax => FieldCubeCounter.Instance.MaxDrawnCubes;

    /// <summary>The counter of the engine, which keeps the largest counts that it gave.</summary>
    private sealed class LargestCounter : IFieldCubeCounter
    {
        public int Places { get; private set; }
        public string PlacesFile { get; private set; } = "";
        public int Filled { get; private set; }
        public string FilledFile { get; private set; } = "";

        public int MaxDrawnCubes => FieldCubeCounter.Instance.MaxDrawnCubes;

        public FieldCubeCount? Count(FieldCubes field)
        {
            if (FieldCubeCounter.Instance.Count(field) is not { } count)
                return null;
            if (count.Places > Places)
                (Places, PlacesFile) = (count.Places, field.Zone.Nickname);
            if (count.Filled > Filled)
                (Filled, FilledFile) = (count.Filled, field.Zone.Nickname);
            return count;
        }
    }
}
