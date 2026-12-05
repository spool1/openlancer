using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.ContentEdit;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using LibreLancer.Media;
using OpenLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Runtime.Audio;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The plans of the voices, the comm lines and the sounds (see <see cref="VoicePlans"/>): a new voice, a new comm line,
/// a change of a line and a new sound, each as one undo step. The audio is PCM WAV that the tests make. The data is
/// invented.
/// </summary>
public sealed partial class VoicePlansTests
{
    private static readonly string VoicesFile = ContentPaths.VoicesFile("act");

    private const string LowerVoicesPath = @"DATA\MODS\lower\AUDIO\voices.ini";

    private static readonly string SoundsFile = ContentPaths.SoundsFile("act");

    private static IVoiceBankCodec Banks => VoiceBankWriter.Instance;

    /// <summary>
    /// The workspace of <see cref="FreelancerIniDataTests.Workspace"/> with a base voice <c>pilot_f</c> and its line, a
    /// voice of the lower mod, and a base file at the bank path of the name <c>base_bank</c>.
    /// </summary>
    private static TestWorkspace Workspace(Dictionary<string, string>? activeFiles = null)
    {
        var ws = FreelancerIniDataTests.Workspace(lowerFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\lower\\AUDIO\\voices.ini\n",
            [@"files\" + LowerVoicesPath] = "[Voice]\nnickname = low_voice\n[Sound]\nmsg = low_line\n",
        }, activeFiles);
        ws.WriteBase(ListWorkspace.VoicesPath, """
            [Voice]
            nickname = pilot_f
            script = SC_OL_HEAD_TEST
            script = SC_OL_BODY_TEST
            [Sound]
            msg = pilot_line
            """);
        ws.WriteBase(@"DATA\AUDIO\base_bank.utf", "not a bank");
        return ws;
    }

    /// <summary>Imported audio: a mono 16-bit PCM WAV file at 22,050 Hz whose samples follow the seed.</summary>
    internal static ImportedAudio Audio(int seed, string file = "vane_01.wav")
    {
        var pcm = new byte[2205 * 2];
        for (var i = 0; i < pcm.Length; i++)
            pcm[i] = (byte)(i * 7 + seed);
        using var stream = new MemoryStream();
        AudioImporter.WritePcmWav(LdFormat.Mono16, 22050, pcm, stream);
        var wav = stream.ToArray();
        return new ImportedAudio(wav, 0.1, -3, -11, false, 0, 22050, 1, file, ContentHash.Of(wav), wav.Length,
            TrimSilence: true, Normalize: false);
    }

    private static VoicePlan Run(EditSession session, VoicePlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
        return plan;
    }

    private static VoicePlan AddLine(EditSession session, string voice, string? line, int seed = 1,
        LineSource? source = null, string? transcript = null) =>
        VoicePlans.AddLine(session, Banks, voice, line, Audio(seed), transcript, source ?? LineSource.Recorded);

    private static Diagnostic Refused(VoicePlan plan, string detail)
    {
        Assert.False(plan.CanRun);
        var refusal = Assert.Single(plan.Refusals);
        Assert.Equal(detail, refusal.Rule ?? EditPlan.PlanRefused);
        return refusal;
    }

    /// <summary>The lines of the sections of a file, one text for each section.</summary>
    private static List<string> Sections(EditSession session, string path) =>
        session.WorkingSections(path)!.Select(s => $"[{s.Name}] " + string.Join("; ",
            s.Select(e => $"{e.Name} = {string.Join(", ", e.Select(v => v.ToString()))}"))).ToList();

    private static IReadOnlyList<VoiceBankLeaf> Leaves(EditSession session, string voice)
    {
        var bytes = Assert.IsType<byte[]>(session.AssetBytes(VoiceBankFormat.BankPath(voice)));
        return Assert.IsAssignableFrom<IReadOnlyList<VoiceBankLeaf>>(Banks.Read(bytes, out _));
    }

    private static AudioLines Entries(EditSession session) =>
        Assert.IsType<AudioLines>(AudioLines.Parse(session.ModFileText(ModFileDocument.AudioLinesPath), out _));

    private static Voice Voice(EditSession session, string nickname) => Assert.IsType<Voice>(session.Voices.Find(nickname));

    private static string Normal(string path) => VfsPath.Normalize(path)!;

