using System;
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

    /// <summary>Why "Frame dock object in Scene" cannot run: the open system has no object that names the
    /// base.</summary>
    public const string NoDockInScene = "No object of the open system docks with this base or links to it.";

    /// <summary>The item of the Scene that a frame of a selection shows: the first object of the open system whose
    /// line names the base. Null when the open system has no such object.</summary>
    /// <param name="itemOf">Gives the item of the Scene of a section, or null when the Scene does not show it.</param>
    public static object? FrameTarget(EditSession edits, object? selection, Func<SectionRef, object?> itemOf) =>
        DockObjects(edits, selection).Select(itemOf).FirstOrDefault(i => i != null);
}
