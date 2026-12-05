using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions;
using OpenLancer.Studio.Agent;

namespace OpenLancer.Studio.Commands;

/// <summary>The state of a comm line of a mission script in the mission studio (section F.1 of the dialogue
/// design).</summary>
internal enum CommLineState
{
    /// <summary>The voice that plays the line has audio for it.</summary>
    Audio,

    /// <summary>No voices file has the line.</summary>
    Missing,

    /// <summary>The voice that plays the line has no audio for it that the game can play, so the line is
    /// silent.</summary>
    NoAudio,

    /// <summary>A line of the script sends the comm line with a voice that does not have it. The game plays
    /// nothing.</summary>
    NotInVoice,
}

/// <summary>A comm line of one voice with its audio, for a Play button, the length and the transcript.</summary>
/// <param name="Section">The <c>[Sound]</c> of the line. The Play button uses it as its item.</param>
/// <param name="File">The install path of the voices file of the line.</param>
/// <param name="Attenuation">The volume of the line in dB, or null without a whole number.</param>
/// <param name="Audio">The audio of the line, as the game finds it.</param>
/// <param name="Transcript">What the line says, from <c>audio\lines.json</c> of the active mod, or null.</param>
/// <param name="Wav">The WAV bytes of the line as W has them, or null without audio that the game can play.</param>
internal sealed record CommLineAudio(string Voice, string Line, SectionRef Section, string File, int? Attenuation,
    LineAudioState Audio, string? Transcript, byte[]? Wav);

/// <summary>A comm line that a mission script names, for a row of the mission studio.</summary>
/// <param name="Audio">The line in the voice that plays it, or null when no voice has the line.</param>
/// <param name="Reason">What the game does with a line that is not in the voice of its speaker or that has no audio, or
/// null.</param>
internal sealed record MissionCommLine(string Name, CommLineState State, CommLineAudio? Audio, string? Reason)
{
    /// <summary>True when the game plays the line without audio: the voice that plays it has no audio for it that the
    /// game can play, or that voice does not have the line.</summary>
    public bool PlaysSilent => State is CommLineState.NoAudio or CommLineState.NotInVoice;
}

/// <summary>The voice that a mission line plays a comm line with.</summary>
/// <param name="Speaker">The speaker of the line, or null for a line that uses its own voice value
/// (<c>Act_EtherComm</c>, or <c>Act_SendComm</c> with a head).</param>
internal sealed record LineVoice(string? Speaker, string Voice);

/// <summary>A comm line of a voice for the comm line picker.</summary>
/// <param name="Section">The <c>[Sound]</c> of the line.</param>
/// <param name="File">The install path of the voices file of the line.</param>
/// <param name="Transcript">What the line says, or null.</param>
internal sealed record CommLineChoice(string Voice, string Line, SectionRef Section, string File, string? Transcript);

/// <summary>
/// The comm lines of W with their audio, for the mission studio and the pickers (section F.1 of the dialogue design):
/// the voice that plays each comm line of a script, its audio, its transcript and its state. One object holds the
/// facts of one revision of W. It reads a bank only when a row of its voice needs it, and it keeps what it read.
/// </summary>
/// <remarks>The voice of a line follows the rules of the game (see <see cref="SpeakerVoices"/>), as the save checks
/// do. So the state "not in the voice of the speaker" shows where the checks give that problem.</remarks>
internal sealed class MissionAudio
{
    private const string CommLineList = "comm_line";

    private readonly EditSession session;
    private readonly VoiceIndex voices;
    private readonly long revision;
    private readonly int cacheRevision;
    private readonly Lazy<Dictionary<(string Voice, string Line), string?>> transcripts;
    private readonly Dictionary<Voice, VoiceTools.AudioOfLines> banks = [];
    private readonly Dictionary<(Voice Voice, VoiceLine Line), CommLineAudio> audioOf = [];
    private readonly Dictionary<MissionLine, MissionCommLine?> ofLine = new(ReferenceEqualityComparer.Instance);
    private (MissionIndex? Index, IReadOnlyList<MissionCommLine> Lines) script = (null, []);
    private IReadOnlyList<CommLineChoice>? choices;

