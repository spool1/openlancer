using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Mods;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the voice index (see <see cref="VoiceIndex"/>), for both games. Each comm line of the retail voices
/// files finds a leaf in the bank of its voice. Each comm line name of the retail mission scripts finds a line of a
/// voice, and each comm line that a script sends has a voice that the index finds. The same check on data without one
/// <c>[Sound]</c> reports that line, so the proof can fail. A patch cannot delete a <c>[Sound]</c>, because the section
/// has no key. So the scratch mod in the test folder gets a whole copy of the voices file without that section. The test
/// writes nothing below the game folder.
/// </summary>
public sealed class VoiceIndexRetailTests(ITestOutputHelper output)
{
    [Fact]
    public void EachRetailCommLineFindsItsAudio() => Check(GameDataPaths.RequireBase(), "voiceindex", []);

    /// <summary>HD Edition has one line twice in a voice of mission 9. The game keeps the first one.</summary>
    [Fact]
    public void EachCommLineOfHdEditionFindsItsAudio() =>
        Check(GameDataPaths.RequireHde(), "voiceindexhde", [(VoiceDropKind.RepeatedLine, "DX_M08_0270_OZU")]);

    private void Check(string baseFolder, string modId, (VoiceDropKind, string)[] knownDrops)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var voices = session.Voices;
        var lines = voices.Voices.Sum(v => v.Lines.Count);
        output.WriteLine($"{voices.Voices.Count} voices, {lines} comm lines, {voices.Drops.Count} dropped sections");
        foreach (var drop in voices.Drops.Take(20))
            output.WriteLine($"dropped: {drop.Kind} {drop.Name} at {drop.Section}");
        // Both games have more than 20,000 comm lines and more than 100 voices with a bank.
        Assert.True(lines > 20_000, $"{lines} comm lines");
        Assert.True(voices.Voices.Count(v => v.Bank?.Exists == true) > 100);
        Assert.Equal(knownDrops, voices.Drops.Select(d => (d.Kind, d.Name)));
        var silent = voices.Voices
            .SelectMany(v => v.Lines.Where(l => !voices.Playable(v, l)).Select(l => $"{v.Nickname}/{l.Name}")).ToList();
        foreach (var name in silent.Take(20))
            output.WriteLine("no audio: " + name);
        Assert.Empty(silent);

        var scripts = Scripts(baseFolder);
        var names = scripts.SelectMany(MissionSummary.CommLines).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        output.WriteLine($"{scripts.Count} mission scripts, {names.Count} comm line names");
        Assert.True(names.Count > 1_000, $"{names.Count} comm line names");
        Assert.Empty(MissingLines(voices, names));
        var (known, total) = LineVoices(voices, scripts);
        output.WriteLine($"{known} of {total} comm lines of the scripts have a known voice");
        Assert.True(total > 1_000, $"{total} comm lines of the scripts");
        Assert.Equal(total, known);

        // The proof can fail: without the [Sound] of a line that only one voice has, the check reports that line.
        var (voice, line) = voices.Voices.SelectMany(v => v.Lines.Select(l => (Voice: v, Line: l)))
            .Where(p => names.Contains(p.Line.Name, StringComparer.OrdinalIgnoreCase))
            .GroupBy(p => p.Line.Hash).First(g => g.Count() == 1).Single();
        var sections = session.WorkingSections(line.Section.Path)!;
        var at = Array.IndexOf(SectionIdentity.Identify(sections), line.Section.Id);
        Assert.True(at >= 0);
        session.Dispose();
        var copy = Path.Combine(workspace.ModFolder, Mod.FilesFolder, line.Section.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        using (var stream = File.Create(copy))
            IniWriter.WriteBini(stream, sections.Where((_, i) => i != at).ToArray());

        var changed = workspace.Open().Voices;
        Assert.Null(changed.Find(voice.Nickname)!.Line(line.Name));
        Assert.Equal([line.Name], MissingLines(changed, names));
    }

    /// <summary>The comm line names that no voice has.</summary>
    private static List<string> MissingLines(VoiceIndex voices, IEnumerable<string> names)
    {
        var hashes = voices.Voices.SelectMany(v => v.Lines).Select(l => l.Hash).ToHashSet();
        return names.Where(n => !hashes.Contains(FLHash.CreateID(n))).ToList();
    }

    /// <summary>How many comm lines of the scripts have a voice that the index finds, of all comm lines that a
    /// sender, a speaker or a voice value sends (not the conditions that wait for a line).</summary>
    private static (int Known, int Total) LineVoices(VoiceIndex voices, IReadOnlyList<MissionIndex> scripts)
    {
        var total = 0;
        var known = 0;
        foreach (var index in scripts)
        {
            foreach (var line in index.Lines.Where(l => l.References.Any(r => r.Kind == MissionValueKind.CommLine)))
            {
                if (line.Key.StartsWith("Cnd_", StringComparison.OrdinalIgnoreCase))
                    continue;
                total++;
                if (voices.LineVoice(index.Document, line) is { } voice && voices.Find(voice) != null)
                    known++;
            }
        }
        return (known, total);
    }

    /// <summary>The mission scripts of the game: each INI file below <c>DATA\MISSIONS</c> with a <c>[Trigger]</c>.
    /// The files are read only.</summary>
    private static List<MissionIndex> Scripts(string baseFolder)
    {
        var data = Path.Combine(baseFolder, "DATA");
        var result = new List<MissionIndex>();
        foreach (var file in Directory.GetFiles(Path.Combine(data, "MISSIONS"), "*.ini", SearchOption.AllDirectories))
        {
            var installPath = Path.GetRelativePath(baseFolder, file);
            var document = MissionDocument.Parse(installPath, File.ReadAllBytes(file));
            if (document.OfKind(MissionSectionKind.Trigger).Any())
                result.Add(MissionIndex.Build(document, MissionSchema.Retail, MissionWorld.Empty, FullCoverage.Instance));
        }
        return result;
    }
}
