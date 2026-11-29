using System;
using System.Collections.Generic;
using LibreLancer.Data.Ini;

namespace OpenLancer.Data.Editing;

/// <summary>
/// The runs of a chunked section. The engine splits such a section at each line of a delimiter key, and reads each run
/// as a section of its own (upstream <c>ParseHelpers.Chunk</c>). A run holds its delimiter line and the lines after it,
/// up to the next delimiter line. The engine ignores the lines before the first delimiter line, so they are in no run.
/// </summary>
/// <remarks>The <c>[Exclusion Zones]</c> section of a nebula or asteroid field file is a chunked section. Each
/// <c>exclusion</c> or <c>exclude</c> line starts a hole (see <see cref="SectionSchema.Delimiters"/>).</remarks>
internal static class SectionRuns
{
    /// <summary>The runs of the lines of a section, in file order: the index of the first line among all lines, and the
    /// number of lines.</summary>
    /// <param name="delimiters">The keys that start a run. They compare without letter case.</param>
    public static IReadOnlyList<(int First, int Count)> Of(IReadOnlyList<Entry> lines, IReadOnlyList<string> delimiters)
    {
        var result = new List<(int, int)>();
        var start = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!Starts(lines[i], delimiters))
                continue;
            if (start >= 0)
                result.Add((start, i - start));
            start = i;
        }
        if (start >= 0)
            result.Add((start, lines.Count - start));
        return result;
    }

    /// <summary>The runs of a section (see <see cref="Of(IReadOnlyList{Entry}, IReadOnlyList{string})"/>).</summary>
    public static IReadOnlyList<(int First, int Count)> Of(Section section, IReadOnlyList<string> delimiters) =>
        Of(Lines(section), delimiters);

    /// <summary>True when a line starts a run: its key is one of the delimiters.</summary>
    public static bool Starts(Entry line, IReadOnlyList<string> delimiters)
    {
        foreach (var delimiter in delimiters)
        {
            if (delimiter.Equals(line.Name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>The lines of a section in file order.</summary>
    public static List<Entry> Lines(Section section)
    {
        var lines = new List<Entry>(section.Count);
        foreach (var entry in section)
            lines.Add(entry);
        return lines;
    }
}
