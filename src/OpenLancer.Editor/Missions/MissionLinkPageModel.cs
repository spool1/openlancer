using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using OpenLancer.Studio.Commands;
using Keys = OpenLancer.Data.Missions.MissionLinkFields.Keys;

namespace OpenLancer.Editor.Missions;

/// <summary>A row of the field "Missions done first" of the Mission link page.</summary>
/// <param name="Nickname">The nickname of the link that the row names, or null when the script has no link.</param>
/// <param name="Script">The install path of the script of the row, or null when no link has the nickname.</param>
/// <param name="Text">The text of the row.</param>
internal sealed record LinkAfterRow(string? Nickname, string? Script, string Text)
{
    /// <summary>True when no link has the nickname of the row.</summary>
    public bool Missing => Script == null;
}

/// <summary>A choice of the picker of "Missions done first": a new mission that the game keeps a link of.</summary>
/// <param name="Script">The install path of the script.</param>
/// <param name="Nickname">The nickname of the link.</param>
/// <param name="Text">The text of the choice.</param>
internal sealed record LinkChoice(string Script, string Nickname, string Text);

/// <summary>
/// The answer to the last change of the Mission link page that wrote nothing: the field and the reason. The fields then
/// show the values of the change, so the user can fix the field with the reason. The next change runs the command with
/// these values again.
/// </summary>
/// <param name="Script">The install path of the script of the page.</param>
/// <param name="Key">The list key of the field of the reason, or an empty text for the link as a whole.</param>
/// <param name="Message">The reason.</param>
internal sealed record LinkRefusal(string Script, string Key, string Message)
{
    /// <summary>The values of the change, or null when the typed text was not a value. Then the fields keep the values
    /// of the link.</summary>
    public SetMissionLink? Values { get; init; }

    /// <summary>The revision of the session at the refusal. A refusal stays only while the revision stays. An Undo, a
    /// Redo or a change from outside the page makes a new revision, and the page then shows the link again.</summary>
    public long Revision { get; init; }

    /// <summary>The answer to a change of the page: the refusal of its first error, or null when the change ran.</summary>
    /// <param name="batch">The batch of the change.</param>
    /// <param name="result">The result of the batch, or null when it did not run.</param>
    public static LinkRefusal? After(string script, MissionBatch batch, MissionEditResult? result)
    {
        if (result is not { Status: EditStatus.Refused } || result.Errors.FirstOrDefault() is not { } error)
            return null;
        // A change of the fields keeps its values. A change of the lines removes one row, and the fields keep the link.
        return new LinkRefusal(script, KeyOf(error.Field), error.Message)
        {
            Values = batch.Commands is [SetMissionLink { Lines: null } values] ? values : null,
            Revision = result.Revision,
        };
    }

    /// <summary>The list key of a field of an error, or an empty text when the error names no field of the page.</summary>
    internal static string KeyOf(string? field) =>
        field != null && MissionLinkPageModel.FieldKeys.FirstOrDefault(k => k.Equals(field, StringComparison.OrdinalIgnoreCase))
            is { } key
            ? key
            : "";
}

/// <summary>The inputs of the Mission link page: the last run, and the functions of the session. A test gives fixed
/// functions.</summary>
/// <param name="Result">The last run, with the links of W.</param>
internal sealed record LinkPageContext(MissionRunResult Result)
{
    /// <summary>The id of the active mod, or null.</summary>
    public string? ActiveMod { get; init; }

    /// <summary>Why the user cannot change the link, or null.</summary>
    public string? ReadOnly { get; init; }

    /// <summary>Gives the plain text of an offer text, or null. The flag is true for the briefing, whose text id is an
    /// infocard.</summary>
    public Func<MissionText, bool, string?> Text { get; init; } = (_, _) => null;

    /// <summary>Gives the name of a base by its nickname, or null.</summary>
    public Func<string, string?> BaseName { get; init; } = _ => null;

    /// <summary>The answer to the last change that wrote nothing, or null.</summary>
    public LinkRefusal? Refusal { get; init; }

    /// <summary>The revision of the session. The page drops a refusal of another revision.</summary>
    public long Revision { get; init; }
}

