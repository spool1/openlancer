using OpenLancer.Data.Editing;

namespace OpenLancer.Editor.Ui;

/// <summary>The layer of an item in plain words, for a column or a tooltip of a list of items. The Assets panel and the
/// Database show it.</summary>
internal static class LayerText
{
    /// <summary>"Active mod" or "Mod" with the id of the mod, or "Base data".</summary>
    /// <param name="origin">The layer that gives the item, and the id of its mod or null.</param>
    public static string Of((ValueOrigin Origin, string? Mod) origin) => origin.Origin switch
    {
        ValueOrigin.ActiveMod => $"Active mod {origin.Mod}",
        ValueOrigin.LowerMod => $"Mod {origin.Mod}",
        _ => "Base data",
    };
}
