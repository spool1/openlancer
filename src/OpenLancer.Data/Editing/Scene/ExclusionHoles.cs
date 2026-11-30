using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>
/// The holes of an <c>[Exclusion Zones]</c> section of a nebula or asteroid field file (milestone M3, decision D143 of
/// the M25 design). The engine starts a new hole at each <c>exclusion</c> or <c>exclude</c> line, and gives the hole the
/// lines after it, up to the next such line. Each hole is a run of the chunked section (see <see cref="SectionRuns"/>).
/// </summary>
/// <remarks>Retail starts a hole only at <c>exclusion</c>. The one retail <c>exclude</c> line is the last line of its
/// section, so both readings give the same lines. The runs follow the fork.</remarks>
internal static class ExclusionHoles
{
    /// <summary>The section type of the holes.</summary>
    internal const string SectionType = "Exclusion Zones";

    /// <summary>The keys that start a hole: the delimiters of the section in the schema of the engine. The nebula and
    /// the field files have the same delimiters.</summary>
    private static readonly IReadOnlyList<string> Starts =
        SchemaCatalog.Section(typeof(Nebula), SectionType)?.Delimiters is { Count: > 0 } delimiters
            ? delimiters
            : throw new InvalidOperationException($"The engine schema has no delimiters for [{SectionType}].");

    /// <summary>
    /// The runs of the holes of a zone in a section, in file order: the index of the first line among all lines of the
    /// section, and the number of lines. The zone compares without letter case. A section can name one zone more than
    /// one time, so the result is a list.
    /// </summary>
    public static IReadOnlyList<(int First, int Count)> Runs(IReadOnlyList<Entry> lines, string zone) =>
        SectionRuns.Of(lines, Starts)
            .Where(run => lines[run.First].Count > 0 &&
                          lines[run.First][0].ToString().Trim().Equals(zone, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>Each hole of the lines of a section, in file order: the index of the first line among all lines, the
    /// number of lines, and the zone of the hole, trimmed. A start line without a value gives an empty zone.</summary>
    public static IReadOnlyList<(int First, int Count, string Zone)> All(IReadOnlyList<Entry> lines) =>
        SectionRuns.Of(lines, Starts)
            .Select(run => (run.First, run.Count, lines[run.First].Count > 0 ? lines[run.First][0].ToString().Trim() : ""))
            .ToList();

    /// <summary>The runs of a section (see <see cref="Runs(IReadOnlyList{Entry}, string)"/>).</summary>
    public static IReadOnlyList<(int First, int Count)> Runs(Section section, string zone) =>
        Runs(SectionRuns.Lines(section), zone);
}
