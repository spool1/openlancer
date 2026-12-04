using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer;
using OpenLancer.Data.Audio;
using OpenLancer.Runtime.Audio;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The audio import reads the retail voice lines of vanilla 1.1 and HD Edition 0.7.1, which are MP3 data in WAV files
/// (section L.1 of the dialogue design). A sample of 200 lines with a fixed seed has a median RMS level near the level
/// target of the import. So new lines sound as loud as the retail lines beside them. The tests only read the game data.
/// They skip without it.
/// </summary>
public sealed class AudioImportRetailTests(ITestOutputHelper output)
{
    private const int Count = 200;
    private const int Seed = 1120;

    static AudioImportRetailTests() => AppHandler.ConsoleInit(silent: true);

    [Fact]
    public void TheVanillaLinesHaveTheLevelTarget() => CheckLevel(GameDataPaths.RequireBase());

    [Fact]
    public void TheHdEditionLinesHaveTheLevelTarget() => CheckLevel(GameDataPaths.RequireHde());

    private void CheckLevel(string root)
    {
        var all = new List<(string Bank, string Leaf)>();
        foreach (var path in Directory.GetFiles(Path.Combine(root, "DATA", "AUDIO"), "*.utf")
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(path);
            var names = VoiceBankFormat.ReadLeafNames(stream, out var reason);
            Assert.True(names != null, $"{Path.GetFileName(path)}: {reason}");
            all.AddRange(names.Order(StringComparer.Ordinal).Select(name => (path, name)));
        }
        var random = new Random(Seed);
        var sample = all.OrderBy(_ => random.Next()).Take(Count).ToList();

        var levels = new List<double>();
        var rates = new SortedDictionary<int, int>();
        foreach (var bank in sample.GroupBy(s => s.Bank))
        {
            var leaves = VoiceBankWriter.Instance.Read(File.ReadAllBytes(bank.Key), out var reason);
            Assert.True(leaves != null, $"{Path.GetFileName(bank.Key)}: {reason}");
            foreach (var (_, name) in bank)
            {
                var wav = leaves.Single(l => l.Name == name).Wav;
                var audio = AudioImport.Import(AudioSource.Of(name, wav), out var refusal, trimSilence: false,
                    normalize: false);
                Assert.True(audio != null, $"{Path.GetFileName(bank.Key)} {name}: {refusal?.Message}");
                Assert.Equal(1, audio.InputChannels);
                levels.Add(audio.RmsDb);
                rates[audio.InputRate] = rates.GetValueOrDefault(audio.InputRate) + 1;
            }
        }

        levels.Sort();
        var median = (levels[(Count - 1) / 2] + levels[Count / 2]) / 2;
        output.WriteLine($"{all.Count} lines, {levels.Count} decoded, rates " +
                         string.Join(", ", rates.Select(r => $"{r.Key} Hz: {r.Value}")) +
                         $", RMS dB quartiles {levels[Count / 4]:0.00}, {median:0.00}, {levels[Count * 3 / 4]:0.00}");
        Assert.Equal(Count, levels.Count);
        Assert.All(rates.Keys, rate => Assert.Contains(rate, new[] { 11025, 22050 }));
        Assert.InRange(median, AudioImport.TargetRmsDb - 0.5, AudioImport.TargetRmsDb + 0.5);
    }
}
