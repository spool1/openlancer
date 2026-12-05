using System;
using System.IO;
using System.Linq;
using LibreLancer;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Editor;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The comm line page of the Inspector (section F.1 of the dialogue design): the view of a comm line from W (see
/// <see cref="AudioItemViews.Line"/>), a read-only line of the base game that still plays, and the hand edits of the page
/// through <see cref="VoiceCommands"/>: the volume, the transcript, the rename and the delete. The fixture is the
/// voices workspace of <see cref="AgentItemToolVoiceTests"/> with a script that sends a line of the active mod. The data
/// is invented.
/// </summary>
public sealed class CommLinePageTests
{
    // The audio import and the decoder of the engine use a native library in the folder of the platform.
    static CommLinePageTests() => AppHandler.ConsoleInit(silent: true);

    private const string ModScript = @"DATA\MISSIONS\OL_VOICE\ol_voice_3.ini";

    /// <summary>A ship that talks with the voice of the active mod sends its line, and a trigger waits for it.</summary>
    private const string ModScriptText = """
        [Mission]

        [NPC]
        nickname = ol_vane_npc
        voice = act_vane

        [MsnShip]
        nickname = ol_vane_ship
        NPC = ol_vane_npc

        [Trigger]
        nickname = ol_vane_talk
        InitState = ACTIVE
        Cnd_True = no_params
        Act_SendComm = ol_vane_ship, Player, act_vane_01
        """;

    private static TestWorkspace Workspace()
    {
        var ws = AgentItemToolVoiceTests.Workspace();
        ws.WriteBase(ModScript, ModScriptText);
        return ws;
    }

    private static void Run(EditSession session, EditPlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    /// <summary>The voice <c>act_vane</c> of the active mod with the line <c>act_vane_01</c>: half a second of a tone,
    /// with a transcript. Returns the <c>[Sound]</c> of the line.</summary>
    private static SectionRef NewLine(TestWorkspace ws, EditSession session)
    {
        Run(session, VoiceCommands.CreateVoice(session, "act_vane"));
        var plan = VoiceCommands.AddLine(session, "act_vane", "act_vane_01",
            AudioSource.Of("tone.wav", File.ReadAllBytes(VoicePageTests.ToneFile(ws))), "Dock now.", LineSource.Recorded);
        Run(session, plan);
        return plan.SelectAfter!;
    }

    private static AudioItemPageView Line(EditSession session, SectionRef section) =>
        Assert.IsType<AudioItemPageView>(AudioItemViews.Line(session, section));

    private static SectionRef BaseLine(EditSession session, string line) =>
        session.Voices.Find("base_pilot")!.Line(line)!.Section;

    [Fact]
    public void ALineOfTheModShowsItsFieldsItsVoiceAndItsAudio()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = NewLine(ws, session);

        var view = Line(session, section);

        Assert.False(view.IsSound);
        Assert.Equal(("act_vane_01", "act_vane", -6), (view.Name, view.Voice, view.Attenuation));
        Assert.Equal(session.Voices.Find("act_vane")!.Section, view.VoiceSection);
        Assert.Equal(("Dock now.", LineSourceKind.Recorded), (view.Transcript, view.Source));
        Assert.Null(view.Type);
        Assert.True(view.CanEdit);
        Assert.Null(view.FieldLock);
        Assert.Equal(LineAudioState.Unsaved, view.Audio.State);
        Assert.NotNull(view.Audio.Wav);
        Assert.Equal(LinePlaySource.Staged, EditorAudio.SourceOf(view.Audio.State, false));
        Assert.Empty(view.IniUsers);
        var use = Assert.Single(view.MissionUsers);
        Assert.Equal(("Act_SendComm", "ol_vane_talk"), (use.Key, use.Section.Id.Key));

        var measured = view.Audio.Measure();
        Assert.Equal(0.5, measured.Seconds!.Value, 2);
        Assert.Equal("WAV, 22,050 Hz", AudioItemPage.FormatText(measured.Format, measured.SampleRate));
        Assert.InRange(AudioItemPage.LevelFraction(measured.RmsDb!.Value), 0.1f, 0.9f);
    }

    /// <summary>A line of the base game is read-only. The page gives the reason of the plans, and each plan refuses
    /// with it. Play still plays the line: the bytes of W before the game data loads, then the loaded data.</summary>
    [Fact]
    public void ALineOfTheBaseGameIsReadOnlyAndStillPlays()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = BaseLine(session, "base_line_a");

        var view = Line(session, section);

        const string reason = "A comm line of the base game stays as it is. Its audio is in a file of the game.";
        Assert.False(view.CanEdit);
        Assert.Equal((reason, reason), (view.LockReason, view.FieldLock));
        Assert.Equal(LineAudioState.Ok, view.Audio.State);
        Assert.NotNull(view.Audio.Wav);
        Assert.Equal(LinePlaySource.Staged, EditorAudio.SourceOf(view.Audio.State, false));
        Assert.Equal(LinePlaySource.Loaded, EditorAudio.SourceOf(view.Audio.State, true));
        Assert.Empty(SteLint.Problems(reason));
        Assert.Equal(VoicePlans.BaseGameLine, Assert.Single(VoiceCommands.SetVolume(session, section, -10).Refusals).Rule);
        Assert.Equal(VoicePlans.BaseGameLine,
            Assert.Single(VoiceCommands.SetTranscript(session, section, "Hello.").Refusals).Rule);
        Assert.False(VoiceCommands.RenameItem(session, section, "base_line_z").CanRun);
        Assert.False(VoiceCommands.DeleteItem(session, section).CanRun);

        var lower = Line(session, BaseLine(session, "base_line_low"));
        Assert.Equal(reason, lower.LockReason);
    }

    /// <summary>Used by lists the mission lines that name the line with its voice: the line that sends it and the
    /// trigger that waits for it. A line of another voice with the same name does not count.</summary>
    [Fact]
    public void UsedByListsTheMissionLinesThatNameTheLineWithItsVoice()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var view = Line(session, BaseLine(session, "base_line_a"));

        Assert.Equal(["Act_SendComm", "Cnd_CommComplete"], view.MissionUsers.Select(u => u.Key).Order());
        Assert.All(view.MissionUsers, u => Assert.EndsWith("ol_voice_1.ini", u.Script));
        var loose = Line(session, session.Voices.Find("base_loose")!.Line("loose_1")!.Section);
        Assert.Equal("Act_EtherComm", Assert.Single(loose.MissionUsers).Key);
        Assert.Equal(LineAudioState.LooseFile, loose.Audio.State);
        Assert.Equal(LinePlaySource.LooseFile, EditorAudio.SourceOf(loose.Audio.State, true));
    }

    /// <summary>The Volume row and the Transcript row use the plan of <c>voice_set_line</c>. Each edit is one undo
    /// step. An empty transcript removes the transcript.</summary>
    [Fact]
    public void TheVolumeAndTheTranscriptChangeTheLineInOneUndoStepEach()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = NewLine(ws, session);

        var volume = VoiceCommands.SetVolume(session, section, -12);
        Assert.Equal("Change comm line act_vane_01", volume.Label);
        Run(session, volume);
        Assert.Equal(-12, Line(session, section).Attenuation);

        Run(session, VoiceCommands.SetTranscript(session, section, "  Dock at the ring now.  "));
        Assert.Equal("Dock at the ring now.", Line(session, section).Transcript);

        Run(session, VoiceCommands.SetTranscript(session, section, ""));
        Assert.Null(Line(session, section).Transcript);

        session.Undo();
        Assert.Equal("Dock at the ring now.", Line(session, section).Transcript);
        session.Undo();
        Assert.Equal(("Dock now.", -12), (Line(session, section).Transcript, Line(session, section).Attenuation));
        session.Undo();
        Assert.Equal(-6, Line(session, section).Attenuation);

        Assert.False(VoiceCommands.SetVolume(session, section, -31).CanRun);
        Assert.False(VoiceCommands.SetTranscript(session, section, new string('a', AudioItemViews.MaxTranscript + 1))
            .CanRun);
    }

    /// <summary>A rename changes the mission line that sends the line, so it asks first. A delete leaves that line with
    /// "Missing", and the dialog of the plan lists it. Undo puts the line back.</summary>
    [Fact]
    public void ARenameChangesTheMissionLinesAndADeleteLeavesThemMissing()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = NewLine(ws, session);

        var rename = VoiceCommands.RenameItem(session, section, "act_vane_dock");
        Assert.True(rename.NeedsConfirmation);
        Run(session, rename);
        var renamed = Line(session, rename.SelectAfter!);
        Assert.Equal("act_vane_dock", renamed.Name);
        Assert.Equal("Act_SendComm", Assert.Single(renamed.MissionUsers).Key);
        Assert.Equal(("Dock now.", LineAudioState.Unsaved), (renamed.Transcript, renamed.Audio.State));
        session.Undo();
        Assert.Equal("act_vane_01", Line(session, section).Name);

        var delete = VoiceCommands.DeleteItem(session, section);
        Assert.True(delete.NeedsConfirmation);
        var missing = Assert.Single(PlanDialog.MissingLines(delete));
        Assert.Contains("Act_SendComm", missing);
        Run(session, delete);
        Assert.Null(session.Voices.Find("act_vane")!.Line("act_vane_01"));
        Assert.Null(AudioItemViews.Line(session, section));
        // The mission line keeps the name, so it shows "Missing".
        Assert.Single(session.Missions.References.Uses(Data.Missions.Editing.MissionReferences.CommLineKinds,
            "act_vane_01"));
        session.Undo();
        Assert.Equal("act_vane_01", Line(session, section).Name);
    }

    /// <summary>A <c>[Sound]</c> of a voices file that the game drops has the note of the page and no view.</summary>
    [Fact]
    public void ADroppedSoundOfAVoicesFileHasANoteAndNoView()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        const string lowerVoices = @"DATA\MODS\lower\AUDIO\voices.ini";
        var dropped = new SectionRef(lowerVoices, SectionIdentity.Of(session.WorkingSections(lowerVoices)!, 5));

        Assert.True(CommLinePage.Shows(session, dropped));
        Assert.False(SoundPage.Shows(session, dropped));
        Assert.Null(AudioItemViews.Line(session, dropped));
        var note = AudioItemViews.NoPageReason(session, dropped);
        Assert.Equal("The game keeps no comm line for this [Sound]. The note of the [Voice] before it tells why.", note);
        Assert.Empty(SteLint.Problems(note));
        Assert.False(CommLinePage.Shows(session, VoicePageTests.PilotVoice));
    }

    [Theory]
    [InlineData("wav", 22050, "WAV, 22,050 Hz")]
    [InlineData("wav_mp3", 11025, "MP3 in a WAV file, 11,025 Hz")]
    [InlineData("ogg_vorbis", 48000, "Ogg Vorbis, 48,000 Hz")]
    [InlineData("flac", null, "FLAC")]
    [InlineData(null, null, "")]
    public void TheFormatRowNamesTheFormatAndTheSampleRate(string? format, int? rate, string text) =>
        Assert.Equal(text, AudioItemPage.FormatText(format, rate));

    [Theory]
    [InlineData(-70, 0)]
    [InlineData(-60, 0)]
    [InlineData(-30, 0.5)]
    [InlineData(0, 1)]
    [InlineData(3, 1)]
    public void TheLevelBarRunsFromMinusSixtyToZeroDecibels(double db, float fraction) =>
        Assert.Equal(fraction, AudioItemPage.LevelFraction(db), 3);

    [Fact]
    public void TheSourceRowAndTheLevelTextArePlainWords()
    {
        Assert.Equal("Recorded", AudioItemPage.SourceText(LineSourceKind.Recorded, null));
        Assert.Equal("Speech service (Nova)", AudioItemPage.SourceText(LineSourceKind.SpeechService, "Nova"));
        Assert.Equal("Speech service", AudioItemPage.SourceText(LineSourceKind.SpeechService, " "));
        Assert.Equal("Not known", AudioItemPage.SourceText(null, null));
        Assert.Equal("RMS -18.0 dB, peak -1.0 dB", AudioItemPage.LevelText(-18, -1));
    }

    [Fact]
    public void TheHelpTextsAndTooltipsOfThePageAreSimpleEnglish()
    {
        Assert.Empty(SteLint.Problems(CommLinePage.LineHelp.WhatItIs));
        Assert.Empty(SteLint.Problems(CommLinePage.LineHelp.WhatItWrites));
        foreach (var text in new[]
                 {
                     CommLinePage.LineTranscriptTip, CommLinePage.LineVolumeTip, CommLinePage.VoiceTip,
                     AudioItemPage.AudioTip, AudioItemPage.LengthTip, AudioItemPage.FormatTip, AudioItemPage.LevelTip,
                     AudioItemPage.SourceTip, AudioItemPage.NameTip("comm line", false),
                     AudioItemPage.NameTip("comm line", true),
                     AudioItemPage.TranscriptHelp(CommLinePage.LineTranscriptTip, null),
                 }.Concat(Enum.GetValues<LinePlaySource>().Select(s => AudioPageParts.PlayTip(s, "comm line"))))
        {
            Assert.Empty(SteLint.Problems(text));
        }
    }

    /// <summary>The Transcript tooltip of a line that can change tells how to set it. The tooltip of a locked line
    /// gives only the reason.</summary>
    [Fact]
    public void TheTranscriptTooltipOfALockedLineGivesOnlyTheReason()
    {
        const string reason = "A mod cannot change a comm line of a voice of the base game.";

        Assert.EndsWith("Leave the field to set it.", AudioItemPage.TranscriptHelp(CommLinePage.LineTranscriptTip, null));
        Assert.Equal($"{CommLinePage.LineTranscriptTip} {reason}",
            AudioItemPage.TranscriptHelp(CommLinePage.LineTranscriptTip, reason));
    }
}
