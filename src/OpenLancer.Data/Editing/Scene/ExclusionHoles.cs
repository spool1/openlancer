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

    /// <summary>The lines of the first hole of a zone in the lines of a section, from its start line, or null when no
    /// hole names the zone.</summary>
    public static IReadOnlyList<Entry>? Lines(IReadOnlyList<Entry> lines, string zone) =>
        Runs(lines, zone) is [var (first, count), ..] ? lines.Skip(first).Take(count).ToList() : null;

    /// <summary>The lines of the first hole of a zone in a section (see
    /// <see cref="Lines(IReadOnlyList{Entry}, string)"/>).</summary>
    public static IReadOnlyList<Entry>? Lines(Section section, string zone) => Lines(SectionRuns.Lines(section), zone);

    /// <summary>
    /// The lines of a section after a change of each hole of a zone. <paramref name="change"/> gets the lines of one
    /// hole from its start line, and gives the new lines of the hole. No lines remove the hole. The other lines stay in
    /// their order. A section can name one zone more than one time, and each such hole gets the change.
    /// </summary>
    /// <exception cref="ArgumentException">The new lines of a hole do not start with a start line.</exception>
    public static List<EntryView> Replace(IReadOnlyList<Entry> lines, string zone,
        Func<IReadOnlyList<Entry>, IReadOnlyList<EntryView>> change)
    {
        var result = lines.Select(View).ToList();
        foreach (var (first, count) in Runs(lines, zone).Reverse())
        {
            var hole = change(lines.Skip(first).Take(count).ToList());
            CheckStart(hole);
            result.RemoveRange(first, count);
            result.InsertRange(first, hole);
        }
        return result;
    }

    /// <summary>The lines of a section with a new hole after the last line.</summary>
    /// <param name="hole">The lines of the hole, from its start line.</param>
    /// <exception cref="ArgumentException">The lines of the hole do not start with a start line.</exception>
    public static List<EntryView> Append(IReadOnlyList<Entry> lines, IReadOnlyList<EntryView> hole)
    {
        if (hole.Count == 0)
            throw new ArgumentException("A new hole needs its start line.", nameof(hole));
        CheckStart(hole);
        return [.. lines.Select(View), .. hole];
    }

    /// <summary>True when a key starts a hole.</summary>
    public static bool IsStart(string key) => Starts.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>The key of the wall model of a nebula hole.</summary>
    public const string WallKey = "zone_shell";

    /// <summary>The key of the line that starts a new hole and names its zone.</summary>
    public const string StartKey = "exclusion";

    /// <summary>The keys of the values of the wall model of a nebula hole.</summary>
    public static readonly IReadOnlyList<string> WallValueKeys = ["shell_scalar", "max_alpha", "exclusion_tint"];

    /// <summary>
    /// The indexes of the wall values of the lines of one nebula hole that have no wall model before them in the hole.
    /// The retail games keep one current wall model while they read <c>[Exclusion Zones]</c>. Only a
    /// <see cref="WallKey"/> line changes it, and a line without a value clears it. A wall value goes to the current
    /// model, so a value without a model before it in its hole goes to the model of an earlier hole, or the games
    /// ignore it.
    /// </summary>
    /// <param name="hole">The key of each line of the hole, and true when the line has a value.</param>
    public static List<int> LooseWallValues(IReadOnlyList<(string Key, bool HasValue)> hole)
    {
        var loose = new List<int>();
        var wall = false;
        for (var i = 0; i < hole.Count; i++)
        {
            if (hole[i].Key.Equals(WallKey, StringComparison.OrdinalIgnoreCase))
                wall = hole[i].HasValue;
            else if (!wall && WallValueKeys.Contains(hole[i].Key, StringComparer.OrdinalIgnoreCase))
                loose.Add(i);
        }
        return loose;
    }

    /// <summary>Throws when lines of a hole do not start with a start line, or have a second one.</summary>
    private static void CheckStart(IReadOnlyList<EntryView> hole)
    {
        if (hole.Count > 0 && (!IsStart(hole[0].Name) || hole.Skip(1).Any(l => IsStart(l.Name))))
            throw new ArgumentException($"The lines of a hole start with one {string.Join(" or ", Starts)} line.",
                nameof(hole));
    }

    private static EntryView View(Entry entry) => new(entry.Name, entry.ToArray());
}