/// <summary>
/// The Mission link page of the Inspector: the link of the open mission to the story, as named typed fields. The link is
/// one <c>[OLMission]</c> section of a mission list. Each change makes one command <see cref="SetMissionLink"/> with
/// all fields of the link, so each change is one Undo step. "Remove link" makes one <see cref="RemoveMissionLink"/>. The
/// model has no ImGui, so the tests check it.
/// </summary>
internal sealed record MissionLinkPageModel
{
    /// <summary>The info icon of the page.</summary>
    public static HelpText Help => MissionSchema.Retail.Help["missionLink"];

    /// <summary>The list keys of the fields of the page, in the order of the page.</summary>
    public static readonly IReadOnlyList<string> FieldKeys =
    [
        Keys.Script, Keys.Nickname, Keys.FirstWindow, Keys.LastWindow, Keys.Start, Keys.Base, Keys.Delay, Keys.WorthMin,
        Keys.After, Keys.OfferTitle, Keys.OfferText, Keys.OfferBriefing, Keys.OfferIcon, Keys.OfferReward,
    ];

    /// <summary>The values of the field "Start" and their plain names.</summary>
    public static readonly IReadOnlyList<(string Value, string Label)> Starts =
        [(Launch, "At a launch from a base"), (JobBoard, "On the job board of a base")];

    /// <summary>The plain names of the six icons of the job board, from icon 1.</summary>
    public static readonly IReadOnlyList<string> Icons =
        ["Destroy ships", "Destroy an installation", "Assassinate", "Destroy contraband", "Bounty hunt", "Retrieve cargo"];

    public const string Launch = "launch";
    public const string JobBoard = "jobboard";
    public const string NotSet = "Not set";

    // The tooltips of the fields (UI rule 9).
    public const string ScriptTip = "The mission script of the link: the open mission. The game starts it as a new " +
                                    "mission outside the 14 story slots.";
    public const string NicknameTip = "The name of the link. The editor makes it at the first change. The editor does " +
                                      "not change a good nickname later, because saves name the mission by it.";
    public const string FirstWindowTip = "The first story window in which the game can start the mission. In a story " +
                                         "window, no story mission runs, and the story waits for the worth of the player.";
    public const string LastWindowTip = "The last story window in which the game can start the mission. The default is " +
                                        "After the story. That window stays open.";
    public const string StartTip = "How the mission starts: some seconds after the player launches from the base, or " +
                                   "when the player accepts the offer on the job board of the base.";
    public const string BaseTip = "The base of the start.";
    public const string DelayTip = "The seconds from the launch to the start of the mission, from 0 to 60. An empty " +
                                   "field gives 3 seconds.";
    public const string WorthTip = "The worth in credits that the player needs before the mission can start. An empty " +
                                   "field gives no rule.";
    public const string AfterTip = "The new missions that must have a success before this mission can start. The order " +
                                   "of the rows has no effect.";
    public const string AfterRowTip = "Pick another new mission with a link.";
    public const string AddAfterTip = "Adds a new mission with a link. This mission then waits for its success.";
    public const string OfferTitleTip = "The title of the offer on the job board. The editor writes it into the texts " +
                                        "of the mod.";
    public const string OfferTextTip = "The short text of the offer on the job board.";
    public const string BriefingTip = "The briefing of the offer. A line break starts a new paragraph.";
    public const string IconTip = "The icon of the offer on the job board.";
    public const string RewardTip = "The reward in credits that the offer shows. The script pays its own reward.";
    public const string RemoveTip = "Removes the link from the mission list of the mod. The script stays, but the game " +
                                    "then never starts it.";
    public const string RawTip = "The section of the link in the mission list, with the marks of the link checks.";

    /// <summary>The text of a script without a link and without values.</summary>
    public const string NotLinkedText = "No mission list links this script, so the game never starts it. Set the first " +
                                        "window, the start and the base to link it to the story.";

    /// <summary>The text of a change that wrote nothing.</summary>
    public const string RefusedText = "The link does not change until each field has a value that the game can use. Fix " +
                                      "the field with the mark, or click Discard.";

    /// <summary>The install path of the script in normal form.</summary>
    public required string Script { get; init; }

    /// <summary>Why the user cannot change the link, or null.</summary>
    public string? ReadOnly { get; init; }

    /// <summary>The list of the link, or null for a script without a link.</summary>
    public MissionListFile? List { get; init; }

