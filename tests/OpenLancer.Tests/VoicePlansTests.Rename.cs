using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.ThnScripts;

namespace OpenLancer.Tests;

/// <summary>
/// The renames of the voice plans (see <see cref="VoicePlans.Rename"/>): a voice with its bank, its extend, the
/// mission lines and an <c>[Object] voice</c>, a comm line with its leaf and the mission lines of its voice, and a sound
/// with its WAV file and a SOUND entity. Each rename is one undo step. The data is invented.
/// </summary>
public sealed partial class VoicePlansTests
{
    private const string VoiceScript = @"DATA\MISSIONS\OL_VOICE\ol_voice_1.ini";

    private const string OtherVoiceScript = @"DATA\MISSIONS\OL_VOICE\ol_voice_2.ini";

    private static VoicePlan Rename(EditSession session, VoiceItem item, string name) =>
        VoicePlans.Rename(session, Banks, item, name);

    /// <summary>The values of each line of a key in a file, one text for each line.</summary>
    private static List<string> Keyed(EditSession session, string path, string key) =>
        session.WorkingSections(path)!.SelectMany(s => s).Where(e => e.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(e => string.Join(", ", e.Select(v => v.ToString()))).ToList();

    private static SectionRef Station => new(Normal(ListWorkspace.Li01Path), new SectionIdentity("Object", "Li01_01"));

    /// <summary>
    /// The voice act_vane of the active mod with the line act_vane_hello and its bank, an extend with the line
    /// act_vane_more, a mission script that names the voice in four lines, and a station of Li01 that talks with the
    /// voice.
    /// </summary>
    private static EditSession VoiceWithReferences(TestWorkspace ws)
    {
        ws.WriteBase(VoiceScript, """
            [Mission]

            [NPC]
            nickname = ol_npc
            voice = act_vane

            [MsnShip]
            nickname = ol_ship
            NPC = ol_npc

            [Trigger]
            nickname = ol_a
            InitState = ACTIVE
            Cnd_True = no_params
            Act_EtherComm = act_vane, 0, Player, act_vane_hello, -1, ol_head, ol_body
            Act_SendComm = ol_ship, Player, act_vane_hello, -1, ACT_VANE
            """);
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_hello", 1, transcript: "Hello."));
        session.Execute(EditCommand.AddSection(VoicesFile, "Voice", [new EntryView("extend", [new StringValue("act_vane")])]));
        session.Execute(EditCommand.AddSection(VoicesFile, "Sound", [new EntryView("msg", [new StringValue("act_vane_more")])]));
        session.Execute(EditCommand.SetLinesFromText(Station, "voice", ["act_vane"]));
        return session;
    }

    /// <summary>
    /// The rename of a voice gives the new name to the [Voice], its extend, the mission lines, the [Object] voice of the
    /// station and the entries, and the bank moves to the new path. It changes other files, so it needs a confirmation.
    /// One undo takes back all of it, and a redo changes it again.
    /// </summary>
    [Fact]
    public void ARenameOfAVoiceMovesTheBankAndChangesEachLineThatNamesTheVoiceInOneUndoStep()
    {
        using var ws = Workspace();
        var session = VoiceWithReferences(ws);
        var oldBank = VoiceBankFormat.BankPath("act_vane");
        var newBank = VoiceBankFormat.BankPath("act_wren");
        var bank = session.AssetBytes(oldBank)!;
        var voices = Sections(session, VoicesFile);

        var plan = Run(session, Rename(session, VoiceItem.OfVoice("act_vane"), "act_wren"));

        Assert.Equal("Rename act_vane to act_wren", plan.Label);
        Assert.Equal("Rename act_vane to act_wren", session.UndoLabel);
        Assert.Equal("act_wren", plan.Voice);
        Assert.Equal([newBank], plan.NewFiles);
        Assert.Equal([oldBank], plan.DeletedFiles);
        var renamed = new SectionRef(Normal(VoicesFile), new SectionIdentity("Voice", "act_wren"));
        Assert.Equal(renamed, plan.Changes[0]);
        Assert.Equal(renamed, plan.SelectAfter);
        Assert.Contains(Station, plan.Changes);
        Assert.Contains(plan.Changes, c => c.Path.Equals(Normal(VoiceScript), StringComparison.OrdinalIgnoreCase));
        Assert.True(plan.NeedsConfirmation);
        Assert.Empty(plan.Warnings);

        Assert.Null(session.Voices.Find("act_vane"));
        var voice = Voice(session, "act_wren");
        Assert.Equal(["act_vane_hello", "act_vane_more"], voice.Lines.Select(l => l.Name));
        Assert.Equal(voices.Select(s => s.Replace("= act_vane;", "= act_wren;").Replace("extend = act_vane", "extend = act_wren")),
            Sections(session, VoicesFile));
        Assert.False(session.HasFile(Normal(oldBank)));
        Assert.Equal(bank, session.AssetBytes(newBank));
        Assert.True(session.Voices.Playable(voice, voice.Line("act_vane_hello")!));
        Assert.Equal(["act_wren"], Keyed(session, VoiceScript, "voice"));
        Assert.Equal(["act_wren, 0, Player, act_vane_hello, -1, ol_head, ol_body"], Keyed(session, VoiceScript, "Act_EtherComm"));
        Assert.Equal(["ol_ship, Player, act_vane_hello, -1, act_wren"], Keyed(session, VoiceScript, "Act_SendComm"));
        Assert.Equal(["act_wren"], Keyed(session, ListWorkspace.Li01Path, "voice").Take(1));
        Assert.Equal("Hello.", Entries(session).Find("act_wren", "act_vane_hello")!.Transcript);
        Assert.Null(Entries(session).Find("act_vane", "act_vane_hello"));

        session.Undo();

        Assert.Equal(voices, Sections(session, VoicesFile));
        Assert.Null(session.Voices.Find("act_wren"));
        Assert.Equal(bank, session.AssetBytes(oldBank));
        Assert.False(session.HasFile(Normal(newBank)));
        Assert.Equal(["act_vane"], Keyed(session, VoiceScript, "voice"));
        Assert.Equal(["ol_ship, Player, act_vane_hello, -1, ACT_VANE"], Keyed(session, VoiceScript, "Act_SendComm"));
        Assert.Equal(["act_vane"], Keyed(session, ListWorkspace.Li01Path, "voice").Take(1));
        Assert.NotNull(Entries(session).Find("act_vane", "act_vane_hello"));

        session.Redo();
        Assert.NotNull(session.Voices.Find("act_wren"));
        Assert.Equal(bank, session.AssetBytes(newBank));
    }

    /// <summary>A rename that changes only the files of the voice or the line needs no confirmation.</summary>
    [Fact]
    public void ARenameThatChangesOnlyTheFilesOfTheItemNeedsNoConfirmation()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_solo"));
        Run(session, AddLine(session, "act_solo", "act_solo_01"));

        var line = Run(session, Rename(session, VoiceItem.OfLine("act_solo", "act_solo_01"), "act_solo_hi"));
        var voice = Run(session, Rename(session, VoiceItem.OfVoice("act_solo"), "act_duo"));

        Assert.False(line.NeedsConfirmation);
        Assert.Equal([VoiceBankFormat.BankPath("act_solo")], line.ChangedFiles);
        Assert.False(voice.NeedsConfirmation);
        Assert.Single(voice.Changes);
        Assert.Equal(["act_solo_hi"], Voice(session, "act_duo").Lines.Select(l => l.Name));
    }

