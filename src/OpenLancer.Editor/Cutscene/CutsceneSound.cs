using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.Schema.Audio;
using LibreLancer.Media;
using LibreLancer.Sounds;
using OpenLancer.Editor.Logs;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Cutscene;

/// <summary>
/// The sounds and the voice lines of one load of the game data, as the preview looks for them before it gives a name to
/// the engine (section 5.3 of the M8b design). A name that the data does not have gives one warning, and the engine
/// never gets it. Else the engine writes a warning at each start (GameDataManager.cs:239-250). An entry whose file is
/// <c>audio\null.wav</c> is silent without a warning, as in the engine (SoundManager.cs:193-197).
/// A sound that W has and the loaded game data does not have plays the file of W. So the preview plays a new sound of
/// the mod before the save (section F.1 of the dialogue design).
/// </summary>
/// <param name="entry">Null when the audio data has no entry with a name, true for a silent entry, else false.</param>
/// <param name="voiceLine">True when the voice data has a voice with a line, and the voice has its file.</param>
/// <param name="voiceWithLine">The first voice of the voice data that has a line, or null.</param>
/// <param name="staged">The sound of W with a name, or null when W has no such sound.</param>
/// <param name="log">Writes a line for the Console: a warning, or an information line.</param>
internal sealed class SoundCatalog(Func<string, bool?> entry, Func<string, string, bool> voiceLine,
    Func<string, string?> voiceWithLine, Func<string, StagedSound?> staged, Action<ConsoleSeverity, string> log)
{
    private const string NullFile = "audio/null.wav";

    // The names that a warning or an information line already gave. A sound of W without a readable file has its own
    // set, so its warning does not hide the warning of a name that the data and W do not have.
    private readonly HashSet<string> warned = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> warnedStaged = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> told = new(StringComparer.OrdinalIgnoreCase);

    // The sounds of W whose file the editor could not decode, with that file.
    private readonly Dictionary<string, byte[]> undecoded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The catalog of a load of the game data: its audio entries, and its voices with their lines and
    /// files.</summary>
    /// <param name="staged">The sound of W with a name, or null.</param>
    public static SoundCatalog Of(GameDataManager data, Func<string, StagedSound?> staged,
        Action<ConsoleSeverity, string> log)
    {
        var entries = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in data.AllSounds)
        {
            entries[entry.Nickname] =
                entry.File?.Replace('\\', '/').Equals(NullFile, StringComparison.OrdinalIgnoreCase) == true;
        }

        return new SoundCatalog(name => entries.TryGetValue(name, out var silent) ? silent : null,
            (voice, line) => data.Items.Voices.Get(voice) is { } found &&
                             found.LinesByHash.ContainsKey(FLHash.CreateID(line)) &&
                             data.GetVoicePath(voice) is { } path && data.VFS.FileExists(path),
            line => data.Items.Voices.FirstOrDefault(v => v.LinesByHash.ContainsKey(FLHash.CreateID(line)))?.Nickname,
            staged, log);
    }

    /// <summary>
    /// What a cue plays when the engine or the file of a sound of W can play it, or null: for a name that the data and W
    /// do not have, with one warning for each name, and for a silent entry. The first play of a voice line tells which
    /// voice the preview took, and the first play of a sound of W tells that the preview plays its file.
    /// </summary>
    /// <param name="scene">The voice and the actor of a scene object, or null.</param>
    public SoundSource? Playable(SoundCue cue, Func<string, (string? Voice, string? Actor)?> scene)
    {
        var source = TimelineAudio.SourceOf(cue, scene, voiceWithLine);
        var found = source.Voice == null ? entry(source.Name) : voiceLine(source.Voice, source.Name) ? false : null;
        if (found == null && source.Voice == null && staged(source.Name) is { } sound)
        {
            return Staged(source, sound);
        }

        if (found == null)
        {
            if (warned.Add(source.Text))
            {
                log(ConsoleSeverity.Warning, $"The game data has no sound {source.Text}.");
            }

            return null;
        }

        if (found == true)
        {
            // A silent entry.
            return null;
        }

        if (source.Rule != null && told.Add($"{cue.Sound} {source.Voice}"))
        {
            log(ConsoleSeverity.Info, $"The preview plays {cue.Sound} with the voice {source.Voice}: {source.Rule}.");
        }

        return source;
    }

    /// <summary>The source of a sound of W that the loaded game data does not have, or null with one warning when W has
    /// no file of the sound that the editor can read.</summary>
    private SoundSource? Staged(SoundSource source, StagedSound sound)
    {
        if (sound.Wav == null)
        {
            if (warnedStaged.Add(source.Name))
            {
                log(ConsoleSeverity.Warning, $"The sound {source.Name} of the mod has no audio file that the editor can read.");
            }

            return null;
        }

        // The key of a voice line has a space, so the name of a sound does not match it.
        if (told.Add(source.Name))
        {
            log(ConsoleSeverity.Info, $"The preview plays the sound {source.Name} from the file of the mod, because the " +
                                      "loaded game data does not have it yet.");
        }

        return source with { Staged = sound };
    }

    /// <summary>True when the editor could not decode this file of a sound of W before, in this load of the game data.
    /// The preview then does not decode it again, so the Console shows its warning one time. Another file of the sound
    /// decodes again.</summary>
    public bool Undecodable(string name, byte[] wav) =>
        undecoded.TryGetValue(name, out var failed) && failed.AsSpan().SequenceEqual(wav);

    /// <summary>Keeps the file of a sound of W that the editor could not decode (see <see cref="Undecodable"/>).</summary>
    public void FailedToDecode(string name, byte[] wav) => undecoded[name] = wav;

    /// <summary>The sounds of the cues to decode before the first play: each sound that the data has, that is not
    /// silent, and that is not a voice line. A voice line decodes at its first start.</summary>
    public IEnumerable<string> Preloads(IEnumerable<SoundCue> cues, Func<string, (string? Voice, string? Actor)?> scene) =>
        cues.Select(c => TimelineAudio.SourceOf(c, scene, voiceWithLine))
            .Where(s => s.Voice == null && entry(s.Name) == false)
            .Select(s => s.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// The engine output of the sound of the preview (section 5.3 of the M8b design): the <see cref="AudioManager"/> of the
/// editor window (see <see cref="EditorAudio.Manager"/>), and one <see cref="SoundManager"/> for each load of the game
/// data, as LancerEdit has them. A sound of W that the loaded game data does not have plays its file of W through the
/// same audio manager, with no engine change. The engine disables sound when the machine has no audio device.
/// </summary>
/// <remarks>A new load of the game data gets a new sound manager. The cache of a manager keeps the decoded sounds and
/// voice files of its data, so a manager of the old data would play the old sound of a changed <c>[Sound]</c> entry
/// (SoundManager.cs:35, :49).</remarks>
internal sealed class CutsceneSound(EditorWindow window) : ISoundOutput, IDisposable
{
    /// <summary>The source of the Console lines of the sound.</summary>
    public const string Source = "Sound";

    private GameDataManager? data;
    private SoundManager? manager;
    private SoundCatalog? catalog;

    // The sound of the Preview row of the Inspector, or null.
    private SoundInstance? single;

    /// <summary>Gives the voice and the actor of a scene object of the visible player, or null.</summary>
    public Func<string, (string? Voice, string? Actor)?> Scene { get; set; } = _ => null;

    /// <summary>
    /// Uses the sounds of a load of the game data. A new load disposes the manager of the old load and makes a new one.
    /// Stop each cue of the old load first (<see cref="TimelineAudio.StopAll"/>). Null disposes the manager.
    /// </summary>
    public void Use(GameDataManager? gameData)
    {
        if (ReferenceEquals(data, gameData))
        {
            return;
        }

        StopSingle();
        manager?.Dispose();
        (manager, catalog, data) = (null, null, gameData);
        if (gameData == null)
        {
            return;
        }

        manager = new SoundManager(gameData, window.Audio.Manager, window);
        catalog = SoundCatalog.Of(gameData, Staged, (severity, message) => window.Log.Add(severity, Source, message));
    }

    /// <summary>Starts the decode of each sound of the cues that is not a voice line, so that the first play does not
    /// wait for it (SoundManager.cs:146-159).</summary>
    public void Preload(IEnumerable<SoundCue> cues)
    {
        if (manager == null || catalog == null)
        {
            return;
        }

        foreach (var name in catalog.Preloads(cues, Scene))
        {
            manager.LoadSound(name);
        }
    }

    public object? Start(SoundCue cue, double offset, float pitch)
    {
        if (Instance(cue, offset) is not ({ } instance, var at))
        {
            return null;
        }

        instance.SetPitch(pitch);
        instance.Play(cue.Loop, at);
        // The level that the game gives the sound from its first update on (ThnSound.cs:37).
        instance.SetAttenuation(cue.Attenuation);
        return instance;
    }

    public void SetPitch(object handle, float pitch) => ((SoundInstance)handle).SetPitch(pitch);

    public void Stop(object handle) => ((SoundInstance)handle).Stop();

    /// <summary>Plays the sound of a SOUND entity once from its start, with the voice rule, for the Preview row of the
    /// Inspector. A sound that plays from this row stops first.</summary>
    public void PlayOnce(SoundCue cue)
    {
        StopSingle();
        if (Instance(cue, null) is ({ } instance, _))
        {
            instance.Play(false, 0);
            instance.SetAttenuation(cue.Attenuation);
            single = instance;
        }
    }

    /// <summary>Stops the sound of the Preview row.</summary>
    public void StopSingle()
    {
        single?.Stop();
        single = null;
    }

    /// <summary>Disposes the sound manager. The audio manager of the window stays (see <see cref="EditorAudio"/>).</summary>
    public void Dispose() => Use(null);

    /// <summary>The category of the audio manager for the <c>type</c> of a sound, as the engine picks it
    /// (SoundManager.cs:263-279). A type that the engine does not know plays as a sound effect.</summary>
    internal static SoundCategory CategoryOf(string? type) =>
        Enum.TryParse<AudioType>(type?.Trim(), true, out var parsed)
            ? parsed switch
            {
                AudioType.Ambience => SoundCategory.Ambience,
                AudioType.Interface => SoundCategory.Interface,
                AudioType.Voice => SoundCategory.Voice,
                _ => SoundCategory.Sfx,
            }
            : SoundCategory.Sfx;

    /// <summary>The sound of W with a name, for a sound that the loaded game data does not have.</summary>
    private StagedSound? Staged(string name) =>
        window.Session?.Edits is { } edits ? AudioItemViews.Staged(edits, name) : null;

    /// <summary>
    /// A new sound instance of a cue with its offset in the data, or null. The engine plays a sound of the loaded game
    /// data. A sound of W plays its file of W through the audio manager of the window: the data of the instance is its
    /// own, and the stop of the instance frees it. An offset past the end of a sound that does not loop gives null (see
    /// <see cref="TimelineAudio.OffsetIn"/>).
    /// </summary>
    /// <param name="offset">The offset in seconds, or null to play from the start.</param>
    private (SoundInstance Instance, float At)? Instance(SoundCue cue, double? offset)
    {
        if (manager == null || catalog?.Playable(cue, Scene) is not { } source)
        {
            return null;
        }

        if (source.Staged is not { Wav: { } wav } staged)
        {
            return manager.GetInstance(source.Voice, source.Name, cue.Attenuation, -1, -1, null) is { } instance &&
                   At(instance.Length) is { } at
                ? (instance, at)
                : null;
        }

        if (catalog.Undecodable(source.Name, wav))
        {
            return null;
        }

        if (window.Audio.Decode(wav, Source) is not { } data)
        {
            catalog.FailedToDecode(source.Name, wav);
            return null;
        }

        // Only the stop of an instance that plays frees its data.
        if (At(data.Duration) is not { } start)
        {
            data.Dispose();
            return null;
        }

        var made = window.Audio.Manager.CreateInstance(data, CategoryOf(staged.Type));
        made.OnStop = data.Dispose;
        return (made, start);

        float? At(double length) => offset is { } time ? (float?)TimelineAudio.OffsetIn(time, length, cue.Loop) : 0;
    }
}
