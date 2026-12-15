using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.IO;
using ListLink = LibreLancer.Data.Schema.MissionLists.MissionLink;

namespace OpenLancer.Data.Missions;

/// <summary>The kind of a part of the story order.</summary>
public enum StoryOrderKind
{
    /// <summary>A story mission: the scripts of its story slots. Mission 1 has two slots.</summary>
    Mission,

    /// <summary>A story window with the new missions whose first window it is.</summary>
    Window,

    /// <summary>The mission scripts that no story slot loads and no link names.</summary>
    NotLinked,
}

/// <summary>One part of the story order: a story mission, a story window or the scripts without a link.</summary>
/// <param name="Title">The plain name, for example "Mission 2", "Free time after Mission 1 (stage 5)", "After the
/// story (stage 42)" or "Not linked".</param>
/// <param name="Tooltip">The meaning of the part.</param>
/// <param name="Scripts">The scripts of the part in story order. A window part can have none.</param>
/// <param name="Window">The window of a window part, else null.</param>
public sealed record StoryOrderPart(StoryOrderKind Kind, string Title, string Tooltip,
    IReadOnlyList<MissionScriptInfo> Scripts, StoryWindow? Window = null);

/// <summary>
/// The story order of the mission scripts: each story mission, and before the story mission that ends a story window,
/// the window with the new missions whose first window it is. The window after the story comes after the last story
/// mission, and the scripts without a link come last. A story mission with no window before it follows the mission
/// before it at once. The Missions tab and the agent tools show the same order. The queries make no ImGui call.
/// </summary>
public static class MissionStoryOrder
{
    /// <summary>The name of the part of the scripts without a link, and the link text of such a script.</summary>
    public const string NotLinked = "Not linked";

    /// <summary>The tooltip of the part of the scripts without a link.</summary>
    public const string NotLinkedTooltip =
        "Mission scripts that no story slot loads and no mission list links to the story. " +
        "The game never starts them. F5 and Play from here play such a script as a new mission.";

    /// <summary>
    /// The parts of the story order of a run. Each story window has a part, also a window without new missions. The
    /// part of the scripts without a link comes only when such a script exists. In a window, the new missions come in
    /// the order of the links: the order of the mod folders, then the list order. A mission comes after the missions of
    /// its window that it waits for, so a chain of "Missions done first" reads from top to bottom.
    /// </summary>
    public static IReadOnlyList<StoryOrderPart> Parts(MissionRunResult result) => Parts(result.Scripts, result.Links);

    /// <inheritdoc cref="Parts(MissionRunResult)"/>
    /// <param name="scripts">The scripts, each with its slot and its link of <paramref name="links"/>.</param>
    /// <param name="links">The links of the mission lists.</param>
    public static IReadOnlyList<StoryOrderPart> Parts(IReadOnlyList<MissionScriptInfo> scripts, MissionListLinks links)
    {
        var linked = InLinkOrder(scripts.Where(s => s.SlotState == MissionSlotState.Linked), links)
            .ToLookup(s => s.Link!.FirstWindow.Index);
        var windows = new Queue<StoryWindow>(MissionListLinks.Windows);
        var parts = new List<StoryOrderPart>();
        // The slot scripts come in slot order, and the two slots of Mission 1 are next to each other.
        var missions = scripts.Where(s => s.Slot != null)
            .OrderBy(s => s.Slot!.StartStage).ThenBy(s => s.Slot!.Slot, StringComparer.OrdinalIgnoreCase)
            .GroupBy(s => MissionListLinks.PlainName(s.Slot!));
        foreach (var mission in missions)
        {
            var start = mission.First().Slot!.StartStage;
            while (windows.TryPeek(out var window) && window.Window.Stage < start)
                parts.Add(WindowPart(windows.Dequeue(), linked));
            var slots = mission.Select(s => s.Slot!.Slot).ToList();
            parts.Add(new StoryOrderPart(StoryOrderKind.Mission, mission.Key,
                $"{mission.Key}: the story {(slots.Count == 1 ? "slot" : "slots")} {string.Join(" and ", slots)}. " +
                "The game code starts the story missions in a fixed order.", mission.ToList()));
        }
        while (windows.TryDequeue(out var window))
            parts.Add(WindowPart(window, linked));
        var notLinked = scripts.Where(s => s.SlotState == MissionSlotState.NotLinked).ToList();
        if (notLinked.Count > 0)
            parts.Add(new StoryOrderPart(StoryOrderKind.NotLinked, NotLinked, NotLinkedTooltip, notLinked));
        return parts;
    }

