using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The deletes of the voice plans (see <see cref="VoicePlans.Delete"/>): a voice with its lines, its extend and its
/// bank, a comm line with its leaf, and a sound with its WAV file. The lines that name an item that goes show "Missing",
/// and an <c>[Object] voice</c> gets a warning. Each delete is one undo step. The data is invented.
/// </summary>
public sealed partial class VoicePlansTests
{
    private static VoicePlan Delete(EditSession session, params VoiceItem[] targets) =>
        VoicePlans.Delete(session, Banks, targets);

    /// <summary>The rules of the mission problems of a script that name a name.</summary>
    private static List<string> ProblemsNaming(EditSession session, string script, string name) =>
        [.. session.Missions.Model(script).Problems.Where(p => p.Message.Contains($"'{name}'")).Select(p => p.Rule ?? "")];

    /// <summary>
    /// The delete of a voice takes its [Voice], its line, its extend with the line of the extend, its bank and its entry.
    /// The other voice of the file stays. The mission lines that name the voice show "Missing", so the delete needs a
    /// confirmation. One undo gives back each part and heals the mission lines.
    /// </summary>
    [Fact]
    public void ADeleteOfAVoiceLeavesMissingMissionLinesAndOneUndoHealsThem()
    {
        using var ws = Workspace();
        var session = VoiceWithReferences(ws);
        Run(session, VoicePlans.CreateVoice(session, "act_kai"));
        var bank = VoiceBankFormat.BankPath("act_vane");
        var bytes = session.AssetBytes(bank);
        var voices = Sections(session, VoicesFile);
        Assert.Empty(ProblemsNaming(session, VoiceScript, "act_vane"));

        var plan = Run(session, VoiceCommands.Delete(session, [VoiceItem.OfVoice("ACT_VANE")]));

        Assert.Equal("Delete voice act_vane", plan.Label);
        Assert.Equal("Delete voice act_vane", session.UndoLabel);
        Assert.Equal([DeleteReason.Target, DeleteReason.Cascade, DeleteReason.Cascade, DeleteReason.Cascade],
            plan.Deletes.Select(d => d.Why));
        Assert.Equal("extend = act_vane", plan.Deletes[2].Cause);
        Assert.Equal([bank], plan.DeletedFiles);
        Assert.Empty(plan.ChangedFiles);
        Assert.Equal(["Act_EtherComm", "Act_SendComm", "voice"], plan.MissionMissing.Select(m => m.Key).Order(StringComparer.Ordinal));
        Assert.All(plan.MissionMissing, m => Assert.True(m.BlocksSave));
        Assert.True(plan.NeedsConfirmation);
        Assert.Null(plan.SelectAfter);
        Assert.Null(session.Voices.Find("act_vane"));
        Assert.Equal(["[Voice] nickname = act_kai; script = SC_MLHEAD_MOTION_WALLA_CASL_000LV_XA_%; " +
                      "script = SC_MLBODY_CHRB_IDLE_SMALL_000LV_XA_07"], Sections(session, VoicesFile));
        Assert.False(session.HasFile(Normal(bank)));
        Assert.Null(session.ModFileText(ModFileDocument.AudioLinesPath));
        Assert.Equal(["act_vane"], Keyed(session, VoiceScript, "voice"));
        Assert.Contains("M23", ProblemsNaming(session, VoiceScript, "act_vane"));
        Assert.Contains("M21", ProblemsNaming(session, VoiceScript, "act_vane_hello"));

        session.Undo();

        Assert.Equal(voices, Sections(session, VoicesFile));
        Assert.Equal(["act_vane_hello", "act_vane_more"], Voice(session, "act_vane").Lines.Select(l => l.Name));
        Assert.Equal(bytes, session.AssetBytes(bank));
        Assert.Equal("Hello.", Entries(session).Find("act_vane", "act_vane_hello")!.Transcript);
        Assert.Empty(ProblemsNaming(session, VoiceScript, "act_vane"));
        Assert.Empty(ProblemsNaming(session, VoiceScript, "act_vane_hello"));
    }

