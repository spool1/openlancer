using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Agent;

namespace OpenLancer.Studio.Commands;

/// <summary>A SOUND entity of a cutscene that plays a sound: its template is the nickname of the sound.</summary>
/// <param name="Path">The install path of the cutscene.</param>
/// <param name="Name">The entity name, or null.</param>
internal sealed record SoundCutsceneUse(string Path, ThnRef Entity, string? Name);

/// <summary>The facts of the page of a comm line or of a sound of a sounds file (section F.1 of the dialogue
/// design).</summary>
/// <param name="IsSound">True for a sound of a sounds file, false for a comm line of a voice.</param>
/// <param name="Name">The name of the comm line or the nickname of the sound.</param>
/// <param name="Section">The <c>[Sound]</c> of the line or of the sound.</param>
/// <param name="LockReason">Why the active mod cannot rename or delete the item, or null. For a comm line, it also
/// locks the transcript and the volume (see <see cref="VoicePlans.LineLockReason"/> and
/// <see cref="VoicePlans.SoundLockReason"/>).</param>
/// <param name="FieldLock">Why the volume and the volume type of a sound cannot change, or null. These rows use the
/// plan of <c>set_fields</c>, so a patch can change them also for a sound of a lower layer. For a comm line, it is the
/// lock reason.</param>
/// <param name="Voice">The nickname of the voice of a comm line, or null for a sound.</param>
/// <param name="VoiceSection">The <c>[Voice]</c> that defines the voice of a comm line, or null.</param>
/// <param name="Attenuation">The volume in dB, or null without a whole number.</param>
/// <param name="Type">The value of the <c>type</c> line of a sound in lower case, or null for a comm line and for a
/// sound without the line.</param>
/// <param name="Audio">The audio as the game finds it, with its bytes, its transcript and its source.
/// <see cref="ItemAudio.Measure"/> decodes it. Call it on a thread of its own.</param>
/// <param name="IniUsers">The lines of the INI files that name the sound. A comm line has none.</param>
/// <param name="MissionUsers">The lines of the mission scripts that name the comm line with its voice, or the
/// sound.</param>
internal sealed record AudioItemPageView(bool IsSound, string Name, SectionRef Section, string? LockReason,
    string? FieldLock, string? Voice, SectionRef? VoiceSection, int? Attenuation, string? Type, ItemAudio Audio,
    IReadOnlyList<ListReference> IniUsers, IReadOnlyList<MissionNameUse> MissionUsers)
{
    /// <summary>True when the active mod can rename and delete the item.</summary>
    public bool CanEdit => LockReason == null;

    /// <summary>What the line or the sound says, from <c>audio\lines.json</c> of the active mod, or null.</summary>
    public string? Transcript => Audio.Transcript;

    /// <summary>How the audio was made, or null when <c>audio\lines.json</c> of the active mod does not tell it.</summary>
    public LineSourceKind? Source => VoiceTools.KindOf(Audio.Source);

    /// <summary>The speech service and its voice, or null.</summary>
    public string? SpeechService => Audio.Source?.SpeechService;
}

/// <summary>A sound of W for the Cutscene preview (section F.1 of the dialogue design).</summary>
/// <param name="Wav">The bytes of the file of the sound in W, or null when W has no file that OpenLancer can
/// read.</param>
/// <param name="Type">The value of the <c>type</c> line, or null without the line.</param>
internal sealed record StagedSound(byte[]? Wav, string? Type);

/// <summary>
/// The read side of the pages of a comm line and of a sound (content phase C9): the facts of the item from W, so the
/// pages show each edit before the save. The edits of the pages go through <see cref="VoiceCommands"/>.
/// </summary>
internal static class AudioItemViews
{
    /// <summary>The value of the <c>type</c> line of a sound that plays at the voice volume of the game options.</summary>
    public const string VoiceType = "voice";

    /// <summary>The value of the <c>type</c> line of a sound that plays at the sound effect volume of the game
    /// options.</summary>
    public const string EffectType = "normal";

    /// <summary>The most characters of a transcript.</summary>
    public const int MaxTranscript = AudioLines.MaxTranscriptLength;

    /// <summary>The lowest volume of a line or a sound in dB. The highest is 0.</summary>
    public const int MinVolume = VoicePlans.MinAttenuation;

    private const string AttenuationKey = "attenuation";
    private const string TypeKey = "type";
    private const string SoundType = "Sound";
    private const string SoundList = "sound";

    private static readonly IReadOnlySet<ThnItemKind> SoundKinds = new HashSet<ThnItemKind> { ThnItemKind.Sound };

    /// <summary>True for a <c>[Sound]</c> of a voices file. Such a section has the comm line page.</summary>
    public static bool IsVoicesSound(EditSession session, SectionRef section) =>
        section.Id.Type.Equals(SoundType, StringComparison.OrdinalIgnoreCase) && session.IsVoicesFile(section.Path);

    /// <summary>True for a <c>[Sound]</c> of a sounds file. Such a section has the sound page.</summary>
    public static bool IsSoundsSound(EditSession session, SectionRef section) => ItemAudio.IsSound(session, section);

