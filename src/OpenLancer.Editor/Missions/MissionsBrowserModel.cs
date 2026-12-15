using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Missions;

/// <summary>
/// The model of the Missions tab (section 5 of the M6a design): the column texts, and the rows, the story order, the
/// search matches and the bundles of the last run of the checks. The queries of <see cref="MissionSummary"/> and
/// <see cref="MissionStoryOrder"/> make them. The model keeps each result until the run, the toggle or the search
/// changes. So the tab does not make them again in each frame. The model makes no ImGui call, so the tests check it
/// (review finding RV12).
/// </summary>
internal sealed class MissionsBrowserModel
{
    /// <summary>The tooltips of the columns (section 13.1 of the M6a design).</summary>
    public static readonly IReadOnlyList<(string Name, string Tooltip)> Columns =
    [
        ("Slot", "The story slot. The game code has 14 slots in a fixed order."),
        ("Mission script", "The file that the game loads for this slot."),
        ("Link", "How the game starts the script. A slot script starts in its story slot. A new mission starts by its " +
                 "link in the mission list of a mod. Not linked: the game never starts the script."),
        ("Start stage", "The story stage when the mission starts. News and rumors use the stage."),
        ("Accept stage", "The story stage after the player accepts the mission. A success adds 1 to it."),
        ("Next mission", "The time when the next mission starts after a success. The game code sets it. A mod cannot change it."),
        ("State", "Base game: no mod changes this script. Changed: a mod patch changes it. Replaced: a mod has its own file " +
                  "at this path. Missing: no file is at this path."),
        ("Triggers", "The number of triggers in the script."),
        // A base-game problem is a warning (decision D410), so only the Warnings column has a hidden count.
        ("Errors", "Problems that make the game stop, drop an item or ignore a line."),
        ("Warnings", "Problems that can give a result that you do not expect. The number in brackets counts the hidden " +
                     "base-game messages."),
        ("OpenLancer", "What the OpenLancer engine runs of this script. The retail game runs all lines."),
    ];

    /// <summary>The index of the OpenLancer column. It is the last column, so the table can leave it out.</summary>
    public const int OpenLancerColumn = 10;

    /// <summary>The tooltip of the toggle "Story order".</summary>
    public const string StoryOrderTip =
        "Show the missions in the order of the story. Each story window shows the new missions that can start first " +
        "in it. The scripts without a link come last.";

    private (MissionRunResult? Result, bool ShowBaseGame, int NamesVersion, IReadOnlyList<MissionRow> Rows,
        Dictionary<string, MissionRow> ByPath) rows = (null, false, 0, [], []);
    private (MissionRunResult? Result, IReadOnlyList<StoryOrderPart> Parts) story = (null, []);
    private (MissionRunResult? Result, string Search, Dictionary<string, IReadOnlyList<MissionTrigger>> Matches) matches =
        (null, "", []);
    private (MissionRunResult? Result, IReadOnlyList<string> Systems) systems = (null, []);
    private (MissionRunResult? Result, MissionAudio? Audio, Dictionary<string, IReadOnlyList<MissionBundleRow>> Rows)
        bundles = (null, null, []);

    /// <summary>The rows of the scripts of a run, in the order of <see cref="MissionSummary.Rows"/>.</summary>
    /// <param name="showBaseGame">True while the base-game messages show.</param>
    /// <param name="baseName">The name of a base by its nickname, for the link texts, or null for the nicknames. The
    /// rows keep the names until the run, the toggle or <paramref name="namesVersion"/> changes.</param>
    /// <param name="namesVersion">A number that changes when a name of <paramref name="baseName"/> can change, for
    /// example <see cref="EditorSession.Version"/>. So a new name of a base shows at once in the link texts.</param>
    public IReadOnlyList<MissionRow> Rows(MissionRunResult result, bool showBaseGame,
        Func<string, string?>? baseName = null, int namesVersion = 0)
    {
        if (!ReferenceEquals(rows.Result, result) || rows.ShowBaseGame != showBaseGame ||
            rows.NamesVersion != namesVersion)
        {
            var made = MissionSummary.Rows(result, showBaseGame, baseName);
            rows = (result, showBaseGame, namesVersion, made, made.ToDictionary(r => r.Script.Path, VfsPath.Comparer));
        }

        return rows.Rows;
    }

