using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Overlay;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The agent edit tools of the voices, <c>voice_create</c>, <c>voice_add_line</c>, <c>voice_set_line</c> and
/// <c>sound_create</c> (sections E.3, E.5 and E.7 of the dialogue design). The tools read the tone files of the import
/// folder of the test profile. Each call is one Undo step, a preview changes nothing, and each tool is a step of
/// <c>edit_batch</c>.
/// </summary>
public sealed partial class AgentVoiceToolTests
{
    private static readonly string VoicesFile = ContentPaths.VoicesFile("act");

    private static readonly string SoundsFile = ContentPaths.SoundsFile("act");

    private const string Bank = @"DATA\AUDIO\act_vane.utf";

    private const string Line1 = "comm:act_vane/act_vane_01";

    /// <summary>The voice workspace with tone files in the import folder of its profile (see
    /// <see cref="WriteImportFiles"/>).</summary>
    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) EditHost(TestWorkspace? workspace = null)
    {
        var ws = workspace ?? Workspace();
        WriteImportFiles(ws);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>Writes tone files into the default import folder of the profile: two readable WAV files, a silent file,
    /// a file of 61 s and a WAV name that holds text.</summary>
    internal static void WriteImportFiles(TestWorkspace ws)
    {
        var folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ws.ProfilePath)!, "import", "audio"));
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "vane_01.wav"),
            AudioImportTests.Wav(44100, 2, 0.5, AudioImportTests.Sine(0.25)));
        File.WriteAllBytes(Path.Combine(folder, "vane_02.wav"),
            AudioImportTests.Wav(22050, 1, 0.75, AudioImportTests.Sine(0.5)));
        File.WriteAllBytes(Path.Combine(folder, "silent.wav"), AudioImportTests.Wav(22050, 1, 0.5, _ => 0));
        File.WriteAllBytes(Path.Combine(folder, "long.wav"), AudioImportTests.Wav(8000, 1, 61, AudioImportTests.Sine(0.25)));
        File.WriteAllBytes(Path.Combine(folder, "notes.wav"), Encoding.ASCII.GetBytes("This text is not audio."));
    }

    /// <summary>The code, the detail and the argument of a tool error. The error fits the output schema of the
    /// tool.</summary>
    private static (string? Code, string? Detail, string? Field) Refusal(AgentHost host, string tool, string arguments)
    {
        var result = Call(host, tool, arguments);
        Assert.True(result.IsError, result.Text);
        Assert.Empty(SchemaCheck.Problems(AgentTools.Find(tool)!.OutputSchema, result.Content));
        return ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]);
    }

    private static JsonObject AddLine1(TestAgentHost host) => Ok(host, "voice_add_line",
        """{ "voice": "act_vane", "line": "act_vane_01", "audio_file": "vane_01.wav", "transcript": "Hold your fire." }""");

    /// <summary>The first voice makes the voices file and its <c>[Data]</c> line, as one Undo step with the label of
    /// the agent. The result gives the <c>voice:</c> reference and the files. A later voice changes only the voices
    /// file. Undo takes the file and the line back.</summary>
    [Fact]
    public void TheFirstVoiceMakesTheVoicesFileAndTheDataLineInOneUndoStep()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;

        var first = Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        var second = Ok(host, "voice_create", """{ "nickname": "act_ozu", "face": "female" }""");

        Assert.Equal(("applied", "voice:act_vane"), ((string?)first["status"], (string?)first["voice"]));
        Assert.Equal(["voice:act_vane"], Texts(first["adds"]));
        Assert.Equal([VoicesFile], Texts(first["new_files"]));
        Assert.Equal([ModOverlay.FreelancerIniPath], Texts(first["changed_files"]));
        Assert.Null(first["audio"]);
        Assert.Empty(second["new_files"]!.AsArray());
        Assert.Empty(second["changed_files"]!.AsArray());
        Assert.Equal((VoiceFace.Male, VoiceFace.Female),
            (session.Voices.Find("act_vane")!.Face, session.Voices.Find("act_ozu")!.Face));
        Assert.Equal("Agent: Create voice act_ozu", session.UndoLabel);

        Ok(host, "undo");
        Ok(host, "undo");

        Assert.Null(session.Voices.Find("act_vane"));
        Assert.False(session.HasFile(VoicesFile));
        Assert.Empty(session.DataLines!.Lines);
    }

    /// <summary><c>like</c> copies the face of another voice, by its nickname or its <c>voice:</c> reference.</summary>
    [Fact]
    public void LikeCopiesTheFaceOfAnotherVoice()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;

        Ok(host, "voice_create", """{ "nickname": "act_copy", "like": "voice:base_loose" }""");
        Ok(host, "voice_create", """{ "nickname": "act_none", "face": "none" }""");

        Assert.Equal(VoiceFace.Female, session.Voices.Find("act_copy")!.Face);
        Assert.Equal(VoiceFace.None, session.Voices.Find("act_none")!.Face);
    }

    /// <summary>Each refusal of voice_create gives its code, its detail and its argument. The schema refuses a name
    /// that does not have the form of a voice name. A Windows device name has the form, so the plan refuses it.</summary>
    [Fact]
    public void VoiceCreateRefusesEachNameThatTheGameCannotUseAndAFaceWithALikeVoice()
    {
        var (ws, _, host) = EditHost();
        using var __ = ws;
        ws.WriteBase(@"DATA\AUDIO\act_orphan.utf", "a bank without a voice");

        Assert.Equal(("invalid_value", "NameInvalid", "nickname"), Refusal(host, "voice_create", """{ "nickname": "COM1" }"""));
        Assert.Equal(("name_taken", "VoiceTaken", "nickname"),
            Refusal(host, "voice_create", """{ "nickname": "BASE_PILOT" }"""));
        Assert.Equal(("name_taken", "BankTaken", "nickname"),
            Refusal(host, "voice_create", """{ "nickname": "act_orphan" }"""));
        Assert.Equal(("invalid_argument", "FaceAndLike", "like"),
            Refusal(host, "voice_create", """{ "nickname": "act_x", "face": "male", "like": "base_pilot" }"""));
        Assert.Equal(("not_found", "like"), Pick(Refusal(host, "voice_create", """{ "nickname": "act_x", "like": "no_voice" }""")));
        Assert.Equal(("invalid_argument", "like"),
            Pick(Refusal(host, "voice_create", """{ "nickname": "act_x", "like": "comm:base_pilot/base_line_a" }""")));
        Assert.Equal("invalid_argument", Refusal(host, "voice_create", """{ "nickname": "1_vane" }""").Code);
        Assert.Equal("invalid_argument", Refusal(host, "voice_create", $$"""{ "nickname": "{{new string('a', 32)}}" }""").Code);
        return;

        static (string?, string?) Pick((string? Code, string? Detail, string? Field) error) => (error.Code, error.Field);
    }

    /// <summary>A mod of format version 1 cannot add the <c>[Data]</c> line of a voices file or a sounds file.</summary>
    [Fact]
    public void AModOfFormatVersion1GetsFormatTooOld()
    {
        var (ws, session, host) = EditHost(ListWorkspace.Create());
        using var _ = ws;

        Assert.Equal(("refused", "FormatTooOld", null), Refusal(host, "voice_create", """{ "nickname": "act_vane" }"""));
        Assert.Equal(("refused", "FormatTooOld", null),
            Refusal(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_01.wav" }"""));
        Assert.False(session.HasFile(VoicesFile));
        Assert.False(session.HasFile(SoundsFile));
    }

    /// <summary>
    /// voice_add_line imports the file and adds the line, its leaf and its entry in one Undo step. The result gives the
    /// <c>comm:</c> reference, the numbers of the take and the new bank. The level step sets the RMS level of the
    /// retail lines. Without a name, the line gets the next free name. Undo takes the line and the bank back.
    /// </summary>
    [Fact]
    public void AddLineImportsTheFileIntoTheBankAndGivesTheNumbersOfTheTake()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");

        var result = AddLine1(host);
        var second = Ok(host, "voice_add_line", """
            { "voice": "voice:act_vane", "audio_file": "vane_02.wav", "source": "speech_service",
              "speech_service": "local Kokoro, am_adam", "volume_db": -12, "normalize": false }
            """);

        Assert.Equal(("applied", Line1, "voice:act_vane"),
            ((string?)result["status"], (string?)result["line"], (string?)result["voice"]));
        Assert.Equal([Line1], Texts(result["adds"]));
        Assert.Equal([Bank], Texts(result["new_files"]));
        Assert.Empty(result["changed_files"]!.AsArray());
        Assert.Equal("Agent: Add comm line act_vane_01", result["undo_label"]?.GetValue<string>());
        var audio = result["audio"]!;
        Assert.Equal((44100, 2, false), ((int)audio["input_rate"]!, (int)audio["input_channels"]!, (bool)audio["clipped"]!));
        Assert.InRange((double)audio["seconds"]!, 0.45, 0.5);
        Assert.InRange((double)audio["rms_db"]!, -11.2, -11.0);
        Assert.InRange((int)audio["trimmed_ms"]!, 0, 50);
        Assert.Equal(["comm:act_vane/act_vane_02"], Texts(second["adds"]));
        Assert.Equal([Bank], Texts(second["changed_files"]));
        Assert.InRange((double)second["audio"]!["peak_db"]!, -6.1, -5.9);
        var voice = session.Voices.Find("act_vane")!;
        Assert.Equal((-6, -12), (voice.Line("act_vane_01")!.Attenuation, voice.Line("act_vane_02")!.Attenuation));
        var entries = VoiceTools.EntriesOf(session);
        var entry = entries.Find("act_vane", "act_vane_01")!;
        Assert.Equal(("Hold your fire.", "vane_01.wav", false), (entry.Transcript, entry.Audio!.File, entry.Source.IsSpeechService));
        Assert.Equal("local Kokoro, am_adam", entries.Find("act_vane", "act_vane_02")!.Source.SpeechService);
        Assert.Equal((true, false), (entries.Find("act_vane", "act_vane_02")!.Audio!.TrimSilence,
            entries.Find("act_vane", "act_vane_02")!.Audio!.Normalize));

        Ok(host, "undo");
        Ok(host, "undo");

        Assert.Empty(session.Voices.Find("act_vane")!.Lines);
        Assert.Null(session.AssetBytes(Bank));
    }

    /// <summary>A preview of each tool decodes the file and gives the result of the edit, with the same numbers of the
    /// take. It changes nothing, also not the revision.</summary>
    [Fact]
    public void APreviewOfEachToolGivesTheSameResultAndChangesNothing()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;
        var revision = session.Revision;

        var voice = Ok(host, "voice_create", """{ "nickname": "act_vane", "preview": true }""");
        var sound = Ok(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_01.wav", "preview": true }""");

        Assert.Equal(("previewed", "voice:act_vane"), ((string?)voice["status"], (string?)voice["voice"]));
        Assert.Equal(["voice:act_vane"], Texts(voice["adds"]));
        Assert.Equal(("previewed", "list:sound/act_hello"), ((string?)sound["status"], (string?)sound["sound"]));
        Assert.Equal(revision, session.Revision);
        Assert.Null(session.Voices.Find("act_vane"));
        Assert.False(session.HasFile(SoundsFile));

        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        var preview = Ok(host, "voice_add_line",
            """{ "voice": "act_vane", "line": "act_vane_01", "audio_file": "vane_01.wav", "preview": true }""");
        revision = session.Revision;
        Assert.Empty(session.Voices.Find("act_vane")!.Lines);
        var applied = AddLine1(host);
        var change = Ok(host, "voice_set_line",
            $$"""{ "line": "{{Line1}}", "audio_file": "vane_02.wav", "preview": true }""");

        Assert.Equal(("previewed", Line1), ((string?)preview["status"], (string?)preview["line"]));
        Assert.Equal(applied["audio"]!.ToJsonString(), preview["audio"]!.ToJsonString());
        Assert.Equal(revision + 1, session.Revision);
        Assert.Equal("previewed", (string?)change["status"]);
        Assert.Equal(0.75, (double)change["audio"]!["seconds"]!, 2);
        Assert.Equal(applied["audio"]!["seconds"]!.GetValue<double>(),
            (double)Ok(host, "get_voice", """{ "voice": "act_vane" }""")["lines"]![0]!["seconds"]!, 2);
        // The applied calls of sound_create and voice_set_line give the audio numbers of their previews.
        var madeSound = Ok(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_01.wav" }""");
        var changed = Ok(host, "voice_set_line", $$"""{ "line": "{{Line1}}", "audio_file": "vane_02.wav" }""");
        Assert.Equal(sound["audio"]!.ToJsonString(), madeSound["audio"]!.ToJsonString());
        Assert.Equal(change["audio"]!.ToJsonString(), changed["audio"]!.ToJsonString());
    }

    /// <summary>Each refusal of voice_add_line gives its code, its detail and its argument. Nothing changes.</summary>
    [Fact]
    public void AddLineRefusesEachVoiceNameAndFileThatTheGameCannotUse()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        var (one, other) = VoicePlansTests.SameHash();
        Ok(host, "voice_add_line", $$"""{ "voice": "act_vane", "line": "{{one}}", "audio_file": "vane_01.wav" }""");
        var revision = session.Revision;
        (string?, string?, string?) Add(string arguments) =>
            Refusal(host, "voice_add_line", "{ \"voice\": \"act_vane\", " + arguments + " }");

        Assert.Equal(("refused", "BaseGameVoice", "voice"),
            Refusal(host, "voice_add_line", """{ "voice": "base_pilot", "audio_file": "vane_01.wav" }"""));
        Assert.Equal(("refused", "BaseGameVoice", "voice"),
            Refusal(host, "voice_add_line", """{ "voice": "voice:low_voice", "audio_file": "vane_01.wav" }"""));
        Assert.Equal(("not_found", "ReferenceNotFound", "voice"),
            Refusal(host, "voice_add_line", """{ "voice": "no_voice", "audio_file": "vane_01.wav" }"""));
        Assert.Equal(("name_taken", "LineTaken", "line"), Add($$""" "line": "{{one.ToUpperInvariant()}}", "audio_file": "vane_01.wav" """));
        Assert.Equal(("name_taken", "HashTaken", "line"), Add($$""" "line": "{{other}}", "audio_file": "vane_01.wav" """));
        Assert.Equal(("invalid_argument", "AudioPathNotAllowed", "audio_file"), Add(""" "audio_file": "..\\vane_01.wav" """));
        Assert.Equal(("invalid_argument", "AudioPathNotAllowed", "audio_file"), Add(""" "audio_file": "C:\\vane_01.wav" """));
        Assert.Equal(("not_found", "AudioMissing", "audio_file"), Add(""" "audio_file": "none.wav" """));
        Assert.Equal(("invalid_value", "AudioUnreadable", "audio_file"), Add(""" "audio_file": "notes.wav" """));
        Assert.Equal(("invalid_value", "AudioUnreadable", "audio_file"), Add(""" "audio_file": "readme.txt" """));
        Assert.Equal(("invalid_value", "AudioSilent", "audio_file"), Add(""" "audio_file": "silent.wav" """));
        Assert.Equal(("limit", "AudioTooLong", "audio_file"), Add(""" "audio_file": "long.wav" """));
        Assert.Equal(("invalid_argument", "SpeechServiceMissing", "speech_service"),
            Add(""" "audio_file": "vane_01.wav", "source": "speech_service" """));
        Assert.Equal(("invalid_argument", "BadArgument", "speech_service"),
            Add(""" "audio_file": "vane_01.wav", "speech_service": "local Kokoro" """));
        Assert.Equal(("invalid_value", "FieldValue", "speech_service"),
            Add(""" "audio_file": "vane_01.wav", "source": "speech_service", "speech_service": "a\tb" """));
        // A name of only spaces passes the schema, and the plan refuses it as a missing name.
        Assert.Equal(("invalid_argument", "SpeechServiceMissing", "speech_service"),
            Add(""" "audio_file": "vane_01.wav", "source": "speech_service", "speech_service": "  " """));
        Assert.Equal("invalid_argument", Add(""" "line": "act.vane", "audio_file": "vane_01.wav" """).Item1);
        Assert.Equal("invalid_argument", Add(""" "audio_file": "vane_01.wav", "volume_db": 1 """).Item1);
        Assert.Equal(revision, session.Revision);
        Assert.Single(session.Voices.Find("act_vane")!.Lines);
    }

    /// <summary>voice_set_line changes the audio and the level of a line and keeps its name. A <c>sec:</c> reference of
    /// the line works too. A call with the values that the line has gives <c>no_change</c> with a note.</summary>
    [Fact]
    public void SetLineChangesTheAudioAndTheLevelAndKeepsTheName()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        AddLine1(host);
        var before = session.AssetBytes(Bank)!;

        var change = Ok(host, "voice_set_line", $$"""{ "line": "{{Line1}}", "audio_file": "vane_02.wav", "volume_db": -10 }""");
        var section = ItemRefs.Of(session.Voices.Find("act_vane")!.Line("act_vane_01")!.Section);
        var text = Ok(host, "voice_set_line", $$"""{ "line": {{Json(section)}}, "transcript": "Hold it." }""");
        var same = Ok(host, "voice_set_line", $$"""{ "line": "{{Line1}}", "transcript": "Hold it." }""");

        Assert.Equal(("applied", Line1, "Agent: Change comm line act_vane_01"),
            ((string?)change["status"], (string?)change["line"], (string?)change["undo_label"]));
        Assert.Equal([Line1], Texts(change["changes"]));
        Assert.Equal([Bank], Texts(change["changed_files"]));
        Assert.Equal(0.75, (double)change["audio"]!["seconds"]!, 2);
        Assert.NotEqual(before, session.AssetBytes(Bank));
        Assert.Equal(-10, session.Voices.Find("act_vane")!.Line("act_vane_01")!.Attenuation);
        Assert.Equal(("applied", Line1), ((string?)text["status"], (string?)text["line"]));
        Assert.Null(text["audio"]);
        Assert.Empty(text["changed_files"]!.AsArray());
        Assert.Equal(("Hold it.", "vane_02.wav"),
            (VoiceTools.EntriesOf(session).Find("act_vane", "act_vane_01")!.Transcript,
                VoiceTools.EntriesOf(session).Find("act_vane", "act_vane_01")!.Audio!.File));
        Assert.Equal(("no_change", Line1), ((string?)same["status"], (string?)same["line"]));
        Assert.Contains("changes nothing", (string?)same["notes"]![0]);

        Ok(host, "undo");
        Ok(host, "undo");

        Assert.Equal(before, session.AssetBytes(Bank));
        Assert.Equal(-6, session.Voices.Find("act_vane")!.Line("act_vane_01")!.Attenuation);
    }

    /// <summary>Each refusal of voice_set_line gives its code, its detail and its argument.</summary>
    [Fact]
    public void SetLineRefusesALineOfTheBaseGameNoValueAndAnImportFlagWithoutAFile()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        AddLine1(host);
        var revision = session.Revision;
        (string?, string?, string?) Set(string arguments) => Refusal(host, "voice_set_line", arguments);

        Assert.Equal(("refused", "BaseGameLine", "line"), Set("""{ "line": "comm:base_pilot/base_line_a", "volume_db": -3 }"""));
        Assert.Equal(("invalid_argument", "NothingToSet", null), Set($$"""{ "line": "{{Line1}}" }"""));
        Assert.Equal(("invalid_argument", "BadArgument", "trim_silence"),
            Set($$"""{ "line": "{{Line1}}", "transcript": "Hold.", "trim_silence": false }"""));
        Assert.Equal(("invalid_argument", "BadArgument", "line"), Set("""{ "line": "voice:act_vane", "volume_db": -3 }"""));
        Assert.Equal(("not_found", "ReferenceNotFound", "line"), Set("""{ "line": "comm:act_vane/act_vane_09", "volume_db": -3 }"""));
        Assert.Equal(("invalid_value", "AudioSilent", "audio_file"), Set($$"""{ "line": "{{Line1}}", "audio_file": "silent.wav" }"""));
        Assert.Equal(("invalid_argument", "SpeechServiceMissing", "speech_service"),
            Set($$"""{ "line": "{{Line1}}", "source": "speech_service" }"""));
        Assert.Equal(revision, session.Revision);
    }

    /// <summary>voice_set_line takes a new service name alone for a line whose source is a speech service. A recorded
    /// line needs the source too. The import flags with their default value, true, change nothing without a file, so
    /// the call takes them.</summary>
    [Fact]
    public void SetLineTakesAServiceNameAloneForALineOfASpeechServiceAndTheDefaultFlags()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        AddLine1(host);
        string? Service() => VoiceTools.EntriesOf(session).Find("act_vane", "act_vane_01")!.Source.SpeechService;

        var recorded = Refusal(host, "voice_set_line", $$"""{ "line": "{{Line1}}", "speech_service": "local Kokoro, am_adam" }""");
        Ok(host, "voice_set_line", $$"""{ "line": "{{Line1}}", "source": "speech_service", "speech_service": "local Kokoro, am_adam" }""");
        var renamed = Ok(host, "voice_set_line",
            $$"""{ "line": "{{Line1}}", "speech_service": "local Kokoro, af_bella", "trim_silence": true, "normalize": true }""");
        var blank = Refusal(host, "voice_set_line", $$"""{ "line": "{{Line1}}", "speech_service": "  " }""");

        Assert.Equal(("invalid_argument", "BadArgument", "speech_service"), recorded);
        Assert.Equal("applied", (string?)renamed["status"]);
        Assert.Equal("local Kokoro, af_bella", Service());
        Assert.Equal(("invalid_argument", "SpeechServiceMissing", "speech_service"), blank);
        Assert.Equal("local Kokoro, af_bella", Service());
    }

    /// <summary>The first sound makes the sounds file, its <c>[Data]</c> line and the WAV file of the sound in one Undo
    /// step. The <c>[Sound]</c> has the kind, the position mode and the level of the call.</summary>
    [Fact]
    public void TheFirstSoundMakesTheSoundsFileTheDataLineAndTheWavFile()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;

        var result = Ok(host, "sound_create", """
            { "nickname": "act_hello", "audio_file": "vane_02.wav", "transcript": "Hello there.", "kind": "normal",
              "is_2d": false, "volume_db": -3 }
            """);

        var wav = ContentPaths.SoundAudioFile("act", "act_hello");
        Assert.Equal(("applied", "list:sound/act_hello", "Agent: Create sound act_hello"),
            ((string?)result["status"], (string?)result["sound"], (string?)result["undo_label"]));
        Assert.Null(result["voice"]);
        Assert.Equal([SoundsFile, wav], Texts(result["new_files"]));
        Assert.Equal([ModOverlay.FreelancerIniPath], Texts(result["changed_files"]));
        Assert.Equal(0.75, (double)result["audio"]!["seconds"]!, 2);
        var sound = Assert.Single(session.WorkingSections(SoundsFile)!);
        Assert.Equal(("normal", "false", "-3"), (sound["type"]![0].ToString(),
            sound["is_2d"]![0].ToString()!.ToLowerInvariant(), sound["attenuation"]![0].ToString()));
        Assert.Equal("Hello there.", VoiceTools.EntriesOf(session).FindSound("act_hello")!.Transcript);
        Assert.NotNull(session.AssetBytes(wav));

        Ok(host, "undo");

        Assert.False(session.HasFile(SoundsFile));
        Assert.Null(session.AssetBytes(wav));
    }

    /// <summary>Each refusal of sound_create gives its code, its detail and its argument.</summary>
    [Fact]
    public void SoundCreateRefusesATakenNameADeviceNameAndAFileThatTheGameCannotUse()
    {
        var (ws, _, host) = EditHost();
        using var __ = ws;
        Ok(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_01.wav" }""");
        (string?, string?, string?) Create(string nickname, string file = "vane_01.wav") =>
            Refusal(host, "sound_create", $$"""{ "nickname": "{{nickname}}", "audio_file": "{{file}}" }""");

        Assert.Equal(("name_taken", "SoundTaken", "nickname"), Create("ACT_HELLO"));
        Assert.Equal(("invalid_value", "NameInvalid", "nickname"), Create("nul"));
        Assert.Equal(("not_found", "AudioMissing", "audio_file"), Create("act_bye", "bye.wav"));
        Assert.Equal(("limit", "AudioTooLong", "audio_file"), Create("act_bye", "long.wav"));
        Assert.Equal("invalid_argument", Create("act bye").Item1);
    }

    /// <summary>The voice tools are in the group Missions and <c>sound_create</c> is in the group Cutscenes, so each one
    /// refuses while the user hides its group (decision D725 of the MCP1 design).</summary>
    [Fact]
    public void AHiddenGroupRefusesTheVoiceToolsAndTheSoundTool()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;

        host.Hidden.Add(ToolGroup.Missions);
        var voices = new[] { "voice_create", "voice_add_line", "voice_set_line" }
            .Select(tool => Refusal(host, tool, """{ "nickname": "act_vane", "voice": "act_vane", "line": "act_vane_01", "audio_file": "vane_01.wav" }"""))
            .ToList();
        host.Hidden.Clear();
        host.Hidden.Add(ToolGroup.Cutscenes);
        var sound = Refusal(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_01.wav" }""");

        Assert.All(voices, e => Assert.Equal(("not_available", "GroupHidden"), (e.Code, e.Detail)));
        Assert.Equal(("not_available", "GroupHidden"), (sound.Code, sound.Detail));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// One batch makes a voice, adds two lines and makes a sound, as one Undo step. A later step finds the voice of an
    /// earlier step. A batch with a step that refuses changes nothing and names the step.
    /// </summary>
    [Fact]
    public void ABatchMakesAVoiceWithLinesAndASoundInOneUndoStep()
    {
        var (ws, session, host) = EditHost();
        using var _ = ws;
        const string steps = """
            { "tool": "voice_create", "arguments": { "nickname": "act_vane" } },
            { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "audio_file": "vane_01.wav" } },
            { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "audio_file": "vane_02.wav" } },
            { "tool": "voice_set_line", "arguments": { "line": "comm:act_vane/act_vane_01", "volume_db": -10 } },
            { "tool": "sound_create", "arguments": { "nickname": "act_hello", "audio_file": "vane_02.wav" } }
            """;

        var failed = Refusal(host, "edit_batch", $$"""{ "steps": [{{steps}}, {{"""
            { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "audio_file": "none.wav" } }
            """}}] }""");
        Assert.Equal(("step_failed", "AudioMissing", "steps[5].arguments.audio_file"), failed);
        Assert.Null(session.Voices.Find("act_vane"));
        Assert.False(session.HasFile(VoicesFile));
        Assert.Null(session.AssetBytes(Bank));
        var revision = session.Revision;

        var result = Ok(host, "edit_batch", $$"""{ "steps": [{{steps}}] }""");

        Assert.Equal(revision + 1, session.Revision);
        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal(["voice:act_vane", "comm:act_vane/act_vane_01", "comm:act_vane/act_vane_02"],
            result["steps"]!.AsArray().Take(3).Select(s => (string?)s!["adds"]![0]));
        Assert.Equal("Agent: Create voice act_vane", session.UndoLabel);
        Assert.Equal(2, session.Voices.Find("act_vane")!.Lines.Count);
        Assert.Equal(-10, session.Voices.Find("act_vane")!.Line("act_vane_01")!.Attenuation);
        Assert.NotNull(session.Lists.List("sound")!.Find("act_hello"));

        Ok(host, "undo");

        Assert.Null(session.Voices.Find("act_vane"));
        Assert.Null(session.Lists.List("sound")?.Find("act_hello"));
        Assert.False(session.HasFile(VoicesFile));
        Assert.Empty(session.DataLines!.Lines);
    }
}
