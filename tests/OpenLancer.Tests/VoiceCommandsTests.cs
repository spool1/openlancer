using System;
using System.IO;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The voice wrappers of the Studio (see <see cref="VoiceCommands"/>): an audio file of the user goes through the import
/// into a voice plan, and the save writes the files that the game reads. The audio is PCM WAV that the tests make. The
/// data is invented.
/// </summary>
public sealed class VoiceCommandsTests
{
    /// <summary>Half a second of a stereo tone at 44,100 Hz, so the import must mix and resample it.</summary>
    private static byte[] Tone() => AudioImportTests.Wav(44100, 2, 0.5, AudioImportTests.Sine(0.5));

    private static void Run(EditSession session, VoicePlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    private static void AssertSaved(SaveResult result) =>
        Assert.True(result.Saved, string.Join("\n", result.Problems));

    /// <summary>Writes an audio file, and gives its full path.</summary>
    private static string WriteAudio(string folder, string name, byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>The format of a PCM WAV file: the channels, the sample rate and the bits of a sample.</summary>
    private static (int Channels, int Rate, int Bits) WavFormat(byte[] wav) =>
        (BitConverter.ToInt16(wav, 22), BitConverter.ToInt32(wav, 24), BitConverter.ToInt16(wav, 34));

    [Fact]
    public void ALineFromTheImportFolderSavesAsABankThatTheGameReads()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var folder = new AudioFolder(ws.ProfilePath);
        WriteAudio(folder.FullPath, "vane_01.wav", Tone());
        var session = ws.Session("act");

        Run(session, VoiceCommands.CreateVoice(session, "act_vane"));
        Run(session, VoiceCommands.AddLine(session, "act_vane", null, folder.Read("vane_01.wav"), "Dock now.",
            LineSource.Recorded));
        AssertSaved(session.Save());

        var files = Path.Combine(ws.ModFolder("act"), Mod.FilesFolder);
        var bank = File.ReadAllBytes(Path.Combine(files, @"DATA\AUDIO\act_vane.utf"));
        using (var stream = new MemoryStream(bank))
            Assert.Equal([VoiceBankFormat.LeafName("act_vane_01")], VoiceBankFormat.ReadLeafNames(stream, out _));
        var leaf = Assert.Single(VoiceBankWriter.Instance.Read(bank, out _)!);
        Assert.Equal((1, AudioImport.SampleRate, 16), WavFormat(leaf.Wav));
        Assert.True(File.Exists(Path.Combine(files, ContentPaths.VoicesFile("act"))));
        Assert.Contains(@"voices = MODS\act\AUDIO\voices.ini", File.ReadAllText(FreelancerIniDataTests.PatchFile(ws)));
        session.Dispose();
        var reopened = ws.Session("act");
        var voice = Assert.IsType<Voice>(reopened.Voices.Find("act_vane"));
        var line = Assert.Single(voice.Lines);
        Assert.Equal("act_vane_01", line.Name);
        Assert.True(reopened.Voices.Playable(voice, line));
        var entry = Assert.IsType<AudioLines>(AudioLines.Parse(reopened.ModFileText(ModFileDocument.AudioLinesPath),
            out _)).Find("act_vane", "act_vane_01")!;
        Assert.Equal(("Dock now.", "vane_01.wav"), (entry.Transcript, entry.Audio!.File));
    }

    [Fact]
    public void ASoundFromAFileThatTheUserPicksSavesAsAWavFileWithBothDataLines()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var path = WriteAudio(Path.Combine(ws.Root, "picked"), "hello.wav", Tone());
        var session = ws.Session("act");
        Run(session, VoiceCommands.CreateVoice(session, "act_vane"));

        Run(session, VoiceCommands.CreateSound(session, "act_hello", VoiceCommands.ReadFile(path), "Hello.",
            new LineSource("local Kokoro, am_adam")));
        AssertSaved(session.Save());

        var files = Path.Combine(ws.ModFolder("act"), Mod.FilesFolder);
        var wav = File.ReadAllBytes(Path.Combine(files, ContentPaths.SoundAudioFile("act", "act_hello")));
        Assert.Equal((1, AudioImport.SampleRate, 16), WavFormat(wav));
        Assert.Equal("[Sound]\r\nnickname = act_hello\r\ntype = voice\r\nattenuation = 0\r\n" +
                     "file = MODS\\act\\AUDIO\\act_hello.wav\r\nis_2d = true\r\n",
            File.ReadAllText(Path.Combine(files, ContentPaths.SoundsFile("act"))));
        var patch = File.ReadAllText(FreelancerIniDataTests.PatchFile(ws));
        Assert.Contains(@"voices = MODS\act\AUDIO\voices.ini", patch);
        Assert.Contains(@"sounds = MODS\act\AUDIO\sounds.ini", patch);
        session.Dispose();
        var reopened = ws.Session("act");
        Assert.NotNull(reopened.Lists.List("sound")!.Find("act_hello"));
        var entry = AudioLines.Parse(reopened.ModFileText(ModFileDocument.AudioLinesPath), out _)!.FindSound("act_hello")!;
        Assert.Equal(("hello.wav", "local Kokoro, am_adam"), (entry.Audio!.File, entry.Source.SpeechService));
    }

    [Fact]
    public void ReadFileRefusesAMissingFileAndAnExtensionThatTheImportCannotRead()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var folder = Path.Combine(ws.Root, "picked");

        var missing = Assert.Throws<EditException>(() => VoiceCommands.ReadFile(Path.Combine(folder, "none.wav"))).Error;
        var extension = Assert.Throws<EditException>(() =>
            VoiceCommands.ReadFile(WriteAudio(folder, "notes.txt", [1, 2, 3]))).Error;

        Assert.Equal((EditErrorKind.NotFound, AudioFolder.Missing), (missing.Kind, missing.Detail));
        Assert.Equal("The audio file none.wav does not exist. Give the path of an audio file.", missing.Message);
        Assert.Equal((EditErrorKind.InvalidValue, AudioImport.Unreadable), (extension.Kind, extension.Detail));
        var picked = WriteAudio(folder, "notes.wav", Tone());
        Assert.Equal("notes.wav", VoiceCommands.ReadFile(picked).Name);
        Assert.Equal(@"vane\notes.wav", VoiceCommands.ReadFile(picked, @"vane\notes.wav").Name);
    }

    [Fact]
    public void AnImportThatRefusesTheAudioGivesItsErrorAndChangesNothing()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var session = ws.Session("act");
        Run(session, VoiceCommands.CreateVoice(session, "act_vane"));
        var silent = AudioSource.Of("quiet.wav", AudioImportTests.Wav(22050, 1, 0.5, _ => 0));

        var line = Assert.Throws<EditException>(() =>
            VoiceCommands.AddLine(session, "act_vane", null, silent, null, LineSource.Recorded)).Error;
        var sound = Assert.Throws<EditException>(() =>
            VoiceCommands.CreateSound(session, "act_hello", silent, null, LineSource.Recorded)).Error;

        Assert.Equal(AudioImport.Silent, line.Detail);
        Assert.Equal(AudioImport.Silent, sound.Detail);
        Assert.Empty(session.Voices.Find("act_vane")!.Lines);
        Assert.False(session.HasFile(VfsPath.Normalize(ContentPaths.SoundsFile("act"))!));
    }
}
