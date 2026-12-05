using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using LibreLancer;
using OpenLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The generic read tools <c>get_item</c> and <c>find_references</c> on voices, comm lines and sounds (section E.2 of
/// the dialogue design). A <c>voice:</c> reference gives the <c>[Voice]</c>, a <c>comm:</c> reference the
/// <c>[Sound]</c> of a line, and a <c>list:sound/</c> reference a <c>[Sound]</c> of a sounds file. A line and a sound
/// also give their audio, measured by the engine decoder. The fixture adds a sounds file, body parts, costumes and a
/// second script to the voices of <see cref="AgentVoiceToolTests"/>. The data is invented.
/// </summary>
public sealed class AgentItemToolVoiceTests
{
    static AgentItemToolVoiceTests() => AppHandler.ConsoleInit(silent: true);

    private const string SoundsPath = @"DATA\AUDIO\sounds.ini";

    private const string SoundScript = @"DATA\MISSIONS\OL_VOICE\ol_voice_2.ini";

    /// <summary>A trigger plays the sound <c>ol_base_sound</c>. It also sends <c>loose_1</c> with <c>base_pilot</c>,
    /// which has no such line, so the line does not count for <c>base_loose</c>.</summary>
    private const string SoundScriptText = """
        [Mission]

        [Trigger]
        nickname = ol_sound
        InitState = ACTIVE
        Cnd_True = no_params
        Act_PlaySoundEffect = ol_base_sound
        Act_EtherComm = base_pilot, 0, Player, loose_1, -1, ol_head, ol_body
        """;

    /// <summary>The voices workspace with a sounds file of two sounds: <c>ol_base_sound</c> plays a sine of 0.5 s with
    /// the peak 0.5 after 100 ms of silence, and the file of <c>ol_no_file</c> does not exist. It also has a head, a
    /// body, an accessory and a costume.</summary>
    internal static TestWorkspace Workspace()
    {
        var ws = AgentVoiceToolTests.Workspace();
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni + """

            sounds = audio\sounds.ini
            bodyparts = characters\bodyparts.ini
            costumes = characters\costumes.ini
            """);
        ws.WriteBase(SoundsPath, """
            [Sound]
            nickname = ol_base_sound
            file = audio\ol_base_sound.wav
            [Sound]
            nickname = ol_no_file
            file = audio\ol_no_file.wav
            """);
        File.WriteAllBytes(Path.Combine(ws.Base, @"DATA\AUDIO\ol_base_sound.wav"),
            AudioImportTests.Wav(22050, 1, 0.5, t => t < 0.1 ? 0 : 0.5 * Math.Sin(2 * Math.PI * 440 * t)));
        ws.WriteBase(@"DATA\CHARACTERS\bodyparts.ini", """
            [Head]
            nickname = ol_head
            [Body]
            nickname = ol_body
            [Accessory]
            nickname = ol_comm_set
            """);
        ws.WriteBase(@"DATA\CHARACTERS\costumes.ini", """
            [Costume]
            nickname = ol_costume
            head = ol_head
            body = ol_body
            """);
        ws.WriteBase(SoundScript, SoundScriptText);
        return ws;
    }

    /// <summary>A sine of 0.5 s with the peak 0.5, imported without the trim and the level step.</summary>
    internal static ImportedAudio Tone() =>
        AudioImport.Import(AudioSource.Of("tone.wav", AudioImportTests.Wav(22050, 1, 0.5, AudioImportTests.Sine(0.5))),
            out var refusal, trimSilence: false, normalize: false) ?? throw new InvalidOperationException(refusal!.Message);

    internal static void Run(EditSession session, VoicePlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    private static JsonNode Item(TestAgentHost host, string reference, bool usedBy = false) =>
        Ok(host, "get_item", $$"""{ "ref": {{Json(reference)}}, "include_used_by": {{(usedBy ? "true" : "false")}} }""")
            ["section"]!;

    private static string Field(JsonNode item, string key) =>
        item["fields"]!.AsArray().Single(f => (string?)f!["key"] == key)!["lines"]!.ToJsonString();

    private static string?[] MissionLines(JsonNode result, string field) =>
        result[field]!.AsArray().Select(l => (string?)l!["line"]).ToArray();

    /// <summary>A voice of the base data gives the fields of its <c>[Voice]</c>, and its own reference also from its
    /// <c>sec:</c> reference. A voice has no audio of its own. The mission lines of its NPC and of a comm line name
    /// it.</summary>
    [Fact]
    public void AVoiceOfTheBaseDataGivesTheFieldsOfItsVoiceSection()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var host = new TestAgentHost(session);

        var voice = Item(host, "voice:BASE_PILOT", usedBy: true);
        var bySection = Item(host, ItemRefs.Of(session.Voices.Find("base_pilot")!.Section));

        Assert.Equal(("voice:base_pilot", "Voice", "base"), ((string?)voice["ref"], (string?)voice["type"],
            (string?)voice["origin"]!["layer"]));
        Assert.Equal("""[["SC_MLHEAD_OL_TEST"],["SC_MLBODY_OL_TEST"]]""", Field(voice, "script"));
        Assert.Null(voice["audio"]);
        Assert.Equal("voice:base_pilot", (string?)bySection["ref"]);
        var users = MissionLines(voice, "mission_used_by");
        Assert.Equal(2, users.Length);
        Assert.Contains(users, u => u!.EndsWith("ol_voice_1.ini#NPC/ol_npc/1"));
        Assert.Contains(users, u => u!.EndsWith("ol_voice_2.ini#Trigger/ol_sound/4"));
        Assert.NotNull(voice["mentions"]);
    }

    /// <summary>A comm line of the base data gives the fields of its <c>[Sound]</c> and its audio: the facts and the
    /// levels of a leaf of the bank, of a loose file, or the state of audio that the game cannot play. The lines that
    /// send it with its voice or wait for it name it. A line name is a name in one voice, so no text mentions
    /// show.</summary>
    [Fact]
    public void ACommLineOfTheBaseDataGivesItsAudioAndTheMissionLinesOfItsVoice()
    {
        using var ws = Workspace();
        var host = new TestAgentHost(ws.Session("act"));

        var a = Item(host, "comm:base_pilot/BASE_LINE_A", usedBy: true);

        Assert.Equal(("comm:base_pilot/base_line_a", "Sound"), ((string?)a["ref"], (string?)a["type"]));
        Assert.Equal("""[[-6]]""", Field(a, "attenuation"));
        var audio = a["audio"]!;
        // The leaf is 0.5 s of silence.
        Assert.Equal(("ok", 0.5, 22050, "wav", -200.0, -200.0, false, 500),
            ((string?)audio["state"], (double?)audio["seconds"], (int?)audio["sample_rate"], (string?)audio["format"],
                (double?)audio["peak_db"], (double?)audio["rms_db"], (bool?)audio["clipped"],
                (int?)audio["leading_silence_ms"]));
        Assert.Null(audio["transcript"]);
        Assert.Null(audio["source"]);
        var users = MissionLines(a, "mission_used_by");
        Assert.Equal(2, users.Length);
        Assert.Contains(users, u => u!.EndsWith("#Trigger/ol_a/3"));
        Assert.Contains(users, u => u!.EndsWith("#Trigger/ol_wait/1"));
        Assert.Equal(2, (int)a["used_by_total"]!);
        Assert.Null(a["mentions"]);

        var missing = Item(host, "comm:base_pilot/base_line_b")["audio"]!;
        Assert.Equal("missing", (string?)missing["state"]);
        Assert.Null(missing["seconds"]);
        Assert.Null(missing["peak_db"]);
        Assert.Equal("unreadable", (string?)Item(host, "comm:base_pilot/base_line_c")["audio"]!["state"]);
        var loose = Item(host, "comm:base_loose/loose_1")["audio"]!;
        Assert.Equal(("loose_file", 0.25), ((string?)loose["state"], (double?)loose["seconds"]));
    }

    /// <summary>A line of the active mod gives its transcript, its source and audio that is unsaved until the save. The
    /// levels come from the audio in the bank.</summary>
    [Fact]
    public void ALineOfTheActiveModGivesItsTranscriptItsSourceAndUnsavedAudio()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, VoicePlans.AddLine(session, VoiceBankWriter.Instance, "act_vane", "act_vane_01", Tone(), "Hello.",
            new LineSource("local Kokoro, am_adam")));
        var host = new TestAgentHost(session);

        var line = Item(host, "comm:act_vane/act_vane_01");

        Assert.Equal(("comm:act_vane/act_vane_01", "active_mod", true), ((string?)line["ref"],
            (string?)line["origin"]!["layer"], (bool)line["origin"]!["unsaved"]!));
        var audio = line["audio"]!;
        Assert.Equal(("unsaved", 0.5, 22050, -6.0, -9.0, false, 0),
            ((string?)audio["state"], (double?)audio["seconds"], (int?)audio["sample_rate"], (double?)audio["peak_db"],
                (double?)audio["rms_db"], (bool?)audio["clipped"], (int?)audio["leading_silence_ms"]));
        Assert.Equal(("Hello.", "speech_service", "local Kokoro, am_adam"), ((string?)audio["transcript"],
            (string?)audio["source"], (string?)audio["speech_service"]));
        Assert.Equal("voice:act_vane", (string?)Item(host, "voice:act_vane")["ref"]);

        Assert.True(session.Save().Saved);
        Assert.Equal("ok", (string?)Item(host, "comm:act_vane/act_vane_01")["audio"]!["state"]);
    }

    /// <summary>A sound gives the fields of its <c>[Sound]</c> and the audio of its file. A sound of the active mod
    /// gives its transcript and its source, and its file is unsaved until the save. A sound whose file does not exist
    /// has no audio. The mission line that plays a sound names it.</summary>
    [Fact]
    public void ASoundGivesTheAudioOfItsFileAndTheMissionLineThatPlaysIt()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateSound(session, "act_hello", Tone(), "Welcome to the bar.", LineSource.Recorded));
        var host = new TestAgentHost(session);

        var sound = Item(host, "list:sound/OL_BASE_SOUND", usedBy: true);

        Assert.Equal((@"sec:DATA\AUDIO\sounds.ini#Sound/ol_base_sound", "Sound"), ((string?)sound["ref"],
            (string?)sound["type"]));
        Assert.Equal("""[["audio\\ol_base_sound.wav"]]""", Field(sound, "file"));
        var audio = sound["audio"]!;
        Assert.Equal(("ok", 0.5, 22050, "wav", -6.0, false, 100),
            ((string?)audio["state"], (double?)audio["seconds"], (int?)audio["sample_rate"], (string?)audio["format"],
                (double?)audio["peak_db"], (bool?)audio["clipped"], (int?)audio["leading_silence_ms"]));
        Assert.Null(audio["source"]);
        Assert.EndsWith("ol_voice_2.ini#Trigger/ol_sound/3", Assert.Single(MissionLines(sound, "mission_used_by")));
        Assert.Equal(MissionLines(sound, "mission_used_by"),
            MissionLines(Item(host, (string)sound["ref"]!, usedBy: true), "mission_used_by"));

        var mine = Item(host, "list:sound/act_hello")["audio"]!;
        Assert.Equal(("unsaved", 0.5, "Welcome to the bar.", "recorded"), ((string?)mine["state"],
            (double?)mine["seconds"], (string?)mine["transcript"], (string?)mine["source"]));
        var none = Item(host, "list:sound/ol_no_file")["audio"]!;
        Assert.Equal("missing", (string?)none["state"]);
        Assert.Null(none["seconds"]);

        Assert.True(session.Save().Saved);
        Assert.Equal("ok", (string?)Item(host, "list:sound/act_hello")["audio"]!["state"]);
    }

    /// <summary>find_references gives the INI lines and the mission lines that name a voice, a comm line and a sound.
    /// A comm line counts only where its voice sends it or where a trigger waits for it, also from the sec: reference of
    /// its section. A sound counts also from the sec: reference of its section. Only the voice and the sound give text
    /// mentions.</summary>
    [Fact]
    public void FindReferencesGivesTheLinesThatNameAVoiceACommLineAndASound()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        JsonObject Find(string reference) => Ok(host, "find_references", $$"""{ "ref": {{Json(reference)}} }""");

        var voice = Find("voice:base_loose");
        var line = Find("comm:base_loose/loose_1");
        var bySection = Find(ItemRefs.Of(session.Voices.Find("base_loose")!.Line("loose_1")!.Section));
        var sound = Find("list:sound/ol_base_sound");
        var soundBySection = Find(ItemRefs.Of(ItemRefs.ResolveSection(session, ItemRefs.Parse("list:sound/ol_base_sound"))));

        var ini = Assert.Single(voice["lines"]!.AsArray())!;
        Assert.Equal(("obj:ol_station_talk", "voice", "voice"), ((string?)ini["ref"], (string?)ini["key"],
            (string?)ini["list"]));
        Assert.EndsWith("ol_voice_1.ini#Trigger/ol_a/4", Assert.Single(MissionLines(voice, "mission_lines")));
        Assert.NotNull(voice["mentions"]);
        Assert.Equal(2, (int)voice["total"]!);

        Assert.Empty(line["lines"]!.AsArray());
        Assert.EndsWith("ol_voice_1.ini#Trigger/ol_a/4", Assert.Single(MissionLines(line, "mission_lines")));
        Assert.Null(line["mentions"]);
        Assert.Equal(line.ToJsonString(), bySection.ToJsonString());

        Assert.EndsWith("ol_voice_2.ini#Trigger/ol_sound/3", Assert.Single(MissionLines(sound, "mission_lines")));
        Assert.NotNull(sound["mentions"]);
        Assert.Equal(MissionLines(sound, "mission_lines"), MissionLines(soundBySection, "mission_lines"));
    }
}