    /// <summary>
    /// The mod gives the player the voice act_vane. The script names no voice, but the player sends the line
    /// act_vane_hello, and a trigger waits for it. The comm lines of the voice go with the voice, so these mission lines
    /// show "Missing" and the delete asks first. The save checks stop at the same lines. One undo heals them.
    /// </summary>
    [Fact]
    public void ADeleteOfAVoiceLeavesTheMissionLinesOfItsCommLinesMissing()
    {
        using var ws = Workspace(new()
        {
            [@"files\DATA\CHARACTERS\NewCharacter.ini"] = "[Pilot]\nnickname = ol_new\nvoice = act_vane\n",
        });
        ws.WriteBase(VoiceScript, """
            [Mission]

            [MsnShip]
            nickname = ol_ship

            [Dialog]
            nickname = ol_talk
            system = Li01
            line = Player, ol_ship, act_vane_hello

            [Trigger]
            nickname = ol_send
            InitState = ACTIVE
            Cnd_True = no_params
            Act_SendComm = Player, ol_ship, act_vane_hello

            [Trigger]
            nickname = ol_wait
            Cnd_CommComplete = act_vane_hello
            Act_ChangeState = SUCCEED
            """);
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_hello", 1));
        Assert.Empty(ProblemsNaming(session, VoiceScript, "act_vane_hello"));

        var plan = Run(session, Delete(session, VoiceItem.OfVoice("act_vane")));

        Assert.Equal(["Act_SendComm", "Cnd_CommComplete", "line"], plan.MissionMissing.Select(m => m.Key).Order(StringComparer.Ordinal));
        Assert.All(plan.MissionMissing, m => Assert.True(m.BlocksSave));
        Assert.True(plan.NeedsConfirmation);
        Assert.Contains("M21", ProblemsNaming(session, VoiceScript, "act_vane_hello"));

        session.Undo();

        Assert.Empty(ProblemsNaming(session, VoiceScript, "act_vane_hello"));
    }

