using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenLancer.Data.Audio;

/// <summary>Where the audio of a line comes from: a recording, or a speech service.</summary>
/// <param name="SpeechService">The service and the voice that made the audio, for example <c>local Kokoro, am_adam</c>.
/// Null for a recording.</param>
public sealed record LineSource(string? SpeechService = null)
{
    /// <summary>The most characters of <see cref="SpeechService"/>.</summary>
    public const int MaxServiceLength = 64;

    /// <summary>Audio that a person recorded.</summary>
    public static LineSource Recorded { get; } = new();

    /// <summary>True when a speech service made the audio. The mod page must then say so.</summary>
    public bool IsSpeechService => SpeechService != null;
}

/// <summary>The import of the audio of a line: the file that the user gave and the settings of the import.</summary>
/// <param name="File">The name of the input file, for example <c>vane_01.ogg</c>.</param>
/// <param name="Sha256">The SHA-256 of the input file, in lowercase hex.</param>
/// <param name="Seconds">The length of the audio in the bank.</param>
/// <param name="TrimSilence">True when the import removed the silence at the start and the end.</param>
/// <param name="Normalize">True when the import set the level of the audio.</param>
internal sealed record AudioTake(string File, string Sha256, double Seconds, bool TrimSilence, bool Normalize)
{
    /// <summary>The take of an import result. The length keeps three decimals.</summary>
    public static AudioTake Of(ImportedAudio audio) => new(audio.SourceName, audio.SourceSha256,
        Math.Round(audio.Seconds, 3), audio.TrimSilence, audio.Normalize);
}

