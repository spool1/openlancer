using System.Linq;
using LibreLancer;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The comm lines of W with their audio for the mission studio and the pickers (section F.1 of the dialogue design, see
/// <see cref="MissionAudio"/>): the voice that plays each comm line of a script, the states "No audio" and "Not in the
/// voice of the speaker", the comm line of one mission line, and the choices of the comm line picker. The audio is PCM
/// WAV that the tests make. The data is invented.
/// </summary>
public sealed class MissionAudioTests
{
    // The audio import uses a native library in the folder of the platform.
    static MissionAudioTests() => AppHandler.ConsoleInit(silent: true);

    // The base voice pilot_f has the line pilot_line without audio. The player talks with trent_voice, which no voices
    // file has. The lower voice low_voice has no bank, and its line low_line has no loose file. The active mod adds the
    // voice act_vane with one line.
    internal const string Script = """
        [Mission]

        [NPC]
        nickname = npc_vane
        voice = act_vane

        [MsnShip]
        nickname = s_vane
        npc = npc_vane

        [Trigger]
        nickname = t_comm
        Cnd_True = no_params
        Act_SendComm = s_vane, Player, act_vane_01
        Act_EtherComm = low_voice, 0, Player, low_line, -1, ol_head, ol_body
        Act_SendComm = s_vane, Player, pilot_line
        Act_SendComm = s_vane, Player, gone_line
        Act_SetTitle = 1

        [Trigger]
        nickname = t_wait
        Cnd_CommComplete = act_vane_01

        [Dialog]
        nickname = d_talk
        line = Player, s_vane, pilot_line
        """;

    internal const string Transcript = "Hold the lane until the convoy passes the second ring of the gate.";

    /// <summary>The session of <see cref="VoicePageTests.Workspace"/> with the voice act_vane of the active mod. Its line
    /// act_vane_01 has unsaved audio and a transcript.</summary>
    internal static EditSession Session(TestWorkspace ws)
    {
        var session = ws.Session("act");
        VoicePageTests.NewVoice(session);
        Run(session, VoicePage.ImportPlan(session, "act_vane", VoicePageTests.ToneFile(ws), out _));
        var line = session.Voices.Find("act_vane")!.Line("act_vane_01")!.Section;
        Run(session, VoiceCommands.SetTranscript(session, line, Transcript));
        return session;
    }

    private static void Run(EditSession session, EditPlan? plan)
    {
        Assert.NotNull(plan);
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    [Fact]
    public void EachCommLineOfAScriptGetsTheVoiceThatPlaysItAndItsState()
    {
        using var ws = VoicePageTests.Workspace();
        var session = Session(ws);
        var index = MissionTestData.Index(Script);
        var audio = new MissionAudio(session);

        var lines = audio.Lines(index);

        Assert.Equal(["act_vane_01", "low_line", "pilot_line", "gone_line"], lines.Select(l => l.Name));
        var vane = lines[0];
        Assert.Equal((CommLineState.Audio, "act_vane", LineAudioState.Unsaved),
            (vane.State, vane.Audio!.Voice, vane.Audio.Audio));
        Assert.Equal(Transcript, vane.Audio.Transcript);
        Assert.NotNull(vane.Audio.Wav);
        Assert.Equal(-6, vane.Audio.Attenuation);
        Assert.Null(vane.Reason);
        Assert.Equal(session.Voices.Find("act_vane")!.Line("act_vane_01")!.Section, vane.Audio.Section);

        var low = lines[1];
        Assert.Equal((CommLineState.NoAudio, "low_voice", LineAudioState.Missing),
            (low.State, low.Audio!.Voice, low.Audio.Audio));
        Assert.Null(low.Audio.Wav);
        Assert.Contains("low_voice", low.Reason);

        // The ship talks with act_vane, which has no pilot_line. The row still plays the line of the first voice with
        // it.
        var pilot = lines[2];
        Assert.Equal((CommLineState.NotInVoice, "pilot_f"), (pilot.State, pilot.Audio!.Voice));
        Assert.Equal(MissionAudio.NotInVoiceReason("s_vane", "act_vane", "pilot_line"), pilot.Reason);

        Assert.Equal((CommLineState.Missing, null), (lines[3].State, lines[3].Audio));
        Assert.Same(lines, audio.Lines(index));
        foreach (var reason in lines.Select(l => l.Reason).OfType<string>())
            Assert.Empty(SteLint.Problems(reason));
    }

    /// <summary>A line that sends a comm line plays it with its own voice. A line that waits for a comm line gets the
    /// comm line of the script. Another line has no comm line.</summary>
    [Fact]
    public void OneMissionLineGetsTheCommLineOfItsOwnVoice()
    {
        using var ws = VoicePageTests.Workspace();
        var session = Session(ws);
        var index = MissionTestData.Index(Script);
        var audio = new MissionAudio(session);
        MissionLine Line(string key, string value) =>
            index.Lines.Single(l => l.Key == key && Enumerable.Range(0, l.Count).Any(i => l.Value(i) == value));

        // The voice of the player is not a voice of W, so the row plays the line of the first voice with it.
        var row = audio.Of(index, Line("line", "pilot_line"));
        Assert.Equal((CommLineState.NoAudio, "pilot_f"), (row!.State, row.Audio!.Voice));
        var sent = audio.Of(index, Line("Act_SendComm", "pilot_line"));
        // The voice of the ship does not have the line. Play then plays the line of the first voice with it.
        Assert.Equal((CommLineState.NotInVoice, "pilot_f"), (sent!.State, sent.Audio!.Voice));
        var waited = audio.Of(index, Line("Cnd_CommComplete", "act_vane_01"));
        Assert.Equal((CommLineState.Audio, "act_vane"), (waited!.State, waited.Audio!.Voice));
        Assert.Null(audio.Of(index, Line("Act_SetTitle", "1")));

        Assert.Equal(new LineVoice("s_vane", "act_vane"), audio.VoiceOf(index.Document, Line("Act_SendComm", "gone_line")));
        Assert.Equal(new LineVoice(null, "low_voice"), audio.VoiceOf(index.Document, Line("Act_EtherComm", "low_line")));
        Assert.Equal(new LineVoice("Player", "trent_voice"), audio.SpeakerVoice(index.Document, " Player "));
        Assert.Null(audio.SpeakerVoice(index.Document, "nobody"));
    }

    /// <summary>The object keeps the audio of each line that it found, so the Play button of a picker row does not read
    /// the bank or the loose file again in each frame.</summary>
    [Fact]
    public void TheAudioOfALineIsFoundOnceForEachObject()
    {
        using var ws = VoicePageTests.Workspace();
        var session = Session(ws);
        var audio = new MissionAudio(session);

        var vane = audio.Line("act_vane", "act_vane_01");
        var low = audio.Line("low_voice", "low_line");

        Assert.Equal((LineAudioState.Unsaved, Transcript), (vane!.Audio, vane.Transcript));
        Assert.Same(vane, audio.Line("ACT_VANE", "act_vane_01"));
        Assert.Same(vane, audio.Lines(MissionTestData.Index(Script))[0].Audio);
        Assert.Equal(LineAudioState.Missing, low!.Audio);
        Assert.Same(low, audio.Line("low_voice", "low_line"));
        Assert.Null(audio.Line("act_vane", "low_line"));
        Assert.NotSame(vane, new MissionAudio(session).Line("act_vane", "act_vane_01"));
    }

    [Fact]
    public void ThePickerChoicesHoldEachLineOfEachVoiceWithItsTranscript()
    {
        using var ws = VoicePageTests.Workspace();
        var session = Session(ws);
        var audio = new MissionAudio(session);

        var choices = audio.Choices();

        Assert.Equal(["pilot_f/pilot_line", "low_voice/low_line", "act_vane/act_vane_01"],
            choices.Select(c => $"{c.Voice}/{c.Line}"));
        Assert.Equal(Transcript, choices[2].Transcript);
        Assert.Null(choices[0].Transcript);
        Assert.Equal(("Male", 1), audio.FaceAndLines("ACT_VANE"));
        Assert.Null(audio.FaceAndLines("nobody"));
        Assert.True(audio.Fits(session));

        VoicePageTests.NewVoice(session, "act_wren");
        Assert.False(audio.Fits(session));
    }
}