    /// <summary>The facts of the page of a <c>[Sound]</c> that the game keeps as a comm line, or null for another
    /// section (see <see cref="NoPageReason"/>). The view reads the bank and the mission scripts, so make it once for
    /// each change of W.</summary>
    public static AudioItemPageView? Line(EditSession session, SectionRef section)
    {
        if (session.Voices.LineAt(section) is not ({ } voice, { } line) || ItemAudio.Of(session, section) is not { } audio)
            return null;
        var references = session.Missions.References;
        var locked = VoicePlans.LineLockReason(session, voice, line);
        return new AudioItemPageView(false, line.Name, section, locked, locked, voice.Nickname, voice.Section,
            line.Attenuation, null, audio, [],
            references.Uses(MissionReferences.CommLineKinds, line.Name, references.OfVoice(voice.Nickname)));
    }

    /// <summary>The facts of the page of a <c>[Sound]</c> of a sounds file that the list of the sounds keeps, or null
    /// for another section (see <see cref="NoPageReason"/>). The view reads the mission scripts, so make it once for
    /// each change of W.</summary>
    public static AudioItemPageView? Sound(EditSession session, SectionRef section)
    {
        if (VoicePlans.ItemAt(session, section) is not { Kind: VoiceItemKind.Sound } item ||
            session.Get(section) is not { } view || ItemAudio.Of(session, section) is not { } audio)
            return null;
        var fieldLock = FieldBinding.Create(session, section, view, AttenuationKey).ReadOnlyReason ??
                        FieldBinding.Create(session, section, view, TypeKey).ReadOnlyReason;
        var attenuation = int.TryParse(Value(view, AttenuationKey), NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var volume)
            ? volume
            : (int?)null;
        return new AudioItemPageView(true, item.Name, section, VoicePlans.SoundLockReason(session, item.Name),
            fieldLock, null, null, attenuation, Value(view, TypeKey)?.ToLowerInvariant(), audio,
            session.Lists.ReferencesTo(SoundList, item.Name),
            session.Missions.References.Uses(MissionReferences.SoundKinds, item.Name));
    }

    /// <summary>Why a <c>[Sound]</c> of a voices file or of a sounds file has no page. The page then shows only the
    /// keys of the section with this note.</summary>
    public static string NoPageReason(EditSession session, SectionRef section)
    {
        if (!IsVoicesSound(session, section))
        {
            return section.Id.Key is { Length: > 0 } key
                ? $"Another [Sound] has the nickname {key}, and the game keeps that sound. A cutscene does not play " +
                  "this one."
                : "This [Sound] has no nickname, so no cutscene can find it.";
        }
        return session.Voices.Drops.FirstOrDefault(d => d.Section.Equals(section)) switch
        {
            { Kind: VoiceDropKind.RepeatedLine } drop => $"An earlier comm line of the voice has the name {drop.Name}. " +
                                                         "The game keeps only the first line of a name.",
            { Kind: VoiceDropKind.NoVoice } => "No [Voice] comes before this [Sound], so the game finds no voice for it.",
            _ => "The game keeps no comm line for this [Sound]. The note of the [Voice] before it tells why.",
        };
    }

    /// <summary>
    /// The sound of W with a nickname, as the list of the sounds keeps it, or null when W has no such sound. The
    /// Cutscene preview plays it when the loaded game data does not have the sound, for example a new sound of the
    /// agent before the save.
    /// </summary>
    public static StagedSound? Staged(EditSession session, string nickname)
    {
        if (session.Lists.List(SoundList)?.Find(nickname) is not { Section: { } section } ||
            !ItemAudio.IsSound(session, section) || session.Get(section) is not { } view)
            return null;
        // The preview needs only the file of W and the type line, so a cue start reads no saved file.
        var wav = ItemAudio.SoundFileOf(session, view) is { } path
            ? VoiceTools.AudioOfLines.Read(session.AssetBytes, path)
            : null;
        return new StagedSound(wav, Value(view, TypeKey));
    }

    /// <summary>
    /// The SOUND entities of the cutscenes of W that play a sound, also in a cutscene that the editor cannot change. Null
    /// while the word index of the cutscenes is not ready. The call then starts the index, so a later call gives the
    /// entities.
    /// </summary>
    public static IReadOnlyList<SoundCutsceneUse>? CutscenesOf(EditSession session, string sound)
    {
        if (!session.StoryMentionsReady)
        {
            session.StartStoryMentions();
            return null;
        }
        return ItemEdits.TemplateEntities(session, SoundKinds, sound).Select(e =>
        {
            var entity = e.Document.Working.Entities[e.Index];
            return new SoundCutsceneUse(e.Document.Path, new ThnRef(e.Document.Path, ThnElementKind.Entity, entity.Id),
                ThnScriptModel.NameOf(entity.Table));
        }).ToList();
    }

    /// <summary>The first value of the first line of a key, without the spaces around it, or null.</summary>
    private static string? Value(SectionView view, string key) =>
        view.Lines(key).Select(l => l.Values.Count > 0 ? l.Values[0].ToString()?.Trim() : null).FirstOrDefault();
}