    /// <summary>The index of the section of the link in <see cref="List"/>, or -1.</summary>
    public int Index { get; init; } = -1;

    /// <summary>The read of the section of the link, or null for a script without a link.</summary>
    public MissionLinkRead? Read { get; init; }

    /// <summary>The values that the fields show: the values of a refused change, else the values of the link.</summary>
    public required SetMissionLink Values { get; init; }

    /// <summary>The answer to the last change that wrote nothing, or null.</summary>
    public LinkRefusal? Refusal { get; init; }

    /// <summary>The revision of the session of the model.</summary>
    public long Revision { get; init; }

    /// <summary>The rows of "Missions done first".</summary>
    public IReadOnlyList<LinkAfterRow> AfterRows { get; init; } = [];

    /// <summary>The new missions with a link that "Missions done first" can add.</summary>
    public IReadOnlyList<LinkChoice> AfterChoices { get; init; } = [];

    /// <summary>The problems of each field by its list key. The key of an empty text holds the problems of the link as
    /// a whole, for example the line <c>test</c>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> Problems { get; init; } =
        new Dictionary<string, IReadOnlyList<Diagnostic>>();

    /// <summary>The name of the base of the start, or null.</summary>
    public string? BaseName { get; init; }

    /// <summary>The marks of the link checks on the lines of <see cref="Raw"/>: a problem of a line marks its line, and
    /// a problem of the section marks the header.</summary>
    public IReadOnlyList<RawMark> RawMarks { get; init; } = [];

    /// <summary>True when a section of a mission list links the script.</summary>
    public bool Linked => Read != null;

    /// <summary>The nickname of the link, or null.</summary>
    public string? Nickname => Read?.Fields.Nickname;

    /// <summary>The path of the script below the DATA folder, as the page shows it.</summary>
    public string ScriptText => MissionFiles.Display(Script);

    /// <summary>True when the page shows the field "Delay": for a launch start.</summary>
    public bool ShowsDelay => Shows(Keys.Delay, Values.Start);

    /// <summary>True when the page shows the offer fields: for a start on the job board.</summary>
    public bool ShowsOffer => Shows(Keys.OfferTitle, Values.Start);

    /// <summary>True when the page shows the field of a list key for a start (UI rule 4): the delay only for a launch
    /// start, and the offer fields only for a start on the job board.</summary>
    private static bool Shows(string key, string? start) => key switch
    {
        Keys.Delay => start == Launch,
        Keys.OfferTitle or Keys.OfferText or Keys.OfferBriefing or Keys.OfferIcon or Keys.OfferReward => start == JobBoard,
        _ => true,
    };

    /// <summary>Why a change of a field other than a row of "Missions done first" cannot run, or null. A change writes
    /// all fields of the link. A row whose nickname no link has cannot be a value of a change, so the change would
    /// remove the row.</summary>
    public string? Blocked => AfterRows.FirstOrDefault(r => r.Missing) is { } row
        ? $"Remove the row '{row.Nickname}' of Missions done first before you change another field. A change writes " +
          "each field of the link, and no link has this nickname."
        : null;

    /// <summary>The problems of a field by its list key, or none.</summary>
    public IReadOnlyList<Diagnostic> ProblemsOf(string key) => Problems.GetValueOrDefault(key) ?? [];

