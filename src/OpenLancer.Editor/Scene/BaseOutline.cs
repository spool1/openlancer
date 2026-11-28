using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Scene;

/// <summary>
/// The objects that a selected base outlines in the Scene (AGENTS.md UI rule 6, section F of the bases design). The
/// selection can be a <c>[Base]</c>, the market of a base, or a section of its base file or of its bar data. It outlines
/// each object whose <c>dock_with</c> or <c>base</c> line names the base.
/// </summary>
internal static class BaseOutline
{
    /// <summary>The <c>[Object]</c> sections that name the base of a selection, or an empty list for another
    /// selection.</summary>
    public static IReadOnlyList<SectionRef> DockObjects(EditSession edits, object? selection)
    {
        var nickname = selection switch
        {
            BaseMarket market => market.Base,
            SectionRef section => BaseCommands.BaseOf(edits, section),
            _ => null,
        };
        return nickname != null && edits.Base(nickname) is { } view
            ? view.DockObjects.Select(d => d.Section).ToList()
            : [];
    }
}