    public MissionAudio(EditSession session)
    {
        this.session = session;
        voices = session.Voices;
        revision = session.Revision;
        cacheRevision = session.CacheRevision;
        transcripts = new Lazy<Dictionary<(string, string), string?>>(() => Transcripts(session));
    }

    /// <summary>True when the object has the facts of the session now: the same session and the same revision of
    /// W.</summary>
    public bool Fits(EditSession other) =>
        ReferenceEquals(other, session) && other.Revision == revision && other.CacheRevision == cacheRevision;

    /// <summary>The reason of a line that is not in the voice of its speaker. The save checks give the same rule
    /// (see <see cref="SpeakerVoices.NotInVoiceText"/>).</summary>
    /// <param name="speaker">The speaker, or null for a line with its own voice value.</param>
    public static string NotInVoiceReason(string? speaker, string voice, string line) =>
        SpeakerVoices.NotInVoiceText(speaker ?? "This line", voice, line);

    /// <summary>The comm line of a voice with its audio, or null when the voice does not have the line. The object keeps
    /// the audio of each line that it found, so a Play button can ask for it in each frame.</summary>
    public CommLineAudio? Line(string voice, string line) =>
        voices.Find(voice) is { } found && found.Line(line) is { } kept ? AudioOf(found, kept) : null;

    /// <summary>The voice that a mission line plays its comm line with, or null for a line that sends no comm line and
    /// for a speaker without a voice (see <see cref="SpeakerVoices.LineVoice"/>).</summary>
    public LineVoice? VoiceOf(MissionDocument script, MissionLine line)
    {
        if (!SpeakerVoices.Sends(line))
            return null;
        if (SpeakerVoices.OwnVoice(voices, line) is { } own)
            return new LineVoice(null, own);
        return SpeakerVoices.SpeakerOf(line) is { } speaker ? SpeakerVoice(script, speaker) : null;
    }

    /// <summary>The voice of a mission speaker, for example of a row of a conversation, or null for a speaker without a
    /// voice and for a speaker that the game does not find.</summary>
    public LineVoice? SpeakerVoice(MissionDocument script, string speaker) =>
        SpeakerVoices.Of(voices, script, speaker).Voice is { } voice ? new LineVoice(speaker.Trim(), voice) : null;

    /// <summary>The comm lines that a script names, in file order, each with the voice that plays it and its state (see
    /// <see cref="MissionSummary.CommLines"/>).</summary>
    public IReadOnlyList<MissionCommLine> Lines(MissionIndex index)
    {
        if (ReferenceEquals(script.Index, index))
            return script.Lines;
        var senders = Senders(index);
        var lines = MissionSummary.CommLines(index)
            .Select(name => Resolve(index.Document, name, senders.GetValueOrDefault(name) ?? [])).ToList();
        script = (index, lines);
        return lines;
    }

    /// <summary>
    /// The comm line of one mission line, or null for a line that names no comm line. A line that sends the comm line
    /// plays it with its own voice. Another line, for example one that waits for the end of the line, gets the comm line
    /// of the script (see <see cref="Lines"/>).
    /// </summary>
    public MissionCommLine? Of(MissionIndex index, MissionLine line)
    {
        if (ofLine.TryGetValue(line, out var known))
            return known;
        MissionCommLine? result = null;
        if (SpeakerVoices.CommLineOf(line) is { } name)
        {
            result = SpeakerVoices.Sends(line)
                ? Resolve(index.Document, name, [line])
                : Lines(index).FirstOrDefault(l => Is(l.Name, name));
        }
        ofLine[line] = result;
        return result;
    }

    /// <summary>Each comm line of each voice of W, in the load order of the voices, for the comm line picker.</summary>
    public IReadOnlyList<CommLineChoice> Choices() => choices ??= voices.Voices
        .SelectMany(v => v.Lines.Select(l => new CommLineChoice(v.Nickname, l.Name, l.Section, l.Section.Path,
            TranscriptOf(v.Nickname, l.Name))))
        .ToList();