    /// <summary>The model of the link of a script.</summary>
    /// <param name="script">The install path of the script.</param>
    public static MissionLinkPageModel Of(string script, LinkPageContext context)
    {
        var path = VfsPath.Normalize(script) ?? script;
        var links = context.Result.Links;
        var (list, index) = SectionOf(links, path, context.ActiveMod);
        var read = list?.Sections[index];
        var good = GoodLinks(links);
        // A refusal of an older revision is stale: an Undo, a Redo or a change from outside the page came after it.
        var refusal = context.Refusal is { } r && VfsPath.Comparer.Equals(r.Script, path) && r.Revision == context.Revision
            ? r
            : null;

        (string?, string?, string?) offers = read?.Fields is { } f
            ? (TextOf(f.OfferTitle, false), TextOf(f.OfferText, false), TextOf(f.OfferBriefing, true))
            : (null, null, null);
        var rows = refusal?.Values is { } draft
            ? draft.After.Select(a => RowOfScript(good, VfsPath.Normalize(a.Path) ?? a.Path)).ToList()
            : (read?.Fields.After ?? []).Select(n => RowOf(good, n)).ToList();
        var values = refusal?.Values ?? Normal(read == null
            ? new SetMissionLink(new ScriptRef(path))
            : ValuesOf(path, read.Fields, offers, rows));
        var slots = context.Result.Scripts.Where(s => s.Slot != null).Select(s => s.Path).ToHashSet(VfsPath.Comparer);
        var chosen = rows.Select(r => r.Script).OfType<string>().ToHashSet(VfsPath.Comparer);
        var choices = good.Where(g => g.Script != null && !VfsPath.Comparer.Equals(g.Script, path) &&
                                      !slots.Contains(g.Script) && !chosen.Contains(g.Script))
            .Select(g => new LinkChoice(g.Script!, g.Nickname, ChoiceText(g.Script!, g.Nickname))).ToList();
        var sectionProblems = list != null && read != null ? SectionProblems(context.Result, list, index, read) : [];

        return new MissionLinkPageModel
        {
            Script = path,
            ReadOnly = context.ReadOnly,
            List = list,
            Index = index,
            Read = read,
            Values = values,
            Refusal = refusal,
            Revision = context.Revision,
            AfterRows = rows,
            AfterChoices = choices,
            // While the fields show the values of a refused change, the problems of the section are not about them.
            Problems = ProblemsOf(context.Result, path, refusal?.Values == null ? sectionProblems : [], refusal,
                key => key == Keys.Nickname ? read?.Fields.Nickname != null : Shows(key, values.Start)),
            BaseName = values.Base is { } name ? context.BaseName(name) : null,
            RawMarks = IniLint.Marks(sectionProblems.Select(p => (p.EntryIndex >= 0 ? p.EntryIndex + 1 : 0, p)),
                showBaseGame: true),
        };

        string? TextOf(MissionText? text, bool infocard) => text is { } value ? context.Text(value, infocard) : null;
    }

    /// <summary>
    /// Gives the plain text of an offer text of a session: the text of a placeholder of the mod, or the text of a text
    /// id of the game data. An infocard gives its plain text, one paragraph on each line. Each line ends with a LF, as
    /// in a text field.
    /// </summary>
    /// <param name="name">Gives the text of a string resource.</param>
    /// <param name="info">Gives the plain text of an infocard.</param>
    public static Func<MissionText, bool, string?> TextsOf(EditSession edits, Func<int, string> name,
        Func<int, string> info) => (text, infocard) =>
    {
        if (text.Placeholder is { } value)
        {
            if (!StringPlaceholder.TryParse(value, out var placeholder) || edits.Text(placeholder) is not { } own)
                return null;
            return Lines(placeholder.Kind == StringKind.Infocard ? ItemTexts.PlainText(own) : own);
        }
        var id = (int)Math.Min(text.Ids, int.MaxValue);
        return (infocard ? info(id) : name(id)) is { Length: > 0 } found ? Lines(found) : null;
    };

    /// <summary>A text with a LF at the end of each line but the last, as a text field gives it.</summary>
    private static string Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The section of the link of a script: the first section of the list of the active mod that names the
    /// script, else the first section of another list that names it. (null, -1) when no section names it.</summary>
    private static (MissionListFile? List, int Index) SectionOf(MissionListLinks links, string script, string? activeMod)
    {
        (MissionListFile?, int) other = (null, -1);
        foreach (var list in links.Lists)
        {
            for (var i = 0; i < list.Sections.Count; i++)
            {
                if (!VfsPath.Comparer.Equals(links.ScriptOf(list.Sections[i]), script))
                    continue;
                if (string.Equals(list.Mod, activeMod, StringComparison.OrdinalIgnoreCase))
                    return (list, i);
                if (other.Item1 == null)
                    other = (list, i);
                break;
            }
        }
        return other;
    }

