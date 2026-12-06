using System;
using System.IO;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Runtime.Audio;

namespace OpenLancer.Studio.Agent;

/// <summary>The audio of a comm line or a sound (tool <c>get_item</c>).</summary>
/// <param name="State">The audio as the game finds it. A sound gives <c>ok</c>, <c>missing</c>, <c>unreadable</c> or
/// <c>unsaved</c>.</param>
/// <param name="Seconds">The length of the audio, or null without audio that OpenLancer can read. The same holds for
/// each number after it.</param>
/// <param name="SampleRate">The sample rate in Hz.</param>
/// <param name="Format">The container and the codec, for example <c>wav</c> or <c>wav_mp3</c>.</param>
/// <param name="PeakDb">The highest sample in dB of full scale.</param>
/// <param name="RmsDb">The RMS level of all samples in dB of full scale.</param>
/// <param name="Clipped">True when the audio has a run of samples at full scale, a sign of distortion.</param>
/// <param name="LeadingSilenceMs">The milliseconds of silence before the sound starts.</param>
/// <param name="Transcript">What the line or the sound says, or null.</param>
/// <param name="Source">How the audio was made, or null when <c>audio\lines.json</c> of the active mod does not
/// tell it.</param>
/// <param name="SpeechService">The speech service and its voice, or null.</param>
internal sealed record ItemAudioView(LineAudioState State, double? Seconds, int? SampleRate, string? Format,
    double? PeakDb, double? RmsDb, bool? Clipped, int? LeadingSilenceMs, string? Transcript, LineSourceKind? Source,
    string? SpeechService);

/// <summary>
/// The audio of a comm line or a sound, in two parts (section E.2 of the dialogue design). <see cref="Of"/> runs in the
/// session part of a call. It finds the audio as the game finds it and reads its bytes. <see cref="Measure"/> runs in
/// the tail of the call on a thread of its own, because a decode takes time. It reads only these bytes.
/// </summary>
internal sealed class ItemAudio
{
    private const string SoundType = "Sound";

    private readonly LineAudioState state;
    private readonly byte[]? bytes;
    private readonly string name;
    private readonly string? transcript;
    private readonly LineSource? source;

    private ItemAudio(LineAudioState state, byte[]? bytes, string name, string? transcript, LineSource? source)
    {
        this.state = state;
        this.bytes = bytes;
        this.name = name;
        this.transcript = transcript;
        this.source = source;
    }

    /// <summary>The audio as the game finds it, before the decode.</summary>
    public LineAudioState State => state;

    /// <summary>The WAV bytes of the audio in W, or null without audio to decode.</summary>
    public byte[]? Wav => bytes;

    /// <summary>What the line or the sound says, or null.</summary>
    public string? Transcript => transcript;

    /// <summary>How the audio was made, or null when <c>audio\lines.json</c> of the active mod does not tell it.</summary>
    public LineSource? Source => source;

    /// <summary>
    /// The audio of a section: a section of a voices file that the game keeps as a comm line, or a <c>[Sound]</c> of a
    /// sounds file. Null for another section. A line plays the leaf of its voice bank, or its loose
    /// file when the voice has no bank. A sound plays the file of its <c>file</c> line.
    /// </summary>
    public static ItemAudio? Of(EditSession session, SectionRef section)
    {
        if (session.Voices.LineAt(section) is ({ } voice, { } line))
        {
            var audio = new VoiceTools.AudioOfLines(session, voice).Of(line);
            var entry = VoiceTools.EntriesOf(session).Find(voice.Nickname, line.Name);
            return new ItemAudio(audio.State, audio.Wav, line.Name + ".wav", entry?.Transcript, entry?.Source);
        }
        if (!IsSound(session, section) || session.Get(section) is not { } view)
            return null;
        var sound = section.Id.Key is { } nickname ? VoiceTools.EntriesOf(session).FindSound(nickname) : null;
        if (SoundFileOf(session, view) is not { } path)
            return new ItemAudio(LineAudioState.Missing, null, "", sound?.Transcript, sound?.Source);
        var wav = VoiceTools.AudioOfLines.Read(session.AssetBytes, path);
        // Only a file that differs from the file of the last save is unsaved.
        var saved = wav == null ? null : VoiceTools.AudioOfLines.Read(session.SavedAssetBytes, path);
        var fileState = wav == null ? LineAudioState.Unreadable
            : saved == null || !saved.AsSpan().SequenceEqual(wav) ? LineAudioState.Unsaved
            : LineAudioState.Ok;
        return new ItemAudio(fileState, wav, Path.GetFileName(path), sound?.Transcript, sound?.Source);
    }

    /// <summary>The data path of the file that the <c>file</c> line of a sound names, or null when W does not have the
    /// file.</summary>
    public static string? SoundFileOf(EditSession session, SectionView sound)
    {
        var file = sound.Lines("file").Select(l => l.Values.Count > 0 ? l.Values[0].ToString()?.Trim() : null)
            .FirstOrDefault();
        return string.IsNullOrEmpty(file) || session.DataPath(file) is not { } path || !session.HasFile(path)
            ? null
            : path;
    }

    /// <summary>True for a <c>[Sound]</c> of a sounds file, the section of a <c>list:sound/</c> reference.</summary>
    public static bool IsSound(EditSession session, SectionRef section) =>
        section.Id.Type.Equals(SoundType, StringComparison.OrdinalIgnoreCase) && session.IsSoundsFile(section.Path);

    /// <summary>The view of the audio, with the facts and the levels from the engine decoder. Audio that the decoder
    /// cannot read is unreadable.</summary>
    public ItemAudioView Measure()
    {
        var levels = bytes == null ? null : AudioImport.Measure(new AudioSource(name, bytes, ""), out _);
        var shown = bytes != null && levels == null ? LineAudioState.Unreadable : state;
        var facts = levels?.Facts;
        return new ItemAudioView(shown, facts == null ? null : Math.Round(facts.Seconds, 3), facts?.SampleRate,
            facts?.Format, levels == null ? null : Math.Round(levels.PeakDb, 1),
            levels == null ? null : Math.Round(levels.RmsDb, 1), levels?.Clipped, levels?.LeadingSilenceMs, transcript,
            VoiceTools.KindOf(source), source?.SpeechService);
    }
}
