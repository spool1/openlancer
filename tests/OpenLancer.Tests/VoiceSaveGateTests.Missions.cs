using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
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

    private const string Stops = "The game plays nothing and never ends this line, so a trigger that waits for it never " +
                                 "starts and the conversation stops.";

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
            "ol_ship_silent has no voice. The game plays no sound for the comm line ol_hello. Give the pilot a voice.",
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
}
