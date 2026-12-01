using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the templates of a new hole zone in <c>sceneBuilders.holes</c> of the rule data (content phase C7,
/// step 4). Each key of the template of a hole of a nebula, of a field and of both is the most frequent value of that
/// key on the retail hole zones of its kind. A key that the template does not write is missing on most retail hole
/// zones of the kind. The kind of a hole zone comes from the files whose holes name it in its system. The tests only
/// read the game data, and they hold no retail text.
/// </summary>
public sealed class HoleTemplateRetailTests(ITestOutputHelper output)
{
    /// <summary>The keys that the test compares. A new hole zone is a sphere unless the request gives a shape.</summary>
    private static readonly string[] Keys =
        ["shape", "property_flags", HoleRule.FogColor, "edge_fraction", "visit", "sort"];

    /// <summary>The value of a key that a hole zone does not have.</summary>
    private const string Missing = "(none)";

    /// <summary>The value of the nav map color, which a nebula hole copies from the zone of the nebula.</summary>
    private const string Copied = "(copied)";

    /// <summary>
    /// Result on vanilla 1.1: 96 nebula hole zones, 465 field hole zones and 27 hole zones of both. The most frequent
    /// values are the values of the templates (see the comment of <c>sceneBuilders</c> in the rule data). The 2 hole
    /// zones of the stations of Li01 are spheres with the radius of a hole around an object.
    /// </summary>
    [Fact]
    public void EachKeyOfTheHoleTemplatesIsTheMostFrequentVanillaValue() =>
        Check(GameDataPaths.RequireBase(), "c7holetemplate", "vanilla 1.1", stationHoles: 2);

    /// <summary>Result on HD Edition 0.7.1: 93 nebula hole zones, 467 field hole zones and 30 hole zones of both,
    /// with the same most frequent values as vanilla 1.1.</summary>
    [Fact]
    public void EachKeyOfTheHoleTemplatesIsTheMostFrequentHdEditionValue() =>
        Check(GameDataPaths.RequireHde(), "c7holetemplatehd", "HD Edition 0.7.1", stationHoles: 2);

    private void Check(string baseFolder, string modId, string game, int stationHoles)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var rule = session.Lists.RuleData.Builders.Holes!;

        // The kinds of the files whose holes name each zone, by its system file and its nickname.
        var kinds = new Dictionary<(string System, string Zone), (bool Nebula, bool Field)>();
        var paths = new Dictionary<string, string>();
        foreach (var type in new[] { "Nebula", "Asteroids" })
        {
            foreach (var file in session.FieldFiles.Files(type))
            {
                var zones = session.WorkingSections(file)!
                    .Where(s => Is(s.Name, ExclusionHoles.SectionType))
                    .SelectMany(s => ExclusionHoles.All(SectionRuns.Lines(s)).Select(h => h.Zone.ToLowerInvariant()))
                    .Distinct();
                foreach (var path in session.FieldFiles.UsersOf(file).Select(u => u.Path).Distinct(VfsPath.Comparer))
                {
                    var system = path.ToLowerInvariant();
                    paths[system] = path;
                    foreach (var zone in zones)
                    {
                        var (nebula, field) = kinds.GetValueOrDefault((system, zone));
                        kinds[(system, zone)] = (nebula || type == "Nebula", field || type == "Asteroids");
                    }
                }
            }
        }

        var counts = new Dictionary<string, Dictionary<string, Dictionary<string, int>>>();
        var zoneCounts = new Dictionary<string, int>();
        var stations = new List<SectionView>();
        foreach (var ((system, zone), (nebula, field)) in kinds)
        {
            if (session.Sections(paths[system]).FirstOrDefault(s => Is(s.Id.Type, SceneSections.ZoneType) &&
                                                                     Is(s.Id.Key, zone)) is not { } section ||
                session.Get(section) is not { } view)
                continue;
            var kind = nebula && field ? "both" : nebula ? "nebula" : "field";
            zoneCounts[kind] = zoneCounts.GetValueOrDefault(kind) + 1;
            foreach (var key in Keys)
            {
                var value = view.Lines(key).LastOrDefault() is { } line
                    ? Is(key, HoleRule.FogColor) ? Copied : Text(line.Values[0])
                    : Missing;
                var byKey = counts.TryGetValue(kind, out var k) ? k : counts[kind] = [];
                var byValue = byKey.TryGetValue(key, out var v) ? v : byKey[key] = [];
                byValue[value] = byValue.GetValueOrDefault(value) + 1;
            }
            if (VfsPath.Comparer.Equals(paths[system], session.SystemPath("Li01")) &&
                zone.Contains("station", StringComparison.OrdinalIgnoreCase))
                stations.Add(view);
        }

        output.WriteLine(game);
        foreach (var (kind, byKey) in counts.OrderBy(c => c.Key))
        {
            output.WriteLine($"{kind}: {zoneCounts[kind]} hole zones");
            foreach (var (key, byValue) in byKey)
                output.WriteLine($"  {key}: " + string.Join(", ", byValue.OrderByDescending(v => v.Value).Take(4)
                    .Select(v => $"{v.Key} in {v.Value}")));
        }

        foreach (var (kind, template) in new[] { ("nebula", rule.Nebula), ("field", rule.Field), ("both", rule.Both) })
        {
            foreach (var key in Keys)
            {
                var expected = Is(key, "shape") ? "SPHERE"
                    : template.Lines.FirstOrDefault(l => Is(l.Key, key)) is not { } line ? Missing
                    : line.Value == null ? Copied
                    : float.Parse(line.Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                var mostFrequent = counts[kind][key].MaxBy(v => v.Value).Key;
                Assert.True(expected == mostFrequent, $"{game}, {kind} hole, {key}: the template gives {expected}, " +
                                                      $"retail most often {mostFrequent}.");
            }
        }
        Assert.Equal(stationHoles, stations.Count);
        Assert.All(stations, s => Assert.Equal(("SPHERE", rule.Around),
            (Text(s.Lines("shape").Last().Values[0]), s.Lines("size").Last().Values[0].ToSingle())));
    }

    /// <summary>The text of a value to count: a number in the invariant form, or the text in upper case.</summary>
    private static string Text(ValueBase value) =>
        value.TryToSingle(out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : value.ToString()!.Trim().ToUpperInvariant();

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
