using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.ContentEdit;
using LibreLancer.Data;
using LibreLancer.Media;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions;
using OpenLancer.Runtime.Audio;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The voice index (see <see cref="VoiceIndex"/>): the voices of W after the rules of the game, the bank of each voice,
/// and the voice of each mission speaker and comm line. The data is invented.
/// </summary>
public sealed class VoiceIndexTests
{
    private const string BaseVoices = """
        [Voice]
        nickname = ol_pilot_m
        script = SC_MLHEAD_OL_TEST
        script = SC_MLBODY_OL_TEST
        [Sound]
        msg = ol_line_a
        attenuation = -6
        [Sound]
        msg = ol_line_b
        [Voice]
        nickname = ol_pilot_f
        script = SC_FMHEAD_OL_TEST
        [Sound]
        msg = ol_line_c
        [Voice]
        nickname = ol_loose
        [Sound]
        msg = ol_loose_1
        file = audio\ol_loose_1.wav
        [Sound]
        file = audio\ol_loose_2.wav
        msg = ol_loose_2
        [Sound]
        msg = ol_loose_3
        file = audio\ol_missing.wav
        [Voice]
        nickname = OL_PILOT_M
        [Sound]
        msg = ol_line_dropped
        [Voice]
        extend = ol_unknown
        [Sound]
        msg = ol_line_lost
        [Voice]
        extend = ol_pilot_m
        script = SC_FMHEAD_OL_TEST
        [Sound]
        msg = ol_line_d
        [Sound]
        msg = OL_LINE_A
        attenuation = -5
        [Voice]
        nickname = ol_broken
        [Sound]
        msg = ol_broken_1
        """;

    private const string LowerVoicesPath = @"DATA\MODS\lower\AUDIO\voices.ini";

    private const string LowerVoices = """
        [Sound]
        msg = ol_orphan
        [Voice]
        nickname = ol_lower_voice
        script = ol_other_script
        [Sound]
        msg = ol_lower_1
        """;

    private const string ActiveVoices = """
        [Voice]
        nickname = act_voice
        [Sound]
        msg = act_line_1
        [Sound]
        msg = act_line_2
        """;

    private const string ActiveBank = @"DATA\AUDIO\act_voice.utf";

    private const string Script = """
        [Mission]
        [NPC]
        nickname = ol_npc_m
        voice = ol_pilot_m
        [NPC]
        nickname = ol_npc_silent
        [MsnShip]
        nickname = ol_ship
        NPC = ol_npc_m
        [MsnShip]
        nickname = ol_ship_silent
        NPC = ol_npc_silent
        [MsnFormation]
        nickname = ol_wing
        ship = ol_ship
        [MsnSolar]
        nickname = ol_Solar
        voice = ol_pilot_f
        [MsnLoot]
        nickname = ol_crate
        [MsnLoot]
        nickname = ol_station_talk
        [Dialog]
        nickname = ol_talk
        system = Li01
        line = ol_Solar, Player, ol_line_c
        [Trigger]
        nickname = ol_trigger
        Act_SendComm = ol_ship, Player, ol_line_a
        Act_SendComm = ol_ship, Player, ol_line_c, -1, ol_pilot_f, 0, ol_head, ol_body
        Act_SendComm = ol_ship, Player, ol_line_c, -1, ol_pilot_f, 0, NO_HEAD, ol_body
        Act_SendComm = ol_ship, Player, ol_line_c, -1, ol_pilot_f, 0, ol_no_head, ol_body
        Act_SendComm = ol_ship, Player, ol_line_c, -1, ol_pilot_f
        Act_EtherComm = ol_loose, 0, Player, ol_loose_1, -1, ol_head, ol_body
        Act_PlayMusic = none
        """;

    /// <summary>A mono 16-bit PCM WAV file of this many samples.</summary>
    private static byte[] Wav(int samples)
    {
        using var stream = new MemoryStream();
        AudioImporter.WritePcmWav(LdFormat.Mono16, 22050, new byte[samples * 2], stream);
        return stream.ToArray();
    }

