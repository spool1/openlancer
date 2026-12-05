using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using LibreLancer;
using LibreLancer.ContentEdit;
using LibreLancer.Media;
using OpenLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The agent read tools of the voices, <c>list_voices</c> and <c>get_voice</c> (sections E.2 and E.7 of the dialogue
/// design). The tools read the voice index, the entries of <c>audio\lines.json</c> and the voice checks. The fixture
/// has voices of the base data with each bank state, a voice of a lower mod, an <c>extend</c>, a loose WAV file, an
/// object and mission lines that name the voices. The data is invented.
/// </summary>
public sealed partial class AgentVoiceToolTests
{
    static AgentVoiceToolTests() => AppHandler.ConsoleInit(silent: true);

    private const string LowerVoicesPath = @"DATA\MODS\lower\AUDIO\voices.ini";

    private const string Script = @"DATA\MISSIONS\OL_VOICE\ol_voice_1.ini";

    /// <summary>The voices of the base data: <c>base_pilot</c> with a bank that has a valid leaf for
    /// <c>base_line_a</c>, no leaf for <c>base_line_b</c> and a leaf that is not audio for <c>base_line_c</c>.
    /// <c>base_loose</c> has no bank, and only <c>loose_1</c> has a WAV file. The game cannot read the bank of
    /// <c>base_broken</c>.</summary>
    private const string BaseVoices = """
        [Voice]
        nickname = base_pilot
        script = SC_MLHEAD_OL_TEST
        script = SC_MLBODY_OL_TEST
        [Sound]
        msg = base_line_a
        attenuation = -6
        [Sound]
        msg = base_line_b
        [Sound]
        msg = base_line_c
        [Voice]
        nickname = base_loose
        script = SC_FMHEAD_OL_TEST
        [Sound]
        msg = loose_1
        file = audio\loose_1.wav
        [Sound]
        msg = loose_2
        [Voice]
        nickname = base_broken
        [Sound]
        msg = broken_1
        """;

    /// <summary>A voice of the lower mod, an <c>extend</c> that adds a line without audio to <c>base_pilot</c>, and a
    /// second voice with the name of <c>base_broken</c>, which the game drops.</summary>
    private const string LowerVoices = """
        [Voice]
        nickname = low_voice
        [Sound]
        msg = low_line
        [Voice]
        extend = base_pilot
        [Sound]
        msg = base_line_low
        [Voice]
        nickname = BASE_BROKEN
        [Sound]
        msg = dropped_line
        """;

    /// <summary>A ship that talks with <c>base_pilot</c> sends <c>base_line_a</c>, and a trigger waits for it. An
    /// <c>Act_EtherComm</c> sends <c>loose_1</c> with <c>base_loose</c>.</summary>
    private const string ScriptText = """
        [Mission]

        [NPC]
        nickname = ol_npc
        voice = base_pilot

        [MsnShip]
        nickname = ol_ship
        NPC = ol_npc

        [Trigger]
        nickname = ol_a
        InitState = ACTIVE
        Cnd_True = no_params
        Act_SendComm = ol_ship, Player, base_line_a
        Act_EtherComm = base_loose, 0, Player, loose_1, -1, ol_head, ol_body

        [Trigger]
        nickname = ol_wait
        Cnd_CommComplete = base_line_a
        Act_ChangeState = SUCCEED
        """;

    /// <summary>A mono 16-bit PCM WAV file at 22,050 Hz with this many samples.</summary>
    private static byte[] Wav(int samples)
    {
        using var stream = new MemoryStream();
        AudioImporter.WritePcmWav(LdFormat.Mono16, 22050, new byte[samples * 2], stream);
        return stream.ToArray();
    }

    /// <summary>The workspace with the voices of the fixture, in format version 2. An object of Li01 talks with
    /// <c>base_loose</c>.</summary>
    internal static TestWorkspace Workspace()
    {
        var ws = FreelancerIniDataTests.Workspace(lowerFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\lower\\AUDIO\\voices.ini\n",
            [@"files\" + LowerVoicesPath] = LowerVoices,
        });
        ws.WriteBase(ListWorkspace.VoicesPath, BaseVoices);
        ws.WriteBase(ListWorkspace.Li01Path, ListWorkspace.Li01Text +
                                             "\n[Object]\nnickname = ol_station_talk\nvoice = base_loose\n");
        ws.WriteBase(@"DATA\AUDIO\base_broken.utf", "not a bank");
        var bank = VoiceBankWriter.Instance.Write(
        [
            new VoiceBankLeaf(VoiceBankFormat.LeafName("base_line_a"), Wav(11025)),
            new VoiceBankLeaf(VoiceBankFormat.LeafName("base_line_c"), "not audio"u8.ToArray()),
        ], out var reason);
        Assert.Null(reason);
        File.WriteAllBytes(Path.Combine(ws.Base, @"DATA\AUDIO\base_pilot.utf"), bank!);
        File.WriteAllBytes(Path.Combine(ws.Base, @"DATA\AUDIO\loose_1.wav"), Wav(5512));
        ws.WriteBase(Script, ScriptText);
        return ws;
    }

    private static void Run(EditSession session, VoicePlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    /// <summary>Adds a line with the imported audio of a seed to a voice of the active mod.</summary>
    private static void AddLine(EditSession session, string voice, string line, int seed, string? transcript,
        LineSource source) =>
        Run(session, VoicePlans.AddLine(session, VoiceBankWriter.Instance, voice, line, VoicePlansTests.Audio(seed),
            transcript, source));

    private static JsonObject Row(JsonObject result, string field, string name, string key) =>
        result[field]!.AsArray().Select(r => r!.AsObject()).Single(r => (string?)r[key] == name);

    private static List<string?> Texts(JsonNode? array, string? key = null) =>
        array!.AsArray().Select(n => key == null ? (string?)n : (string?)n![key]).ToList();

    /// <summary>The list gives each voice in load order: the voices of the base data, of the lower mod, then of the
    /// active mod. Each row gives the file, the layer, the face, the counts of the lines and the state of the
    /// bank.</summary>
    [Fact]
    public void TheListGivesEachVoiceInLoadOrderWithItsLayerFaceLinesAndBank()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        AddLine(session, "act_vane", "act_vane_01", 1, null, LineSource.Recorded);
        var host = new TestAgentHost(session);

        var result = Ok(host, "list_voices");

        Assert.Equal(["voice:base_pilot", "voice:base_loose", "voice:base_broken", "voice:low_voice", "voice:act_vane"],
            Texts(result["rows"], "ref"));
        Assert.Equal(5, (int)result["total"]!);
        Assert.Null(result["next_cursor"]);
        string Facts(string nickname)
        {
            var row = Row(result, "rows", nickname, "nickname");
            var origin = row["origin"]!;
            return $"{row["file"]} {origin["layer"]} {origin["mod"]} {origin["unsaved"]} {row["face"]} {row["lines"]} " +
                   $"{row["lines_without_audio"]} {row["bank"]}";
        }
        // A leaf that is not audio still counts as audio here. get_voice gives it as unreadable.
        Assert.Equal(@"DATA\AUDIO\voices.ini base  false male 4 2 ok", Facts("base_pilot"));
        Assert.Equal(@"DATA\AUDIO\voices.ini base  false female 2 1 missing", Facts("base_loose"));
        Assert.Equal(@"DATA\AUDIO\voices.ini base  false none 1 1 unreadable", Facts("base_broken"));
        Assert.Equal($"{LowerVoicesPath} lower_mod lower false none 1 1 missing", Facts("low_voice"));
        Assert.Equal(@"DATA\MODS\act\AUDIO\voices.ini active_mod act true male 1 0 unsaved", Facts("act_vane"));
    }

    [Fact]
    public void TheOriginTheTextAndTheProblemFilterChooseTheVoices()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        AddLine(session, "act_vane", "act_vane_01", 1, null, LineSource.Recorded);
        var host = new TestAgentHost(session);
        List<string?> Names(string arguments) => Texts(Ok(host, "list_voices", arguments)["rows"], "nickname");

        Assert.Equal(["base_pilot", "base_loose", "base_broken"], Names("""{ "origin": "base" }"""));
        Assert.Equal(["low_voice", "act_vane"], Names("""{ "origin": "mod" }"""));
        Assert.Equal(["base_loose"], Names("""{ "text": "LOOSE" }"""));
        Assert.Equal(["base_pilot", "base_loose", "base_broken", "low_voice"], Names("""{ "problems_only": true }"""));
        Assert.Equal(["low_voice"], Names("""{ "origin": "mod", "problems_only": true }"""));
        Assert.Equal("invalid_argument", Error(host, "list_voices", """{ "origin": "lower" }""").Code);
    }

    [Fact]
    public void TheCursorGivesTheNextPageOfTheVoices()
    {
        using var ws = Workspace();
        var host = new TestAgentHost(ws.Session("act"));

        var first = Ok(host, "list_voices", """{ "limit": 3 }""");
        var second = Ok(host, "list_voices", $$"""{ "limit": 3, "cursor": {{Json((string)first["next_cursor"]!)}} }""");

        Assert.Equal(["base_pilot", "base_loose", "base_broken"], Texts(first["rows"], "nickname"));
        Assert.Equal(["low_voice"], Texts(second["rows"], "nickname"));
        Assert.Equal((4, 4), ((int)first["total"]!, (int)second["total"]!));
        Assert.Null(second["next_cursor"]);
        Assert.Equal("invalid_argument", Error(host, "list_voices", """{ "cursor": "x" }""").Code);
    }

    /// <summary>
    /// A voice by its nickname gives its <c>script</c> lines, the file of its <c>extend</c>, its bank and one page of its
    /// lines with their audio. A valid leaf gives its length, a line without a leaf is missing, and a leaf that is not
    /// audio is unreadable. The lines that name the voice and each line come from the INI files and the mission scripts.
    /// The line of the lower mod without audio is an error. The voice checks also find the problems of the base game, as
    /// warnings with that origin, but the tool does not show them.
    /// </summary>
    [Fact]
    public void AVoiceByItsNicknameGivesItsBankItsLinesWithTheirAudioItsUsersAndItsProblems()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var host = new TestAgentHost(session);

        var result = Ok(host, "get_voice", """{ "voice": "BASE_PILOT" }""");

        Assert.Equal(("voice:base_pilot", "base_pilot", @"DATA\AUDIO\voices.ini", "base", "male"),
            ((string?)result["ref"], (string?)result["nickname"], (string?)result["file"],
                (string?)result["origin"]!["layer"], (string?)result["face"]));
        Assert.Equal([LowerVoicesPath], Texts(result["extends"]));
        Assert.Equal(["SC_MLHEAD_OL_TEST", "SC_MLBODY_OL_TEST"], Texts(result["scripts"]));
        Assert.Equal((@"DATA\AUDIO\base_pilot.utf", "ok", 4), ((string?)result["bank"], (string?)result["bank_state"],
            (int)result["total"]!));
        Assert.Equal(["base_line_a", "base_line_b", "base_line_c", "base_line_low"], Texts(result["lines"], "line"));
        var a = Row(result, "lines", "base_line_a", "line");
        Assert.Equal(("comm:base_pilot/base_line_a", -6, 0.5, "ok"),
            ((string?)a["ref"], (int?)a["attenuation"], (double?)a["seconds"], (string?)a["audio"]));
        Assert.Null(a["transcript"]);
        Assert.Null(a["source"]);
        var users = Texts(a["used_by"]);
        Assert.Equal(2, users.Count);
        Assert.Contains(users, u => u!.StartsWith("line:") && u.EndsWith("#Trigger/ol_a/3"));
        Assert.Contains(users, u => u!.StartsWith("line:") && u.EndsWith("#Trigger/ol_wait/1"));
        var b = Row(result, "lines", "base_line_b", "line");
        Assert.Equal("missing", (string?)b["audio"]);
        Assert.Null(b["seconds"]);
        Assert.Null(b["attenuation"]);
        Assert.Empty(b["used_by"]!.AsArray());
        Assert.Equal("unreadable", (string?)Row(result, "lines", "base_line_c", "line")["audio"]);
        Assert.Equal("missing", (string?)Row(result, "lines", "base_line_low", "line")["audio"]);

        var user = Assert.Single(result["used_by"]!.AsArray())!;
        Assert.Equal("voice", (string?)user["key"]);
        Assert.EndsWith("#NPC/ol_npc/1", (string?)user["ref"]);
        Assert.Equal(1, (int)result["used_by_total"]!);

        var lower = Assert.Single(result["problems"]!.AsArray())!;
        Assert.Contains("comm line base_line_low", (string?)lower["message"]);
        Assert.Equal(("error", "unknown"), ((string?)lower["severity"], (string?)lower["origin"]));
        var all = VoiceChecks.ProblemsOf(session, session.Voices.Find("base_pilot")!);
        var baseGame = all.Where(d => d.Origin?.Kind == OriginKind.BaseGame).Select(d => d.Message).ToList();
        Assert.Equal(2, baseGame.Count);
        Assert.Contains(baseGame, m => m.Contains("comm line base_line_b"));
        Assert.Contains(baseGame, m => m.Contains("comm line base_line_c"));
        Assert.Equal(3, all.Count);
    }

    /// <summary>A voice without a bank plays the WAV file of a line that has one. The object and the mission line that
    /// name the voice come in that order: the INI files first.</summary>
    [Fact]
    public void AVoiceByItsReferenceGivesTheLooseFilesAndTheObjectThatTalksWithIt()
    {
        using var ws = Workspace();
        var host = new TestAgentHost(ws.Session("act"));

        var result = Ok(host, "get_voice", """{ "voice": "voice:base_loose" }""");

        Assert.Equal(("missing", @"DATA\AUDIO\base_loose.utf"), ((string?)result["bank_state"], (string?)result["bank"]));
        var loose = Row(result, "lines", "loose_1", "line");
        Assert.Equal(("loose_file", 0.25), ((string?)loose["audio"], (double?)loose["seconds"]));
        Assert.EndsWith("#Trigger/ol_a/4", Assert.Single(Texts(loose["used_by"])));
        Assert.Equal("missing", (string?)Row(result, "lines", "loose_2", "line")["audio"]);
        var users = result["used_by"]!.AsArray().Select(u => u!.AsObject()).ToList();
        Assert.Equal(["voice", "Act_EtherComm"], users.Select(u => (string?)u["key"]));
        Assert.Equal("obj:ol_station_talk", (string?)users[0]["ref"]);
        Assert.StartsWith("line:", (string?)users[1]["ref"]);
        Assert.EndsWith("#Trigger/ol_a/4", (string?)users[1]["ref"]);
        Assert.Equal(2, (int)result["used_by_total"]!);
    }

    /// <summary>The game cannot read the bank, so each line is unreadable. The problems of the voice name the later voice
    /// with its name, which the game drops. The bank problem of the base game does not show.</summary>
    [Fact]
    public void AVoiceWithABankThatTheGameCannotReadGivesItsProblemsAndTheDroppedVoice()
    {
        using var ws = Workspace();
        var host = new TestAgentHost(ws.Session("act"));

        var result = Ok(host, "get_voice", """{ "voice": "base_broken" }""");

        Assert.Equal("unreadable", (string?)result["bank_state"]);
        Assert.Equal(["broken_1"], Texts(result["lines"], "line"));
        Assert.Equal("unreadable", (string?)result["lines"]![0]!["audio"]);
        Assert.Null(result["lines"]![0]!["seconds"]);
        var dropped = Assert.Single(result["problems"]!.AsArray())!;
        Assert.StartsWith("The voice BASE_BROKEN is in", (string?)dropped["message"]);
        Assert.Equal(("error", "unknown"), ((string?)dropped["severity"], (string?)dropped["origin"]));
    }

    /// <summary>The lines of the active mod give the transcript and the source of their entries. Before the save, the
    /// bank and the audio of the line are unsaved. After the save, only a new line is unsaved.</summary>
    [Fact]
    public void ALineOfTheActiveModGivesItsTranscriptItsSourceAndIfItsAudioIsSaved()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        AddLine(session, "act_vane", "act_vane_01", 1, "Hello.", new LineSource("local Kokoro, am_adam"));
        var host = new TestAgentHost(session);
        JsonObject Line(JsonObject result, string name) => Row(result, "lines", name, "line");

        var before = Ok(host, "get_voice", """{ "voice": "act_vane" }""");

        Assert.Equal(("active_mod", "act", true), ((string?)before["origin"]!["layer"], (string?)before["origin"]!["mod"],
            (bool)before["origin"]!["unsaved"]!));
        Assert.Equal("unsaved", (string?)before["bank_state"]);
        var first = Line(before, "act_vane_01");
        Assert.Equal(("unsaved", 0.1, "Hello.", "speech_service", "local Kokoro, am_adam"),
            ((string?)first["audio"], (double?)first["seconds"], (string?)first["transcript"], (string?)first["source"],
                (string?)first["speech_service"]));

        Assert.True(session.Save().Saved);
        var saved = Ok(host, "get_voice", """{ "voice": "act_vane" }""");
        Assert.Equal(("ok", "ok", false), ((string?)saved["bank_state"], (string?)Line(saved, "act_vane_01")["audio"],
            (bool)saved["origin"]!["unsaved"]!));

        AddLine(session, "act_vane", "act_vane_02", 2, null, LineSource.Recorded);
        var after = Ok(host, "get_voice", """{ "voice": "act_vane" }""");
        Assert.Equal("unsaved", (string?)after["bank_state"]);
        Assert.Equal("ok", (string?)Line(after, "act_vane_01")["audio"]);
        Assert.Equal(("unsaved", "recorded"), ((string?)Line(after, "act_vane_02")["audio"],
            (string?)Line(after, "act_vane_02")["source"]));
        Assert.Null(Line(after, "act_vane_02")["speech_service"]);
    }

    [Fact]
    public void TheTextAndTheCursorChooseThePageOfTheLines()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        AddLine(session, "act_vane", "act_vane_01", 1, "The convoy is late.", LineSource.Recorded);
        AddLine(session, "act_vane", "act_vane_02", 2, "Go.", LineSource.Recorded);
        var host = new TestAgentHost(session);

        var first = Ok(host, "get_voice", """{ "voice": "base_pilot", "limit": 3 }""");
        var second = Ok(host, "get_voice",
            $$"""{ "voice": "base_pilot", "limit": 3, "cursor": {{Json((string)first["next_cursor"]!)}} }""");

        Assert.Equal(["base_line_a", "base_line_b", "base_line_c"], Texts(first["lines"], "line"));
        Assert.Equal(["base_line_low"], Texts(second["lines"], "line"));
        Assert.Equal((4, 4), ((int)first["total"]!, (int)second["total"]!));
        Assert.Null(second["next_cursor"]);
        var low = Ok(host, "get_voice", """{ "voice": "base_pilot", "text": "LOW" }""");
        Assert.Equal(["base_line_low"], Texts(low["lines"], "line"));
        Assert.Equal(1, (int)low["total"]!);
        // The text also finds a line by its transcript.
        Assert.Equal(["act_vane_01"], Texts(Ok(host, "get_voice", """{ "voice": "act_vane", "text": "convoy" }""")["lines"],
            "line"));
    }

    [Fact]
    public void AnUnknownVoiceAndAnotherReferenceGiveAnError()
    {
        using var ws = Workspace();
        var host = new TestAgentHost(ws.Session("act"));

        var (code, detail, message) = Error(host, "get_voice", """{ "voice": "base_pilt" }""");
        Assert.Equal(("not_found", "ReferenceNotFound"), (code, detail));
        Assert.Contains("base_pilot", message);
        var other = Error(host, "get_voice", """{ "voice": "obj:ol_station_talk" }""");
        Assert.Equal(("invalid_argument", "BadArgument"), (other.Code, other.Detail));
        Assert.Equal("not_found", Error(host, "get_voice", """{ "voice": "voice:nobody" }""").Code);
    }
}