    /// <summary>
    /// The voices act_vane and act_kai both have the line act_greet. The first script talks with act_vane, and the
    /// second script with act_kai. Each script sends the line from a ship, in a conversation, and waits for it.
    /// </summary>
    private static EditSession TwoVoicesWithOneLineName(TestWorkspace ws)
    {
        ws.WriteBase(VoiceScript, Script("v", "act_vane"));
        ws.WriteBase(OtherVoiceScript, Script("k", "act_kai"));
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, VoicePlans.CreateVoice(session, "act_kai"));
        Run(session, AddLine(session, "act_vane", "act_greet", 1, transcript: "Hi."));
        Run(session, AddLine(session, "act_kai", "act_greet", 2));
        return session;

        static string Script(string id, string voice) => $"""
            [Mission]

            [NPC]
            nickname = ol_npc_{id}
            voice = {voice}

            [MsnShip]
            nickname = ol_ship_{id}
            NPC = ol_npc_{id}

            [Dialog]
            nickname = ol_talk_{id}
            system = Li01
            line = ol_ship_{id}, Player, act_greet

            [Trigger]
            nickname = ol_send_{id}
            InitState = ACTIVE
            Cnd_True = no_params
            Act_SendComm = ol_ship_{id}, Player, act_greet

            [Trigger]
            nickname = ol_wait_{id}
            Cnd_CommComplete = act_greet
            Act_ChangeState = SUCCEED
            """;
    }

    /// <summary>
    /// The rename of a line gives the leaf the new hash with the same audio, and changes the [Dialog] line, the
    /// Act_SendComm and the Cnd_CommComplete of the script of its voice. The line of the same name in the other voice
    /// and the lines of its script keep the name. One undo takes back all of it.
    /// </summary>
    [Fact]
    public void ARenameOfALineRehashesTheLeafAndChangesOnlyTheMissionLinesOfItsVoice()
    {
        using var ws = Workspace();
        var session = TwoVoicesWithOneLineName(ws);
        var vaneLeaves = Leaves(session, "act_vane");
        var kaiLeaves = Leaves(session, "act_kai");

        var plan = Run(session, VoiceCommands.Rename(session, VoiceItem.OfLine("ACT_VANE", "act_greet"), "act_hello"));

        Assert.Equal("Rename act_greet to act_hello", session.UndoLabel);
        Assert.Equal(("act_vane", "act_hello"), (plan.Voice, plan.Line));
        Assert.Equal([VoiceBankFormat.BankPath("act_vane")], plan.ChangedFiles);
        Assert.True(plan.NeedsConfirmation);
        Assert.Equal(4, plan.Changes.Count);
        Assert.All(plan.Changes.Skip(1), c => Assert.Equal(Normal(VoiceScript), c.Path, StringComparer.OrdinalIgnoreCase));
        var leaf = Assert.Single(Leaves(session, "act_vane"));
        Assert.Equal(VoiceBankFormat.LeafName("act_hello"), leaf.Name);
        Assert.Equal(vaneLeaves[0].Wav, leaf.Wav);
        Assert.Equal(Shown(kaiLeaves), Shown(Leaves(session, "act_kai")));
        Assert.Equal(["act_hello"], Voice(session, "act_vane").Lines.Select(l => l.Name));
        Assert.Equal(["act_greet"], Voice(session, "act_kai").Lines.Select(l => l.Name));
        Assert.True(session.Voices.Playable(Voice(session, "act_vane"), Voice(session, "act_vane").Line("act_hello")!));
        Assert.Equal(["ol_ship_v, Player, act_hello"], Keyed(session, VoiceScript, "line"));
        Assert.Equal(["ol_ship_v, Player, act_hello"], Keyed(session, VoiceScript, "Act_SendComm"));
        Assert.Equal(["act_hello"], Keyed(session, VoiceScript, "Cnd_CommComplete"));
        Assert.Equal(["ol_ship_k, Player, act_greet"], Keyed(session, OtherVoiceScript, "line"));
        Assert.Equal(["ol_ship_k, Player, act_greet"], Keyed(session, OtherVoiceScript, "Act_SendComm"));
        Assert.Equal(["act_greet"], Keyed(session, OtherVoiceScript, "Cnd_CommComplete"));
        Assert.Equal("Hi.", Entries(session).Find("act_vane", "act_hello")!.Transcript);
        Assert.NotNull(Entries(session).Find("act_kai", "act_greet"));
        Assert.Null(Entries(session).Find("act_vane", "act_greet"));

        session.Undo();

        Assert.Equal(Shown(vaneLeaves), Shown(Leaves(session, "act_vane")));
        Assert.Equal(["act_greet"], Voice(session, "act_vane").Lines.Select(l => l.Name));
        Assert.Equal(["ol_ship_v, Player, act_greet"], Keyed(session, VoiceScript, "line"));
        Assert.Equal(["act_greet"], Keyed(session, VoiceScript, "Cnd_CommComplete"));
        Assert.NotNull(Entries(session).Find("act_vane", "act_greet"));
    }

    /// <summary>
    /// The rename of a sound gives the new name to its [Sound], moves its WAV file with the file line, and changes the
    /// SOUND entity of a cutscene of the mod and the mission line that plays it. A PSYS with the same template keeps it.
    /// One undo takes back all of it.
    /// </summary>
    [Fact]
    public void ARenameOfASoundMovesTheWavFileAndChangesTheSoundEntityOfACutscene()
    {
        using var ws = SoundWorkspace();
        ws.WriteBase(VoiceScript, """
            [Mission]

            [Trigger]
            nickname = ol_a
            InitState = ACTIVE
            Cnd_True = no_params
            Act_PlaySoundEffect = act_hello
            """);
        var session = ws.Session("act");
        Run(session, CreateSound(session, "act_hello", 4));
        var cutscene = session.NewCutscenePath("act_room")!;
        session.Execute(ThnEdits.NewCutscene(cutscene, ThnTemplates.NewScript()));
        session.Execute(ThnEdits.AddEntity(cutscene,
            Record(F("entity_name", T("Hello")), F("type", S("SOUND")), F("template_name", T("act_hello")))));
        session.Execute(ThnEdits.AddEntity(cutscene,
            Record(F("entity_name", T("Fx")), F("type", S("PSYS")), F("template_name", T("act_hello")))));
        var oldWav = ContentPaths.SoundAudioFile("act", "act_hello");
        var newWav = ContentPaths.SoundAudioFile("act", "act_greeting");
        var before = Templates(session, cutscene);

        var plan = Run(session, Rename(session, VoiceItem.OfSound("act_hello"), "act_greeting"));

        Assert.Equal("Rename act_hello to act_greeting", session.UndoLabel);
        Assert.Equal("act_greeting", plan.Sound);
        Assert.Equal([newWav], plan.NewFiles);
        Assert.Equal([oldWav], plan.DeletedFiles);
        Assert.True(plan.NeedsConfirmation);
        Assert.Equal(cutscene, Assert.Single(plan.CutsceneChanges).Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(new SectionRef(Normal(SoundsFile), new SectionIdentity("Sound", "act_greeting")), plan.SelectAfter);
        Assert.Equal(
            [@"[Sound] nickname = act_greeting; type = voice; attenuation = 0; file = MODS\act\AUDIO\act_greeting.wav; is_2d = True"],
            Sections(session, SoundsFile));
        Assert.False(session.HasFile(Normal(oldWav)));
        Assert.Equal(Audio(4).Wav, session.AssetBytes(newWav));
        Assert.Equal(["act_greeting", "act_hello"], Templates(session, cutscene).Skip(before.Count - 2));
        Assert.Equal(["act_greeting"], Keyed(session, VoiceScript, "Act_PlaySoundEffect"));
        Assert.NotNull(Entries(session).FindSound("act_greeting"));
        Assert.Null(Entries(session).FindSound("act_hello"));

        session.Undo();

        Assert.Equal(before, Templates(session, cutscene));
        Assert.Equal(Audio(4).Wav, session.AssetBytes(oldWav));
        Assert.False(session.HasFile(Normal(newWav)));
        Assert.Equal(["act_hello"], Keyed(session, VoiceScript, "Act_PlaySoundEffect"));
        Assert.NotNull(Entries(session).FindSound("act_hello"));
    }

    /// <summary>A sound whose file line names another file keeps the file and the line. Only the name changes.</summary>
    [Fact]
    public void ARenameOfASoundKeepsAFileThatHasNotThePathOfItsName()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");
        Run(session, CreateSound(session, "act_hello"));
        session.Execute(EditCommand.AddSection(SoundsFile, "Sound",
        [
            new EntryView("nickname", [new StringValue("act_shared")]),
            new EntryView("file", [new StringValue(@"audio\base_snd.wav")]),
        ]));

        var plan = Run(session, Rename(session, VoiceItem.OfSound("act_shared"), "act_common"));

        Assert.Empty(plan.NewFiles);
        Assert.Empty(plan.DeletedFiles);
        Assert.False(plan.NeedsConfirmation);
        Assert.Equal(@"[Sound] nickname = act_common; file = audio\base_snd.wav", Sections(session, SoundsFile)[1]);
    }

    /// <summary>The name and the hash of the audio of each leaf.</summary>
    private static List<(string, string)> Shown(IEnumerable<VoiceBankLeaf> leaves) =>
        [.. leaves.Select(l => (l.Name, ContentHash.Of(l.Wav)))];

    private static List<string?> Templates(EditSession session, string path) =>
        [.. session.Cutscene(path)!.Entities.Select(e => (e.Table["template_name"] as ThnText)?.Value)];

    [Fact]
    public void RenameRefusesAnItemOfTheBaseGameOrOfALowerMod()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");

        Assert.Equal("The voice pilot_f is a voice of the base game. A mod cannot rename it.",
            Refused(Rename(session, VoiceItem.OfVoice("pilot_f"), "act_x"), VoicePlans.BaseGameVoice).Message);
        Assert.Equal("The voice low_voice is a voice of the mod lower. A mod cannot rename it.",
            Refused(Rename(session, VoiceItem.OfVoice("low_voice"), "act_x"), VoicePlans.BaseGameVoice).Message);
        Assert.Equal("A comm line of the base game keeps its name. Its audio is in a file of the game.",
            Refused(Rename(session, VoiceItem.OfLine("pilot_f", "pilot_line"), "act_x"), VoicePlans.BaseGameLine).Message);
        Assert.Equal("A comm line of the mod lower keeps its name. Its audio is in a file of that mod.",
            Refused(Rename(session, VoiceItem.OfLine("low_voice", "low_line"), "act_x"), VoicePlans.BaseGameLine).Message);
        Assert.Equal("A sound of the base game keeps its name. Its audio is in a file of the game.",
            Refused(Rename(session, VoiceItem.OfSound("base_snd"), "act_x"), VoicePlans.BaseGameSound).Message);
        Refused(Rename(session, VoiceItem.OfVoice("no_voice"), "act_x"), MissionErrors.ItemNotFound);
        Refused(Rename(session, VoiceItem.OfLine("pilot_f", "no_line"), "act_x"), MissionErrors.ItemNotFound);
        Refused(Rename(session, VoiceItem.OfSound("no_sound"), "act_x"), MissionErrors.ItemNotFound);
    }

    [Fact]
    public void RenameRefusesANameThatIsTakenOrThatTheGameCannotUse()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");
        var (one, other) = SameHash();
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_01"));
        Run(session, AddLine(session, "act_vane", one));
        Run(session, CreateSound(session, "act_hello"));
        var voice = VoiceItem.OfVoice("act_vane");
        var line = VoiceItem.OfLine("act_vane", "act_vane_01");
        var sound = VoiceItem.OfSound("act_hello");

        Refused(Rename(session, voice, "PILOT_F"), VoicePlans.VoiceTaken);
        Refused(Rename(session, voice, "base_bank"), VoicePlans.BankTaken);
        Assert.Equal("The new name ACT_VANE must differ from act_vane in more than letter case. The game finds the name " +
                     "without letter case.", Refused(Rename(session, voice, "ACT_VANE"), MissionErrors.NameInvalid).Message);
        Refused(Rename(session, voice, "1vane"), MissionErrors.NameInvalid);
        Refused(Rename(session, voice, "com1"), MissionErrors.NameInvalid);
        Refused(Rename(session, line, one.ToUpperInvariant()), VoicePlans.LineTaken);
        Refused(Rename(session, line, other), VoicePlans.HashTaken);
        Refused(Rename(session, line, "act vane"), MissionErrors.NameInvalid);
        Refused(Rename(session, line, "ACT_VANE_01"), MissionErrors.NameInvalid);
        Refused(Rename(session, sound, "base_snd"), VoicePlans.SoundTaken);
        Refused(Rename(session, sound, "left_over"), VoicePlans.SoundTaken);
        Refused(Rename(session, sound, "nul"), MissionErrors.NameInvalid);
    }
}
