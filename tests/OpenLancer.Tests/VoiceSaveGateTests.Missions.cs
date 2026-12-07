using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Prefabs;
using Xunit;
using static OpenLancer.Tests.MissionEdits;

namespace OpenLancer.Tests;

/// <summary>
/// The voice rules of the mission checks (see <see cref="OpenLancer.Data.Audio.SpeakerVoices"/>): a line of the active
/// mod that plays a comm line that is not in its voice stops the save. A voice value without a head and a speaker
/// without a voice give warnings. The same problem in the base game is a warning, and strict mode counts the new
/// warnings. The data is invented.
/// </summary>
public sealed partial class VoiceSaveGateTests
{
    /// <summary>The voices of the base data. The player talks with <c>trent_voice</c>, because the test data has no
    /// <c>NewCharacter.ini</c>.</summary>
    private const string MissionVoices = """
        [Voice]
        nickname = ol_voice
        [Sound]
        msg = ol_hello
        [Voice]
        nickname = ol_other_voice
        [Sound]
        msg = ol_other_line
        [Sound]
        msg = ol_player_new
        [Voice]
        nickname = trent_voice
        [Sound]
        msg = ol_player_old
        """;

    private const string ModScript = @"DATA\MISSIONS\OL_VOICE\ol_voice.ini";

    /// <summary>A script that only the active mod has. Each line that sends a comm line is a line of the mod.</summary>
    private const string ModScriptText = """
        [Mission]

        [NPC]
        nickname = ol_npc_1
        voice = ol_voice

        [NPC]
        nickname = ol_npc_silent

        [MsnShip]
        nickname = ol_ship_1
        system = ol_system
        npc = ol_npc_1

        [MsnShip]
        nickname = ol_ship_silent
        system = ol_system
        npc = ol_npc_silent

        [MsnSolar]
        nickname = ol_beacon
        system = ol_system
        voice = ol_other_voice

        [Dialog]
        nickname = ol_talk
        system = ol_system
        line = ol_ship_1, Player, ol_hello
        line = Player, ol_ship_1, ol_player_new
        line = ol_beacon, Player, ol_player_old

        [Trigger]
        nickname = ol_start
        InitState = ACTIVE
        Cnd_True = no_params
        Act_SendComm = ol_ship_1, Player, ol_other_line
        Act_SendComm = ol_beacon, Player, ol_hello
        Act_SendComm = ol_ship_1, Player, ol_hello, -1, ol_other_voice
        Act_SendComm = ol_ship_1, Player, ol_hello, -1, ol_other_voice, 0, NO_HEAD
        Act_SendComm = ol_ship_silent, Player, ol_hello
        Act_SendComm = Player, ol_ship_1, ol_player_old
        Act_SendComm = Player, ol_ship_1, ol_hello
        Act_StartDialog = ol_talk
        Act_ChangeState = SUCCEED
        """;

    private const string Stops = "The game plays nothing and ends this line only when another comm line plays at that " +
                                 "time. Else a trigger that waits for it never starts, and the conversation stops.";

