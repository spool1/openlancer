using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Export;

namespace OpenLancer.Data.Ini;

/// <summary>
/// The one canonical line writer of INI text (section 11.5 of the M6a design, review finding RV10): <c>key = v1, v2</c>
/// with the values of <see cref="RetailText.Of"/>, and a bare key for an entry without a value. The export, the merged
/// text files and the raw INI editor use it.
/// </summary>
internal static class IniLines
{
    /// <summary>The line end of canonical text.</summary>
    public const string LineEnd = "\r\n";

    /// <summary>The text of an entry line, without its indent and comment: <c>key = value, value</c>, or the key alone
    /// for an entry without a value.</summary>
    /// <remarks>An entry is a list of values, so a caller can give an entry with another key, for example the key as a
    /// file writes it.</remarks>
    public static string Line(string key, IEnumerable<ValueBase> values) => Line(key, values, RetailText.Of);

    /// <summary>The text of an entry line with another text of each value, for example the text that FLMM writes (see
    /// <see cref="FlmmText"/>).</summary>
    public static string Line(string key, IEnumerable<ValueBase> values, Func<ValueBase, string> valueText)
    {
        var texts = values.Select(valueText).ToList();
        return texts.Count == 0 ? key : key + " = " + string.Join(", ", texts);
    }

    /// <summary>The text of an entry line with the key of the entry.</summary>
    public static string Line(Entry entry) => Line(entry.Name, entry);

    /// <summary>The lines of a section: its header and its entries.</summary>
    public static List<string> SectionLines(Section section) => SectionLines(section, RetailText.Of);

    private static List<string> SectionLines(Section section, Func<ValueBase, string> valueText) =>
        [$"[{section.Name}]", .. section.Select(e => Line(e.Name, e, valueText))];

    /// <summary>The canonical text of sections: the lines of each section, with an empty line between two sections,
    /// and a line end after each line.</summary>
    public static string Text(IEnumerable<Section> sections) => Text(sections, RetailText.Of);

    /// <summary>The canonical text of sections with another text of each value (see <see cref="Line(string,
    /// IEnumerable{ValueBase}, Func{ValueBase, string})"/>).</summary>
    public static string Text(IEnumerable<Section> sections, Func<ValueBase, string> valueText)
    {
        var text = new StringBuilder();
        var first = true;
        foreach (var section in sections)
        {
            if (!first)
                text.Append(LineEnd);
            first = false;
            foreach (var line in SectionLines(section, valueText))
                text.Append(line).Append(LineEnd);
        }
        return text.ToString();
    }
}