    private static StoryOrderPart WindowPart(StoryWindow window, ILookup<int, MissionScriptInfo> linked)
    {
        var waits = window.Next == null
            ? "After the last story mission, the story stays at this stage, and this window stays open."
            : window.WorthGap is { } gap
                ? string.Create(CultureInfo.InvariantCulture,
                    $"{window.Label}, the story waits until the worth of the player grows by {gap:N0} credits. " +
                    $"Then it starts {MissionListLinks.PlainName(window.Next)}.")
                : $"{window.Label}, the story waits for the worth of the player. Then it starts " +
                  $"{MissionListLinks.PlainName(window.Next)}.";
        return new StoryOrderPart(StoryOrderKind.Window, window.Title,
            $"{waits} A new mission can start in this window. Below it are the new missions whose first window it is.",
            linked[window.Window.Index].ToList(), window);
    }

    // The linked scripts in the order of their links. A script comes after the scripts of the links that it waits for,
    // also in a loop of such links, where the order of the links breaks the loop.
    private static List<MissionScriptInfo> InLinkOrder(IEnumerable<MissionScriptInfo> scripts, MissionListLinks links)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in links.All)
            rank.TryAdd(link.Nickname, rank.Count);
        var ordered = scripts.OrderBy(s => rank.GetValueOrDefault(s.Link!.Nickname, int.MaxValue))
            .ThenBy(s => s.Path, VfsPath.Comparer).ToList();
        var byNickname = new Dictionary<string, MissionScriptInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var script in ordered)
            byNickname.TryAdd(script.Link!.Nickname, script);
        var result = new List<MissionScriptInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var script in ordered)
            Place(script);
        return result;

        void Place(MissionScriptInfo script)
        {
            if (!seen.Add(script.Link!.Nickname))
                return;
            foreach (var first in script.Link.After)
            {
                if (byNickname.TryGetValue(first, out var before))
                    Place(before);
            }
            result.Add(script);
        }
    }

    /// <summary>
    /// The text of the column Link of a script: "Story slot" and the slot of a slot script, the windows and the start
    /// of a linked script, for example "After Mission 3 or later: At a launch from Planet Manhattan, after 3 s", or
    /// "Not linked". A link with a "Missing" entry in "Missions done first" also names the entry, for example
    /// "(Missing: act_rescue)".
    /// </summary>
    /// <param name="links">The links of the run. They tell which entries of "Missions done first" no link has.</param>
    /// <param name="baseName">The name of a base in the game data by its nickname, or null when the base has no name.
    /// Without a name, the text gives the nickname.</param>
    public static string LinkText(MissionScriptInfo script, MissionListLinks links, Func<string, string?>? baseName = null) =>
        script.Slot is { } slot ? $"Story slot {slot.Slot}"
        : script.Link is { } link ? LinkText(link, baseName) +
                                    (MissingAfter(link, links) is { Count: > 0 } missing
                                        ? $" ({MissingText(missing)})"
                                        : "")
        : NotLinked;

    /// <summary>The entries of "Missions done first" of a link that no link has, in list order. The game keeps such a
    /// link, but it never starts its mission (rule L04 of the link checks). The editor shows each entry as
    /// "Missing".</summary>
    /// <param name="links">The links of the mission lists.</param>
    public static IReadOnlyList<string> MissingAfter(ListLink link, MissionListLinks links) =>
        link.After.Where(a => links.Find(a) == null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The text of the "Missing" entries of a link, for example "Missing: act_rescue".</summary>
    private static string MissingText(IReadOnlyList<string> missing) => $"Missing: {string.Join(", ", missing)}";

    /// <summary>The windows and the start of a link, for example "After Mission 3 or later: At a launch from Planet
    /// Manhattan, after 3 s".</summary>
    /// <param name="baseName">The name of a base by its nickname, or null. Without a name, the text gives the
    /// nickname.</param>
    public static string LinkText(ListLink link, Func<string, string?>? baseName = null) =>
        $"{WindowsText(link)}: {StartText(link, baseName)}";

    /// <summary>The tooltip of the column Link of a script: the slot, or the parts of the link in plain words, or why
    /// the game never starts the script.</summary>
    /// <param name="links">The links of the run. They tell whether a list names a script whose link the reader
    /// skips.</param>
    /// <param name="baseName">The name of a base by its nickname (see
    /// <see cref="LinkText(MissionScriptInfo, Func{string, string?}?)"/>).</param>
    public static string LinkTooltip(MissionScriptInfo script, MissionListLinks links,
        Func<string, string?>? baseName = null)
    {
        if (script.Slot is { } slot)
            return $"The game code starts this script as the story mission of slot {slot.Slot}. " +
                   "A story slot needs no link.";
        if (script.Link is not { } link)
            return links.Names(script.Path)
                ? "A mission list names this script, but the game skips the link. The Errors column counts the problem."
                : "No mission list links this script to the story, so the game never starts it. " +
                  "F5 and Play from here play it as a new mission.";
        var name = BaseText(link.Base, baseName?.Invoke(link.Base));
        var windows = WindowRange(link, w =>
            $"{w.Label} (stage {w.Window.Stage.ToString(CultureInfo.InvariantCulture)})");
        var lines = new List<string>
        {
            $"The mission list of the mod {link.Mod} links this script to the story as the mission {link.Nickname}.",
            $"Windows: {windows}. The game can start the mission only while the story waits in these windows.",
            link.Start == MissionStart.JobBoard
                ? $"Start: the job board of {name} shows the offer. The mission starts when the player accepts it."
                : link.Delay > 0
                    ? $"Start: {Seconds(link.Delay)} s after the player launches from {name}."
                    : $"Start: when the player launches from {name}.",
        };
        if (link.After.Count > 0)
            lines.Add($"Missions done first: {string.Join(", ", link.After)}.");
        if (MissingAfter(link, links) is { Count: > 0 } missing)
            lines.Add($"{MissingText(missing)}. No link has " + (missing.Count == 1 ? "this nickname" : "these nicknames") +
                      ", so the game never starts this mission. Remove the entry, or link its mission again.");
        if (link.WorthMin is { } worth)
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"Worth at least: {worth:N0} credits."));
        return string.Join("\n", lines);
    }

    /// <summary>The windows of a link in plain words: "After Mission 3" for one window, "After Mission 3 to after
    /// Mission 7" for more windows, or "After Mission 3 or later" when the last window is the window after the story
    /// (the default of a link).</summary>
    public static string WindowsText(ListLink link) =>
        link.LastWindow.Index == MissionWindow.All.Count - 1 && link.FirstWindow.Index != link.LastWindow.Index
            ? $"{MissionListLinks.Windows[link.FirstWindow.Index].Label} or later"
            : WindowRange(link, w => w.Label);

    /// <summary>The start of a link in plain words: "At a launch from {base}, after {delay} s" or "On the job board of
    /// {base}". A launch start with no delay has no delay part.</summary>
    /// <param name="baseName">The name of a base by its nickname (see
    /// <see cref="LinkText(MissionScriptInfo, Func{string, string?}?)"/>).</param>
    public static string StartText(ListLink link, Func<string, string?>? baseName = null)
    {
        var name = NameOf(link.Base, baseName);
        return link.Start == MissionStart.JobBoard
            ? $"On the job board of {name}"
            : $"At a launch from {name}{DelayText(link)}";
    }

    /// <summary>The start of a link without its base: "At a launch, after {delay} s", "At a launch" or "On the job
    /// board". A text that shows the base in another place uses it.</summary>
    public static string StartRuleText(ListLink link) =>
        link.Start == MissionStart.JobBoard ? "On the job board" : $"At a launch{DelayText(link)}";

    /// <summary>A base in plain words: "{name} ({nickname})", or the nickname when the base has no name.</summary>
    /// <param name="name">The name of the base in the game data, or null.</param>
    public static string BaseText(string nickname, string? name) =>
        name is { Length: > 0 } ? $"{name} ({nickname})" : nickname;

    /// <summary>The delay part of a launch start, or an empty text for a launch start with no delay.</summary>
    private static string DelayText(ListLink link) => link.Delay > 0 ? $", after {Seconds(link.Delay)} s" : "";

    private static string WindowRange(ListLink link, Func<StoryWindow, string> text)
    {
        var windows = MissionListLinks.Windows;
        var (first, last) = (text(windows[link.FirstWindow.Index]), text(windows[link.LastWindow.Index]));
        return link.LastWindow.Index == link.FirstWindow.Index
            ? first
            : $"{first} to {char.ToLowerInvariant(last[0])}{last[1..]}";
    }

    private static string NameOf(string nickname, Func<string, string?>? baseName) =>
        baseName?.Invoke(nickname) is { Length: > 0 } name ? name : nickname;

    private static string Seconds(float delay) => delay.ToString("0.##", CultureInfo.InvariantCulture);
}