    /// <summary>The mission test data of <see cref="MissionEdits"/> with <see cref="MissionVoices"/> as the voices file of
    /// the base data.</summary>
    private static MissionEdits VoiceMission(string? text = null, Dictionary<string, string>? modFiles = null) =>
        Create(text, setup: ws =>
        {
            ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n\n" + TestWorkspace.ResourcesSection +
                                                "\n[Data]\nvoices = audio\\voices.ini\n");
            ws.WriteBase(@"DATA\AUDIO\voices.ini", MissionVoices);
        }, modFiles: modFiles);

    private static IReadOnlyList<Diagnostic> VoiceProblems(MissionEdits m, string script) =>
        m.Missions.Model(script).Problems.Where(p => p.Rule is "V09" or "V10" or "V14").ToList();

    /// <summary>Two [Dialog] rows and a Send comm line of an NPC ship, of a mission solar and of the player play a comm
    /// line that is not in the voice of the speaker. Each one stops the save. The player gets a hint for a new line. A
    /// line whose voice has the comm line gives no problem.</summary>
    [Fact]
    public void AMissionLineWithACommLineThatIsNotInItsVoiceStopsTheSave()
    {
        using var m = VoiceMission(modFiles: new() { [@"files\" + ModScript] = ModScriptText });

        var errors = VoiceProblems(m, ModScript).Where(p => p.Rule == "V09").ToList();

        Assert.Equal(
        [
            $"Player talks with the voice trent_voice, and that voice has no comm line ol_player_new. {Stops} For a new " +
            "line of the player, use Send comm line from Player with a voice of the mod and a head.",
            $"ol_beacon talks with the voice ol_other_voice, and that voice has no comm line ol_player_old. {Stops}",
            $"ol_ship_1 talks with the voice ol_voice, and that voice has no comm line ol_other_line. {Stops}",
            $"ol_beacon talks with the voice ol_other_voice, and that voice has no comm line ol_hello. {Stops}",
            $"Player talks with the voice trent_voice, and that voice has no comm line ol_hello. {Stops} For a new line " +
            "of the player, use Send comm line from Player with a voice of the mod and a head.",
        ], errors.Select(e => e.Message));
        Assert.All(errors, e => Assert.Equal((DiagnosticSeverity.Error, "act"), (e.Severity, e.Origin!.ModId)));
        Assert.Equal(2, errors.Count(e => e.Target!.Id.Type == "Dialog" && e.Key == "line"));
        var result = m.Session.Save();
        Assert.False(result.Saved);
        Assert.Equal(5, result.Problems.Count(p => p.Rule == "V09"));
    }

    /// <summary>A placed "Play space cutscene with lines" whose row plays a comm line that is not in the voice of its
    /// speaker gets the error on its [Dialog] row. The step "Comm lines" of the instance is missing, and the save
    /// stops.</summary>
    [Fact]
    public void ARowOfASpaceCutsceneWithLinesThatIsNotInTheVoiceOfItsSpeakerStopsTheSave()
    {
        using var m = VoiceMission();

        m.Apply(new PlacePrefabInstance(TestScript, PrefabRef.BuiltinOf(SpaceCutscenePrefabs.WithLines))
        {
            Id = "ol_c",
            Values =
            [
                new PrefabFieldInput("file", [@"missions\\ol_test\\ol_c.thn"]),
                new PrefabFieldInput("anchor", ["ol_ship_1"]),
                new PrefabFieldInput("system", ["ol_system"]),
                new PrefabFieldInput("lines", ["ol_ship_1, Player, ol_other_line"]),
            ],
        });

        var error = Assert.Single(VoiceProblems(m, Script), p => p.Rule == "V09");
        Assert.Equal((DiagnosticSeverity.Error, "Dialog", "line"), (error.Severity, error.Target!.Id.Type, error.Key));
        Assert.Equal($"ol_ship_1 talks with the voice ol_voice, and that voice has no comm line ol_other_line. {Stops}",
            error.Message);
        var analysis = m.Missions.AnalysisOf(Script)!;
        var instance = analysis.Prefabs!.Instances.Single(i => i.Linked?.Record.Id == "ol_c");
        var step = MissionCompleteness.OfInstance(analysis, instance).Steps.Single(s => s.Name == "Comm lines");
        Assert.Equal((CompletenessState.Missing, true), (step.State, step.IsError));
        var result = m.Session.Save();
        Assert.False(result.Saved);
        Assert.Contains(result.Problems, p => p.Rule == "V09");
    }

    /// <summary>
    /// A hand-written "Play space cutscene with lines" has no record. So only its Start conversation line reaches
    /// the [Dialog]. A row that is not in the voice of its speaker makes the step "Comm lines" missing. A row with an
    /// unknown speaker has its error on the [Dialog], and that error does not make the step "Anchor" missing.
    /// </summary>
    [Fact]
    public void TheConversationOfAMatchedSpaceCutsceneWithLinesCountsOnlyForTheStepCommLines()
    {
        const string text = """
            [Mission]

            [NPC]
            nickname = ol_npc_1
            voice = ol_voice

            [MsnShip]
            nickname = ol_ship_1
            system = ol_system
            npc = ol_npc_1

            [Dialog]
            nickname = ol_clip_dialog
            system = ol_system
            line = ol_ship_1, Player, ol_other_line
            line = ol_typo_speaker, Player, ol_hello

            [Trigger]
            nickname = ol_clip_play
            InitState = ACTIVE
            system = ol_system
            Cnd_True = no_params
            Act_CallThorn = missions\ol_voice\ol_clip.thn, ol_ship_1
            Act_ActTrig = ol_clip_lines
            Act_ActTrig = ol_clip_revert

            [Trigger]
            nickname = ol_clip_lines
            Cnd_Timer = 1
            Act_StartDialog = ol_clip_dialog

            [Trigger]
            nickname = ol_clip_revert
            Cnd_Timer = 12
            Act_RevertCam = no_params
            """;
        using var m = VoiceMission(modFiles: new() { [@"files\" + ModScript] = text });

        var analysis = m.Missions.AnalysisOf(ModScript)!;
        Assert.Contains(analysis.Problems, p => p.Rule == "V09" && p.Target!.Id.Type == "Dialog");
        Assert.Contains(analysis.Problems, p => p.Rule == "M06" && p.Target!.Id.Type == "Dialog");
        var instance = analysis.Prefabs!.Instances.Single(i => i.Definition.Id == SpaceCutscenePrefabs.WithLines);
        Assert.Null(instance.Linked);
        var steps = MissionCompleteness.OfInstance(analysis, instance).Steps.ToDictionary(s => s.Name, s => s.State);
        Assert.Equal((CompletenessState.Missing, CompletenessState.Done), (steps["Comm lines"], steps["Anchor"]));
    }

    /// <summary>A Send comm line with a voice value and no head, or the head NO_HEAD, uses the voice of its sender. A
    /// speaker without a voice plays no sound. Both give a warning only.</summary>
    [Fact]
    public void AVoiceWithoutAHeadAndASpeakerWithoutAVoiceGiveWarnings()
    {
        using var m = VoiceMission(modFiles: new() { [@"files\" + ModScript] = ModScriptText });

        var warnings = VoiceProblems(m, ModScript).Where(p => p.Severity == DiagnosticSeverity.Warning).ToList();

        var noHead = "The voice ol_other_voice of this Send comm line has no effect, because the line has no head. The " +
                     "game uses the voice of ol_ship_1.";
        Assert.Equal(
        [
            noHead,
            noHead,
            "ol_ship_silent has no voice. The game plays no sound for the comm line ol_hello. Give ol_ship_silent a voice.",
        ], warnings.Select(w => w.Message));
        Assert.Equal(["V10", "V10", "V14"], warnings.Select(w => w.Rule));
        Assert.All(warnings, w => Assert.Equal("act", w.Origin!.ModId));
        Assert.DoesNotContain(m.Session.SaveProblems(),
            p => p.Severity == DiagnosticSeverity.Error && p.Rule is "V10" or "V14");
    }

    /// <summary>The same problem in the base version of the script is a warning of the base game. A new line of the
    /// active mod with the same problem stops the save.</summary>
    [Fact]
    public void AMissionLineOfTheBaseGameWithACommLineThatIsNotInItsVoiceIsAWarning()
    {
        using var m = VoiceMission(MissionEdits.Text + """


            [Trigger]
            nickname = ol_old_talk
            Cnd_True = no_params
            Act_SendComm = ol_ship_1, Player, ol_other_line
            """);

        m.Apply(new SetTriggerSystem(T("ol_wave")) { System = "ol_other" });

        var old = Assert.Single(VoiceProblems(m, Script));
        Assert.Equal(("V09", DiagnosticSeverity.Warning, MessageOrigin.BaseGame), (old.Rule, old.Severity, old.Origin));
        Assert.DoesNotContain(m.Session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);

        m.Apply(new AddAction(T("ol_wave"), LineSpec.Raw("Act_SendComm", "ol_ship_1", "Player", "ol_other_line")));

        var added = Assert.Single(VoiceProblems(m, Script), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal(("V09", "act"), (added.Rule, added.Origin!.ModId));
        Assert.False(m.Session.Save().Saved);
    }

    /// <summary>Strict mode with RejectNewWarnings counts a new warning of a voice value without a head. Without it, the
    /// edit applies and gives the new warning.</summary>
    [Fact]
    public void StrictModeCountsANewWarningOfAVoiceWithoutAHead()
    {
        using var m = VoiceMission();
        var send = new AddAction(T("ol_wave"),
            LineSpec.Raw("Act_SendComm", "ol_ship_1", "Player", "ol_hello", "-1", "ol_other_voice"));
        var message = "The voice ol_other_voice of this Send comm line has no effect, because the line has no head. The " +
                      "game uses the voice of ol_ship_1.";

        var refused = m.Missions.Apply(new MissionBatch("Voice", [send])
        {
            Options = new MissionEditOptions(RejectNewErrors: true, RejectNewWarnings: true),
        });
        var applied = m.Missions.Apply(new MissionBatch("Voice", [send]) { Options = MissionEditOptions.Strict });

        Assert.Equal(EditStatus.Refused, refused.Status);
        Assert.Equal(MissionErrors.NewWarnings, refused.Errors[0].Detail);
        Assert.Contains(message, refused.Errors[0].Message);
        Assert.Equal(EditStatus.Applied, applied.Status);
        var warning = Assert.Single(applied.NewProblems);
        Assert.Equal((DiagnosticSeverity.Warning, message), (warning.Severity, warning.Message));
    }

    private const string BaseScript = @"DATA\MISSIONS\OL_TALK\ol_talk.ini";

    /// <summary>The voices of the base data for <see cref="BaseScript"/>. The object Li01_01 and the player talk with
    /// <c>pilot_f</c>.</summary>
    private const string SpeakerVoicesText = """
        [Voice]
        nickname = pilot_f
        [Sound]
        msg = ol_hello
        [Voice]
        nickname = quiet_voice
        [Sound]
        msg = ol_other
        [Voice]
        nickname = third_voice
        [Sound]
        msg = ol_third
        [Sound]
        msg = ol_hello
        """;

    /// <summary>A script of the base game that no mod changes. Its second line never ends in the base game too.</summary>
    private const string BaseScriptText = """
        [Mission]

        [Trigger]
        nickname = ol_start
        InitState = ACTIVE
        Cnd_True = no_params
        Act_SendComm = Li01_01, Player, ol_hello
        Act_SendComm = Li01_01, Player, ol_third
        Act_SendComm = Player, Li01_01, ol_hello
        """;

    private const string NewCharacterPath = @"DATA\CHARACTERS\NewCharacter.ini";

    private const string QuietPlayer = "[Pilot]\nnickname = ol_new\nvoice = quiet_voice\n";

    /// <summary>The workspace of <see cref="FreelancerIniDataTests"/> with <see cref="BaseScript"/>.</summary>
    private static TestWorkspace SpeakerWorkspace(Dictionary<string, string>? lowerFiles = null,
        Dictionary<string, string>? activeFiles = null)
    {
        var ws = FreelancerIniDataTests.Workspace(lowerFiles, activeFiles);
        ws.WriteBase(ListWorkspace.VoicesPath, SpeakerVoicesText);
        ws.WriteBase(BaseScript, BaseScriptText);
        ws.WriteBase(NewCharacterPath, "[Pilot]\nnickname = ol_new\nvoice = pilot_f\n");
        return ws;
    }

    /// <summary>The problems of the voice rules of <see cref="BaseScript"/>: the text, the severity, and the mod or null
    /// for the base game.</summary>
    private static List<(string Message, DiagnosticSeverity Severity, string? Mod)> SpeakerProblems(EditSession session) =>
        session.Missions.Model(BaseScript).Problems.Where(p => p.Rule is "V09" or "V14")
            .Select(p => (p.Message, p.Severity, p.Origin!.IsBaseGame ? null : p.Origin.ModId)).ToList();

    private static string NotInVoice(string speaker, string voice, string line) =>
        $"{speaker} talks with the voice {voice}, and that voice has no comm line {line}. {Stops}" +
        (speaker == "Player"
            ? " For a new line of the player, use Send comm line from Player with a voice of the mod and a head."
            : "");

    private static readonly (string, DiagnosticSeverity, string?) BaseProblem =
        (NotInVoice("Li01_01", "pilot_f", "ol_third"), DiagnosticSeverity.Warning, null);

    /// <summary>The active mod gives the object Li01_01 a voice without the comm line of a line of the base game. The
    /// conversation stops in the game, so the save stops. A line that never ends in the base game too stays a warning of
    /// the base game. The undo makes the save pass again.</summary>
    [Fact]
    public void AModThatChangesTheVoiceOfAnObjectStopsALineOfTheBaseGame()
    {
        using var ws = SpeakerWorkspace();
        var session = ws.Session("act");
        Assert.Equal([BaseProblem], SpeakerProblems(session));
        var station = session.Sections(Normal(ListWorkspace.Li01Path)).First(s => s.Id.Key == "Li01_01");

        session.Execute(EditCommand.SetLinesFromText(station, "voice", ["quiet_voice"]));

        Assert.Equal(
        [
            (NotInVoice("Li01_01", "quiet_voice", "ol_hello"), DiagnosticSeverity.Error, "act"),
            (NotInVoice("Li01_01", "quiet_voice", "ol_third"), DiagnosticSeverity.Warning, null),
        ], SpeakerProblems(session));
        var result = session.Save();
        Assert.False(result.Saved);
        Assert.Single(result.Problems, p => p.Rule == "V09" && p.Severity == DiagnosticSeverity.Error);
        session.Undo();
        Assert.True(session.Save().Saved);
    }

    /// <summary>A whole <c>NewCharacter.ini</c> of the active mod gives the player a voice without the comm line of a
    /// line of the base game. The save stops.</summary>
    [Fact]
    public void AModThatChangesTheVoiceOfThePlayerStopsALineOfTheBaseGame()
    {
        using var ws = SpeakerWorkspace(activeFiles: new() { [@"files\" + NewCharacterPath] = QuietPlayer });
        var session = ws.Session("act");

        Assert.Equal(
        [
            BaseProblem,
            (NotInVoice("Player", "quiet_voice", "ol_hello"), DiagnosticSeverity.Error, "act"),
        ], SpeakerProblems(session));
        Assert.False(session.Save().Saved);
    }

    /// <summary>A whole voices file of the active mod takes a comm line from a voice of the base game. Each line of the
    /// base game that plays it with that voice stops the save.</summary>
    [Fact]
    public void AModThatTakesACommLineFromAVoiceStopsTheLinesOfTheBaseGameThatPlayIt()
    {
        using var ws = SpeakerWorkspace(activeFiles: new()
        {
            [@"files\" + ListWorkspace.VoicesPath] = "[Voice]\nnickname = pilot_f\n[Sound]\nmsg = ol_bye\n" +
                SpeakerVoicesText[SpeakerVoicesText.IndexOf("[Voice]", 1, StringComparison.Ordinal)..],
        });
        var session = ws.Session("act");
        Assert.Null(session.Voices.Find("pilot_f")!.Line("ol_hello"));

        Assert.Equal(
        [
            (NotInVoice("Li01_01", "pilot_f", "ol_hello"), DiagnosticSeverity.Error, "act"),
            BaseProblem,
            (NotInVoice("Player", "pilot_f", "ol_hello"), DiagnosticSeverity.Error, "act"),
        ], SpeakerProblems(session));
        Assert.False(session.Save().Saved);
    }

    /// <summary>A lower mod that changes the voice of the player causes the problem, so it is a warning of that mod. The
    /// save of the active mod goes on.</summary>
    [Fact]
    public void AVoiceThatALowerModChangesGivesAWarningOfThatMod()
    {
        using var ws = SpeakerWorkspace(lowerFiles: new() { [@"files\" + NewCharacterPath] = QuietPlayer });
        var session = ws.Session("act");

        Assert.Equal(
        [
            BaseProblem,
            (NotInVoice("Player", "quiet_voice", "ol_hello"), DiagnosticSeverity.Warning, "lower"),
        ], SpeakerProblems(session));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>A script of the active mod whose comm lines use their own voice.</summary>
    private const string OwnVoiceText = """
        [Mission]

        [NPC]
        nickname = ol_npc_1
        voice = ol_voice

        [MsnShip]
        nickname = ol_ship_1
        system = ol_system
        npc = ol_npc_1

        [Trigger]
        nickname = ol_start
        InitState = ACTIVE
        Cnd_True = no_params
        Act_EtherComm = ol_voice, 0, Player, ol_other_line, -1, ol_head, ol_body
        Act_EtherComm = ol_other_voice, 0, Player, ol_other_line, -1, ol_head, ol_body
        Act_SendComm = ol_ship_1, Player, ol_other_line, -1, ol_other_voice, 0, ol_head, ol_body
        Act_SendComm = ol_ship_1, Player, ol_hello, -1, ol_other_voice, 0, ol_head, ol_body
        Act_ChangeState = SUCCEED
        """;

    /// <summary>Send comm line with a face plays its comm line with its own voice. A Send comm line with a voice and a
    /// head of the body parts uses its own voice too, not the voice of its sender. Each one needs the comm line in the
    /// voice that plays it.</summary>
    [Fact]
    public void ALineWithItsOwnVoiceNeedsTheCommLineInThatVoice()
    {
        using var m = Create(setup: ws =>
        {
            ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n\n" + TestWorkspace.ResourcesSection +
                                                "\n[Data]\nvoices = audio\\voices.ini\nbodyparts = characters\\bodyparts.ini\n");
            ws.WriteBase(@"DATA\AUDIO\voices.ini", MissionVoices);
            ws.WriteBase(@"DATA\CHARACTERS\bodyparts.ini", "[Head]\nnickname = ol_head\n[Body]\nnickname = ol_body\n");
        }, modFiles: new() { [@"files\" + ModScript] = OwnVoiceText });

        var problems = VoiceProblems(m, ModScript);

        Assert.Equal(
        [
            ("V09", $"This Send comm line with a face talks with the voice ol_voice, and that voice has no comm line " +
                    $"ol_other_line. {Stops}"),
            ("V09", $"ol_ship_1 talks with the voice ol_other_voice, and that voice has no comm line ol_hello. {Stops}"),
        ], problems.Select(p => (p.Rule!, p.Message)));
        Assert.All(problems, p => Assert.Equal(DiagnosticSeverity.Error, p.Severity));
    }

    /// <summary>A new voices file of the mod with a new voice keeps each voice of the base game. So the base-game run has
    /// no other voice data, and the save gate does not check each script again.</summary>
    [Fact]
    public void ANewVoiceOfTheModChangesNoVoiceDataOfTheBaseGame()
    {
        using var ws = SpeakerWorkspace();
        var session = ws.Session("act");

        session.Execute(FreelancerIniDataTests.NewVoices());

        Assert.Null(session.MissionWorldInputs(FullCoverage.Instance).BaseWorld?.Voices?.Changes);
        Assert.Equal([BaseProblem], SpeakerProblems(session));
    }
}
