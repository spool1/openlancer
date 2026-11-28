using OpenLancer.Data.Editing;

namespace OpenLancer.Editor;

/// <summary>
/// The market of one base as an item that the user selects: the Market row of a base in the Hierarchy. The Inspector
/// shows the market lines of the base, one row for each good (section F of the bases design). The edits of the rows
/// change the market lines, so the item has the section of its base for the read-only chip and the checks.
/// </summary>
/// <param name="Entry">The <c>[Base]</c> of <c>universe.ini</c>.</param>
internal sealed record BaseMarket(SectionRef Entry)
{
    /// <summary>The nickname of the base.</summary>
    public string Base => Entry.Id.Key ?? "";
}
