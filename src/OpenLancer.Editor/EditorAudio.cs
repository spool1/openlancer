using System;
using System.IO;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Media;
using LibreLancer.Sounds;
using OpenLancer.Editor.Logs;
using OpenLancer.Data.Editing;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor;

/// <summary>Where the Play button of a comm line gets its audio (section F.1 of the dialogue design).</summary>
internal enum LinePlaySource
{
    /// <summary>The line has no audio that the game can play, so Play is off.</summary>
    None,

    /// <summary>The bytes of the line in W, for example a line that an agent added and the user did not save.</summary>
    Staged,

    /// <summary>The bytes of the loose file of a line of a voice without a bank, as the retail games play it. The
    /// engine plays a comm line only from the bank, so the editor plays the bytes of W.</summary>
    LooseFile,

    /// <summary>The loaded game data, through the sound manager of the engine, as the game plays the line.</summary>
    Loaded,
}

/// <summary>
/// The audio of the editor window: one engine audio manager for the window, made at the first use, which the Cutscene
/// preview shares. The Play button of a comm line plays one line at a time. A line of W that the session did not save
/// plays from its bytes in memory, so the user hears an agent line before the save. A loose file plays from its bytes
/// too, as the retail games play it. A saved line of a bank plays from the loaded game data, as the game plays it. The
/// engine disables sound when the machine has no audio device.
/// </summary>
/// <remarks>The editor plays the bytes with the public audio API of the engine: a sound from a stream and an instance of
/// the audio manager. So the editor needs no engine change.</remarks>
internal sealed class EditorAudio(IUIThread ui, ConsoleLog log) : IDisposable
{
    /// <summary>The source of the Console lines of the Play buttons.</summary>
    public const string Source = "Audio";

    private AudioManager? audio;
    /// <summary>The load of the game data that the saved lines play from, and its sound manager, which the first
    /// play of that load makes.</summary>
    private GameDataManager? data;

    private SoundManager? sounds;
    private SoundInstance? playing;

    /// <summary>True while the sound that plays comes from the sound manager of <see cref="data"/>.</summary>
    private bool playingLoaded;

    /// <summary>The item of the line or the sound that plays now, or null.</summary>
    private object? playingItem;

    /// <summary>The comm lines of W with their audio for the revision of W that made them, or null.</summary>
    private MissionAudio? commLines;

    /// <summary>The audio manager of the window. The first use makes it.</summary>
    public AudioManager Manager => audio ??= new AudioManager(ui);

    /// <summary>The lengths of the audio of the comm lines of the mission studio.</summary>
    public AudioLengths Lengths { get; } = new();

    /// <summary>The comm lines of W with their audio, for the rows of the mission studio and the pickers (see
    /// <see cref="MissionAudio"/>). A new revision of W makes new facts.</summary>
    public MissionAudio CommLines(EditSession session) =>
        commLines is { } known && known.Fits(session) ? known : commLines = new MissionAudio(session);

    /// <summary>
    /// The source of the Play button of a comm line. A line without audio that the game can play has none. A line that
    /// the session did not save plays its bytes of W. A loose file plays its bytes of W, because the engine plays a comm
    /// line only from the bank. A saved line of a bank plays from the loaded game data when that data has the line and
    /// no load runs. Else the bytes of W play, for example after a save while the data loads again.
    /// </summary>
    /// <param name="state">The audio of the line in W.</param>
    /// <param name="loaded">True when the loaded game data has the line and no load of the game data runs.</param>
    public static LinePlaySource SourceOf(LineAudioState state, bool loaded) => state switch
    {
        LineAudioState.Missing or LineAudioState.Unreadable => LinePlaySource.None,
        LineAudioState.Unsaved => LinePlaySource.Staged,
        LineAudioState.LooseFile => LinePlaySource.LooseFile,
        _ => loaded ? LinePlaySource.Loaded : LinePlaySource.Staged,
    };

