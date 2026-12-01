using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Validation;
using OpenLancer.Runtime.Play;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The plans of the sections and of the mining loot on the retail data (content phase C7, step 5). The fog of the
/// Badlands nebula of Li01 gets a new color and a new distance, and its zone gets the new nav map color. Its inner
/// clouds get a new puff distance, a new second color and new weights, and keep the order of lines that the retail
/// games read. The gold field of Br05 gets new loot for the whole field. After the save, a new session reads the files with the new lines,
/// and the loot keeps the loot lines of the cube asteroids. The data of OpenLancer Play has the new fog and the new
/// loot. The tests also check each most frequent value of the rule data on the retail files. Each test writes its files
/// in a <see cref="RetailWorkspace"/> below the temporary folder. The tests only read the game data, and they hold no
/// retail text.
/// </summary>
public sealed class VolumeSectionRetailTests(ITestOutputHelper output)
{
    static VolumeSectionRetailTests() => AppHandler.ConsoleInit(silent: true);

    private const string GoldZone = "Zone_Br05_GSM_mineable_gold_field";
    private const string BadlandsZone = "Zone_Li01_Badlands_Nebula";

    /// <summary>The loot keys of the cube asteroids, which no retail game reads.</summary>
    private static readonly string[] CubeLootKeys =
        ["asteroid_loot_container", "asteroid_loot_commodity", "asteroid_loot_count", "asteroid_loot_difficulty"];