/// <summary>The editor data of one comm line of the active mod. The game does not read it.</summary>
/// <param name="Voice">The nickname of the voice.</param>
/// <param name="Line">The name of the line, the <c>msg</c> value of its <c>[Sound]</c>.</param>
/// <param name="Transcript">What the line says, or null. The games show no subtitles, so only the editor shows
/// it.</param>
/// <param name="Source">Where the audio comes from.</param>
/// <param name="Audio">The import of the audio, or null when the editor did not import it.</param>
internal sealed record AudioLineEntry(string Voice, string Line, string? Transcript, LineSource Source, AudioTake? Audio)
{
    /// <summary>True when the entry is for the line of the voice. Names compare without letter case, as the game
    /// compares them.</summary>
    public bool Is(string voice, string line) =>
        Voice.Equals(voice, StringComparison.OrdinalIgnoreCase) && Line.Equals(line, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The editor file <c>audio\lines.json</c> of a mod (see <see cref="Editing.ModFileDocument.AudioLinesPath"/>): the
/// transcript, the source and the import of each comm line of the mod. An instance is immutable. The voice plans read
/// the file, change an entry and write the text in the same undo step as the line.
/// </summary>
internal sealed class AudioLines
{
    /// <summary>The version of the file that this editor reads and writes.</summary>
    public const int Version = 1;

    /// <summary>The most characters of a transcript.</summary>
    public const int MaxTranscriptLength = 1000;

    private const string RecordedWord = "recorded";
    private const string SpeechServiceWord = "speech_service";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        NewLine = "\n",
        // A transcript keeps its letters as they are, so the file is easy to read.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private AudioLines(ImmutableArray<AudioLineEntry> lines)
    {
        Lines = lines;
    }

    /// <summary>A file with no entries.</summary>
    public static AudioLines Empty { get; } = new([]);

    /// <summary>The entries, in file order.</summary>
    public ImmutableArray<AudioLineEntry> Lines { get; }

    /// <summary>The entry of a line of a voice, or null.</summary>
    public AudioLineEntry? Find(string voice, string line) => Lines.FirstOrDefault(e => e.Is(voice, line));

    /// <summary>A copy with the entry. It takes the place of the entry of its line, or it goes at the end.</summary>
    public AudioLines With(AudioLineEntry entry)
    {
        for (var i = 0; i < Lines.Length; i++)
        {
            if (Lines[i].Is(entry.Voice, entry.Line))
                return new AudioLines(Lines.SetItem(i, entry));
        }
        return new AudioLines(Lines.Add(entry));
    }

    /// <summary>The model of the text of the file. <see cref="Empty"/> for null, when the file does not exist. Null
    /// with the reason when the text does not read.</summary>
    public static AudioLines? Parse(string? text, out string? problem)
    {
        problem = null;
        if (text == null)
            return Empty;
        FileJson? file;
        try
        {
            file = JsonSerializer.Deserialize<FileJson>(text, JsonOptions);
        }
        catch (JsonException e)
        {
            problem = Problem($"the JSON does not read: {e.Message}");
            return null;
        }
        if (file == null)
        {
            problem = Problem("the file has no JSON object");
            return null;
        }
        if (file.Version != Version)
        {
            problem = Problem($"its version is {file.Version}, and this editor reads only version {Version}. Use the " +
                              "editor that wrote the file");
            return null;
        }
        var lines = ImmutableArray.CreateBuilder<AudioLineEntry>();
        foreach (var line in file.Lines ?? [])
        {
            if (Entry(line, out var reason) is not { } entry)
            {
                problem = Problem($"entry {lines.Count + 1} {reason}");
                return null;
            }
            lines.Add(entry);
        }
        return new AudioLines(lines.ToImmutable());
    }

    /// <summary>The text of the file: JSON in UTF-8 with LF line ends and two spaces of indent.</summary>
    public string ToText() => JsonSerializer.Serialize(new FileJson
    {
        Version = Version,
        Lines = Lines.Select(e => new LineJson
        {
            Voice = e.Voice,
            Line = e.Line,
            Transcript = e.Transcript,
            Source = e.Source.IsSpeechService ? SpeechServiceWord : RecordedWord,
            SpeechService = e.Source.SpeechService,
            Audio = e.Audio is { } take
                ? new TakeJson
                {
                    File = take.File,
                    Sha256 = take.Sha256,
                    Seconds = take.Seconds,
                    TrimSilence = take.TrimSilence,
                    Normalize = take.Normalize,
                }
                : null,
        }).ToList(),
    }, JsonOptions) + "\n";

    private static string Problem(string reason) =>
        $@"The editor cannot read {Editing.ModFileDocument.AudioLinesPath} of the active mod: {reason}. Correct the file first.";

    private static AudioLineEntry? Entry(LineJson line, out string? reason)
    {
        reason = null;
        if (string.IsNullOrWhiteSpace(line.Voice) || string.IsNullOrWhiteSpace(line.Line))
        {
            reason = "has no voice or no line";
            return null;
        }
        LineSource source;
        switch (line.Source)
        {
            case null or RecordedWord:
                source = LineSource.Recorded;
                break;
            case SpeechServiceWord when !string.IsNullOrWhiteSpace(line.SpeechService):
                source = new LineSource(line.SpeechService);
                break;
            case SpeechServiceWord:
                reason = "has the source speech_service and no speechService";
                return null;
            default:
                reason = $"has the source '{line.Source}'. The source is {RecordedWord} or {SpeechServiceWord}";
                return null;
        }
        AudioTake? take = null;
        if (line.Audio is { } audio)
        {
            if (string.IsNullOrWhiteSpace(audio.File) || string.IsNullOrWhiteSpace(audio.Sha256))
            {
                reason = "has audio with no file or no sha256";
                return null;
            }
            take = new AudioTake(audio.File, audio.Sha256, audio.Seconds, audio.TrimSilence, audio.Normalize);
        }
        return new AudioLineEntry(line.Voice, line.Line, line.Transcript, source, take);
    }

    private sealed class FileJson
    {
        public int Version { get; set; }

        public List<LineJson>? Lines { get; set; }
    }

    private sealed class LineJson
    {
        public string? Voice { get; set; }

        public string? Line { get; set; }

        public string? Transcript { get; set; }

        public string? Source { get; set; }

        public string? SpeechService { get; set; }

        public TakeJson? Audio { get; set; }
    }

    private sealed class TakeJson
    {
        public string? File { get; set; }

        public string? Sha256 { get; set; }

        public double Seconds { get; set; }

        public bool TrimSilence { get; set; }

        public bool Normalize { get; set; }
    }
}
