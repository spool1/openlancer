using System;
using System.Globalization;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;

namespace OpenLancer.Editor.Missions;

/// <summary>A way to the Mission link page: the item of the row menu of the Missions tab, or the toolbar chip of the
/// Mission tab.</summary>
/// <param name="Text">The label of the item, or the text of the chip.</param>
/// <param name="Reason">Why the way is off, or null for a way that is on.</param>
/// <param name="Tooltip">The tooltip of the way while it is on.</param>
/// <param name="Page">The item that a click selects. The Inspector shows the Mission link page for it.</param>
internal sealed record LinkPageWay(string Text, string? Reason, string Tooltip, MissionRef Page)
{
    /// <summary>The number of errors of the link checks of the script. The chip then shows a warning.</summary>
    public int Errors { get; init; }
}

/// <summary>
/// The ways to the Mission link page (section 4.7 of the mission list design): the item "Link to the story..." of the
/// row menu of the Missions tab, and the chip "Link: {state}" of the toolbar of the Mission tab. A click on either one
/// selects the link of the script, so the Inspector shows the page. The ways make no ImGui call, so the tests check
/// them.
/// </summary>
internal static class MissionLinkWays
{
    /// <summary>The label of the item of the row menu.</summary>
    public const string MenuLabel = "Link to the story...";

    /// <summary>The tooltip of the item of the row menu.</summary>
    public const string MenuTip = "Shows the Mission link page of this mission in the Inspector. The page sets when and " +
                                  "where the game starts the mission.";

    /// <summary>The reason of the item of the row menu for a script that the run did not read.</summary>
    public const string NotReadReason = "The editor did not read this script, so the Mission link page cannot show it.";

    /// <summary>The last line of the tooltip of the chip.</summary>
    public const string ChipClick = "Click to see the link.";

    /// <summary>The reason of the item of the row menu on the row of a story slot.</summary>
    public static string SlotReason(string slot) =>
        $"The game starts the script of story slot {slot} in the order of the story, so the script cannot have a " +
        "link. Only a new mission has a link.";

    /// <summary>The tooltip of the warning after the chip.</summary>
    public static string ErrorsTip(int errors) =>
        (errors == 1 ? "The link has an error." : $"The link has {errors.ToString(CultureInfo.InvariantCulture)} errors.") +
        " The Mission link page shows each error at its field.";

    /// <summary>The item "Link to the story..." of the row menu of a script. It is off for the script of a story slot,
    /// and for a script that the run did not read, because the page then has nothing to show.</summary>
    /// <param name="read">True when the run has an analysis of the script.</param>
    public static LinkPageWay MenuItem(MissionScriptInfo script, bool read)
    {
        var reason = script.Slot is { } slot ? SlotReason(slot.Slot)
            : read ? null
            : NotReadReason;
        return new LinkPageWay(MenuLabel, reason, MenuTip, MissionRef.LinkOf(script.Path));
    }

    /// <summary>
    /// The chip "Link: {state}" of the open mission: the windows of its link, or "Not linked". The tooltip gives each
    /// part of the link, as the column Link of the Missions tab does. The chip counts the errors of the link checks of
    /// the script. The script of a story slot gets no chip, because it cannot have a link (UI rule 4).
    /// </summary>
    /// <param name="result">The last run, with the links of the unsaved edits.</param>
    /// <param name="script">The install path of the open mission.</param>
    /// <param name="baseName">The name of a base by its nickname, or null.</param>
    public static LinkPageWay? Chip(MissionRunResult result, string script, Func<string, string?>? baseName = null)
    {
        // The scripts of the result have the links of the last edit. An analysis keeps its links until the next run.
        if (result.Scripts.FirstOrDefault(s => VfsPath.Comparer.Equals(s.Path, script)) is not { Slot: null } info)
            return null;
        var state = info.Link is { } link ? MissionStoryOrder.WindowsText(link) : MissionStoryOrder.NotLinked;
        var problems = result.LinkProblemsOf(info.Path)
            .Concat(result.Of(info.Path)?.Problems.Where(p => p.Rule != null && MissionLinkChecks.Rules.Contains(p.Rule)) ?? []);
        return new LinkPageWay($"Link: {state}", null,
            $"{MissionStoryOrder.LinkTooltip(info, result.Links, baseName)}\n{ChipClick}", MissionRef.LinkOf(info.Path))
        {
            Errors = problems.Count(p => p.Severity == DiagnosticSeverity.Error),
        };
    }
}