    /// <summary>Result on vanilla 1.1: the Badlands fog and the gold loot save and merge. The gold field file has one
    /// loot section, for the whole field.</summary>
    [Fact]
    public void TheBadlandsFogAndTheGoldLootOfVanillaSaveAndMerge()
    {
        var baseFolder = GameDataPaths.RequireBase();
        FogAndLoot(baseFolder, "c7sections");
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    [Fact]
    public void TheBadlandsFogAndTheGoldLootOfHdEditionSaveAndMerge() => FogAndLoot(GameDataPaths.RequireHde(), "c7sectionshd");

    /// <summary>
    /// Result on vanilla 1.1: each most frequent value of the rule data is a most frequent value of its key on the
    /// sections of the nebula and field files that a system names. The most outer puffs of a ring have two most frequent
    /// values, 8 and 12, in 14 files each. The rule data takes 8, which draws fewer puffs.
    /// </summary>
    [Fact]
    public void EachMostFrequentValueOfTheRuleDataIsAVanillaValue() =>
        Frequent(GameDataPaths.RequireBase(), "c7frequent", new Dictionary<string, string>());

    /// <summary>Result on HD Edition 0.7.1: the same values, except the start distance of the far asteroids. Its most
    /// frequent value is 2000, two times the vanilla value, so the rule data keeps the vanilla value 1000.</summary>
    [Fact]
    public void EachMostFrequentValueOfTheRuleDataIsAnHdEditionValue() =>
        Frequent(GameDataPaths.RequireHde(), "c7frequenthd", new Dictionary<string, string> { ["start_dist"] = "2000" });

    private void FogAndLoot(string baseFolder, string modId)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var li01 = session.SystemPath("Li01")!;
        var br05 = session.SystemPath("Br05")!;
        var badlands = Section(session, li01, "Nebula", BadlandsZone);
        var gold = Section(session, br05, "Asteroids", GoldZone);
        var fogFile = File(session, badlands);
        var goldFile = File(session, gold);
        var lootBefore = LootSections(session, goldFile);
        output.WriteLine($"{goldFile}: {lootBefore.Count} loot sections before.");

        var fog = VolumePlans.SetSection(session, badlands, new VolumeSectionEdit("fog")
        {
            Values = [new("color", "200, 40, 10"), new("distance", "900")],
        });
        Assert.True(fog.CanRun, string.Join("\n", fog.Refusals.Select(r => r.Message)));
        session.Execute(fog.Command!);
        // The retail games read the two puff colors, and the shapes with their weights, in their order.
        var cloudsBefore = session.WorkingSections(fogFile)!.First(s => Is(s.Name, "Clouds"));
        var shapes = cloudsBefore.Where(e => Is(e.Name, "puff_shape")).Select(e => e[0].ToString()!.Trim()).ToList();
        var firstColor = Lines(cloudsBefore).Single(l => l.StartsWith("puff_colora ", StringComparison.Ordinal));
        var clouds = VolumePlans.SetSection(session, badlands, new VolumeSectionEdit("clouds")
        {
            Values = [new("max_distance", "1600"), new("puff_colorb", "1, 2, 3")],
            Shapes = shapes.Select((shape, i) => new ShapeRow(shape, i + 1)).ToList(),
        });
        Assert.True(clouds.CanRun, string.Join("\n", clouds.Refusals.Select(r => r.Message)));
        session.Execute(clouds.Command!);
        var loot = VolumePlans.SetLoot(session, gold,
            [new LootRow(null, "commodity_gold", "lootcrate_ast_loot_gold", (3, 6), 8)]);
        Assert.True(loot.CanRun, string.Join("\n", loot.Refusals.Select(r => r.Message)));
        session.Execute(loot.Command!);
        foreach (var warning in fog.Warnings.Concat(loot.Warnings))
            output.WriteLine($"Warning: {warning.Message}");
        Assert.Empty(loot.Warnings);
        Assert.Equal(["OpenLancer Play drops no loot from asteroids yet. Check the loot in a retail game."], loot.Notes);
        var cubeLoot = CubeLoot(lootBefore.Single());
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));

        // A new session reads the merge of the patches with the game data.
        var merged = workspace.Open();
        var fogLines = Lines(merged.WorkingSections(fogFile)!.First(s => Is(s.Name, "Fog")));
        Assert.Contains("color = 200, 40, 10", fogLines);
        Assert.Contains("distance = 900", fogLines);
        Assert.Contains("property_fog_color = 200, 40, 10",
            Lines(merged.WorkingSection(ScenePlans.ZoneOf(merged, badlands)!)!));
        var cloudLines = Lines(merged.WorkingSections(fogFile)!.First(s => Is(s.Name, "Clouds")));
        Assert.Contains("max_distance = 1600", cloudLines);
        Assert.Equal([firstColor, "puff_colorb = 1, 2, 3"],
            cloudLines.Where(l => l.StartsWith("puff_color", StringComparison.Ordinal)));
        Assert.Equal([.. shapes.Select(shape => $"puff_shape = {shape}"),
                "puff_weights = " + string.Join(", ", Enumerable.Range(1, shapes.Count))],
            cloudLines.Where(l => l.StartsWith("puff_shape ", StringComparison.Ordinal) ||
                                  l.StartsWith("puff_weights ", StringComparison.Ordinal)));
        var lootAfter = Assert.Single(LootSections(merged, goldFile));
        Assert.Equal(["dynamic_loot_container = lootcrate_ast_loot_gold", "dynamic_loot_commodity = commodity_gold",
            "dynamic_loot_count = 3, 6", "dynamic_loot_difficulty = 8"], Lines(lootAfter).Where(l => l.StartsWith("dynamic_", StringComparison.Ordinal)));
        Assert.Equal(cubeLoot, CubeLoot(lootAfter));

        // The data of OpenLancer Play: the play view of the active mod, loaded by the engine.
        var view = PlayView.Build(ModProfile.Load(workspace.ProfilePath), workspace.ModId);
        var items = EngineDataLoader.Load(view.CreateFileSystem()).RequireComplete();
        var playFog = items.Systems.Get("Li01")!.Nebulae.Single(n => Is(n.Zone!.Nickname, BadlandsZone));
        Assert.Equal((200 / 255f, 40 / 255f, 10 / 255f), (playFog.FogColor.R, playFog.FogColor.G, playFog.FogColor.B));
        var playGold = items.Systems.Get("Br05")!.AsteroidFields.Single(f => Is(f.Zone!.Nickname, GoldZone));
        Assert.Equal((3f, 6f, 8f), (playGold.FieldLoot!.LootCount.X, playGold.FieldLoot.LootCount.Y,
            playGold.FieldLoot.LootDifficulty));
    }

    /// <summary>Checks that each most frequent value of the rule data (see <see cref="VolumeKey.CommonValue"/>) is a
    /// most frequent value of its key on the retail files, or the value of <paramref name="others"/>.</summary>
    /// <param name="others">The most frequent value of a key whose value differs from the rule data in this game.</param>
    private void Frequent(string baseFolder, string modId, IReadOnlyDictionary<string, string> others)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var keys = new[] { true, false }
            .SelectMany(nebula => VolumeSections.Of(nebula)
                .SelectMany(s => s.Keys.Where(k => k.CommonValue != null).Select(k => (Nebula: nebula, s.Type, Key: k))))
            .ToList();
        Assert.Equal(9, keys.Count);
        var counts = keys.ToDictionary(k => (k.Type, k.Key.Name), _ => new Dictionary<string, int>());
        foreach (var (nebula, type) in new[] { (true, "Nebula"), (false, "Asteroids") })
        {
            foreach (var file in session.FieldFiles.Files(type))
            {
                foreach (var section in session.WorkingSections(file)!)
                {
                    foreach (var key in keys.Where(k => k.Nebula == nebula && Is(k.Type, section.Name)))
                    {
                        if (section.LastOrDefault(e => Is(e.Name, key.Key.Name)) is not { } line)
                            continue;
                        var value = string.Join(", ", line.Select(v => Number(v)));
                        var count = counts[(key.Type, key.Key.Name)];
                        count[value] = count.GetValueOrDefault(value) + 1;
                    }
                }
            }
        }
        foreach (var (_, type, key) in keys)
        {
            var count = counts[(type, key.Name)];
            var most = count.Values.Max();
            var top = count.Where(c => c.Value == most).Select(c => c.Key).Order(StringComparer.Ordinal).ToList();
            output.WriteLine($"[{type}] {key.Name}: {string.Join(" or ", top)} in {most} of {count.Values.Sum()} files.");
            Assert.Contains(others.GetValueOrDefault(key.Name, key.CommonValue!), top);
        }
    }

    /// <summary>A value as the plain text of a number, or as its text.</summary>
    private static string Number(ValueBase value) =>
        value.TryToSingle(out var number) ? number.ToString(CultureInfo.InvariantCulture) : value.ToString()!.Trim();

    private static SectionRef Section(EditSession session, string path, string type, string key) =>
        session.Sections(path).Single(s => Is(s.Id.Type, type) && Is(s.Id.Key, key));

    /// <summary>The install path of the file of a nebula or a field in W.</summary>
    private static string File(EditSession session, SectionRef volume) =>
        session.StoredPath(session.DataPath(SceneSections.Last(session.Get(volume)!, "file")!)!);

    private static List<Section> LootSections(EditSession session, string path) =>
        session.WorkingSections(path)!.Where(s => Is(s.Name, VolumeSections.LootType)).ToList();

    /// <summary>The loot lines of the cube asteroids of a loot section.</summary>
    private static List<string> CubeLoot(Section section) =>
        Lines(section).Where(l => CubeLootKeys.Any(k => l.StartsWith(k + " ", StringComparison.OrdinalIgnoreCase))).ToList();

    private static List<string> Lines(Section section) =>
        section.Select(e => $"{e.Name} = {string.Join(", ", e.Select(v => Number(v)))}").ToList();

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
