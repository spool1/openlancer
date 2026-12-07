using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Thn;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The rows of the picker of a value of the kind space cutscene, without ImGui (section F of the space cutscene
/// design). The picker shows the space scripts first, then the other scripts, each group in name order. A mission line
/// plays the value in space, so a space script is the usual choice.
/// </summary>
internal static class SpaceCutscenePicker
{
    /// <summary>The header of the group of the space scripts.</summary>
    public const string SpaceGroup = "Space cutscenes";

    /// <summary>The header of the group of the other scripts.</summary>
    public const string OtherGroup = "Other cutscenes";

    /// <summary>
    /// The rows of the picker: the scripts that play in space first, then the other scripts. Each group is in the order
    /// of the names, then of the values. Without a space script, the rows have no groups.
    /// </summary>
    /// <param name="entries">The entries of the list <c>cutscene</c> with their display names. The value of an entry is
    /// the path below <c>DATA</c>, as an INI line writes it.</param>
    /// <param name="inSpace">True for the install path of a script that plays in space (see <see cref="SpaceTest"/>).</param>
    public static IReadOnlyList<ListPickerRow> Rows(IEnumerable<(ListEntry Entry, string Name)> entries,
        Func<string, bool> inSpace)
    {
        var rows = entries.Select(e => (Row: new ListPickerRow(ListRowKind.Entry, e.Entry.Value,
                    string.IsNullOrWhiteSpace(e.Name) ? e.Entry.Value : e.Name, e.Entry),
                Space: ThnReferences.PathOf(e.Entry.Value) is { } path && inSpace(path)))
            .OrderBy(r => !r.Space)
            .ThenBy(r => r.Row.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Row.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return rows.Any(r => r.Space)
            ? rows.Select(r => r.Row with { Group = r.Space ? SpaceGroup : OtherGroup }).ToList()
            : rows.Select(r => r.Row).ToList();
    }

    /// <summary>
    /// The test of a space script for <see cref="Rows"/>: an <c>Act_CallThorn</c> line of W names the script, or the
    /// active mod adds or changes the script and it has the marker of the anchor (see
    /// <see cref="EditSession.CutsceneScriptKind"/>). The test reads only the scripts of the active mod, so the
    /// picker opens fast with all retail scripts.
    /// </summary>
    public static Func<string, bool> SpaceTest(EditSession edits)
    {
        var references = edits.CutsceneReferences;
        return path => references.PlaysInSpace(path) ||
                       edits.CutsceneSource(path).Kind != ThnFileKind.Lower &&
                       edits.CutsceneScriptKind(path) == ThnScriptKind.Space;
    }
}
