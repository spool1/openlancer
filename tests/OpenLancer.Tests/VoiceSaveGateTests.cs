using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.ContentEdit;
using LibreLancer.Media;
using OpenLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Runtime.Audio;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The voice checks of the save gate (see <see cref="VoiceChecks"/>): each problem of a voice, a comm line, a bank or a
/// sound that the active mod adds or changes stops the save with its reason. The same problem in the base game is a
/// warning, and a voice mod that the plans make passes. The audio is PCM WAV that the tests make. The data is invented.
/// </summary>
public sealed partial class VoiceSaveGateTests
{
    private static readonly string VoicesFile = ContentPaths.VoicesFile("act");

    private static readonly string SoundsFile = ContentPaths.SoundsFile("act");

    private const string ActiveBank = @"DATA\AUDIO\act_voice.utf";

    /// <summary>The base voices: a line two times in one voice, a voice without a bank whose line has no file, and an
    /// extend of a voice that no file has.</summary>
    private const string BaseVoices = """
        [Voice]
        nickname = base_voice
        [Sound]
        msg = base_line
        [Sound]
        msg = base_line
        [Voice]
        nickname = base_loose
        script = SC_OL_HEAD_TEST
        [Sound]
        msg = base_quiet
        [Voice]
        extend = gone_voice
        [Sound]
        msg = base_lost
        """;

    /// <summary>The base sounds: a good sound, and a sound with a type and a file that the game does not have.</summary>
    private const string BaseSounds = """
        [Sound]
        nickname = base_snd
        type = voice
        file = audio\base_snd.wav
        [Sound]
        nickname = base_odd
        type = speech
        file = audio\no_such.wav
        """;

