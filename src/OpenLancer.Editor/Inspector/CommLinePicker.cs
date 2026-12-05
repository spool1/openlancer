using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenLancer.Data.Missions;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The rows of the comm line picker and the notes of the voice picker (section F.1 of the dialogue design), without
/// ImGui. The comm line picker shows the lines of the voice of the speaker first. Then it groups the lines of the other
/// voices by voice, and the header of each such group tells that the voice is not the voice of the speaker. Each row
/// shows the start of its transcript, and the footer shows all of it.
/// </summary>
internal static class CommLinePicker
{
    /// <summary>The id of the data list of the comm lines.</summary>
    public const string List = "comm_line";

    /// <summary>The id of the data list of the voices.</summary>
    public const string VoiceList = "voice";

    /// <summary>The rows of the comm line picker. Without the voice of the speaker, the groups are the voices in name
    /// order.</summary>
    /// <param name="choices">Each comm line of each voice (see <see cref="MissionAudio.Choices"/>).</param>
    /// <param name="voice">The voice that the line plays with, or null when it is not known.</param>
    public static IReadOnlyList<ListPickerRow> Rows(IReadOnlyList<CommLineChoice> choices, LineVoice? voice)
    {
        var who = voice?.Speaker ?? "this line";
        var rows = new List<ListPickerRow>(choices.Count);
        // The game finds a line in the voice of the speaker by its name, so a row of another voice with a name of that
        // voice plays the line of that voice.
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (voice != null)
        {
            var mine = choices.Where(c => Is(c.Voice, voice.Voice)).ToList();
            own.UnionWith(mine.Select(c => c.Line.Trim()));
            rows.AddRange(mine.OrderBy(c => c.Line, StringComparer.OrdinalIgnoreCase)
                .Select(c => Row(c, $"{voice.Voice}: the voice of {who}", null)));
        }

        foreach (var group in choices.Where(c => voice == null || !Is(c.Voice, voice.Voice))
                     .GroupBy(c => c.Voice, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var header = voice == null ? group.Key : $"{group.Key}: not the voice of {who}";
            rows.AddRange(group.OrderBy(c => c.Line, StringComparer.OrdinalIgnoreCase).Select(c => Row(c, header,
                voice == null ? null
                : own.Contains(c.Line.Trim()) ? AlsoInVoiceReason(voice.Speaker, voice.Voice, c.Line)
                : MissionAudio.NotInVoiceReason(voice.Speaker, voice.Voice, c.Line))));
        }

        return rows;
    }

    /// <summary>The footer text of a row of another voice when the voice of the speaker has a line with the same name.
    /// The picker writes only the name, so the game plays the line of the voice of the speaker.</summary>
    /// <param name="speaker">The speaker, or null for a line with its own voice value.</param>
    public static string AlsoInVoiceReason(string? speaker, string voice, string line) =>
        $"{speaker ?? "This line"} talks with the voice {voice}, and that voice also has the comm line {line}. The game " +
        "plays the line with that voice.";

    /// <summary>The comm line picker for a value (see <see cref="Rows"/>).</summary>
    /// <param name="none">True when the value can be empty: the first row is "None".</param>
    public static ListPickerModel Model(IReadOnlyList<CommLineChoice> choices, LineVoice? voice, string current,
        bool none) => new(Rows(choices, voice), current.Trim(), none);

    /// <summary>The note of a voice in the voice picker: its face and its number of comm lines, for example "Male, 12
    /// comm lines". An empty text for a name that no voice has.</summary>
    public static string VoiceNote((string Face, int Lines)? facts) => facts is var (face, lines)
        ? $"{face}, {lines.ToString(CultureInfo.InvariantCulture)} comm line{(lines == 1 ? "" : "s")}"
        : "";

    private static ListPickerRow Row(CommLineChoice choice, string group, string? reason)
    {
        List<string> details = [$"A comm line of the voice {choice.Voice}, in {MissionFiles.Display(choice.File)}."];
        if (!string.IsNullOrWhiteSpace(choice.Transcript))
            details.Add($"Transcript: {choice.Transcript.Trim()}");
        if (reason != null)
            details.Add(reason);
        return new ListPickerRow(ListRowKind.Entry, choice.Line, choice.Line, null)
        {
            Group = group,
            Note = AudioTexts.TranscriptStart(choice.Transcript),
            Details = details,
            Item = choice,
        };
    }

    private static bool Is(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