    /// <summary>The face of a voice in plain words and its number of comm lines, for the voice picker. Null for a
    /// name that no voice has.</summary>
    public (string Face, int Lines)? FaceAndLines(string voice) =>
        voices.Find(voice) is { } found ? (VoiceViews.FaceText(found.Face), found.Lines.Count) : null;

    /// <summary>The lines of a script that send a comm line, by the comm line without letter case.</summary>
    private static Dictionary<string, List<MissionLine>> Senders(MissionIndex index)
    {
        var result = new Dictionary<string, List<MissionLine>>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in index.Lines.Where(SpeakerVoices.Sends))
        {
            if (SpeakerVoices.CommLineOf(line) is not { } name)
                continue;
            if (!result.TryGetValue(name, out var list))
                result[name] = list = [];
            list.Add(line);
        }
        return result;
    }

    /// <summary>
    /// The comm line of a script that its senders play. The first sender whose voice has the line gives the audio. A
    /// sender whose voice does not have the line gives the state <see cref="CommLineState.NotInVoice"/>. Without a
    /// sender that gives the audio, the first voice of the voices files with the line gives it, so Play still works. A
    /// line that no voice has is <see cref="CommLineState.Missing"/>.
    /// </summary>
    private MissionCommLine Resolve(MissionDocument document, string name, IReadOnlyList<MissionLine> senders)
    {
        CommLineAudio? audio = null;
        LineVoice? lacking = null;
        foreach (var sender in senders)
        {
            if (VoiceOf(document, sender) is not { } voice || voices.Find(voice.Voice) is not { } found)
                continue;
            if (found.Line(name) is { } kept)
                audio ??= AudioOf(found, kept);
            else
                lacking ??= voice;
        }
        if (audio == null && session.Lists.List(CommLineList)?.Find(name)?.Section is { } section &&
            voices.LineAt(section) is ({ } other, { } line))
            audio = AudioOf(other, line);
        // A line that no voice has is missing for each voice. The save checks give it as a missing line, not as a line
        // that is not in the voice of its speaker.
        if (audio == null)
            return new MissionCommLine(name, CommLineState.Missing, null, null);
        if (lacking != null)
            return new MissionCommLine(name, CommLineState.NotInVoice, audio,
                NotInVoiceReason(lacking.Speaker, lacking.Voice, name));
        return audio.Audio switch
        {
            LineAudioState.Missing => new MissionCommLine(name, CommLineState.NoAudio, audio,
                $"The voice {audio.Voice} has no audio for the line, so the game plays it silent."),
            LineAudioState.Unreadable => new MissionCommLine(name, CommLineState.NoAudio, audio,
                $"The game cannot play the audio of the line in the voice {audio.Voice}, so the line is silent."),
            _ => new MissionCommLine(name, CommLineState.Audio, audio, null),
        };
    }

    private CommLineAudio AudioOf(Voice voice, VoiceLine line)
    {
        if (audioOf.TryGetValue((voice, line), out var known))
            return known;
        if (!banks.TryGetValue(voice, out var bank))
            banks[voice] = bank = new VoiceTools.AudioOfLines(session, voice);
        var found = bank.Of(line);
        return audioOf[(voice, line)] = new CommLineAudio(voice.Nickname, line.Name, line.Section, line.Section.Path,
            line.Attenuation, found.State, TranscriptOf(voice.Nickname, line.Name), found.Wav);
    }

    private string? TranscriptOf(string voice, string line) =>
        transcripts.Value.GetValueOrDefault((voice.ToUpperInvariant(), line.ToUpperInvariant()));

    /// <summary>The transcript of each entry of <c>audio\lines.json</c> of the active mod, by the voice and the line
    /// in upper case. The first entry of a line wins, as <see cref="AudioLines.Find"/> finds it.</summary>
    private static Dictionary<(string, string), string?> Transcripts(EditSession session)
    {
        var result = new Dictionary<(string, string), string?>();
        foreach (var entry in VoiceTools.EntriesOf(session).Lines)
            result.TryAdd((entry.Voice.ToUpperInvariant(), entry.Line.ToUpperInvariant()), entry.Transcript);
        return result;
    }

    private static bool Is(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