    /// <summary>The links that the engine reader keeps, in its order: the first section of each nickname without a
    /// problem that skips it, with the install path of its script.</summary>
    private static List<(string Nickname, string? Script)> GoodLinks(MissionListLinks links)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return links.Lists.SelectMany(l => l.Sections)
            .Where(s => !s.Skipped && s.Fields.Nickname is { } name && seen.Add(name))
            .Select(s => (s.Fields.Nickname!, links.ScriptOf(s))).ToList();
    }

    /// <summary>The row of a nickname of a list line.</summary>
    private static LinkAfterRow RowOf(List<(string Nickname, string? Script)> good, string nickname) =>
        good.FirstOrDefault(g => g.Nickname.Equals(nickname, StringComparison.OrdinalIgnoreCase)) is { Script: { } script }
            ? new LinkAfterRow(nickname, script, ChoiceText(script, nickname))
            : new LinkAfterRow(nickname, null, $"Missing: {nickname}");

    /// <summary>The row of a script of a refused change: the nickname of the first good link of the script, or none.</summary>
    private static LinkAfterRow RowOfScript(List<(string Nickname, string? Script)> good, string script) =>
        good.FirstOrDefault(g => g.Script != null && VfsPath.Comparer.Equals(g.Script, script)).Nickname is { } name
            ? new LinkAfterRow(name, script, ChoiceText(script, name))
            : new LinkAfterRow(null, script, $"{MissionFiles.Display(script)} (no link)");

    private static string ChoiceText(string script, string nickname) => $"{MissionFiles.Display(script)} ({nickname})";

    /// <summary>The values of the fields of a link. A row without a link is not a value.</summary>
    private static SetMissionLink ValuesOf(string script, MissionLinkFields fields,
        (string? Title, string? Text, string? Briefing) offers, IReadOnlyList<LinkAfterRow> rows) =>
        new(new ScriptRef(script))
        {
            FirstWindow = fields.FirstWindow?.Name,
            LastWindow = fields.LastWindow?.Name,
            Start = fields.Start switch
            {
                MissionStart.Launch => Launch,
                MissionStart.JobBoard => JobBoard,
                _ => null,
            },
            Base = fields.Base,
            Delay = fields.Delay,
            WorthMin = fields.WorthMin,
            After = rows.Where(r => !r.Missing).Select(r => new ScriptRef(r.Script!)).ToList(),
            OfferTitle = offers.Title,
            OfferText = offers.Text,
            OfferBriefing = offers.Briefing,
            OfferIcon = fields.OfferIcon,
            OfferReward = fields.OfferReward,
        };

    /// <summary>The values without the fields that have no effect for the start (UI rule 4): the offer fields of a
    /// launch start, and the delay of a start on the job board.</summary>
    private static SetMissionLink Normal(SetMissionLink values) => values.Start switch
    {
        Launch => values with
        {
            OfferTitle = null, OfferText = null, OfferBriefing = null, OfferIcon = null, OfferReward = null,
        },
        JobBoard => values with { Delay = null },
        _ => values,
    };

    /// <summary>
    /// The problems of each field. A refused change gives its reason at its field. The link checks of the section and a
    /// delay outside its range show at their fields. The script rules of a linked script show at the field
    /// "Script". The problem of a field that the page does not show goes to the top of the page.
    /// </summary>
    /// <param name="section">The problems of the section of the link.</param>
    /// <param name="shown">True when the page shows the field of a list key.</param>
    private static Dictionary<string, IReadOnlyList<Diagnostic>> ProblemsOf(MissionRunResult result, string script,
        IReadOnlyList<Diagnostic> section, LinkRefusal? refusal, Func<string, bool> shown)
    {
        var problems = new Dictionary<string, List<Diagnostic>>(StringComparer.OrdinalIgnoreCase);
        void Add(string? key, Diagnostic problem)
        {
            var field = LinkRefusal.KeyOf(key) is var known && shown(known) ? known : "";
            if (!problems.TryGetValue(field, out var at))
                problems[field] = at = [];
            at.Add(problem);
        }

        if (refusal != null)
            Add(refusal.Key, Diagnostic.Error(MissionChecks.Source, refusal.Message));
        foreach (var problem in section)
            Add(problem.Key, problem);

        foreach (var problem in result.Of(script)?.Problems.Where(p => p.Rule is "L09" or "L10" or "L11" or "L12") ?? [])
            Add(Keys.Script, problem);
        foreach (var check in result.LinkChecks.Where(c => c.Problem.Rule == "L13" &&
                                                           VfsPath.Comparer.Equals(c.Script, script)))
            Add(Keys.Script, check.Problem);
        return problems.ToDictionary(p => p.Key, p => (IReadOnlyList<Diagnostic>)p.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The problems of the section of the link: the link checks of the section, and a delay outside its
    /// range. The reader keeps such a delay, so no link check has it.</summary>
    private static List<Diagnostic> SectionProblems(MissionRunResult result, MissionListFile list, int index,
        MissionLinkRead read)
    {
        var target = new SectionRef(list.Path, list.IdentityOf(index));
        var problems = result.LinkChecks.Where(c => target.Equals(c.Problem.Target)).Select(c => c.Problem).ToList();
        foreach (var problem in read.Problems.Where(p => !p.Skips))
        {
            var entry = -1;
            for (var i = 0; i < read.Section.Lines.Count; i++)
            {
                if (read.Section.Lines[i].Key.Equals(problem.Key, StringComparison.OrdinalIgnoreCase))
                    entry = i;
            }
            problems.Add(Diagnostic.Warning(MissionChecks.Source, problem.Message) with
            {
                Target = target, Key = problem.Key, EntryIndex = entry,
            });
        }
        return problems;
    }

    /// <summary>The plain name of a field by its list key, for example "Worth at least".</summary>
    public static string Label(string key) => MissionLinkFields.NameOf(key);

    /// <summary>The text of the first window: its plain name, or "Not set".</summary>
    public string FirstWindowText => WindowText(Values.FirstWindow) ?? NotSet;

    /// <summary>The text of the last window: its plain name, or "After the story" for the default.</summary>
    public string LastWindowText => WindowText(Values.LastWindow) ?? MissionListLinks.Windows[^1].Label;

    /// <summary>The choices of the field "First window": each story window.</summary>
    public static IReadOnlyList<StoryWindow> FirstWindows => MissionListLinks.Windows;

    /// <summary>The choices of the field "Last window": the first window and each later window.</summary>
    public IReadOnlyList<StoryWindow> LastWindows =>
        MissionListLinks.Windows.Where(w => w.Window.Index >= (Window(Values.FirstWindow)?.Index ?? 0)).ToList();

    /// <summary>The text of the field "Start": its plain name, or "Not set".</summary>
    public string StartText => Starts.FirstOrDefault(s => s.Value == Values.Start).Label ?? Values.Start ?? NotSet;

    /// <summary>The text of the field "Base": the name and the nickname, or the nickname, or "Not set".</summary>
    public string BaseText => Values.Base is not { } nickname ? NotSet
        : BaseName is { Length: > 0 } name ? $"{name} ({nickname})"
        : nickname;

    /// <summary>The text of the field "Delay", or an empty text for the default.</summary>
    public string DelayText => Values.Delay is { } delay ? MissionLinkFields.NumberText(delay) : "";

    /// <summary>The text of a whole number field, or an empty text for no value.</summary>
    public static string NumberText(uint? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>The number of a typed text, or null for an empty text. The problem tells why a text is not a
    /// number.</summary>
    /// <param name="key">The list key of the field.</param>
    public static (double? Value, string? Problem) Number(string key, string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            return (null, null);
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
               double.IsFinite(value)
            ? (value, null)
            : (null, $"{Label(key)} '{trimmed}' is not a number. Type a number, or clear the field.");
    }

    /// <summary>The whole number of a typed text, or null for an empty text. The problem tells why a text is not a whole
    /// number from 0.</summary>
    /// <param name="key">The list key of the field.</param>
    public static (uint? Value, string? Problem) WholeNumber(string key, string text)
    {
        var trimmed = text.Trim().Replace(",", "", StringComparison.Ordinal);
        if (trimmed.Length == 0)
            return (null, null);
        return uint.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? (value, null)
            : (null, $"{Label(key)} '{text.Trim()}' is not a whole number of credits from 0. Type a whole number, or " +
                     "clear the field.");
    }

    /// <summary>The refusal of a typed text that is not a value: the reason at its field. The fields keep the values of
    /// the refused change before it, or the values of the link.</summary>
    /// <param name="key">The list key of the field.</param>
    /// <param name="problem">Why the text is not a value, from <see cref="Number"/> or <see cref="WholeNumber"/>.</param>
    public LinkRefusal TypedRefusal(string key, string problem) =>
        new(Script, key, problem) { Values = Refusal?.Values, Revision = Revision };

    /// <summary>The value of a typed offer text: the text without the blanks at its ends, or null for an empty
    /// text.</summary>
    public static string? OfferValue(string text) => text.Trim() is { Length: > 0 } value ? value : null;

    /// <summary>The text of the field "Offer icon": the plain name of the icon, or "Not set".</summary>
    public string IconText => Values.OfferIcon is { } icon && icon >= 1 && icon <= Icons.Count
        ? IconName((int)icon)
        : Values.OfferIcon?.ToString(CultureInfo.InvariantCulture) ?? NotSet;

    /// <summary>The plain name of an icon from 1, with its number.</summary>
    public static string IconName(int icon) => $"{icon.ToString(CultureInfo.InvariantCulture)}: {Icons[icon - 1]}";

    private static MissionWindow? Window(string? name) => name == null ? null : MissionWindow.Find(name);

    private static string? WindowText(string? name) => name == null ? null
        : Window(name) is { } window ? MissionListLinks.Windows[window.Index].Label
        : name;

    /// <summary>
    /// The command of a change of a field: the values with the change, without the fields that have no effect for the
    /// start. Null while <see cref="Blocked"/> or <see cref="ReadOnly"/> has a reason.
    /// </summary>
    /// <param name="key">The list key of the field.</param>
    public MissionBatch? Set(string key, Func<SetMissionLink, SetMissionLink> change) =>
        ReadOnly != null || Blocked != null
            ? null
            : new MissionBatch($"Set {Label(key)} of the link", [Normal(change(Values))]);

    /// <summary>The command that adds a mission to "Missions done first".</summary>
    /// <param name="script">The install path of the script of the mission.</param>
    public MissionBatch? AddAfter(string script) =>
        Set(Keys.After, v => v with { After = [.. v.After, new ScriptRef(script)] });

    /// <summary>The command that puts another mission into a row of "Missions done first".</summary>
    public MissionBatch? ChangeAfter(int row, string script) =>
        Set(Keys.After, v => v with { After = AfterRefs((s, i) => i == row ? script : s) });

    /// <summary>
    /// The command that removes a row of "Missions done first". Without a refused change, the command writes the lines
    /// of the section without the line of the row. So it also removes a row whose nickname no link has, and it changes
    /// no other line.
    /// </summary>
    public MissionBatch? RemoveAfter(int row)
    {
        if (ReadOnly != null || row < 0 || row >= AfterRows.Count)
            return null;
        if (Refusal?.Values != null || Read == null)
            return Set(Keys.After, v => v with { After = AfterRefs((s, i) => i == row ? null : s) });
        var lines = Read.Section.Lines;
        var at = lines.Select((l, i) => (Line: l, Index: i))
            .Where(l => l.Line.Key.Equals(Keys.After, StringComparison.OrdinalIgnoreCase) && l.Line.Value.Length > 0)
            .ElementAt(row).Index;
        return new MissionBatch($"Set {Label(Keys.After)} of the link",
        [
            new SetMissionLink(new ScriptRef(Script))
            {
                Lines = lines.Where((_, i) => i != at).Select(l => new RawEntry(l.Key, [l.Value])).ToList(),
            },
        ]);
    }

    /// <summary>The rows as the values of a change, each script through a map. A null script leaves the row out. A
    /// change runs only without a missing row (see <see cref="Blocked"/>).</summary>
    private List<ScriptRef> AfterRefs(Func<string, int, string?> map) =>
        AfterRows.Select((r, i) => r.Script is { } script ? map(script, i) : null).OfType<string>()
            .Select(s => new ScriptRef(s)).ToList();

    /// <summary>The command that removes the link, or null for a script without a link or a read-only page.</summary>
    public MissionBatch? Remove() => ReadOnly != null || !Linked
        ? null
        : new MissionBatch("Remove the link", [new RemoveMissionLink(new ScriptRef(Script))]);

    /// <summary>The section of the link as read-only raw INI, or null for a script without a link.</summary>
    public RawText? Raw => Read == null ? null : RawText.Plain(Read.Section.Text);

}