    /// <summary>
    /// The workspace of <see cref="FreelancerIniDataTests.Workspace"/> with the base voices, the base sounds, the bank of
    /// <c>base_voice</c> and the WAV file of <c>base_snd</c>.
    /// </summary>
    private static TestWorkspace Workspace()
    {
        var ws = FreelancerIniDataTests.Workspace();
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni + "\nsounds = audio\\sounds.ini\n");
        ws.WriteBase(ListWorkspace.VoicesPath, BaseVoices);
        ws.WriteBase(@"DATA\AUDIO\sounds.ini", BaseSounds);
        File.WriteAllBytes(Path.Combine(ws.Base, @"DATA\AUDIO\base_voice.utf"), Bank(("base_line", Wav())));
        File.WriteAllBytes(Path.Combine(ws.Base, @"DATA\AUDIO\base_snd.wav"), Wav());
        return ws;
    }

    /// <summary>A mono 16-bit PCM WAV file at 22,050 Hz.</summary>
    private static byte[] Wav()
    {
        using var stream = new MemoryStream();
        AudioImporter.WritePcmWav(LdFormat.Mono16, 22050, new byte[64], stream);
        return stream.ToArray();
    }

    /// <summary>A RIFF WAVE file with these chunks.</summary>
    private static byte[] Riff(params (string Id, byte[] Body)[] chunks)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(4 + chunks.Sum(c => 8 + c.Body.Length + c.Body.Length % 2));
        writer.Write("WAVE"u8);
        foreach (var (id, body) in chunks)
        {
            writer.Write(Encoding.ASCII.GetBytes(id));
            writer.Write(body.Length);
            writer.Write(body);
            if (body.Length % 2 == 1)
                writer.Write((byte)0);
        }
        return stream.ToArray();
    }

    /// <summary>The body of a <c>fmt</c> chunk of one channel with 16-bit samples.</summary>
    private static byte[] Fmt(ushort tag, uint rate)
    {
        var body = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(body, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), rate);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), rate * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(14), 16);
        return body;
    }

    /// <summary>A bank with a leaf for each line.</summary>
    private static byte[] Bank(params (string Line, byte[] Wav)[] leaves)
    {
        var bytes = VoiceBankWriter.Instance.Write(
            leaves.Select(l => new VoiceBankLeaf(VoiceBankFormat.LeafName(l.Line), l.Wav)).ToList(), out var reason);
        Assert.Null(reason);
        return bytes!;
    }

    /// <summary>A session of the active mod with a new voices file, a new sounds file and binary files, in one
    /// edit.</summary>
    private static EditSession Session(TestWorkspace ws, string? voices = null, string? sounds = null,
        params (string Path, byte[] Bytes)[] files)
    {
        var session = ws.Session("act");
        var commands = new List<EditCommand>();
        foreach (var (path, role, text) in new[] { (VoicesFile, "voices", voices), (SoundsFile, "sounds", sounds) })
        {
            if (text == null)
                continue;
            commands.Add(EditCommand.NewFile(path, ContentPathsTests.Sections(text)));
            commands.Add(FreelancerIniData.AddLine(role, ContentPaths.DataValue(path)!));
        }
        commands.AddRange(files.Select(f => EditCommand.NewAsset(f.Path, f.Bytes)));
        session.Execute(EditCommand.Group("Voice data", commands));
        return session;
    }

    private static string Normal(string path) => VfsPath.Normalize(path)!;

    private static string Text(IEnumerable<Diagnostic> problems) => string.Join("\n", problems);

    /// <summary>The save gate has the error, and the save writes no file of the mod.</summary>
    private static void AssertRefused(TestWorkspace ws, EditSession session, params string[] messages)
    {
        var problems = session.SaveProblems();
        foreach (var message in messages)
        {
            var error = Assert.Single(problems, p => p.Message == message);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        }
        var result = session.Save();
        Assert.False(result.Saved);
        Assert.All(messages, m => Assert.Contains(result.Problems, p => p.Message == m));
        Assert.False(Directory.Exists(Path.Combine(ws.ModFolder("act"), Mod.FilesFolder)), Text(problems));
    }

    [Fact]
    public void AVoiceModThatThePlansMakePassesTheGate()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var wav = Wav();
        var audio = new ImportedAudio(wav, 0.1, -3, -11, false, 0, 22050, 1, "line.wav", ContentHash.Of(wav),
            wav.Length, TrimSilence: true, Normalize: false);
        foreach (var plan in new Func<VoicePlan>[]
                 {
                     () => VoicePlans.CreateVoice(session, "act_vane", VoiceFace.Female),
                     () => VoicePlans.AddLine(session, VoiceBankWriter.Instance, "act_vane", null, audio, null,
                         LineSource.Recorded),
                     () => VoicePlans.CreateSound(session, "act_hello", audio, "Hello.", LineSource.Recorded,
                         SoundKind.Voice, true, VoicePlans.DefaultSoundAttenuation),
                 })
        {
            var made = plan();
            Assert.True(made.CanRun, Text(made.Refusals));
            session.Execute(made.Command!);
        }

        // The problems of the base files do not count, because the active mod does not change them.
        Assert.Empty(VoiceChecks.SaveProblems(session));
        Assert.Empty(session.SaveProblems());
        var result = session.Save();
        Assert.True(result.Saved, Text(result.Problems));
    }

    [Fact]
    public void ARepeatedVoiceStopsTheSave()
    {
        using var ws = Workspace();
        var session = Session(ws, "[Voice]\nnickname = BASE_VOICE\n");

        AssertRefused(ws, session,
            $"The voice BASE_VOICE is in {Normal(ListWorkspace.VoicesPath)} and in {Normal(VoicesFile)}. The game keeps " +
            "the first voice and drops each comm line of the second one. Give one voice another name.");
    }

    [Fact]
    public void AnExtendOfAnUnknownVoiceStopsTheSave()
    {
        using var ws = Workspace();
        var session = Session(ws, "[Voice]\nextend = act_nobody\n[Sound]\nmsg = act_lost\n");

        AssertRefused(ws, session,
            $"The voice section in {Normal(VoicesFile)} adds lines to the voice act_nobody, but no earlier voices file " +
            "has that voice. The game drops these comm lines.");
    }

    [Fact]
    public void ARepeatedLineAndTwoLinesWithOneHashStopTheSave()
    {
        using var ws = Workspace();
        var (one, other) = VoicePlansTests.SameHash();
        var session = Session(ws, $"""
            [Voice]
            nickname = act_voice
            [Sound]
            msg = act_a
            [Sound]
            msg = ACT_A
            [Sound]
            msg = {one}
            [Sound]
            msg = {other}
            """, files: (ActiveBank, Bank(("act_a", Wav()), (one, Wav()))));

        AssertRefused(ws, session,
            "The voice act_voice has the comm line ACT_A two times. The game plays only the first one. Remove one line " +
            "or rename it.",
            $"The comm lines {one} and {other} of the voice act_voice have the same hash. The game plays only the first " +
            "one. Rename one of them.");
    }

    [Fact]
    public void ALineWithoutAudioStopsTheSave()
    {
        using var ws = Workspace();
        var session = Session(ws, """
            [Voice]
            nickname = act_voice
            [Sound]
            msg = act_a
            [Sound]
            msg = act_b
            [Voice]
            nickname = act_silent
            [Sound]
            msg = act_quiet
            [Voice]
            extend = base_voice
            [Sound]
            msg = act_new_base_line
            """, files: (ActiveBank, Bank(("act_a", Wav()))));

        AssertRefused(ws, session,
            "The file DATA\\AUDIO\\act_voice.utf has no audio for the comm line act_b. The line is silent. The game " +
            "waits 3 s and then goes on.",
            "The voice act_silent has no file DATA\\AUDIO\\act_silent.utf, and its comm line act_quiet names no audio " +
            "file. The line is silent. The game waits 3 s and then goes on.",
            // A mod cannot add a line to a voice of the base game: the game reads the line only from the base bank.
            "The file DATA\\AUDIO\\base_voice.utf has no audio for the comm line act_new_base_line. The line is silent. " +
            "The game waits 3 s and then goes on.");
    }

    [Fact]
    public void AudioThatTheGameCannotPlayStopsTheSave()
    {
        using var ws = Workspace();
        var notBank = "not a bank"u8.ToArray();
        var wavPath = Normal(ContentPaths.SoundAudioFile("act", "act_snd"));
        var session = Session(ws, """
            [Voice]
            nickname = act_voice
            [Sound]
            msg = act_a
            [Sound]
            msg = act_float
            [Voice]
            nickname = act_broken
            """, """
            [Sound]
            nickname = act_snd
            type = voice
            file = MODS\act\AUDIO\act_snd.wav
            """,
            (ActiveBank, Bank(("act_a", Wav()), ("act_float", Riff(("fmt ", Fmt(3, 22050)), ("data", new byte[8]))))),
            (@"DATA\AUDIO\act_broken.utf", notBank),
            (wavPath, "not a sound"u8.ToArray()));

        AssertRefused(ws, session,
            "The audio of the comm line act_float in DATA\\AUDIO\\act_voice.utf is not a sound that the game can play: " +
            "The WAV file has the format tag 0x3. The game plays only PCM (0x1) and MP3 (0x55).",
            "The audio of the voice act_broken in DATA\\AUDIO\\act_broken.utf is not a sound that the game can play: " +
            VoiceBankFormat.HeaderProblem(notBank),
            $"The audio of the sound act_snd in {session.DataPath(@"MODS\act\AUDIO\act_snd.wav")} is not a sound that " +
            "the game can play: The file is not a RIFF WAV file.");
    }

    [Theory]
    [InlineData("short", "The file is not a RIFF WAV file.")]
    [InlineData("no fmt", "The WAV file has no fmt chunk.")]
    [InlineData("short fmt", "The fmt chunk of the WAV file is too short.")]
    [InlineData("no data", "The WAV file has no data chunk.")]
    [InlineData("float", "The WAV file has the format tag 0x3. The game plays only PCM (0x1) and MP3 (0x55).")]
    [InlineData("rate", "The WAV file has the sample rate 96,000 Hz. The game reads at most 65,535 Hz.")]
    [InlineData("mp3", null)]
    [InlineData("odd chunk", null)]
    [InlineData("pcm", null)]
    public void TheWavCheckGivesTheReason(string kind, string? reason)
    {
        var wav = kind switch
        {
            "short" => "RIFF"u8.ToArray(),
            "no fmt" => Riff(("data", new byte[4])),
            "short fmt" => Riff(("fmt ", new byte[8]), ("data", new byte[4])),
            "no data" => Riff(("fmt ", Fmt(1, 22050))),
            "float" => Riff(("fmt ", Fmt(3, 22050)), ("data", new byte[4])),
            "rate" => Riff(("fmt ", Fmt(1, 96000)), ("data", new byte[4])),
            // The retail leaves are MP3 in WAV with a fact chunk before the data.
            "mp3" => Riff(("fmt ", Fmt(0x55, 11025)), ("fact", new byte[4]), ("data", new byte[4])),
            // A chunk with an odd size has one byte of padding before the next chunk.
            "odd chunk" => Riff(("LIST", new byte[3]), ("fmt ", Fmt(1, 65535)), ("data", new byte[4])),
            _ => Wav(),
        };

        Assert.Equal(reason, VoiceChecks.WavProblem(wav));
    }

    [Fact]
    public void AnEmptyScriptOrFileValueStopsTheSave()
    {
        using var ws = Workspace();
        var session = Session(ws, """
            [Voice]
            nickname = act_voice
            script =
            [Sound]
            msg = act_a
            file =
            """, files: (ActiveBank, Bank(("act_a", Wav()))));

        AssertRefused(ws, session,
            $"The line script of [Voice] act_voice in {Normal(VoicesFile)} has no value. The game reads a text from it " +
            "and can close.",
            $"The line file of [Sound] act_a in {Normal(VoicesFile)} has no value. The game reads a text from it and " +
            "can close.");
    }

    [Fact]
    public void AFileThatNoLayerHasStopsTheSave()
    {
        using var ws = Workspace();
        var session = Session(ws, """
            [Voice]
            nickname = act_loose
            [Sound]
            msg = act_l
            file = audio\nothing.wav
            [Sound]
            msg = act_ok
            file = audio\base_snd.wav
            """, """
            [Sound]
            nickname = act_snd
            type = voice
            file = MODS\act\AUDIO\missing.wav
            """);

        AssertRefused(ws, session,
            "The comm line act_l of the voice act_loose names the file audio\\nothing.wav, and no mod and no game folder " +
            "has it. The game plays nothing for it.",
            "The sound act_snd names the file MODS\\act\\AUDIO\\missing.wav, and no mod and no game folder has it. The " +
            "game plays nothing for it.");
        // A line whose loose file exists plays in the retail games, so it gives only a warning.
        var loose = Assert.Single(session.SaveProblems(), p => p.Message.Contains("act_ok"));
        Assert.Equal(DiagnosticSeverity.Warning, loose.Severity);
        Assert.Equal("The comm line act_ok of the voice act_loose plays from the loose file audio\\base_snd.wav. The " +
                     "retail games play it, but OpenLancer plays only audio in DATA\\AUDIO\\act_loose.utf.", loose.Message);
    }

    [Fact]
    public void ASoundTypeThatTheGameDoesNotKnowStopsTheSave()
    {
        using var ws = Workspace();
        var session = Session(ws, sounds: """
            [Sound]
            nickname = act_snd
            type = speech
            file = audio\base_snd.wav
            [Sound]
            nickname = act_number
            type = 2
            file = audio\base_snd.wav
            [Sound]
            nickname = act_music
            type = MUSIC
            file = audio\base_snd.wav
            """);

        AssertRefused(ws, session,
            "The sound act_snd has the type speech. The game knows only normal, interface, voice, music and ambience.",
            "The sound act_number has the type 2. The game knows only normal, interface, voice, music and ambience.");
        Assert.DoesNotContain(session.SaveProblems(), p => p.Message.Contains("act_music"));
    }


    private static SectionRef Section(EditSession session, string path, string key) =>
        session.Sections(Normal(path)).Single(s => s.Id.Key == key);

    [Fact]
    public void AProblemOfTheBaseGameIsAWarningAndANewProblemIsAnError()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var loose = Section(session, ListWorkspace.VoicesPath, "base_loose");
        var odd = Section(session, @"DATA\AUDIO\sounds.ini", "base_odd");

        // The mod changes the head of a voice and the volume of a sound of the base game. The base game has their other
        // problems too, so the save goes on.
        session.Execute(EditCommand.SetLinesFromText(loose, "script", ["SC_OL_OTHER_TEST"]));
        session.Execute(EditCommand.SetLinesFromText(odd, "attenuation", ["-5"]));
        var quiet = "The voice base_loose has no file DATA\\AUDIO\\base_loose.utf, and its comm line base_quiet names no " +
                    "audio file. The line is silent. The game waits 3 s and then goes on.";
        var missing = "The sound base_odd names the file audio\\no_such.wav, and no mod and no game folder has it. The " +
                      "game plays nothing for it.";
        var speech = "The sound base_odd has the type speech. The game knows only normal, interface, voice, music and " +
                     "ambience.";
        var warnings = VoiceChecks.SaveProblems(session);
        Assert.Equal(new[] { quiet, missing, speech }.Select(m => $"{m} {EditSession.BaseGameSaveSuffix}").Order(),
            warnings.Select(w => w.Message).Order());
        Assert.All(warnings, w =>
        {
            Assert.Equal(DiagnosticSeverity.Warning, w.Severity);
            Assert.Equal(MessageOrigin.BaseGame, w.Origin);
            Assert.Contains(w, session.SaveProblems());
        });
        var saved = session.Save();
        Assert.True(saved.Saved, Text(saved.Problems));

        // A new type and a new line of the base voice are problems of the active mod.
        session.Execute(EditCommand.SetLinesFromText(odd, "type", ["chatter"]));
        session.Execute(EditCommand.Group("New line",
        [
            EditCommand.NewFile(VoicesFile, ContentPathsTests.Sections("[Voice]\nextend = base_loose\n[Sound]\nmsg = act_quiet\n")),
            FreelancerIniData.AddLine("voices", ContentPaths.DataValue(VoicesFile)!),
        ]));
        var problems = VoiceChecks.SaveProblems(session);
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(problems, p => p.Message ==
            "The sound base_odd has the type chatter. The game knows only normal, interface, voice, music and " +
            "ambience.").Severity);
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(problems, p => p.Message ==
            "The voice base_loose has no file DATA\\AUDIO\\base_loose.utf, and its comm line act_quiet names no audio " +
            "file. The line is silent. The game waits 3 s and then goes on.").Severity);
        Assert.Contains(problems, p => p.Message == $"{quiet} {EditSession.BaseGameSaveSuffix}");
        Assert.False(session.Save().Saved);
    }

    /// <summary>A bank of the active mod for a voice of the base game makes a line of the base game silent. The file of
    /// the mod causes the problem, so it is an error of the mod and not a warning of the base game.</summary>
    [Fact]
    public void ABankOfTheModThatLacksALineOfTheBaseGameIsAnError()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewAsset(@"DATA\AUDIO\base_loose.utf", Bank(("other_line", Wav()))));

        var problems = VoiceChecks.SaveProblems(session);

        var error = Assert.Single(problems, p => p.Message.Contains("has no audio for the comm line base_quiet"));
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.NotEqual(MessageOrigin.BaseGame, error.Origin);
        Assert.False(session.Save().Saved);
    }

    /// <summary>A bank of the mod with a leaf that no comm line names, and a new comm line whose name another voice also
    /// has, give warnings. They do not stop the save. A line of the base game with a shared name gives no
    /// warning.</summary>
    [Fact]
    public void AnExtraLeafAndASharedLineNameGiveWarnings()
    {
        using var ws = Workspace();
        var session = Session(ws, """
            [Voice]
            nickname = act_voice
            [Sound]
            msg = act_one
            [Sound]
            msg = base_line
            """, files: (ActiveBank, Bank(("act_one", Wav()), ("base_line", Wav()), ("act_extra", Wav()))));

        var warnings = session.SaveProblems().Where(p => p.Severity == DiagnosticSeverity.Warning).ToList();

        Assert.Equal(
        [
            "The file DATA\\AUDIO\\act_voice.utf has audio that no comm line of the voice act_voice names. The packages " +
            "ship it anyway.",
            "The comm line base_line is also a line of the voice base_voice. A trigger that waits for base_line starts " +
            "after either line.",
        ], warnings.Select(w => w.Message));
        Assert.DoesNotContain(warnings, w => w.Origin == MessageOrigin.BaseGame);
        var saved = session.Save();
        Assert.True(saved.Saved, Text(saved.Problems));
    }
}
