using System.Globalization;
using OpenLancer.Studio.Agent;

namespace OpenLancer.Editor;

/// <summary>The texts of the audio of a comm line that the voice page, the comm line page, the sound page and the
/// mission studio share: the audio state, the length and the start of the transcript.</summary>
internal static class AudioTexts
{
    /// <summary>The most characters of a transcript that a line row shows.</summary>
    internal const int TranscriptChars = 40;

    /// <summary>The audio state of a line in plain words.</summary>
    internal static string StateText(LineAudioState state) => state switch
    {
        LineAudioState.Ok => "Audio",
        LineAudioState.Unsaved => "Unsaved",
        LineAudioState.LooseFile => "Loose file",
        LineAudioState.Missing => "No audio",
        _ => "Cannot play",
    };

    /// <summary>The tooltip of the audio state of a line: what the game does with it.</summary>
    internal static string StateTip(LineAudioState state) => state switch
    {
        LineAudioState.Ok => "The bank has the audio of the line, and the game plays it.",
        LineAudioState.Unsaved => "The bank has new audio for the line. The game plays it after the save.",
        LineAudioState.LooseFile => "The voice has no bank, so the retail games play the loose file of the line. " +
                                    "OpenLancer Play plays only the bank.",
        LineAudioState.Missing => "The game finds no audio for the line, so the line is silent.",
        _ => "The game cannot play the audio of the line, so the line is silent.",
    };

    /// <summary>The length of a line: "2.35 s", an empty text while it is not known, and "?" when the decoder cannot
    /// read the audio.</summary>
    internal static string LengthText(double seconds) =>
        double.IsNaN(seconds) ? "" : seconds < 0 ? "?" : seconds.ToString("0.00", CultureInfo.InvariantCulture) + " s";

    /// <summary>The start of a transcript for a line row: at most <paramref name="chars"/> characters of its first
    /// line, with "..." when the text is longer. An empty text for no transcript.</summary>
    internal static string TranscriptStart(string? transcript, int chars = TranscriptChars)
    {
        if (string.IsNullOrWhiteSpace(transcript))
        {
            return "";
        }

        var text = transcript.Trim();
        var line = text.Split('\n')[0].TrimEnd();
        return line.Length > chars ? line[..chars].TrimEnd() + "..." :
            line.Length < text.Length ? line + "..." : line;
    }
}