    [Fact]
    public void TheFirstVoiceMakesTheFileAndTheDataLineInOneUndoStep()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var plan = Run(session, VoicePlans.CreateVoice(session, "act_vane"));

        Assert.Equal("Create voice act_vane", plan.Label);
        Assert.Equal([VoicesFile], plan.NewFiles);
        Assert.Equal([ModOverlay.FreelancerIniPath], plan.ChangedFiles);
        Assert.Equal(
            ["[Voice] nickname = act_vane; script = SC_MLHEAD_MOTION_WALLA_CASL_000LV_XA_%; " +
             "script = SC_MLBODY_CHRB_IDLE_SMALL_000LV_XA_07"], Sections(session, VoicesFile));
        Assert.Equal([new DataLine("voices", ContentPaths.DataValue(VoicesFile)!)], session.DataLines!.Lines);
        var voice = Voice(session, "act_vane");
        Assert.Equal((VoiceFace.Male, ValueOrigin.ActiveMod), (voice.Face, voice.Origin));
        Assert.Equal(voice.Section, Assert.Single(plan.Adds));
        Assert.Equal(voice.Section, plan.SelectAfter);
        Assert.False(voice.Bank!.Exists);

        session.Undo();

        Assert.Null(session.Voices.Find("act_vane"));
        Assert.False(session.HasFile(Normal(VoicesFile)));
        Assert.Empty(session.DataLines.Lines);
        Assert.False(session.IsVoicesFile(VoicesFile));
    }

    [Fact]
    public void CreateVoiceGivesEachFaceAndCopiesTheScriptsOfAnotherVoice()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_m"));

        var female = Run(session, VoicePlans.CreateVoice(session, "act_f", VoiceFace.Female));
        Run(session, VoicePlans.CreateVoice(session, "act_none", VoiceFace.None));
        Run(session, VoicePlans.CreateVoice(session, "act_like", like: "PILOT_F"));
        Run(session, VoicePlans.CreateVoice(session, "act_like_f", like: "act_f"));

        // A later voice goes at the end of the file, and the file and the [Data] line stay.
        Assert.Empty(female.NewFiles);
        Assert.Empty(female.ChangedFiles);
        Assert.Single(session.DataLines!.Lines);
        Assert.Equal(
        [
            "[Voice] nickname = act_m; script = SC_MLHEAD_MOTION_WALLA_CASL_000LV_XA_%; " +
            "script = SC_MLBODY_CHRB_IDLE_SMALL_000LV_XA_07",
            "[Voice] nickname = act_f; script = SC_FMHEAD_MOTION_WALLA_CASL_000LV_XA_%; " +
            "script = SC_FMBODY_CHRB_IDLE_SMALL_000LV_XA_05",
            "[Voice] nickname = act_none",
            "[Voice] nickname = act_like; script = SC_OL_HEAD_TEST; script = SC_OL_BODY_TEST",
            "[Voice] nickname = act_like_f; script = SC_FMHEAD_MOTION_WALLA_CASL_000LV_XA_%; " +
            "script = SC_FMBODY_CHRB_IDLE_SMALL_000LV_XA_05",
        ], Sections(session, VoicesFile));
        Assert.Equal(VoiceFace.Female, Voice(session, "act_f").Face);
        Assert.Equal(VoiceFace.None, Voice(session, "act_none").Face);
        Assert.Throws<ArgumentException>(() => VoicePlans.CreateVoice(session, "act_other", VoiceFace.Other));
    }

    [Theory]
    [InlineData("1vane")]
    [InlineData("act-vane")]
    [InlineData("act vane")]
    [InlineData("_vane")]
    [InlineData("")]
    [InlineData("a234567890123456789012345678901x")]
    [InlineData("con")]
    [InlineData("Aux")]
    public void CreateVoiceRefusesANameThatTheGameCannotUse(string name)
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        Refused(VoicePlans.CreateVoice(session, name), MissionErrors.NameInvalid);
    }

    [Fact]
    public void CreateVoiceRefusesATakenNameATakenBankAndAFaceWithALikeVoice()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        // 31 characters is the longest name.
        Assert.True(VoicePlans.CreateVoice(session, "a234567890123456789012345678901").CanRun);
        var taken = Refused(VoicePlans.CreateVoice(session, "PILOT_F"), VoicePlans.VoiceTaken);
        Assert.Equal(@"The voice pilot_f exists in DATA\AUDIO\voices.ini. The game keeps only the first voice of a name, " +
                     "so use a new name.", taken.Message);
        Assert.Equal(Voice(session, "pilot_f").Section, taken.Target);
        Refused(VoicePlans.CreateVoice(session, "low_voice"), VoicePlans.VoiceTaken);
        Assert.Equal(@"The game or a mod has the file DATA\AUDIO\base_bank.utf. A new voice needs a name with no such file.",
            Refused(VoicePlans.CreateVoice(session, "base_bank"), VoicePlans.BankTaken).Message);
        Refused(VoicePlans.CreateVoice(session, "act_vane", VoiceFace.Female, "pilot_f"), VoicePlans.FaceAndLike);
        Refused(VoicePlans.CreateVoice(session, "act_vane", like: "no_voice"), MissionErrors.ItemNotFound);
    }

    [Fact]
    public void CreateVoiceRefusesAModOfFormatVersion1()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");

        var refusal = Refused(VoicePlans.CreateVoice(session, "act_vane"), FreelancerIniData.FormatTooOld);

        Assert.Contains("Set formatVersion to 2 in mod.json.", refusal.Message);
        Assert.False(session.HasFile(Normal(VoicesFile)));
    }

    [Fact]
    public void AddLinePutsTheLineAfterTheLastLineOfItsVoice()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_a"));
        Run(session, VoicePlans.CreateVoice(session, "act_b", VoiceFace.None));

        var first = Run(session, AddLine(session, "act_a", "act_a_x"));
        var second = Run(session, AddLine(session, "ACT_A", null));
        var third = Run(session, AddLine(session, "act_b", "act_b_x"));

        Assert.Equal(
        [
            "[Voice] nickname = act_a; script = SC_MLHEAD_MOTION_WALLA_CASL_000LV_XA_%; " +
            "script = SC_MLBODY_CHRB_IDLE_SMALL_000LV_XA_07",
            "[Sound] msg = act_a_x; attenuation = -6",
            "[Sound] msg = act_a_01; attenuation = -6",
            "[Voice] nickname = act_b",
            "[Sound] msg = act_b_x; attenuation = -6",
        ], Sections(session, VoicesFile));
        Assert.Equal(["act_a_x", "act_a_01"], Voice(session, "act_a").Lines.Select(l => l.Name));
        Assert.Equal(("act_a", "act_a_01", "Add comm line act_a_01"), (second.Voice, second.Line, second.Label));
        // The plan names each new [Sound] as the session finds it after the command.
        Assert.Equal(Voice(session, "act_a").Line("act_a_01")!.Section, Assert.Single(second.Adds));
        Assert.Equal(Voice(session, "act_b").Line("act_b_x")!.Section, Assert.Single(third.Adds));
        Assert.Equal(third.Adds[0], third.SelectAfter);
        Assert.NotEqual(first.Adds[0], second.Adds[0]);
    }

    [Fact]
    public void AddLineWritesTheLeafTheBankAndTheEntryAndOneUndoTakesThemBack()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        var bank = VoiceBankFormat.BankPath("act_vane");

        var first = Run(session, AddLine(session, "act_vane", "act_vane_hello", 1,
            new LineSource("local Kokoro, am_adam"), "  Hello, pilot.  "));
        var second = Run(session, AddLine(session, "act_vane", "act_vane_bye", 2));

        Assert.Equal([bank], first.NewFiles);
        Assert.Empty(first.ChangedFiles);
        Assert.Empty(second.NewFiles);
        Assert.Equal([bank], second.ChangedFiles);
        var leaves = Leaves(session, "act_vane");
        Assert.Equal(["0x" + FLHash.CreateID("act_vane_hello").ToString("X"), VoiceBankFormat.LeafName("act_vane_bye")],
            leaves.Select(l => l.Name));
        Assert.Equal(Audio(1).Wav, leaves[0].Wav);
        Assert.Equal(Audio(2).Wav, leaves[1].Wav);
        var voice = Voice(session, "act_vane");
        Assert.True(session.Voices.Playable(voice, voice.Line("act_vane_hello")!));

        var entry = Assert.IsType<AudioLineEntry>(Entries(session).Find("ACT_VANE", "act_vane_hello"));
        Assert.Equal(new AudioLineEntry("act_vane", "act_vane_hello", "Hello, pilot.", new LineSource("local Kokoro, am_adam"),
            new AudioTake("vane_01.wav", Audio(1).SourceSha256, 0.1, true, false)), entry);
        var text = session.ModFileText(ModFileDocument.AudioLinesPath)!;
        Assert.Contains("\"source\": \"speech_service\"", text);
        Assert.Contains("\"speechService\": \"local Kokoro, am_adam\"", text);
        Assert.Contains("\"source\": \"recorded\"", text);
        Assert.DoesNotContain("\r", text);

        session.Undo();

        Assert.Equal(["act_vane_hello"], Voice(session, "act_vane").Lines.Select(l => l.Name));
        Assert.Single(Leaves(session, "act_vane"));
        Assert.Null(Entries(session).Find("act_vane", "act_vane_bye"));
        session.Undo();
        Assert.Empty(Voice(session, "act_vane").Lines);
        Assert.False(session.HasFile(Normal(bank)));
        Assert.Null(session.ModFileText(ModFileDocument.AudioLinesPath));
    }

    [Fact]
    public void TheSaveWritesTheVoiceTheBankAndTheEntryAndANewSessionPlaysTheLine()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane", VoiceFace.Female));
        Run(session, AddLine(session, "act_vane", null, 3, transcript: "Dock now."));

        var result = session.Save();

        Assert.True(result.Saved, string.Join("\n", result.Problems));
        var folder = ws.ModFolder("act");
        Assert.Equal(session.AssetBytes(VoiceBankFormat.BankPath("act_vane")),
            File.ReadAllBytes(Path.Combine(folder, Mod.FilesFolder, @"DATA\AUDIO\act_vane.utf")));
        Assert.True(File.Exists(Path.Combine(folder, ModFileDocument.AudioLinesPath)));
        session.Dispose();
        var reopened = ws.Session("act");
        var voice = Voice(reopened, "act_vane");
        Assert.True(reopened.Voices.Playable(voice, Assert.IsType<VoiceLine>(voice.Line("act_vane_01"))));
        Assert.Equal("Dock now.", Entries(reopened).Find("act_vane", "act_vane_01")!.Transcript);
    }

    [Fact]
    public void AddLineGivesTheFirstFreeNameWithTwoDigits()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));

        Run(session, AddLine(session, "act_vane", null));
        Run(session, AddLine(session, "act_vane", null));
        Run(session, AddLine(session, "act_vane", "ACT_VANE_04"));
        var next = Run(session, AddLine(session, "act_vane", null));

        Assert.Equal("act_vane_03", next.Line);
        Assert.Equal(["act_vane_01", "act_vane_02", "ACT_VANE_04", "act_vane_03"],
            Voice(session, "act_vane").Lines.Select(l => l.Name));
    }

    [Fact]
    public void AddLineRefusesATakenNameAHashOfAnotherLineAndANameThatTheGameCannotUse()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        var (one, other) = SameHash();
        Run(session, AddLine(session, "act_vane", one));

        Assert.Equal($"The voice act_vane has the comm line {one}. Use another name.",
            Refused(AddLine(session, "act_vane", one.ToUpperInvariant()), VoicePlans.LineTaken).Message);
        Assert.Equal($"The comm line {other} has the same hash as {one} in the voice act_vane. The game plays only one of " +
                     "them. Use another name.", Refused(AddLine(session, "act_vane", other), VoicePlans.HashTaken).Message);
        Refused(AddLine(session, "act_vane", "has space"), MissionErrors.NameInvalid);
        Refused(AddLine(session, "act_vane", "act.line"), MissionErrors.NameInvalid);
        Refused(AddLine(session, "act_vane", new string('a', 64)), MissionErrors.NameInvalid);
        // Retail line names can have '-', and 63 characters is the longest name.
        Assert.True(AddLine(session, "act_vane", "act-vane-" + new string('b', 54)).CanRun);
    }

    [Fact]
    public void AddLineRefusesAVoiceOfTheBaseGameOrOfALowerMod()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var baseGame = Refused(AddLine(session, "pilot_f", "pilot_new"), VoicePlans.BaseGameVoice);
        var lower = Refused(AddLine(session, "low_voice", "low_new"), VoicePlans.BaseGameVoice);

        Assert.Equal("The voice pilot_f is a voice of the base game. The game reads its comm lines only from its own file, " +
                     "and a mod cannot add to that file. Make a voice with voice_create. For a line of the player, use " +
                     "Send comm line from Player with a voice of the mod and a head.", baseGame.Message);
        Assert.StartsWith("The voice low_voice is a voice of the mod lower. ", lower.Message);
        Refused(AddLine(session, "no_voice", null), MissionErrors.ItemNotFound);
    }

    [Theory]
    [InlineData(1, null, null, MissionErrors.FieldValue)]
    [InlineData(-31, null, null, MissionErrors.FieldValue)]
    [InlineData(-6, 1001, null, MissionErrors.FieldValue)]
    [InlineData(-6, null, "  ", VoicePlans.SpeechServiceMissing)]
    [InlineData(-6, null, "a234567890123456789012345678901234567890123456789012345678901234x", MissionErrors.FieldValue)]
    public void AddLineRefusesAValueThatALineCannotHave(int volume, int? transcriptLength, string? service, string detail)
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        var transcript = transcriptLength is { } length ? new string('t', length) : null;
        var source = service == null ? LineSource.Recorded : new LineSource(service);

        Refused(VoicePlans.AddLine(session, Banks, "act_vane", null, Audio(1), transcript, source, volume), detail);
        Assert.True(VoicePlans.AddLine(session, Banks, "act_vane", null, Audio(1), new string('t', 1000),
            new LineSource(new string('s', 64)), VoicePlans.MinAttenuation).CanRun);
        Assert.True(VoicePlans.AddLine(session, Banks, "act_vane", null, Audio(1), null, LineSource.Recorded, 0).CanRun);
    }

    [Fact]
    public void AddLineRefusesABankOfALowerLayerABankThatDoesNotReadAndAVoiceInAnotherFile()
    {
        using var ws = Workspace(new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\act\\AUDIO\\voices.ini\n" +
                                              "voices = MODS\\act\\AUDIO\\more.ini\n",
            [@"files\DATA\MODS\act\AUDIO\voices.ini"] = "[Voice]\nnickname = base_bank\n[Voice]\nnickname = act_bad\n",
            [@"files\DATA\MODS\act\AUDIO\more.ini"] = "[Voice]\nnickname = act_other\n",
            [@"files\DATA\AUDIO\act_bad.utf"] = "not a bank",
        });
        var session = ws.Session("act");

        Assert.StartsWith(@"The game or a mod has the file DATA\AUDIO\base_bank.utf, so the voice base_bank cannot have",
            Refused(AddLine(session, "base_bank", null), VoicePlans.BankTaken).Message);
        Assert.StartsWith(@"The bank DATA\AUDIO\act_bad.utf does not read: ",
            Refused(AddLine(session, "act_bad", null), VoicePlans.BankUnreadable).Message);
        Assert.Equal(@"The voice act_other is in DATA\MODS\act\AUDIO\more.ini. The editor changes the lines of a voice of " +
                     @"the mod only in DATA\MODS\act\AUDIO\voices.ini.",
            Refused(AddLine(session, "act_other", null), VoicePlans.NotOwnFile).Message);
    }

    [Fact]
    public void SetLineChangesTheAudioTheVolumeAndTheEntryAndKeepsTheName()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_a", 1, transcript: "First."));
        Run(session, AddLine(session, "act_vane", "act_vane_b", 2));
        var section = Voice(session, "act_vane").Line("act_vane_a")!.Section;

        var audio = Run(session, VoicePlans.SetLine(session, Banks, "act_vane", "ACT_VANE_A", Audio(5, "new.wav")));
        var volume = Run(session, VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", attenuation: -10,
            source: new LineSource("local Kokoro, af_bella"), transcript: ""));

        Assert.Equal(("Change comm line act_vane_a", "act_vane_a"), (audio.Label, audio.Line));
        Assert.Equal([VoiceBankFormat.BankPath("act_vane")], audio.ChangedFiles);
        Assert.Empty(audio.Changes);
        Assert.Equal([section], volume.Changes);
        Assert.Equal(section, volume.SelectAfter);
        var leaves = Leaves(session, "act_vane");
        Assert.Equal([VoiceBankFormat.LeafName("act_vane_a"), VoiceBankFormat.LeafName("act_vane_b")],
            leaves.Select(l => l.Name));
        Assert.Equal(Audio(5).Wav, leaves[0].Wav);
        Assert.Equal(Audio(2).Wav, leaves[1].Wav);
        Assert.Contains("[Sound] msg = act_vane_a; attenuation = -10", Sections(session, VoicesFile));
        Assert.Equal(new AudioLineEntry("act_vane", "act_vane_a", null, new LineSource("local Kokoro, af_bella"),
            new AudioTake("new.wav", Audio(5).SourceSha256, 0.1, true, false)), Entries(session).Find("act_vane", "act_vane_a"));

        session.Undo();
        session.Undo();

        Assert.Equal(Audio(1).Wav, Leaves(session, "act_vane")[0].Wav);
        Assert.Contains("[Sound] msg = act_vane_a; attenuation = -6", Sections(session, VoicesFile));
        Assert.Equal("First.", Entries(session).Find("act_vane", "act_vane_a")!.Transcript);
    }

    [Fact]
    public void SetLineGivesAHandWrittenLineAnEntryAndALeaf()
    {
        using var ws = Workspace(new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\act\\AUDIO\\voices.ini\n",
            [@"files\DATA\MODS\act\AUDIO\voices.ini"] = "[Voice]\nnickname = act_hand\n[Sound]\nmsg = act_hand_1\n",
        });
        var session = ws.Session("act");

        // A new volume alone does not give the line an entry.
        Run(session, VoicePlans.SetLine(session, Banks, "act_hand", "act_hand_1", attenuation: -9));
        Assert.Null(Entries(session).Find("act_hand", "act_hand_1"));
        Run(session, VoicePlans.SetLine(session, Banks, "act_hand", "act_hand_1", transcript: "By hand."));
        var plan = Run(session, VoicePlans.SetLine(session, Banks, "act_hand", "act_hand_1", Audio(4)));

        Assert.Equal(new AudioLineEntry("act_hand", "act_hand_1", "By hand.", LineSource.Recorded,
            AudioTake.Of(Audio(4))), Entries(session).Find("act_hand", "act_hand_1"));
        Assert.Equal([VoiceBankFormat.BankPath("act_hand")], plan.NewFiles);
        Assert.Equal([VoiceBankFormat.LeafName("act_hand_1")], Leaves(session, "act_hand").Select(l => l.Name));
    }

    [Fact]
    public void SetLineRefusesNoValueNoChangeALineOfTheBaseGameAndAnUnknownLine()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_a", transcript: "Same."));

        Assert.Equal("Give at least one value to change.",
            Refused(VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a"), VoicePlans.NothingToSet).Message);
        Refused(VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", transcript: "Same.", attenuation: -6,
            source: LineSource.Recorded), MarketPlans.NoChange);
        // The same audio again does not change the bank.
        Refused(VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", Audio(1)), MarketPlans.NoChange);
        Assert.Equal("A comm line of the base game keeps its audio. Its audio is in a file of the game.",
            Refused(VoicePlans.SetLine(session, Banks, "pilot_f", "pilot_line", transcript: "x"), VoicePlans.BaseGameLine)
                .Message);
        Refused(VoicePlans.SetLine(session, Banks, "low_voice", "low_line", transcript: "x"), VoicePlans.BaseGameLine);
        Refused(VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_z", transcript: "x"), MissionErrors.ItemNotFound);
        Refused(VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", attenuation: 3), MissionErrors.FieldValue);
    }

    [Fact]
    public void APlanDoesNotRunAfterAnotherEditChangedTheEditorFileOfTheLines()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_a"));

        var stale = VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", transcript: "Old plan.");
        Run(session, VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", transcript: "New plan."));

        Assert.Throws<InvalidOperationException>(() => session.Execute(stale.Command!));
        Assert.Equal("New plan.", Entries(session).Find("act_vane", "act_vane_a")!.Transcript);
    }

    /// <summary>A plan also does not run after another edit changed a binary file of the mod or the [Data] lines of the
    /// mod.</summary>
    [Fact]
    public void APlanDoesNotRunAfterAnotherEditChangedABankOrTheDataLines()
    {
        using var ws = Workspace();
        ws.WriteBase(@"DATA\AUDIO\extra_voices.ini", "[Voice]\nnickname = ol_extra\n");
        var session = ws.Session("act");
        Run(session, VoicePlans.CreateVoice(session, "act_vane"));
        Run(session, AddLine(session, "act_vane", "act_vane_a"));
        var bank = VoiceBankFormat.BankPath("act_vane");

        var beforeBank = VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", transcript: "Old plan.");
        var other = Banks.Write([new VoiceBankLeaf(VoiceBankFormat.LeafName("act_vane_a"), Audio(7).Wav)], out _)!;
        session.Execute(EditCommand.SetAsset(bank, other));
        var beforeLine = VoicePlans.SetLine(session, Banks, "act_vane", "act_vane_a", transcript: "Old plan.");
        session.Execute(FreelancerIniData.AddLine("voices", @"audio\extra_voices.ini"));

        Assert.Throws<InvalidOperationException>(() => session.Execute(beforeBank.Command!));
        Assert.Throws<InvalidOperationException>(() => session.Execute(beforeLine.Command!));
        Assert.Equal(other, session.AssetBytes(bank));
        Assert.Null(Entries(session).Find("act_vane", "act_vane_a")!.Transcript);
    }

    [Fact]
    public void TheEditorFileOfTheLinesRefusesAnUnknownVersionAndAnEntryWithoutAName()
    {
        Assert.Null(AudioLines.Parse("""{ "version": 2, "lines": [] }""", out var version));
        Assert.Contains("its version is 2", version);
        Assert.Null(AudioLines.Parse("""{ "version": 1, "lines": [ { "voice": "a" } ] }""", out var name));
        Assert.Contains("entry 1 has no voice or no line", name);
        Assert.Null(AudioLines.Parse("""{ "version": 1, "lines": [ { "voice": "a", "line": "b", "source": "tape" } ] }""",
            out _));
        Assert.Same(AudioLines.Empty, AudioLines.Parse(null, out _));
    }

    /// <summary>
    /// The workspace of <see cref="Workspace"/> with a base sounds file that has the sound <c>base_snd</c>, and a file of
    /// the active mod at the WAV path of the sound name <c>left_over</c>.
    /// </summary>
    private static TestWorkspace SoundWorkspace()
    {
        var ws = Workspace(new() { [@"files\DATA\MODS\act\AUDIO\left_over.wav"] = "not a sound" });
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni + "\nsounds = audio\\story_sounds.ini\n");
        ws.WriteBase(@"DATA\AUDIO\story_sounds.ini", "[Sound]\nnickname = base_snd\nfile = audio\\base_snd.wav\n");
        return ws;
    }

    private static VoicePlan CreateSound(EditSession session, string nickname, int seed = 1,
        SoundKind kind = SoundKind.Voice, bool is2d = true, int attenuation = VoicePlans.DefaultSoundAttenuation) =>
        VoicePlans.CreateSound(session, nickname, Audio(seed, "hello.ogg"), "Hello there.", LineSource.Recorded, kind, is2d,
            attenuation);

    [Fact]
    public void TheFirstSoundMakesTheFileTheDataLineAndTheWavFileInOneUndoStep()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");
        var wav = ContentPaths.SoundAudioFile("act", "act_hello");

        var plan = Run(session, CreateSound(session, "act_hello", 4));

        Assert.Equal("Create sound act_hello", plan.Label);
        Assert.Equal("act_hello", plan.Sound);
        Assert.Null(plan.Voice);
        Assert.Equal([SoundsFile, wav], plan.NewFiles);
        Assert.Equal([ModOverlay.FreelancerIniPath], plan.ChangedFiles);
        Assert.Equal([@"[Sound] nickname = act_hello; type = voice; attenuation = 0; file = MODS\act\AUDIO\act_hello.wav; " +
                      "is_2d = True"], Sections(session, SoundsFile));
        Assert.Equal([new DataLine("sounds", ContentPaths.DataValue(SoundsFile)!)], session.DataLines!.Lines);
        Assert.Equal(Audio(4).Wav, session.AssetBytes(wav));
        var entry = Assert.IsType<AudioSoundEntry>(Entries(session).FindSound("ACT_HELLO"));
        Assert.Equal(("Hello there.", "hello.ogg"), (entry.Transcript, entry.Audio!.File));
        var listed = Assert.IsType<ListEntry>(session.Lists.List("sound")!.Find("act_hello"));
        Assert.Equal(listed.Section, Assert.Single(plan.Adds));
        Assert.Equal(listed.Section, plan.SelectAfter);

        session.Undo();

        Assert.Null(session.Lists.List("sound")!.Find("act_hello"));
        Assert.False(session.HasFile(Normal(SoundsFile)));
        Assert.False(session.HasFile(Normal(wav)));
        Assert.Empty(session.DataLines.Lines);
        Assert.Null(session.ModFileText(ModFileDocument.AudioLinesPath));
    }

    [Fact]
    public void ALaterSoundGoesAtTheEndOfTheFileWithItsKindItsPositionAndItsVolume()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");
        Run(session, CreateSound(session, "act_hello"));

        var plan = Run(session, CreateSound(session, "act_door", 2, SoundKind.Normal, is2d: false, attenuation: -3));

        Assert.Equal([ContentPaths.SoundAudioFile("act", "act_door")], plan.NewFiles);
        Assert.Empty(plan.ChangedFiles);
        Assert.Equal(@"[Sound] nickname = act_door; type = normal; attenuation = -3; file = MODS\act\AUDIO\act_door.wav; " +
                     "is_2d = False", Sections(session, SoundsFile)[1]);
        Assert.Single(session.DataLines!.Lines);
        Assert.Equal(["act_hello", "act_door"], Entries(session).Sounds.Select(e => e.Sound));
        Assert.Equal(session.Lists.List("sound")!.Find("act_door")!.Section, Assert.Single(plan.Adds));
    }

    [Fact]
    public void CreateSoundRefusesATakenNameATakenFileAndANameThatTheGameCannotUse()
    {
        using var ws = SoundWorkspace();
        var session = ws.Session("act");

        var taken = Refused(CreateSound(session, "BASE_SND"), VoicePlans.SoundTaken);
        Assert.Equal(@"The sound base_snd exists in DATA\AUDIO\story_sounds.ini. A cutscene finds a sound by its name, " +
                     "so use a new name.", taken.Message);
        Assert.Equal(session.Lists.List("sound")!.Find("base_snd")!.Section, taken.Target);
        Assert.Equal(@"The game or a mod has the file DATA\MODS\act\AUDIO\left_over.wav. A new sound needs a name with " +
                     "no such file.", Refused(CreateSound(session, "left_over"), VoicePlans.SoundTaken).Message);
        Assert.Equal("A sound name has letters, digits, '_' and '-', and at most 63 characters.",
            Refused(CreateSound(session, "act hello"), MissionErrors.NameInvalid).Message);
        Refused(CreateSound(session, new string('a', 64)), MissionErrors.NameInvalid);
        Assert.Contains("the file CON.wav", Refused(CreateSound(session, "CON"), MissionErrors.NameInvalid).Message);
        Assert.StartsWith("The volume of a sound is a whole number from -30 to 0 dB.",
            Refused(CreateSound(session, "act_hello", attenuation: 1), MissionErrors.FieldValue).Message);
        Run(session, CreateSound(session, "act_hello"));
        Refused(CreateSound(session, "Act_Hello"), VoicePlans.SoundTaken);
    }

    [Fact]
    public void CreateSoundRefusesAModOfFormatVersion1()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");

        Refused(CreateSound(session, "act_hello"), FreelancerIniData.FormatTooOld);

        Assert.False(session.HasFile(Normal(SoundsFile)));
    }

    [Fact]
    public void TheEditorFileOfTheLinesKeepsTheSoundsInTheirOwnList()
    {
        var take = new AudioTake("hello.ogg", new string('a', 64), 1.5, true, true);
        var lines = AudioLines.Empty.With(new AudioLineEntry("v", "v_01", null, LineSource.Recorded, null))
            .With(new AudioSoundEntry("act_hello", "Hello.", new LineSource("local Kokoro, am_adam"), take));

        var text = lines.ToText();
        var read = Assert.IsType<AudioLines>(AudioLines.Parse(text, out _));

        Assert.Contains("\"sounds\": [\n    {\n      \"sound\": \"act_hello\",\n      \"transcript\": \"Hello.\"", text);
        Assert.Equal(lines.Sounds, read.Sounds);
        Assert.Equal(lines.Lines, read.Lines);
        Assert.DoesNotContain("sounds", AudioLines.Empty.With(lines.Lines[0]).ToText());
        Assert.Null(AudioLines.Parse("""{ "version": 1, "lines": [], "sounds": [ { "source": "recorded" } ] }""",
            out var problem));
        Assert.Contains("sound entry 1 has no sound", problem);
    }

    /// <summary>Two line names with one FLHash, from a search of the names <c>act_h&lt;n&gt;</c>.</summary>
    internal static (string One, string Other) SameHash()
    {
        var seen = new Dictionary<uint, string>();
        for (var i = 0; ; i++)
        {
            var name = $"act_h{i}";
            var hash = FLHash.CreateID(name);
            if (seen.TryGetValue(hash, out var one))
                return (one, name);
            seen[hash] = name;
        }
    }
}