    /// <summary>
    /// The parts of the story order of a run (see <see cref="MissionStoryOrder.Parts"/>), each with its rows that show.
    /// A part without rows that show does not come, except a story window while no search and no filter is on. So the
    /// tab shows each window of the story, and a search or a filter shows only the parts with a match.
    /// </summary>
    /// <param name="showBaseGame">True while the base-game messages show.</param>
    /// <param name="shows">True for a row that the search and the filters show.</param>
    /// <param name="filtered">True while a search or a filter is on.</param>
    /// <param name="baseName">The name of a base by its nickname, or null (see <see cref="Rows"/>).</param>
    /// <param name="namesVersion">The version of the names of <paramref name="baseName"/> (see <see cref="Rows"/>).</param>
    public IReadOnlyList<(StoryOrderPart Part, IReadOnlyList<MissionRow> Rows)> StoryOrder(MissionRunResult result,
        bool showBaseGame, Func<MissionRow, bool> shows, bool filtered, Func<string, string?>? baseName = null,
        int namesVersion = 0)
    {
        Rows(result, showBaseGame, baseName, namesVersion);
        if (!ReferenceEquals(story.Result, result))
            story = (result, MissionStoryOrder.Parts(result));
        var parts = new List<(StoryOrderPart, IReadOnlyList<MissionRow>)>();
        foreach (var part in story.Parts)
        {
            var shown = part.Scripts.Select(s => rows.ByPath[s.Path]).Where(shows).ToList();
            if (shown.Count > 0 || part.Kind == StoryOrderKind.Window && !filtered)
                parts.Add((part, shown));
        }

        return parts;
    }

    /// <summary>The triggers of a script that match the search, in file order (see
    /// <see cref="MissionSummary.MatchingTriggers"/>).</summary>
    public IReadOnlyList<MissionTrigger> MatchingTriggers(MissionRunResult result, MissionAnalysis analysis, string search)
    {
        if (!ReferenceEquals(matches.Result, result) || matches.Search != search)
            matches = (result, search, new Dictionary<string, IReadOnlyList<MissionTrigger>>(StringComparer.OrdinalIgnoreCase));
        if (!matches.Matches.TryGetValue(analysis.Script.Path, out var found))
            matches.Matches[analysis.Script.Path] = found = MissionSummary.MatchingTriggers(analysis, search);
        return found;
    }

    /// <summary>True when a row matches the search (see <see cref="MissionSummary.Matches"/>).</summary>
    public bool Matches(MissionRunResult result, MissionRow row, string search) =>
        MissionSummary.Matches(row, result.Of(row.Script.Path) is { } analysis
            ? MatchingTriggers(result, analysis, search)
            : [], search);

    /// <summary>The systems that the missions of a run name, in name order, for the filter.</summary>
    public IReadOnlyList<string> Systems(MissionRunResult result)
    {
        if (!ReferenceEquals(systems.Result, result))
            systems = (result, result.Analyses.Values.SelectMany(a => MissionSummary.Systems(a.Index))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList());
        return systems.Systems;
    }

    /// <summary>The bundle of a mission (see <see cref="MissionSummary.Bundle"/>). The comm lines of W with their
    /// audio give the number of comm lines without audio. Without them, the bundle gives no such number.</summary>
    public IReadOnlyList<MissionBundleRow> Bundle(MissionRunResult result, MissionAnalysis analysis, MissionAudio? audio)
    {
        if (!ReferenceEquals(bundles.Result, result) || !ReferenceEquals(bundles.Audio, audio))
            bundles = (result, audio,
                new Dictionary<string, IReadOnlyList<MissionBundleRow>>(StringComparer.OrdinalIgnoreCase));
        if (!bundles.Rows.TryGetValue(analysis.Script.Path, out var found))
            bundles.Rows[analysis.Script.Path] = found = MissionSummary.Bundle(result, analysis,
                audio?.Lines(analysis.Index).Count(l => l.PlaysSilent));
        return found;
    }

    /// <summary>Forgets the results, for example when the profile closes.</summary>
    public void Reset()
    {
        rows = (null, false, 0, [], []);
        story = (null, []);
        matches = (null, "", []);
        systems = (null, []);
        bundles = (null, null, []);
    }
}
