using System.Diagnostics;
using System.IO;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Mods;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the voice checks of the save gate (see <see cref="VoiceChecks"/>), for both games. The checks run on
/// each voice, comm line, bank, leaf and sound of the retail data, and they find only the one problem that the game has
/// too. So the checks give no error that the games do not have. The new mod changes nothing, so the save gate gets no
/// voice problem. The proof can fail: a copy of a sounds file in the scratch mod with two more sounds gives their
/// problems. The test writes nothing below the game folder.
/// </summary>
public sealed class VoiceChecksRetailTests(ITestOutputHelper output)
{
    [Fact]
    public void TheVoiceChecksFindNoProblemInVanilla() => Check(GameDataPaths.RequireBase(), "voicechecks", []);

    /// <summary>HD Edition has one line two times in a voice of mission 9. The game plays only the first one.</summary>
    [Fact]
    public void TheVoiceChecksFindOnlyTheRepeatedLineOfHdEdition() =>
        Check(GameDataPaths.RequireHde(), "voicecheckshde", ["the comm line DX_M08_0270_OZU two times"]);

    private void Check(string baseFolder, string modId, string[] known)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var clock = Stopwatch.StartNew();
        var problems = VoiceChecks.AllProblems(session);
        output.WriteLine($"{problems.Count} problems in {clock.ElapsedMilliseconds} ms");
        foreach (var problem in problems.Take(20))
            output.WriteLine(problem.ToString());
        Assert.Equal(known.Length, problems.Count);
        Assert.All(known, k => Assert.Contains(problems, p => p.Message.Contains(k)));
        // The checks read each bank and each sound file of the game.
        Assert.True(session.Voices.Voices.Count(v => v.Bank?.Exists == true) > 100);
        Assert.Empty(VoiceChecks.SaveProblems(session));

        // The proof can fail: one more sound names a file that no layer has, and one more names a file that is not WAV.
        var path = session.DataFiles.Paths(EditSession.SoundsRole).First();
        var sections = session.WorkingSections(path)!;
        var text = path[(path.IndexOf('\\') + 1)..];
        session.Dispose();
        var copy = Path.Combine(workspace.ModFolder, Mod.FilesFolder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        using (var stream = File.Create(copy))
            IniWriter.WriteIni(stream, sections);
        File.AppendAllText(copy, "\r\n[Sound]\r\nnickname = ol_probe_missing\r\nfile = audio\\ol_probe_missing.wav\r\n" +
                                 $"[Sound]\r\nnickname = ol_probe_text\r\nfile = {text}\r\n");
        var changed = workspace.Open();
        var found = VoiceChecks.AllProblems(changed);
        Assert.Equal(known.Length + 2, found.Count);
        Assert.Contains(found, p => p.Message == "The sound ol_probe_missing names the file audio\\ol_probe_missing.wav, " +
                                                 "and no mod and no game folder has it. The game plays nothing for it.");
        Assert.Contains(found, p => p.Message == $"The audio of the sound ol_probe_text in {changed.DataPath(text)} is " +
                                                 "not a sound that the game can play: The file is not a RIFF WAV file.");
    }
}
