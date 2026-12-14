using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using Keys = OpenLancer.Data.Missions.MissionLinkFields.Keys;

namespace OpenLancer.Data.Missions;

/// <summary>A problem of the link checks and the script of its link.</summary>
/// <param name="Script">The install path in normal form of the script that the problem is about, or null when the link
/// names no path of the game data.</param>
/// <param name="Problem">The problem with its origin and its severity.</param>
public sealed record MissionLinkCheck(string? Script, Diagnostic Problem);

/// <summary>
/// The link checks of the missions outside the story slots. Rules L01 to L08 and L14 check each <c>[OLMission]</c>
/// section of the mission lists, also a section that the engine reader skips, because the reader keeps only the links
/// that it can read. Rules L09 to L13 check each script of the active mod that a section names. The editor, the save
/// gate and the agent tools show the problems.
/// </summary>
/// <remarks>Each message says what is wrong, what the retail game with the mission plugin does, and the fix (AGENTS.md
/// style rule 10). A problem of the active mod keeps the severity of its rule. A problem of another mod is a warning
/// (see <see cref="MissionOrigins"/>).</remarks>
public static class MissionLinkChecks
{
    /// <summary>The ids of the rules, in the order of the checks.</summary>
    public static readonly IReadOnlyList<string> Rules =
        ["L01", "L02", "L03", "L04", "L05", "L06", "L07", "L08", "L09", "L10", "L11", "L12", "L13", "L14"];

    /// <summary>The rules whose problems are errors for the active mod. The others are warnings.</summary>
    internal static readonly IReadOnlyList<string> ErrorRules =
        ["L01", "L02", "L03", "L04", "L05", "L06", "L07", "L10", "L13", "L14"];

    /// <summary>The message of rule L07: a link with <c>test = true</c>. The export gives it too (see
    /// <see cref="Export.ModExport"/>).</summary>
    internal const string TestText =
        "The link has test = true. Only a play of one mission writes this line, into its test layer. With it, the " +
        "game also starts the mission after its success and outside its windows. Remove the line.";