    /// <summary>True when the loaded game data has a comm line of a voice.</summary>
    public static bool HasLine(GameDataManager? gameData, string voice, string line) =>
        gameData?.Items.Voices.Get(voice) is { } loaded && loaded.LinesByHash.ContainsKey(FLHash.CreateID(line));

    /// <summary>The load of the game data whose sound manager plays the saved lines, or null.</summary>
    internal GameDataManager? Data => data;

    /// <summary>True while the line or the sound of an item plays.</summary>
    public bool IsPlaying(object item) => playing is { Playing: true } && Equals(playingItem, item);

    /// <summary>Plays the WAV bytes of a line or a sound of W. The sound that plays stops first.</summary>
    /// <param name="item">The item of the line or the sound, for <see cref="IsPlaying"/>.</param>
    /// <param name="attenuation">The volume in dB, from the line or the sound.</param>
    public void PlayBytes(object item, byte[] wav, float attenuation)
    {
        Stop();
        if (Decode(wav, Source) is not { } sound)
        {
            return;
        }

        var instance = Manager.CreateInstance(sound, SoundCategory.Voice);
        instance.OnStop = sound.Dispose;
        Start(item, instance, attenuation, false);
    }

    /// <summary>
    /// Decodes the WAV bytes of a line or a sound of W for an instance of <see cref="Manager"/>, or gives null with a
    /// warning in the Console when the engine cannot read them. The caller disposes the data, for example when the
    /// instance stops. The decode needs no audio device.
    /// </summary>
    /// <param name="source">The source of the Console line.</param>
    public SoundData? Decode(byte[] wav, string source)
    {
        var sound = new SoundData();
        try
        {
            sound.LoadStream(new MemoryStream(wav, false));
            return sound;
        }
        catch (Exception e)
        {
            sound.Dispose();
            log.Add(ConsoleSeverity.Warning, source, $"The editor cannot play the audio: {e.Message.TrimEnd('.')}.");
            return null;
        }
    }

    /// <summary>Plays a comm line of the loaded game data with the sound manager of the engine. The sound that plays
    /// stops first.</summary>
    /// <param name="item">The item of the line, for <see cref="IsPlaying"/>.</param>
    public void PlayLoaded(object item, GameDataManager gameData, string voice, string line, float attenuation)
    {
        Stop();
        Use(gameData);
        sounds ??= new SoundManager(gameData, Manager, ui);
        if (sounds.GetInstance(voice, line) is { } instance)
        {
            Start(item, instance, attenuation, true);
        }
        else
        {
            log.Add(ConsoleSeverity.Warning, Source, $"The game data has no audio for the comm line {line}.");
        }
    }

    /// <summary>
    /// Uses a load of the game data for the saved lines. Another load stops a line of the old load and disposes its
    /// sound manager, so that the old data and its sounds do not stay in memory. Call it when the game data loads
    /// again. Null forgets the game data.
    /// </summary>
    public void Use(GameDataManager? gameData)
    {
        if (ReferenceEquals(data, gameData))
        {
            return;
        }

        if (playingLoaded)
        {
            Stop();
        }

        sounds?.Dispose();
        (data, sounds) = (gameData, null);
    }

    /// <summary>Stops the line or the sound that plays.</summary>
    public void Stop()
    {
        playing?.Stop();
        (playing, playingItem, playingLoaded) = (null, null, false);
    }

    /// <summary>Stops the sound and forgets the sound manager of the game data. Call it when the profile
    /// closes.</summary>
    public void Reset()
    {
        Stop();
        Use(null);
        commLines = null;
        Lengths.Reset();
    }

    /// <summary>Disposes the sound manager and the audio manager of the window.</summary>
    public void Dispose()
    {
        Reset();
        audio?.Dispose();
        audio = null;
    }

    private void Start(object item, SoundInstance instance, float attenuation, bool loaded)
    {
        instance.Play();
        instance.SetAttenuation(attenuation);
        (playing, playingItem, playingLoaded) = (instance, item, loaded);
    }
}