    /// <summary>A bank with one leaf for each line.</summary>
    private static byte[] Bank(params string[] lines)
    {
        var bytes = VoiceBankWriter.Instance.Write(
            lines.Select(l => new VoiceBankLeaf(VoiceBankFormat.LeafName(l), Wav(8))).ToList(), out var reason);
        Assert.Null(reason);
        return bytes!;
    }

    /// <summary>
    /// The workspace of <see cref="ListWorkspace"/> in format version 2, with the voices of the base data, a voices file
    /// of the lower mod, a bank for <c>ol_pilot_m</c> without <c>ol_line_b</c>, a bank that the game refuses for
    /// <c>ol_broken</c>, one loose file, a head and <c>NewCharacter.ini</c>.
    /// </summary>
    private static TestWorkspace Workspace(bool newCharacter = true)
    {
        var ws = FreelancerIniDataTests.Workspace(lowerFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\lower\\AUDIO\\voices.ini\n",
            [@"files\" + LowerVoicesPath] = LowerVoices,
        });
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni + "\nbodyparts = characters\\bodyparts.ini\n");
        ws.WriteBase(ListWorkspace.VoicesPath, BaseVoices);
        ws.WriteBase(ListWorkspace.Li01Path, ListWorkspace.Li01Text +
                                             "\n[Object]\nnickname = ol_station_talk\nvoice = ol_loose\n");
        ws.WriteBase(@"DATA\CHARACTERS\bodyparts.ini", "[Head]\nnickname = ol_head\n[Body]\nnickname = ol_body\n");
        if (newCharacter)
            ws.WriteBase(@"DATA\CHARACTERS\NewCharacter.ini", "[Pilot]\nnickname = ol_new\nvoice = ol_pilot_f\n");
        ws.WriteBase(@"DATA\AUDIO\ol_loose_1.wav", "not audio");
        ws.WriteBase(@"DATA\AUDIO\ol_loose_2.wav", "not audio");
        File.WriteAllBytes(Path.Combine(ws.Base, @"DATA\AUDIO\ol_pilot_m.utf"), Bank("ol_line_a", "ol_line_d"));
        ws.WriteBase(@"DATA\AUDIO\ol_broken.utf", "not a bank");
        return ws;
    }

    /// <summary>The new voices file of the active mod, its <c>[Data]</c> line and its bank with one line.</summary>
    private static EditCommand NewActiveVoice() => EditCommand.Group("New voice",
    [
        EditCommand.NewFile(ContentPaths.VoicesFile("act"), ContentPathsTests.Sections(ActiveVoices)),
        FreelancerIniData.AddLine("voices", ContentPaths.DataValue(ContentPaths.VoicesFile("act"))!),
        EditCommand.NewAsset(ActiveBank, Bank("act_line_1")),
    ]);

    private static Voice Voice(EditSession session, string nickname) => Assert.IsType<Voice>(session.Voices.Find(nickname));

    private static bool Playable(EditSession session, string voice, string line)
    {
        var found = Voice(session, voice);
        return session.Voices.Playable(found, Assert.IsType<VoiceLine>(found.Line(line)));
    }

    [Fact]
    public void SpeakerVoiceFindsTheVoiceOfEachKindOfSpeaker()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var script = MissionTestData.Index(Script).Document;
        var voices = session.Voices;

        Assert.Equal("ol_pilot_m", voices.SpeakerVoice(script, "ol_ship"));
        // Ships and formations compare without letter case. A formation talks with its first ship.
        Assert.Equal("ol_pilot_m", voices.SpeakerVoice(script, "OL_SHIP"));
        Assert.Equal("ol_pilot_m", voices.SpeakerVoice(script, "ol_wing"));
        // A mission solar compares with letter case, as in the game.
        Assert.Equal("ol_pilot_f", voices.SpeakerVoice(script, "ol_Solar"));
        Assert.Null(voices.SpeakerVoice(script, "ol_solar"));
        // A loot compares with letter case and has no voice. A system object compares without letter case.
        Assert.Null(voices.SpeakerVoice(script, "ol_station_talk"));
        Assert.Equal("ol_loose", voices.SpeakerVoice(script, "OL_STATION_TALK"));
        Assert.Equal("ol_pilot_f", voices.SpeakerVoice(script, "player"));
        Assert.Null(voices.SpeakerVoice(script, "ol_ship_silent"));
        Assert.Null(voices.SpeakerVoice(script, "ol_crate"));
        Assert.Null(voices.SpeakerVoice(script, "ol_nobody"));
    }

    [Fact]
    public void ThePlayerTalksWithTrentVoiceWithoutAPilotVoice()
    {
        using var ws = Workspace(newCharacter: false);
        var session = ws.Session("act");

        Assert.Equal(VoiceIndex.PlayerFallbackVoice,
            session.Voices.SpeakerVoice(MissionTestData.Index(Script).Document, "Player"));
    }

    /// <summary>Act_SendComm uses its voice value only with a head of the body parts. Act_EtherComm uses its voice value,
    /// and a [Dialog] row the voice of its speaker.</summary>
    [Fact]
    public void LineVoiceGivesTheVoiceOfEachFormOfLine()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var index = MissionTestData.Index(Script);
        string? VoiceOf(MissionLine line) => session.Voices.LineVoice(index.Document, line);

        var sends = index.Lines.Where(l => l.Key == "Act_SendComm").Select(VoiceOf).ToList();
        Assert.Equal(["ol_pilot_m", "ol_pilot_f", "ol_pilot_m", "ol_pilot_m", "ol_pilot_m"], sends);
        Assert.Equal("ol_loose", VoiceOf(Assert.Single(index.Lines, l => l.Key == "Act_EtherComm")));
        Assert.Equal("ol_pilot_f",
            VoiceOf(Assert.Single(index.Lines, l => l.Section.Kind == MissionSectionKind.Conversation && l.Key == "line")));
        Assert.Null(VoiceOf(Assert.Single(index.Lines, l => l.Key == "Act_PlayMusic")));
    }

    /// <summary>The copy of the voice data for the worker of the mission checks gives the voices of the session. It also
    /// tells which speakers the game finds, and which comm lines each voice has after the rules of the game.</summary>
    [Fact]
    public void TheVoiceFactsOfTheMissionChecksGiveTheVoicesOfTheSession()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var index = MissionTestData.Index(Script);
        var facts = Assert.IsType<VoiceFacts>(session.MissionWorldInputs(FullCoverage.Instance).World.Voices);

        foreach (var label in new[] { "ol_ship", "OL_SHIP", "ol_wing", "ol_Solar", "ol_solar", "OL_STATION_TALK", "player",
                     "ol_ship_silent", "ol_crate", "ol_nobody" })
            Assert.Equal(session.Voices.SpeakerVoice(index.Document, label),
                SpeakerVoices.Of(facts, index.Document, label).Voice);
        foreach (var line in index.Lines)
            Assert.Equal(session.Voices.LineVoice(index.Document, line), SpeakerVoices.LineVoice(facts, index.Document, line));
        Assert.Equal([true, true, false, false],
            new[] { "ol_crate", "ol_ship_silent", "ol_solar", "ol_nobody" }
                .Select(l => SpeakerVoices.Of(facts, index.Document, l).Found));
        Assert.True(facts.HasLine("OL_PILOT_M", "ol_line_d"));
        Assert.False(facts.HasLine("ol_pilot_m", "ol_line_dropped"));
        Assert.False(facts.Knows("ol_unknown"));
    }

    /// <summary>The first voice of a nickname wins, also against another letter case. An extend of an unknown voice and
    /// a line before the first voice have no voice. The first line of a name in a voice wins.</summary>
    [Fact]
    public void TheIndexAppliesTheRulesOfTheGame()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var voices = session.Voices;

        Assert.Equal(["ol_pilot_m", "ol_pilot_f", "ol_loose", "ol_broken", "ol_lower_voice"],
            voices.Voices.Select(v => v.Nickname));
        var pilot = Voice(session, "OL_Pilot_M");
        Assert.Equal(new SectionIdentity("Voice", "ol_pilot_m"), pilot.Section.Id);
        Assert.Equal(["ol_line_a", "ol_line_b", "ol_line_d"], pilot.Lines.Select(l => l.Name));
        Assert.Equal(-6, pilot.Line("OL_LINE_A")!.Attenuation);
        Assert.Equal(FLHash.CreateID("ol_line_d"), pilot.Line("ol_line_d")!.Hash);
        Assert.Single(pilot.Extends);
        Assert.Equal(@"DATA\AUDIO\ol_pilot_m.utf", pilot.BankPath, ignoreCase: true);
        Assert.Equal(
        [
            (VoiceDropKind.RepeatedVoice, "OL_PILOT_M"), (VoiceDropKind.UnknownExtend, "ol_unknown"),
            (VoiceDropKind.RepeatedLine, "OL_LINE_A"), (VoiceDropKind.NoVoice, "ol_orphan"),
        ], voices.Drops.Select(d => (d.Kind, d.Name)));
        Assert.All(voices.Voices,
            v => Assert.Null(v.Line("ol_line_dropped") ?? v.Line("ol_line_lost") ?? v.Line("ol_orphan")));
    }

    /// <summary>A [VoiceSound] counts as a [Sound]. An empty extend line after an extend line makes the block a voice
    /// with its nickname again. A [Voice] without a nickname and without an extend makes no voice, so the game drops its
    /// lines.</summary>
    [Fact]
    public void TheIndexAppliesTheOtherBlockRulesOfTheGame()
    {
        using var ws = Workspace();
        ws.WriteBase(ListWorkspace.VoicesPath, BaseVoices + """

            [Voice]
            nickname = ol_sound_kind
            [VoiceSound]
            msg = ol_voice_sound
            [Voice]
            nickname = ol_again
            extend = ol_pilot_f
            extend =
            [Sound]
            msg = ol_again_1
            [Voice]
            script = SC_MLHEAD_OL_TEST
            [Sound]
            msg = ol_no_name
            """);
        var session = ws.Session("act");
        var voices = session.Voices;

        Assert.Equal(["ol_pilot_m", "ol_pilot_f", "ol_loose", "ol_broken", "ol_sound_kind", "ol_again", "ol_lower_voice"],
            voices.Voices.Select(v => v.Nickname));
        Assert.Equal(["ol_voice_sound"], Voice(session, "ol_sound_kind").Lines.Select(l => l.Name));
        Assert.Equal(["ol_again_1"], Voice(session, "ol_again").Lines.Select(l => l.Name));
        Assert.Empty(Voice(session, "ol_pilot_f").Extends);
        Assert.Equal((VoiceDropKind.NoVoice, ""), voices.Drops.Select(d => (d.Kind, d.Name)).ElementAt(3));
        Assert.All(voices.Voices, v => Assert.Null(v.Line("ol_no_name")));
    }

    /// <summary>For a repeated line of a voice without a bank, the game keeps the first line but plays the file of the
    /// last line with the name.</summary>
    [Fact]
    public void ARepeatedLinePlaysTheFileOfItsLastSound()
    {
        using var ws = Workspace();
        ws.WriteBase(ListWorkspace.VoicesPath, BaseVoices + """

            [Voice]
            nickname = ol_repeat
            [Sound]
            msg = ol_repeat_1
            attenuation = -3
            file = audio\ol_missing.wav
            [Sound]
            msg = ol_repeat_1
            file = audio\ol_loose_1.wav
            """);
        var session = ws.Session("act");

        var line = Assert.Single(Voice(session, "ol_repeat").Lines);

        Assert.Equal((-3, @"audio\ol_loose_1.wav"), (line.Attenuation, line.File));
        Assert.True(Playable(session, "ol_repeat", "ol_repeat_1"));
    }

    [Fact]
    public void EachVoiceHasItsOriginAndItsFace()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewActiveVoice());

        Assert.Equal((ValueOrigin.Base, (string?)null, VoiceFace.Male),
            (Voice(session, "ol_pilot_m").Origin, Voice(session, "ol_pilot_m").ModId, Voice(session, "ol_pilot_m").Face));
        Assert.Equal(VoiceFace.Female, Voice(session, "ol_pilot_f").Face);
        Assert.Equal(VoiceFace.None, Voice(session, "ol_loose").Face);
        var lower = Voice(session, "ol_lower_voice");
        Assert.Equal((ValueOrigin.LowerMod, "lower", VoiceFace.Other), (lower.Origin, lower.ModId, lower.Face));
        var active = Voice(session, "act_voice");
        Assert.Equal((ValueOrigin.ActiveMod, "act"), (active.Origin, active.ModId));
    }

    /// <summary>A voice with a bank plays a line only from a leaf of the bank. A voice without a bank plays the file of a
    /// line when a layer has it. The game files a file line before the msg line under another name.</summary>
    [Fact]
    public void PlayableReadsTheBankOrTheLooseFile()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        Assert.True(Playable(session, "ol_pilot_m", "ol_line_a"));
        Assert.True(Playable(session, "ol_pilot_m", "ol_line_d"));
        Assert.False(Playable(session, "ol_pilot_m", "ol_line_b"));
        Assert.False(Playable(session, "ol_pilot_f", "ol_line_c"));
        Assert.True(Playable(session, "ol_loose", "ol_loose_1"));
        Assert.Null(Voice(session, "ol_loose").Line("ol_loose_2")!.File);
        Assert.False(Playable(session, "ol_loose", "ol_loose_2"));
        Assert.False(Playable(session, "ol_loose", "ol_loose_3"));
        var pilotBank = Voice(session, "ol_pilot_m").Bank!;
        Assert.Equal([VoiceBankFormat.LeafName("ol_line_a"), VoiceBankFormat.LeafName("ol_line_d")], pilotBank.Leaves);
        Assert.Equal((true, null, false), (pilotBank.Exists, pilotBank.Problem, pilotBank.Unsaved));
        Assert.False(Voice(session, "ol_loose").Bank!.Exists);
        // A bank that the game refuses plays nothing, and the loose files of its voice do not count.
        var broken = Voice(session, "ol_broken").Bank!;
        Assert.True(broken.Exists);
        Assert.NotNull(broken.Problem);
        Assert.Empty(broken.Leaves);
        Assert.False(Playable(session, "ol_broken", "ol_broken_1"));
    }

    [Fact]
    public void TheSessionReadsEachBankOfTheLowerLayerOnce()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Assert.True(Voice(session, "ol_pilot_m").Bank!.Exists);

        session.Execute(NewActiveVoice());

        Assert.True(Voice(session, "ol_pilot_m").Bank!.HasLeaf(FLHash.CreateID("ol_line_a")));
        Assert.Equal(1, session.LowerBankReads);
    }

    /// <summary>The index reads the bank of the active mod from W, also before the save. An edit, an undo and a delete of
    /// the bank change the result at once.</summary>
    [Fact]
    public void AnUnsavedBankOfTheActiveModCountsAndFollowsEachEdit()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewActiveVoice());

        var bank = Voice(session, "act_voice").Bank!;
        Assert.Equal((true, true), (bank.Exists, bank.Unsaved));
        Assert.True(Playable(session, "act_voice", "act_line_1"));
        Assert.False(Playable(session, "act_voice", "act_line_2"));

        session.Execute(EditCommand.SetAsset(ActiveBank, Bank("act_line_2")));
        Assert.False(Playable(session, "act_voice", "act_line_1"));
        Assert.True(Playable(session, "act_voice", "act_line_2"));

        session.Undo();
        Assert.True(Playable(session, "act_voice", "act_line_1"));

        session.Execute(EditCommand.SetAsset(ActiveBank, null));
        Assert.False(Voice(session, "act_voice").Bank!.Exists);
        Assert.False(Playable(session, "act_voice", "act_line_1"));
    }

    [Fact]
    public void TheIndexOfARevisionStaysTheSameObject()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var first = session.Voices;

        Assert.Same(first, session.Voices);
        Assert.Equal(5, first.Voices.Count);
        session.Execute(NewActiveVoice());
        Assert.NotSame(first, session.Voices);
        Assert.Null(first.Find("act_voice"));
        Assert.NotNull(session.Voices.Find("act_voice"));
    }
}