    /// <summary>
    /// Rules L01 to L08 and L14: the problems of each section of the lists, in the order of the engine reader. Each
    /// problem has the section as its target and the key of its line.
    /// </summary>
    /// <param name="world">The names of the game data. Rule L02 reads the bases.</param>
    /// <param name="ledger">Which mod changes which file and section. It gives each problem its mod.</param>
    /// <param name="activeModId">The active mod, or null.</param>
    public static IReadOnlyList<MissionLinkCheck> Sections(MissionListLinks links, MissionWorld world,
        IMissionLedger ledger, string? activeModId)
    {
        var places = links.Lists.SelectMany(l => l.Sections.Select((read, index) => new Place(l, index, read))).ToList();
        var good = GoodLinks(places);
        var result = new List<MissionLinkCheck>();
        var firsts = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in places)
        {
            var script = links.ScriptOf(place.Read);
            foreach (var problem in Check(place, good, firsts, world))
                result.Add(new MissionLinkCheck(script,
                    MissionOrigins.OfModFile(problem, place.List.Path, place.List.Mod, ledger, activeModId)));
        }
        return result;
    }

    /// <summary>True when rules L09 to L13 check a script: a script of the active mod without a story slot that a
    /// section of the lists names (see <see cref="MissionListLinks.Names"/>). A script without a link gets no problem of
    /// these rules, so a test script stays quiet.</summary>
    internal static bool ChecksScript(MissionScriptInfo script, MissionListLinks links, string? activeModId) =>
        script.Slot == null && activeModId != null && script.ModId == activeModId && links.Names(script.Path);

    /// <summary>
    /// Rules L09 to L12: the problems of a script that a link names. Each problem has the severity of its rule.
    /// <see cref="MissionOrigins"/> gives it its origin.
    /// </summary>
    internal static IReadOnlyList<Diagnostic> ScriptProblems(MissionIndex index)
    {
        var result = new List<Diagnostic>();
        var triggers = index.Triggers.Where(t => !t.IsDuplicate).ToList();
        var accepts = triggers.Where(t => t.StartsActive && t.WaitsForAccept).ToList();
        var save = Plain(index, "Act_Save");
        if (accepts.Count == 0)
            Add("L09", null, -1,
                $"No trigger starts with the mission and waits for the accept ('{Plain(index, "Cnd_MsnResponse")}' with " +
                "accept). The game accepts a new mission when it starts, so the script cannot react to the accept. Add " +
                "such a trigger.", "accept");
        foreach (var accept in accepts)
        {
            foreach (var line in accept.ActionsOf("Act_Save"))
                Add("L10", accept.Section, line.Entry,
                    $"Trigger '{accept.Nickname}' runs at the accept and has '{save}'. The game then saves the mission as " +
                    "not accepted. Move the save to a trigger after the accept.", accept.Nickname);
        }
        if (!triggers.Any(t => !accepts.Contains(t) && t.ActionsOf("Act_Save").Any()))
            Add("L11", null, -1,
                $"No trigger after the accept has '{save}'. The save that the game makes at the accept has no name in " +
                "the load list. Add a save early in the mission, so the player gets a named save.", "save");
        if (!triggers.Any(t => t.ActionsOf("Act_ChangeState").Any(l => MissionIndex.Is(l.Value(0), "succeed"))))
            Add("L12", null, -1,
                $"No line ends the mission with a success ('{Plain(index, "Act_ChangeState")}' with SUCCEED). The mission " +
                "can then start again, and the missions that wait for its success never start. Add the line where the " +
                "mission ends.", "succeed");
        return result;

        void Add(string rule, MissionSection? section, int entry, string message, string subject) =>
            result.Add(Problem(rule, section?.Ref, section != null && entry >= 0 ? section.Section[entry].Name : null,
                entry, message, subject));
    }

    /// <summary>
    /// Rule L13 for each script that the rules check (see <see cref="ChecksScript"/>): each conversation whose nickname
    /// another script that the game loads also has. Each problem has the origin of its script.
    /// </summary>
    /// <remarks>The game loads the script of a story slot and the script of a link that the engine reader keeps. It never
    /// loads another script, for example a draft without a link, so the conversations of such a script cannot clash.
    /// </remarks>
    /// <param name="linked">The analyses of the scripts that the rule checks.</param>
    /// <param name="scripts">The info with the links of each mission script.</param>
    /// <param name="sectionsOf">The sections of a script by its install path. The rule reads only the scripts that the
    /// game loads.</param>
    /// <param name="ledger">Which mod changes which script and section.</param>
    /// <param name="activeModId">The active mod, or null.</param>
    internal static IReadOnlyList<MissionLinkCheck> Dialogs(IEnumerable<MissionAnalysis> linked,
        IEnumerable<MissionScriptInfo> scripts, Func<string, IReadOnlyList<Section>> sectionsOf, IMissionLedger ledger,
        string? activeModId)
    {
        var checkedScripts = linked.ToList();
        if (checkedScripts.Count == 0)
            return [];
        // The scripts that the game loads and that have each conversation nickname, without letter case.
        var owners = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in scripts.Where(s => s.SlotState != MissionSlotState.NotLinked).Select(s => s.Path))
        {
            foreach (var name in sectionsOf(path).Where(s => MissionIndex.Is(s.Name, "Dialog")).Select(NicknameOf)
                         .OfType<string>())
            {
                if (!owners.TryGetValue(name, out var paths))
                    owners[name] = paths = [];
                paths.Add(path);
            }
        }
        var result = new List<MissionLinkCheck>();
        foreach (var analysis in checkedScripts)
        {
            var problems = new List<Diagnostic>();
            foreach (var dialog in analysis.Document.OfKind(MissionSectionKind.Conversation))
            {
                if (NicknameOf(dialog.Section) is not { } name ||
                    owners.GetValueOrDefault(name)?.FirstOrDefault(p => !VfsPath.Comparer.Equals(p, analysis.Script.Path))
                        is not { } other)
                    continue;
                var entry = Enumerable.Range(0, dialog.Section.Count)
                    .FirstOrDefault(i => MissionIndex.Is(dialog.Section[i].Name, "nickname"));
                problems.Add(Problem("L13", dialog.Ref, dialog.Section[entry].Name, entry,
                    $"Conversation '{name}' is also in script {MissionFiles.Display(other)}. The game keeps one list of " +
                    "conversations for all scripts, and the first conversation with a nickname wins. Give the " +
                    "conversation another nickname.", name));
            }
            result.AddRange(MissionOrigins.Apply(problems, null, analysis.Script, ledger, activeModId)
                .Select(p => new MissionLinkCheck(analysis.Script.Path, p)));
        }
        return result;
    }

    /// <summary>A section of a list in the order of the engine reader.</summary>
    /// <param name="Index">The index of the section in its list.</param>
    private sealed record Place(MissionListFile List, int Index, MissionLinkRead Read)
    {
        public MissionLinkFields Fields => Read.Fields;
    }

    /// <summary>The links that the engine reader keeps, by nickname: each section without a problem that skips it,
    /// whose nickname no earlier kept link has.</summary>
    private static Dictionary<string, Place> GoodLinks(IEnumerable<Place> places)
    {
        var good = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in places.Where(p => !p.Read.Skipped && p.Fields.Nickname != null))
            good.TryAdd(place.Fields.Nickname!, place);
        return good;
    }

    /// <summary>The problems of one section, in the order of the rules.</summary>
    /// <param name="good">The links that the reader keeps.</param>
    /// <param name="firsts">The first section of each nickname before this section. The check adds the section.</param>
    private static List<Diagnostic> Check(Place place, IReadOnlyDictionary<string, Place> good,
        Dictionary<string, Place> firsts, MissionWorld world)
    {
        var read = place.Read;
        var fields = place.Fields;
        var target = new SectionRef(place.List.Path, place.List.IdentityOf(place.Index));
        var id = fields.Nickname ?? target.Id.ToString();
        var result = new List<Diagnostic>();
        const string Skips = "The game skips the link, so the mission never starts.";

        foreach (var problem in read.Problems.Where(p => p.Kind == MissionLinkProblemKind.ScriptNotFound))
            Add("L01", problem.Key, $"{problem.Message} {Skips} Make the script at this path, or remove the link.");

        if (fields.Base is { } baseName && world.Knows(MissionValueKind.Base) && !world.Has(MissionValueKind.Base, baseName))
            Add("L02", Keys.Base,
                $"Base '{baseName}' does not exist in the game data. The game never starts the mission. Pick a base of " +
                "the game data.");

        foreach (var problem in read.Problems.Where(p => p.Kind == MissionLinkProblemKind.ScriptTooLong))
            Add("L03", problem.Key, $"{problem.Message} {Skips} Use a shorter script path.");

        foreach (var after in fields.After.Where(a => !good.ContainsKey(a)).Distinct(StringComparer.OrdinalIgnoreCase))
            Add("L04", Keys.After,
                $"Missions done first names '{after}', but the game has no link with this nickname. So that mission " +
                "never gets a success, and the game never starts this mission. Link the script of " +
                $"'{after}', or remove it from Missions done first.", after);
        if (fields.Nickname is { } nickname && good.GetValueOrDefault(nickname) == place && Loop(nickname, good) is { } loop)
            Add("L04", Keys.After,
                $"Missions done first make a loop: {string.Join(", then ", loop)}. Each mission of the loop waits for " +
                "the success of another one, so the game never starts them. Remove a mission from Missions done " +
                "first.", loop[1]);

        foreach (var problem in read.Problems.Where(p => p.Kind == MissionLinkProblemKind.LastWindowFirst))
            Add("L05", problem.Key, $"{problem.Message} {Skips} Pick a last window at or after the first window.");

        if (fields.Nickname is { } name)
        {
            if (firsts.TryGetValue(name, out var first))
                Add("L06", Keys.Nickname,
                    $"Nickname '{name}' is also the nickname of an earlier link " +
                    (first.List == place.List ? "in this list" : $"in the list of mod {first.List.Mod}") +
                    ". Saves name a link by its nickname, and the game keeps only the first good link with a nickname. " +
                    "Give each link its own nickname.");
            else
                firsts[name] = place;
        }

        if (fields.Test)
            Add("L07", Keys.Test, TestText);

        if (fields.WorthMin is { } worth && fields.FirstWindow is { } window && StoryStartWorth(window) is var (label, limit) &&
            worth >= limit)
            Add("L08", Keys.WorthMin, string.Format(CultureInfo.InvariantCulture,
                "Worth at least is {0:N0} credits. In the window '{1}', the game starts the next story mission at a " +
                "worth of about {2:N0} credits. So that mission can start first. Use less than {2:N0} credits.",
                worth, label, limit));

        foreach (var problem in read.Problems.Where(p => p.Skips && p.Kind is not (MissionLinkProblemKind.ScriptNotFound
                     or MissionLinkProblemKind.ScriptTooLong or MissionLinkProblemKind.LastWindowFirst)))
            Add("L14", problem.Key, $"{problem.Message} {Skips} {Fix(problem)}");
        return result;

        void Add(string rule, string key, string message, string? value = null) =>
            result.Add(Problem(rule, target, key, EntryOf(read.Section, key, value), message, $"{id}|{key}|{value}"));
    }

    /// <summary>The fix of a problem of rule L14.</summary>
    private static string Fix(MissionLinkProblem problem) => problem.Kind switch
    {
        MissionLinkProblemKind.NoNickname or MissionLinkProblemKind.NoScript or MissionLinkProblemKind.NoStart or
            MissionLinkProblemKind.NoBase or MissionLinkProblemKind.NoFirstWindow =>
            $"Give the link a value of {MissionLinkFields.NameOf(problem.Key)}.",
        MissionLinkProblemKind.NoOfferText or MissionLinkProblemKind.NoOfferIcon =>
            "Give the offer this value, or start the mission at a launch.",
        _ => $"Change the value of {MissionLinkFields.NameOf(problem.Key)}.",
    };

    /// <summary>
    /// The window label and the worth at which the story starts its next mission in a window, from the worth gaps of
    /// the slot table. The player starts the window with at least the worth gaps of the earlier windows, and the story
    /// waits for the worth gap of the window. Null after the story, because that window stays open.
    /// </summary>
    private static (string Label, long Worth)? StoryStartWorth(MissionWindow window)
    {
        var windows = MissionListLinks.Windows;
        return windows[window.Index].WorthGap is { } gap
            ? (windows[window.Index].Label, windows.Take(window.Index).Sum(w => (long)(w.WorthGap ?? 0)) + gap)
            : null;
    }

    /// <summary>The nicknames of a loop of the missions done first from a link back to the link, or null. Only the
    /// links that the reader keeps count.</summary>
    private static List<string>? Loop(string start, IReadOnlyDictionary<string, Place> good)
    {
        var path = new List<string> { good[start].Fields.Nickname! };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start };
        return Walk(start) ? path : null;

        bool Walk(string from)
        {
            foreach (var next in good[from].Fields.After)
            {
                if (!good.TryGetValue(next, out var link))
                    continue;
                if (next.Equals(start, StringComparison.OrdinalIgnoreCase))
                {
                    path.Add(link.Fields.Nickname!);
                    return true;
                }
                if (!seen.Add(next))
                    continue;
                path.Add(link.Fields.Nickname!);
                if (Walk(next))
                    return true;
                path.RemoveAt(path.Count - 1);
            }
            return false;
        }
    }

    /// <summary>The index of the line of a key in a section: the line with the value, else the last line of the key,
    /// because the reader uses the last line. -1 when the section has no such line.</summary>
    private static int EntryOf(MissionListSection section, string key, string? value)
    {
        var index = -1;
        for (var i = 0; i < section.Lines.Count; i++)
        {
            var line = section.Lines[i];
            if (!line.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                continue;
            if (value != null && line.Value.Equals(value, StringComparison.OrdinalIgnoreCase))
                return i;
            index = i;
        }
        return index;
    }

    private static Diagnostic Problem(string rule, SectionRef? target, string? key, int entry, string message,
        string subject) =>
        new(MissionChecks.SeverityOf(rule), MissionChecks.Source, message)
        {
            Target = target,
            Key = key,
            EntryIndex = entry,
            Rule = rule,
            Subject = $"{rule}|{subject}",
        };

    private static string? NicknameOf(Section section) =>
        section.FirstOrDefault(e => MissionIndex.Is(e.Name, "nickname") && e.Count > 0)?[0].ToString()?.Trim() is
            { Length: > 0 } name
            ? name
            : null;

    /// <summary>The plain name of a key of the schema, as the editor shows it.</summary>
    private static string Plain(MissionIndex index, string key) => index.Schema.Name(key)?.Plain ?? key;
}
