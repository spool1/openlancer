using System.IO;
using System.Linq;
using LibreLancer;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Thn;
using OpenLancer.Editor;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The sound page of the Inspector (section F.1 of the dialogue design): the view of a sound of a sounds file from W
/// (see <see cref="AudioItemViews.Sound"/>), the volume type, the cutscenes that play the sound, and the hand edits of
/// the page: the volume and the volume type through the plan of <c>set_fields</c>, the rename and the delete. The
/// fixture is the voices workspace of <see cref="AgentItemToolVoiceTests"/> with a room cutscene. The data is invented.
/// </summary>
public sealed class SoundPageTests
{
    // The audio import and the decoder of the engine use a native library in the folder of the platform.
    static SoundPageTests() => AppHandler.ConsoleInit(silent: true);

    private const string SoundsPath = @"DATA\AUDIO\sounds.ini";

    private const string RoomScript = @"DATA\SCRIPTS\OL_ROOMS\ol_room_talk.thn";

    /// <summary>A room cutscene with a SOUND entity of the base sound, a second SOUND entity that a later entity with the
    /// same name hides, and a COMPOUND whose template has the same name.</summary>
    private const string RoomScriptText = """
        duration = 5
        entities = {
            { entity_name = "Greeting", type = SOUND, template_name = "ol_base_sound" },
            { entity_name = "Hidden", type = SOUND, template_name = "ol_base_sound" },
            { entity_name = "Hidden", type = SOUND, template_name = "ol_no_file" },
            { entity_name = "Prop", type = COMPOUND, template_name = "ol_base_sound", userprops = { category = "solar" } }
        }
        events = {}
        """;

    private static readonly SectionRef BaseSound = new(SoundsPath, new SectionIdentity("Sound", "ol_base_sound"));

    private static TestWorkspace Workspace()
    {
        var ws = AgentItemToolVoiceTests.Workspace();
        ws.WriteBase(RoomScript, RoomScriptText);
        return ws;
    }

    private static void Run(EditSession session, EditPlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    private static AudioItemPageView Sound(EditSession session, SectionRef section) =>
        Assert.IsType<AudioItemPageView>(AudioItemViews.Sound(session, section));

    /// <summary>The sound <c>act_hello</c> of the active mod: half a second of a tone, with a transcript. Returns its
    /// <c>[Sound]</c>.</summary>
    private static SectionRef NewSound(TestWorkspace ws, EditSession session)
    {
        var plan = VoiceCommands.CreateSound(session, "act_hello",
            AudioSource.Of("tone.wav", File.ReadAllBytes(VoicePageTests.ToneFile(ws))), "Hello there.",
            LineSource.Recorded);
        Run(session, plan);
        return plan.SelectAfter!;
    }

    /// <summary>A sound of the base game shows its fields and its audio. A mod cannot rename or delete it, but a patch
    /// can change its volume and its volume type, as <c>set_fields</c> can. Each edit is one undo step.</summary>
    [Fact]
    public void ASoundOfTheBaseGameTakesAVolumeAndAVolumeTypeButNoRename()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var view = Sound(session, BaseSound);

        Assert.True(view.IsSound);
        Assert.Equal(("ol_base_sound", null, null, null), (view.Name, view.Voice, view.Attenuation, view.Type));
        Assert.Equal("Sound effect", SoundPage.TypeText(view.Type));
        Assert.Equal("A mod cannot rename or delete a sound of the base game.", view.LockReason);
        Assert.Empty(SteLint.Problems(view.LockReason!));
        Assert.Null(view.FieldLock);
        Assert.Equal(LineAudioState.Ok, view.Audio.State);
        Assert.NotNull(view.Audio.Wav);
        Assert.Equal("Act_PlaySoundEffect", Assert.Single(view.MissionUsers).Key);
        Assert.False(VoiceCommands.RenameItem(session, BaseSound, "ol_other_sound").CanRun);
        Assert.False(VoiceCommands.DeleteItem(session, BaseSound).CanRun);

        var volume = VoiceCommands.SetVolume(session, BaseSound, -3);
        Assert.Equal("Set volume of ol_base_sound", volume.Label);
        Run(session, volume);
        Assert.Equal(-3, Sound(session, BaseSound).Attenuation);

        var type = VoiceCommands.SetVolumeType(session, BaseSound, AudioItemViews.VoiceType);
        Assert.Equal("Set volume type of ol_base_sound", type.Label);
        Run(session, type);
        Assert.Equal(("voice", "Voice"), (Sound(session, BaseSound).Type, SoundPage.TypeText("voice")));

        session.Undo();
        Assert.Null(Sound(session, BaseSound).Type);
        session.Undo();
        Assert.Null(Sound(session, BaseSound).Attenuation);
    }

    /// <summary>A sound of the active mod takes each edit of the page: the volume, the volume type, the rename and the
    /// delete. Its transcript and its source come from <c>audio\lines.json</c>.</summary>
    [Fact]
    public void ASoundOfTheModTakesTheVolumeTheTypeTheRenameAndTheDelete()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = NewSound(ws, session);

        var view = Sound(session, section);
        Assert.True(view.CanEdit);
        Assert.Equal(("act_hello", 0, "voice"), (view.Name, view.Attenuation, view.Type));
        Assert.Equal(("Hello there.", LineSourceKind.Recorded), (view.Transcript, view.Source));
        Assert.Equal(LineAudioState.Unsaved, view.Audio.State);
        Assert.Equal(0.5, view.Audio.Measure().Seconds!.Value, 2);