    /// <summary>
    /// The [Object] voice of a station has an open list rule. It keeps the name with no "Missing" mark, and the plan
    /// warns that the station plays no sound. The warning alone makes the delete ask first.
    /// </summary>
    [Fact]
    public void ADeleteOfAVoiceWarnsAboutAnObjectThatKeepsTheVoice()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, VoicePlans.CreateVoice(session, "act_kai"));
        session.Execute(EditCommand.SetLinesFromText(Station, "voice", ["act_vane"]));

        var plan = Run(session, Delete(session, VoiceItem.OfVoice("act_vane")));

        var warning = Assert.Single(plan.Warnings);
        Assert.Equal("The object Li01_01 keeps the voice act_vane, which is gone. The object then plays no sound.",
            warning.Message);
        Assert.Equal(Station, warning.Target);
        Assert.Empty(plan.Missing);
        Assert.Empty(plan.MissionMissing);
        Assert.True(plan.NeedsConfirmation);
        Assert.Equal(["act_vane"], Keyed(session, ListWorkspace.Li01Path, "voice").Take(1));
        Assert.NotNull(session.Voices.Find("act_kai"));
    }

    /// <summary>
    /// The delete of a comm line takes its [Sound], its leaf and its entry. The mission lines that name the line of this
    /// voice show "Missing". The line of the same name in the other voice, its leaf and the lines of its script stay.
    /// The bank without leaves goes. One undo gives back the line, the bank and the entry.
    /// </summary>
    [Fact]
    public void ADeleteOfTheLastLineOfABankRemovesTheBankAndLeavesTheMissionLinesOfItsVoiceMissing()
    {
        using var ws = Workspace();
        var session = TwoVoicesWithOneLineName(ws);
        var bank = VoiceBankFormat.BankPath("act_vane");
        var bytes = session.AssetBytes(bank);
        var kaiLeaves = Shown(Leaves(session, "act_kai"));

        var plan = Run(session, Delete(session, VoiceItem.OfLine("act_vane", "ACT_GREET")));

        Assert.Equal("Delete comm line act_greet", session.UndoLabel);
        Assert.Equal(DeleteReason.Target, Assert.Single(plan.Deletes).Why);
        Assert.Equal([bank], plan.DeletedFiles);
        Assert.Equal(["Act_SendComm", "Cnd_CommComplete", "line"], plan.MissionMissing.Select(m => m.Key).Order(StringComparer.Ordinal));
        Assert.All(plan.MissionMissing, m => Assert.Contains(Normal(VoiceScript), m.Ref, StringComparison.OrdinalIgnoreCase));
        Assert.True(plan.NeedsConfirmation);
        Assert.Empty(plan.Mentions);
        Assert.Empty(Voice(session, "act_vane").Lines);
        Assert.False(session.HasFile(Normal(bank)));
        Assert.Equal(kaiLeaves, Shown(Leaves(session, "act_kai")));
        Assert.Null(Entries(session).Find("act_vane", "act_greet"));
        Assert.NotNull(Entries(session).Find("act_kai", "act_greet"));

        session.Undo();

        Assert.Equal(["act_greet"], Voice(session, "act_vane").Lines.Select(l => l.Name));
        Assert.Equal(bytes, session.AssetBytes(bank));
        Assert.Equal("Hi.", Entries(session).Find("act_vane", "act_greet")!.Transcript);
    }

    /// <summary>A line delete that leaves leaves in the bank writes the bank without the leaf of the line, and needs no
    /// confirmation without lines that name it.</summary>
    [Fact]
    public void ADeleteOfALineKeepsTheOtherLeavesOfTheBank()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_01", 1));
        Run(session, AddLine(session, "act_vane", "act_vane_02", 2));
        var kept = Leaves(session, "act_vane")[1];

        var plan = Run(session, Delete(session, VoiceItem.OfLine("act_vane", "act_vane_01")));

        Assert.Equal([VoiceBankFormat.BankPath("act_vane")], plan.ChangedFiles);
        Assert.Empty(plan.DeletedFiles);
        Assert.False(plan.NeedsConfirmation);
        Assert.Equal(Shown([kept]), Shown(Leaves(session, "act_vane")));
        Assert.Equal(["act_vane_02"], Voice(session, "act_vane").Lines.Select(l => l.Name));
        Assert.Equal(["act_vane_02"], Entries(session).Lines.Select(e => e.Line));
    }

    /// <summary>
    /// The delete of the last voice and the last sound of the mod also takes the voices file, the sounds file and their
    /// [Data] lines, the bank, the WAV file and the file of the entries. A line of the voice in the same delete is a part
    /// of the voice. One undo gives back each file. After a redo, the save deletes the files and the patch of
    /// freelancer.ini.
    /// </summary>
    [Fact]
    public void ADeleteOfTheLastVoiceAndTheLastSoundRemovesTheFilesAndTheDataLines()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_01"));
        Run(session, CreateSound(session, "act_hello"));
        Assert.True(session.Save().Saved);
        var bank = VoiceBankFormat.BankPath("act_vane");
        var wav = ContentPaths.SoundAudioFile("act", "act_hello");

        var plan = Run(session, Delete(session, VoiceItem.OfVoice("act_vane"), VoiceItem.OfLine("act_vane", "act_vane_01"),
            VoiceItem.OfSound("act_hello")));

        Assert.Equal("Delete voice act_vane and 2 more", plan.Label);
        Assert.Equal([VoicesFile, SoundsFile, bank, wav], plan.DeletedFiles);
        Assert.Equal([ModOverlay.FreelancerIniPath], plan.ChangedFiles);
        Assert.Equal(3, plan.Deletes.Count);
        Assert.False(plan.NeedsConfirmation);
        Assert.Empty(session.DataLines!.Lines);
        Assert.False(session.HasFile(Normal(VoicesFile)));
        Assert.False(session.HasFile(Normal(SoundsFile)));
        Assert.False(session.HasFile(Normal(bank)));
        Assert.False(session.HasFile(Normal(wav)));
        Assert.Null(session.ModFileText(ModFileDocument.AudioLinesPath));
        Assert.Null(session.Lists.List("sound")!.Find("act_hello"));

        session.Undo();

        Assert.Equal(2, session.DataLines.Lines.Length);
        Assert.Equal(["act_vane_01"], Voice(session, "act_vane").Lines.Select(l => l.Name));
        Assert.NotNull(session.Lists.List("sound")!.Find("act_hello"));
        Assert.Equal(Audio(1).Wav, session.AssetBytes(wav));
        Assert.NotNull(Entries(session).FindSound("act_hello"));

        session.Redo();
        var result = session.Save();

        Assert.True(result.Saved, string.Join("\n", result.Problems));
        var files = Path.Combine(ws.ModFolder("act"), Mod.FilesFolder);
        Assert.False(File.Exists(FreelancerIniDataTests.PatchFile(ws)));
        Assert.False(File.Exists(Path.Combine(files, VoicesFile)));
        Assert.False(File.Exists(Path.Combine(files, SoundsFile)));
        Assert.False(File.Exists(Path.Combine(files, bank)));
        Assert.False(File.Exists(Path.Combine(files, wav)));
        Assert.False(File.Exists(Path.Combine(ws.ModFolder("act"), ModFileDocument.AudioLinesPath)));
    }

    /// <summary>
    /// The mod replaces freelancer.ini with a whole file that names its voices file, so the editor cannot change its
    /// [Data] lines. The delete of the last voice keeps the voices file without sections, because a file that goes while
    /// a line still names it fails the save checks.
    /// </summary>
    [Fact]
    public void ADeleteOfTheLastVoiceKeepsTheVoicesFileWhenTheDataLinesCannotChange()
    {
        using var ws = Workspace(new()
        {
            [@"files\EXE\freelancer.ini"] = ListWorkspace.FreelancerIni + $"\nvoices = {ContentPaths.DataValue(VoicesFile)}\n",
            [@"files\" + VoicesFile] = "[Voice]\nnickname = act_vane\n",
        });
        var session = ws.Session("act");
        Assert.NotNull(session.DataLines!.Refusal);
        Assert.NotNull(session.Voices.Find("act_vane"));

        var plan = Run(session, Delete(session, VoiceItem.OfVoice("act_vane")));

        Assert.Equal(DeleteReason.Target, Assert.Single(plan.Deletes).Why);
        Assert.Empty(plan.DeletedFiles);
        Assert.Empty(plan.ChangedFiles);
        Assert.True(session.HasFile(Normal(VoicesFile)));
        Assert.Empty(Sections(session, VoicesFile));
        Assert.Null(session.Voices.Find("act_vane"));

        session.Undo();

        Assert.NotNull(session.Voices.Find("act_vane"));
    }

    /// <summary>
    /// The delete of a sound takes its [Sound], its WAV file and its entry. The mission line that plays the sound and the
    /// space music of a [Music] section show "Missing", because the game ignores an unknown sound there. The mission
    /// checks do not check sound names, so only the music line stops the save. The danger music has an open rule, so it
    /// gets a warning. One undo gives back the sound and its WAV file.
    /// </summary>
    [Fact]
    public void ADeleteOfASoundLeavesTheLinesThatNameItMissingOrWarnsAboutThem()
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
        Run(session, CreateSound(session, "act_bye"));
        session.Execute(EditCommand.AddSection(ListWorkspace.Li01Path, "Music",
        [
            new EntryView("space", [new StringValue("act_hello")]),
            new EntryView("danger", [new StringValue("act_hello")]),
        ]));
        var wav = ContentPaths.SoundAudioFile("act", "act_hello");

        var plan = Run(session, Delete(session, VoiceItem.OfSound("ACT_HELLO")));

        Assert.Equal("Delete sound act_hello", session.UndoLabel);
        Assert.Equal([wav], plan.DeletedFiles);
        var missing = Assert.Single(plan.Missing);
        Assert.Equal(("space", true), (missing.Reference.Key, missing.BlocksSave));
        var warning = Assert.Single(plan.Warnings);
        Assert.EndsWith(": the 'danger' line keeps the sound act_hello, which is gone. The game then plays no sound for " +
                        "this line.", warning.Message);
        var mission = Assert.Single(plan.MissionMissing);
        Assert.Equal(("Act_PlaySoundEffect", false), (mission.Key, mission.BlocksSave));
        Assert.True(plan.NeedsConfirmation);
        Assert.Null(session.Lists.List("sound")!.Find("act_hello"));
        Assert.NotNull(session.Lists.List("sound")!.Find("act_bye"));
        Assert.False(session.HasFile(Normal(wav)));
        Assert.Null(Entries(session).FindSound("act_hello"));
        Assert.Equal(["act_hello"], Keyed(session, VoiceScript, "Act_PlaySoundEffect"));

        session.Undo();

        Assert.NotNull(session.Lists.List("sound")!.Find("act_hello"));
        Assert.Equal(Audio(4).Wav, session.AssetBytes(wav));
        Assert.NotNull(Entries(session).FindSound("act_hello"));
    }

    [Fact]
    public void DeleteRefusesAnItemOfTheBaseGameOrOfALowerModAndAnUnknownItem()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        var undo = session.UndoLabel;

        Assert.Equal("The voice pilot_f is a voice of the base game. A mod cannot remove it.",
            Refused(Delete(session, VoiceItem.OfVoice("pilot_f")), VoicePlans.BaseGameVoice).Message);
        Assert.Equal("The voice low_voice is a voice of the mod lower. A mod cannot remove it.",
            Refused(Delete(session, VoiceItem.OfVoice("low_voice")), VoicePlans.BaseGameVoice).Message);
        Assert.Equal("A comm line of the base game stays. Its audio is in a file of the game.",
            Refused(Delete(session, VoiceItem.OfLine("pilot_f", "pilot_line")), VoicePlans.BaseGameLine).Message);
        Assert.Equal("A comm line of the mod lower stays. Its audio is in a file of that mod.",
            Refused(Delete(session, VoiceItem.OfLine("low_voice", "low_line")), VoicePlans.BaseGameLine).Message);
        Assert.Equal("A sound of the base game stays. Its audio is in a file of the game.",
            Refused(Delete(session, VoiceItem.OfSound("base_snd")), VoicePlans.BaseGameSound).Message);
        Refused(Delete(session, VoiceItem.OfVoice("act_vane"), VoiceItem.OfVoice("pilot_f")), VoicePlans.BaseGameVoice);
        Refused(Delete(session, VoiceItem.OfVoice("no_voice")), MissionErrors.ItemNotFound);
        Refused(Delete(session, VoiceItem.OfLine("act_vane", "no_line")), MissionErrors.ItemNotFound);
        Refused(Delete(session, VoiceItem.OfSound("no_sound")), MissionErrors.ItemNotFound);
        Refused(Delete(session), EditPlan.PlanRefused);

        Assert.Equal(undo, session.UndoLabel);
        Assert.NotNull(session.Voices.Find("act_vane"));
    }
}