        Run(session, VoiceCommands.SetVolume(session, section, -9));
        Run(session, VoiceCommands.SetVolumeType(session, section, AudioItemViews.EffectType));
        Assert.Equal((-9, "normal"), (Sound(session, section).Attenuation, Sound(session, section).Type));

        var rename = VoiceCommands.RenameItem(session, section, "act_hi");
        Run(session, rename);
        var renamed = Sound(session, rename.SelectAfter!);
        Assert.Equal(("act_hi", -9, "Hello there."), (renamed.Name, renamed.Attenuation, renamed.Transcript));
        Assert.Equal(LineAudioState.Unsaved, renamed.Audio.State);

        var delete = VoiceCommands.DeleteItem(session, rename.SelectAfter!);
        Assert.False(delete.NeedsConfirmation);
        Run(session, delete);
        Assert.Null(AudioItemViews.Sound(session, rename.SelectAfter!));
        session.Undo();
        Assert.Equal("act_hi", Sound(session, rename.SelectAfter!).Name);
    }

    /// <summary>The section "Cutscenes" lists each SOUND entity that plays the sound. A hidden entity and a COMPOUND with
    /// the same template do not count.</summary>
    /// <summary>"Used by" of a sound lists the INI lines that name it, for example the open sound of a solar
    /// archetype.</summary>
    [Fact]
    public void UsedByListsTheIniLinesThatNameTheSound()
    {
        using var ws = Workspace();
        File.AppendAllText(Path.Combine(ws.Base, ListWorkspace.SolarPath),
            "\n[Solar]\nnickname = ol_sound_door\nopen_sound = ol_base_sound\n");
        var session = ws.Session("act");

        var user = Assert.Single(Sound(session, BaseSound).IniUsers);

        Assert.Equal(("open_sound", "ol_sound_door"), (user.Key, user.Section.Id.Key));
        Assert.Empty(Sound(session, new SectionRef(SoundsPath, new SectionIdentity("Sound", "ol_no_file"))).IniUsers);
    }

    [Fact]
    public void TheCutscenesOfASoundAreItsSoundEntities()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        // The call waits for the word index of the cutscenes.
        session.StoryMentions("ol_base_sound");

        var uses = AudioItemViews.CutscenesOf(session, "ol_base_sound");

        var use = Assert.Single(uses!);
        Assert.Equal(("Greeting", ThnElementKind.Entity), (use.Name, use.Entity.Kind));
        Assert.Equal(RoomScript, use.Path, ignoreCase: true);
        // The later entity with the name Hidden plays the other sound.
        Assert.Equal("Hidden", Assert.Single(AudioItemViews.CutscenesOf(session, "ol_no_file")!).Name);
        Assert.Empty(AudioItemViews.CutscenesOf(session, "ol_other_sound")!);
    }

    /// <summary>Of two <c>[Sound]</c> sections with one nickname, the list of the sounds keeps one. The other has the
    /// note of the page and no view.</summary>
    [Fact]
    public void ARepeatedSoundHasANoteAndNoView()
    {
        using var ws = Workspace();
        ws.WriteBase(SoundsPath, """
            [Sound]
            nickname = ol_base_sound
            file = audio\ol_base_sound.wav
            [Sound]
            nickname = ol_base_sound
            file = audio\ol_no_file.wav
            """);
        var session = ws.Session("act");
        var sections = session.WorkingSections(SoundsPath)!;
        var kept = session.Lists.List("sound")!.Find("ol_base_sound")!.Section!;
        var repeated = new[] { 0, 1 }.Select(i => new SectionRef(SoundsPath, SectionIdentity.Of(sections, i)))
            .Single(s => !s.Equals(kept));

        Assert.True(SoundPage.Shows(session, repeated));
        Assert.False(CommLinePage.Shows(session, repeated));
        Assert.Null(AudioItemViews.Sound(session, repeated));
        var note = AudioItemViews.NoPageReason(session, repeated);
        Assert.Equal("Another [Sound] has the nickname ol_base_sound, and the game keeps that sound. A cutscene does not " +
                     "play this one.", note);
        Assert.Empty(SteLint.Problems(note));
        Assert.NotNull(AudioItemViews.Sound(session, kept));
    }

    [Theory]
    [InlineData(null, "Sound effect")]
    [InlineData("normal", "Sound effect")]
    [InlineData("voice", "Voice")]
    [InlineData("music", "Music")]
    public void TheVolumeTypeHasAPlainName(string? type, string text) => Assert.Equal(text, SoundPage.TypeText(type));

    [Fact]
    public void TheHelpTextsAndTooltipsOfThePageAreSimpleEnglish()
    {
        Assert.Empty(SteLint.Problems(SoundPage.SoundHelp.WhatItIs));
        Assert.Empty(SteLint.Problems(SoundPage.SoundHelp.WhatItWrites));
        foreach (var text in new[]
                 {
                     SoundPage.SoundTranscriptTip, SoundPage.TranscriptReadOnly, SoundPage.SoundVolumeTip,
                     SoundPage.TypeTip, SoundPage.CutsceneTip, SoundPage.NoDataTip,
                 })
        {
            Assert.Empty(SteLint.Problems(text));
        }

        Assert.Equal(["Voice", "Sound effect"], SoundPage.TypeChoices.Select(c => c.Label));
    }
}
