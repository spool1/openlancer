using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Strings;

namespace OpenLancer.Data.Missions.Editing;

/// <summary>
/// Sets the link of a mission script in the mission list of the active mod, <c>DATA\MODS\&lt;mod id&gt;\ol_missions.ini</c>:
/// the story windows, the start and the rules of a mission outside the story slots. The fields replace all lines of the
/// link. A field that is null gets no line. The first set makes the list a new whole file of the active mod when the mod
/// has none, and gives the link the nickname <c>&lt;mod id&gt;_&lt;file name&gt;</c>, with a number when a link has it.
/// A later set keeps the nickname and the place of the section. The set refuses each value for which the engine reader
/// skips the link, so it never writes such a link.
/// </summary>
/// <remarks>The offer texts are plain texts. They go into <c>strings.json</c> of the active mod: the title and the
/// text as strings (<c>$str:</c>), and the briefing as an infocard (<c>$ifc:</c>). With <see cref="Lines"/>, the
/// command writes the lines as they are, with no check of their values. It refuses the scripts that a set with fields
/// refuses, but not a script without a file. The inverses use the lines.</remarks>
/// <param name="Script">The script of the link: a script of the active mod without a story slot.</param>
public sealed record SetMissionLink(ScriptRef Script) : MissionCommand
{
    /// <summary>The first story window, for example <c>after_m03</c>.</summary>
    public string? FirstWindow { get; init; }

    /// <summary>The last story window, or null for the default: after the story.</summary>
    public string? LastWindow { get; init; }

    /// <summary>The start: <c>launch</c> or <c>jobboard</c>.</summary>
    public string? Start { get; init; }

    /// <summary>The nickname of the base of the start.</summary>
    public string? Base { get; init; }

    /// <summary>For a launch start: the seconds from the launch to the start, or null for the default.</summary>
    public double? Delay { get; init; }

    /// <summary>The worth in credits that the player needs, or null for no rule.</summary>
    public uint? WorthMin { get; init; }

    /// <summary>The scripts whose missions must have a success first. The list writes the nickname of the link of each
    /// script.</summary>
    public IReadOnlyList<ScriptRef> After { get; init; } = [];

    /// <summary>
    /// The "Missing" lines of "Missions done first" that the set keeps, each at its place among the lines of
    /// <see cref="After"/>. A "Missing" line names a nickname that no link has (rule L04). The Mission link page gives
    /// them, so a change of another field keeps a "Missing" row, as Unity keeps a missing reference. Without them, the
    /// fields replace each line, so such a line goes. Each nickname must be a "Missing" line of the link now. Null
    /// keeps no line.
    /// </summary>
    public IReadOnlyList<KeptAfterLine>? KeepMissing { get; init; }

    /// <summary>For a job-board start: the plain text of the title of the offer.</summary>
    public string? OfferTitle { get; init; }

    /// <summary>For a job-board start: the plain text of the offer.</summary>
    public string? OfferText { get; init; }

    /// <summary>For a job-board start: the plain text of the briefing. A line break starts a new paragraph.</summary>
    public string? OfferBriefing { get; init; }

    /// <summary>For a job-board start: the icon of the offer, 1 to 6.</summary>
    public uint? OfferIcon { get; init; }

    /// <summary>For a job-board start: the reward that the offer shows, in credits.</summary>
    public uint? OfferReward { get; init; }

    /// <summary>The lines of the section by position, in place of the fields. The inverses give them.</summary>
    public IReadOnlyList<RawEntry>? Lines { get; init; }

    /// <summary>With <see cref="Lines"/>: the place of a new section in the list file, from 0. The inverse of a remove
    /// gives it.</summary>
    public int? Index { get; init; }

    protected override string Describe() => $"Link {MissionFiles.Display(Script.Path)}";

    internal override void Run(MissionDraft d)
    {
        if (Lines != null)
        {
            RunLines(d, Lines);
            return;
        }
        if (Index != null)
            throw d.Refuse(MissionErrors.LinkValueError("index",
                "Index goes only with lines. Give the lines of the section, or remove the index."));
        var lists = MissionLinkLists.Of(d);
        var script = LinkableScript(d, lists);
        var at = lists.ActiveIndexOf(script);
        if (at == null && lists.OtherModOf(script) is { } mod)
            throw d.Refuse(MissionErrors.LowerModLinkError(script, mod));
        var old = at is { } index ? lists.ActiveRead(index) : null;
        // The reader skips a link with a bad nickname, and a link with the nickname of an earlier good link. Such a link
        // gets a new nickname.
        var nickname = old?.Fields.Nickname is { } kept &&
                       !old.Problems.Any(p => p.Key == MissionLinkFields.Keys.Nickname) &&
                       !lists.NicknameTakenBefore(at!.Value, kept)
            ? kept
            : lists.NewNickname(script);
        // The old section names the same script. Its value keeps its letter case, so a change does not change the line.
        // The letter case of the data folder can be different after a save.
        var scriptValue = old?.Fields.Script is { } oldScript &&
                          !old.Problems.Any(p => p.Key == MissionLinkFields.Keys.Script)
            ? oldScript
            : lists.DataValue(script);
        var start = Start?.ToLowerInvariant();
        CheckStartFields(d, start);

        var texts = new List<(string Key, StringKind Kind, string Text)>();
        string? Offer(string key, string? text, StringKind kind)
        {
            if (text == null)
                return null;
            if (string.IsNullOrWhiteSpace(text))
                throw d.Refuse(MissionErrors.LinkValueError(key,
                    $"{MissionLinkFields.NameOf(key)} is empty. Type a text, or remove the field."));
            var textKey = lists.TextKey(at, old?.Section.Value(key), nickname, key, kind, d.Text);
            texts.Add((textKey, kind, kind == StringKind.Infocard ? ItemEdits.ToInfocard(text) : text));
            return new StringPlaceholder(kind, textKey).ToString();
        }

        var after = Placed(AfterNicknames(d, lists, script, nickname), KeptLines(d, lists, old), k => k.Nickname);
        var lines = new List<MissionListLine>();
        void Add(string key, string? value)
        {
            if (value != null)
                lines.Add(new MissionListLine(key, value));
        }
        Add(MissionLinkFields.Keys.Nickname, nickname);
        Add(MissionLinkFields.Keys.Script, scriptValue);
        Add(MissionLinkFields.Keys.FirstWindow, FirstWindow);
        Add(MissionLinkFields.Keys.LastWindow, LastWindow);
        Add(MissionLinkFields.Keys.Start, Start);
        Add(MissionLinkFields.Keys.Base, Base);
        Add(MissionLinkFields.Keys.Delay, Delay is { } delay ? MissionLinkFields.NumberText(delay) : null);
        Add(MissionLinkFields.Keys.WorthMin, WorthMin?.ToString(CultureInfo.InvariantCulture));
        foreach (var name in after)
            Add(MissionLinkFields.Keys.After, name);
        Add(MissionLinkFields.Keys.OfferTitle, Offer(MissionLinkFields.Keys.OfferTitle, OfferTitle, StringKind.String));
        Add(MissionLinkFields.Keys.OfferText, Offer(MissionLinkFields.Keys.OfferText, OfferText, StringKind.String));
        Add(MissionLinkFields.Keys.OfferBriefing,
            Offer(MissionLinkFields.Keys.OfferBriefing, OfferBriefing, StringKind.Infocard));
        Add(MissionLinkFields.Keys.OfferIcon, OfferIcon?.ToString(CultureInfo.InvariantCulture));
        Add(MissionLinkFields.Keys.OfferReward, OfferReward?.ToString(CultureInfo.InvariantCulture));

        // The read of the section gives the problems of the reader. The problems of the typed fields add a line break in
        // a text, for example a CR at the end of the base.
        var read = MissionLinkFields.Read(new MissionListSection(lines), lists.ScriptExists);
        if (read.Problems.Concat(read.Fields.Problems(lists.ScriptExists)).FirstOrDefault() is { } problem)
            throw d.Refuse(MissionErrors.LinkValueError(problem.Key, problem.Message));
        var written = read.Fields.Write().Lines;

        var list = lists.ListDocument();
        var section = lists.NewSection(written);
        if (old != null && MissionDraft.RawOf(list.Working[at!.Value]).SequenceEqual(MissionDraft.RawOf(section)) &&
            texts.All(t => d.Text.Get(t.Kind, t.Key) == t.Text))
            return;
        d.Script(script);
        if (at is { } place)
        {
            var oldSection = lists.Replace(place, section);
            d.Changes.Add(d.RefOf(list, place));
            d.Inverse(new SetMissionLink(Script) { Lines = MissionDraft.RawOf(oldSection) });
        }
        else
        {
            var added = lists.Insert(null, section);
            d.Adds.Add(d.RefOf(list, added));
            d.Inverse(new RemoveMissionLink(Script) { Index = added });
        }
        foreach (var (key, kind, text) in texts)
        {
            var oldText = d.Text.Get(kind, key);
            if (string.Equals(oldText, text, StringComparison.Ordinal))
                continue;
            d.Text = d.Text.With(kind, key, text);
            d.Inverse(new SetText(key) { Text = oldText, Infocard = kind == StringKind.Infocard });
        }
    }

    /// <summary>True when the command gives a field of the link.</summary>
    private bool HasFields =>
        FirstWindow != null || LastWindow != null || Start != null || Base != null || Delay != null || WorthMin != null ||
        After.Count > 0 || KeepMissing is { Count: > 0 } || OfferTitle != null || OfferText != null ||
        OfferBriefing != null || OfferIcon != null || OfferReward != null;

    /// <summary>
    /// The entries of "Missions done first" in order: the entries of <see cref="After"/>, with each line of
    /// <see cref="KeepMissing"/> at its place. A place after the last entry puts the line at the end. The command and
    /// the Mission link page use the same order.
    /// </summary>
    /// <param name="after">The entries of the scripts of <see cref="After"/>, in order.</param>
    /// <param name="kept">The kept "Missing" lines.</param>
    /// <param name="entryOf">Makes the entry of a kept line.</param>
    public static List<T> Placed<T>(IEnumerable<T> after, IEnumerable<KeptAfterLine> kept,
        Func<KeptAfterLine, T> entryOf)
    {
        var result = after.ToList();
        foreach (var line in kept.OrderBy(k => k.Place))
            result.Insert(Math.Clamp(line.Place, 0, result.Count), entryOf(line));
        return result;
    }

    /// <summary>The lines of <see cref="KeepMissing"/> after the checks: each nickname is a line of "Missions done
    /// first" of the link now, and no link that the reader keeps has it. So the set never adds a "Missing"
    /// line.</summary>
    private IReadOnlyList<KeptAfterLine> KeptLines(MissionDraft d, MissionLinkLists lists, MissionLinkRead? old)
    {
        var kept = KeepMissing ?? [];
        foreach (var line in kept)
        {
            if (old == null || !old.Section.Values(MissionLinkFields.Keys.After)
                    .Contains(line.Nickname, StringComparer.OrdinalIgnoreCase))
                throw d.Refuse(MissionErrors.LinkValueError(MissionLinkFields.Keys.After,
                    $"Missions done first of the link has no line '{line.Nickname}' to keep. Keep only a line that " +
                    "shows \"Missing\", or give the script of the mission."));
            if (lists.HasLink(line.Nickname))
                throw d.Refuse(MissionErrors.LinkValueError(MissionLinkFields.Keys.After,
                    $"A link has the nickname '{line.Nickname}', so its line is not \"Missing\". Give the script of " +
                    "the mission in place of the kept line."));
        }
        return kept;
    }

    /// <summary>The script of the command in normal form, after the checks: a script of W that is a whole file of the
    /// active mod and has no story slot.</summary>
    private string LinkableScript(MissionDraft d, MissionLinkLists lists)
    {
        if (MissionRefs.IsPrefab(Script.Path) ||
            d.Session.OpenDocument(Script.Path) is not { HoldsScript: true, State.Exists: true } document)
            throw d.Refuse(MissionErrors.ScriptNotFoundError(Script.Path) with { Field = "script" });
        lists.CheckScript(document.Path, remove: false);
        return document.Path;
    }

    /// <summary>Refuses a field that does not apply to the start: an offer field without a job-board start, and a delay
    /// without a launch start.</summary>
    private void CheckStartFields(MissionDraft d, string? start)
    {
        if (start == "launch" &&
            new[] { (MissionLinkFields.Keys.OfferTitle, (object?)OfferTitle), (MissionLinkFields.Keys.OfferText, OfferText),
                    (MissionLinkFields.Keys.OfferBriefing, OfferBriefing), (MissionLinkFields.Keys.OfferIcon, OfferIcon),
                    (MissionLinkFields.Keys.OfferReward, OfferReward) }
                .FirstOrDefault(f => f.Item2 != null) is ({ } key, not null))
            throw d.Refuse(MissionErrors.LinkValueError(key,
                $"{MissionLinkFields.NameOf(key)} applies only to a start on the job board. Remove the offer fields, or " +
                "use the start 'jobboard'."));
        if (start == "jobboard" && Delay != null)
            throw d.Refuse(MissionErrors.LinkValueError(MissionLinkFields.Keys.Delay,
                "Delay applies only to a start at a launch. Remove the delay, or use the start 'launch'."));
    }

    /// <summary>The nicknames of the links of the scripts of <see cref="After"/>, each one time, after the checks: each
    /// script has a link, and the missions make no loop.</summary>
    private List<string> AfterNicknames(MissionDraft d, MissionLinkLists lists, string script, string nickname)
    {
        var names = new List<string>();
        foreach (var reference in After)
        {
            var path = VfsPath.Normalize(reference.Path) ?? reference.Path;
            if (VfsPath.Comparer.Equals(path, script))
                throw d.Refuse(MissionErrors.LinkLoopError([nickname, nickname]));
            if (d.Session.StorySlotOf(path) is { } slot)
                throw d.Refuse(MissionErrors.AfterSlotError(path, slot.Slot));
            if (lists.LinkNickname(path) is not { } name)
                throw d.Refuse(MissionErrors.AfterNotLinkedError(path));
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
                names.Add(name);
        }
        if (lists.Loop(nickname, names) is { } loop)
            throw d.Refuse(MissionErrors.LinkLoopError(loop));
        return names;
    }

    /// <summary>Writes the lines as they are: a new section at <see cref="Index"/>, or in place of the link of the
    /// script, or at the end of the list.</summary>
    private void RunLines(MissionDraft d, IReadOnlyList<RawEntry> raw)
    {
        if (HasFields)
            throw d.Refuse(MissionErrors.LinkValueError("lines", "Give the fields of the link or its lines, not both."));
        var lists = MissionLinkLists.Of(d);
        var script = VfsPath.Normalize(Script.Path) ?? Script.Path;
        var named = raw.LastOrDefault(e => e.Key.Equals(MissionLinkFields.Keys.Script, StringComparison.OrdinalIgnoreCase));
        if (named is not { Values.Count: > 0 } || !VfsPath.Comparer.Equals(lists.ScriptPath(string.Join(", ", named.Values)), script))
            throw d.Refuse(MissionErrors.LinkValueError("lines",
                $"The lines do not name the script {MissionFiles.Display(script)}. Give the lines of a link of this script."));
        lists.CheckScript(script, remove: false);
        var list = lists.ListDocument();
        var section = MissionDraft.NewSection(MissionListSection.Type, d.Entries(list, null, raw));
        var count = list.State.Exists ? list.Working.Count : 0;
        if (Index is { } index && (index < 0 || index > count))
            throw d.Refuse(MissionErrors.LinkValueError("index",
                $"Index {index.ToString(CultureInfo.InvariantCulture)} is not a place in the mission list. Use a number " +
                $"from 0 to {count.ToString(CultureInfo.InvariantCulture)}."));
        lists.TouchScript(script);
        if (Index == null && lists.ActiveIndexOf(script) is { } place)
        {
            var old = lists.Replace(place, section);
            d.Changes.Add(d.RefOf(list, place));
            d.Inverse(new SetMissionLink(Script) { Lines = MissionDraft.RawOf(old) });
            return;
        }
        var added = lists.Insert(Index, section);
        d.Adds.Add(d.RefOf(list, added));
        d.Inverse(new RemoveMissionLink(Script) { Index = added });
    }
}

/// <summary>A "Missing" line of "Missions done first" that a set with fields keeps (see
/// <see cref="SetMissionLink.KeepMissing"/>).</summary>
/// <param name="Nickname">The nickname of the line. No link has it.</param>
/// <param name="Place">The place of the line among the lines of "Missions done first" of the set, from 0.</param>
public sealed record KeptAfterLine(string Nickname, int Place);

/// <summary>
/// Removes the link of a mission script from the mission list of the active mod. When the list then has no section, the
/// list file goes too. A link in the mission list of another mod cannot go. A link of a script that a set refuses cannot
/// go either, because the inverse could not put it back. A link of a script without a file can go.
/// </summary>
/// <param name="Script">The script of the link.</param>
public sealed record RemoveMissionLink(ScriptRef Script) : MissionCommand
{
    /// <summary>The place of the section in the list file, from 0. Without it, the first link of the script goes. The
    /// inverse of a set gives it.</summary>
    public int? Index { get; init; }

    protected override string Describe() => $"Remove the link of {MissionFiles.Display(Script.Path)}";

    internal override void Run(MissionDraft d)
    {
        var lists = MissionLinkLists.Of(d);
        var script = VfsPath.Normalize(Script.Path) ?? Script.Path;
        int index;
        if (Index is { } at)
        {
            if (!lists.Names(at, script))
                throw d.Refuse(MissionErrors.NoLinkError(script) with { Field = "index" });
            index = at;
        }
        else if (lists.ActiveIndexOf(script) is { } first)
            index = first;
        else if (lists.OtherModOf(script) is { } mod)
            throw d.Refuse(MissionErrors.LowerModLinkError(script, mod));
        else
            throw d.Refuse(MissionErrors.NoLinkError(script));
        lists.CheckScript(script, remove: true);
        lists.TouchScript(script);
        d.Inverse(lists.Remove(Script, index, DeleteReason.Target, null));
    }
}

/// <summary>
/// The mission lists of W for the commands of the links. The list of the active mod is its document, so a command reads
/// and changes the lines of W, also in an open batch. The other lists are read as the engine reader reads them. The
/// reads give the fields and the problems of each section with the rules of the reader (see
/// <see cref="MissionLinkFields"/>).
/// </summary>
internal sealed class MissionLinkLists
{
    private readonly MissionDraft d;
    private readonly string dataFolder;
    private IReadOnlyList<MissionListFile>? others;

    private MissionLinkLists(MissionDraft d, string listPath, string dataFolder)
    {
        this.d = d;
        ListPath = listPath;
        this.dataFolder = dataFolder;
    }

    /// <summary>The install path of the mission list of the active mod.</summary>
    public string ListPath { get; }

    /// <summary>The lists of the session of a draft.</summary>
    /// <exception cref="EditException"><c>NotEditable</c>: the session has no active mod, or <c>freelancer.ini</c> has
    /// no data path.</exception>
    public static MissionLinkLists Of(MissionDraft d) =>
        TryOf(d) ?? throw d.Refuse(ListsError(d.Session)!);

    /// <summary>The refusal of each link command of a session without the lists of the active mod, or null: the session
    /// has no active mod, or <c>freelancer.ini</c> has no data path.</summary>
    public static EditError? ListsError(EditSession session) =>
        session.ActiveMod is not { } mod ? MissionErrors.NotEditableError("There is no active mod. Select a mod to edit.")
        : session.MissionListPath(mod.Id) == null || session.DataPath("") == null
            ? MissionErrors.NotEditableError(
                "freelancer.ini names no data folder, so the editor cannot find the mission lists.")
            : null;

    /// <summary>The lists of the session of a draft, or null without an active mod or a data path.</summary>
    public static MissionLinkLists? TryOf(MissionDraft d) =>
        d.Session.ActiveMod is { } mod && d.Session.MissionListPath(mod.Id) is { } path &&
        d.Session.DataPath("") is { } data
            ? new MissionLinkLists(d, path, data.Length == 0 ? "" : data + "\\")
            : null;

    /// <summary>
    /// Refuses a script whose link the commands do not write: the script of a story slot, or a file that is not a whole
    /// file of the active mod. A script without a file passes, so the inverse of a remove of its link works.
    /// </summary>
    /// <param name="script">An install path in normal form.</param>
    /// <param name="remove">True for a remove: the reason tells how to remove the link by hand.</param>
    /// <exception cref="EditException"><c>SlotScript</c> or <c>NotWholeFile</c>.</exception>
    public void CheckScript(string script, bool remove)
    {
        if (ScriptError(d.Session, script, remove) is { } error)
            throw d.Refuse(error);
    }

    /// <summary>The refusal of a script whose link the commands do not write, or null (see
    /// <see cref="CheckScript"/>).</summary>
    /// <param name="script">An install path in normal form.</param>
    /// <param name="remove">True for a remove: the reason tells how to remove the link by hand.</param>
    public static EditError? ScriptError(EditSession session, string script, bool remove) =>
        session.StorySlotOf(script) is { } slot
            ? MissionErrors.SlotScriptError(script, slot.Slot, remove) with { Field = "script" }
            : session.OpenDocument(script) is { State.Exists: true, IsWholeFile: false }
                ? MissionErrors.LinkNotWholeFileError(script, remove) with { Field = "script" }
                : null;

    /// <summary>True when the game data has a file at a script path of a list line.</summary>
    public bool ScriptExists(string script) => ScriptPath(script) is { } path && d.Session.HasFile(path);

    /// <summary>The install path in normal form of a script path of a list line, or null.</summary>
    public string? ScriptPath(string script) => VfsPath.Normalize(dataFolder + script);

    /// <summary>The script path of a list line for an install path: the path below the data folder.</summary>
    public string DataValue(string path) =>
        path.StartsWith(dataFolder, StringComparison.OrdinalIgnoreCase) ? path[dataFolder.Length..] : path;

    /// <summary>The document of the list of the active mod, to change it. The session makes a new whole file of the
    /// active mod when the mod has no list.</summary>
    /// <exception cref="EditException"><c>NotWholeFile</c>: the list is not a whole file of the active mod.</exception>
    public EditDocument ListDocument()
    {
        var list = d.NewFile(ListPath);
        if (!list.IsWholeFile)
            throw d.Refuse(MissionErrors.ListNotWholeFileError(list.Path));
        return list;
    }

    /// <summary>The index in the list document of the first section of the active mod whose script is the script, or
    /// null.</summary>
    /// <param name="script">An install path in normal form.</param>
    public int? ActiveIndexOf(string script)
    {
        var sections = ActiveSections();
        for (var i = 0; i < sections.Count; i++)
        {
            if (Names(sections, i, script))
                return i;
        }
        return null;
    }

    /// <summary>True when the section at an index of the list document is a link of the script.</summary>
    public bool Names(int index, string script) => Names(ActiveSections(), index, script);

    /// <summary>The read of the section at an index of the list document.</summary>
    public MissionLinkRead ActiveRead(int index) => MissionLinkFields.Read(ListSection(ActiveSections()[index]), ScriptExists);

    /// <summary>The mod of the first list of another mod with a link of the script, or null.</summary>
    public string? OtherModOf(string script) =>
        Others().FirstOrDefault(l => l.Sections.Any(s => Is(s, script)))?.Mod;

    /// <summary>The nickname of the link of a script for "Missions done first": the first link of the script in the
    /// order of the reader that the reader keeps, or null.</summary>
    public string? LinkNickname(string script) =>
        All().FirstOrDefault(r => Is(r, script) && !r.Skipped && r.Fields.Nickname != null)?.Fields.Nickname;

    /// <summary>The nickname of a new link of a script (see <see cref="MissionListLinks.DefaultNickname"/>). No section of
    /// the lists has it, also no section that the reader skips.</summary>
    public string NewNickname(string script)
    {
        var taken = All().Select(r => r.Fields.Nickname).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return MissionListLinks.NewNickname(script, d.Session.ActiveMod?.Id, taken.Contains);
    }

    /// <summary>True when a good link before the section at an index of the list document, in the order of the reader,
    /// has the nickname. The reader skips a later link with the nickname of an earlier good link.</summary>
    public bool NicknameTakenBefore(int index, string nickname)
    {
        var good = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (read, active) in Ordered())
        {
            if (active == index)
                break;
            if (!read.Skipped && read.Fields.Nickname is { } name)
                good.Add(name);
        }
        return good.Contains(nickname);
    }

    /// <summary>
    /// The loop that the "Missions done first" of a link make, or null. The links are the links that the reader keeps,
    /// with the new "Missions done first" of the link.
    /// </summary>
    /// <param name="nickname">The nickname of the link.</param>
    /// <param name="after">The nicknames of its new "Missions done first".</param>
    /// <returns>The nicknames of the loop from the link back to the link.</returns>
    public List<string>? Loop(string nickname, IReadOnlyList<string> after)
    {
        var afters = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase) { [nickname] = after };
        foreach (var read in All().Where(r => !r.Skipped && r.Fields.Nickname != null))
            afters.TryAdd(read.Fields.Nickname!, read.Fields.After);
        var path = new List<string> { nickname };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return Walk(nickname) ? path : null;

        bool Walk(string from)
        {
            foreach (var next in afters.GetValueOrDefault(from) ?? [])
            {
                if (next.Equals(nickname, StringComparison.OrdinalIgnoreCase))
                {
                    path.Add(nickname);
                    return true;
                }
                if (!seen.Add(next))
                    continue;
                path.Add(next);
                if (Walk(next))
                    return true;
                path.RemoveAt(path.Count - 1);
            }
            return false;
        }
    }

    /// <summary>
    /// The key of the text of an offer field: the key of the placeholder of the old line, when it has the kind and no
    /// other line of the list names it, else a new key <c>&lt;nickname&gt;.&lt;list key&gt;</c> that the text of the mod
    /// does not have, with a number when it has.
    /// </summary>
    /// <param name="at">The index of the section of the link in the list document, or null for a new link.</param>
    /// <param name="old">The value of the old line, or null.</param>
    public string TextKey(int? at, string? old, string nickname, string listKey, StringKind kind, ModText text)
    {
        if (old != null && StringPlaceholder.TryParse(old, out var placeholder) && placeholder.Kind == kind &&
            ModStrings.IsValidKey(placeholder.Key) && !OtherSectionNames(at, old))
            return placeholder.Key;
        var key = MissionDraft.Clean($"{nickname}.{listKey}");
        var candidate = key;
        for (var n = 2; text.Get(kind, candidate) != null; n++)
            candidate = $"{key}_{n.ToString(CultureInfo.InvariantCulture)}";
        return candidate;
    }

    /// <summary>A new section of the list document with the lines of a link.</summary>
    /// <exception cref="EditException"><c>LinkValue</c>: a value has a character that an INI line cannot keep, or the
    /// list cannot keep a value as it is.</exception>
    public Section NewSection(IReadOnlyList<MissionListLine> lines)
    {
        foreach (var line in lines)
        {
            try
            {
                MissionValues.CheckText(line.Value);
            }
            catch (EditException e)
            {
                throw d.Refuse(MissionErrors.LinkValueError(line.Key, e.Error.Message));
            }
        }
        var list = ListDocument();
        var section = MissionDraft.NewSection(MissionListSection.Type,
            d.Entries(list, null, lines.Select(l => new RawEntry(l.Key, [l.Value])).ToList()));
        // A line of the file holds typed values. The section must give the same texts again, or the reader reads other
        // values after the save.
        var back = ListSection(section).Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            if (back[i].Value != lines[i].Value)
                throw d.Refuse(MissionErrors.LinkValueError(lines[i].Key,
                    $"The mission list cannot keep {MissionLinkFields.NameOf(lines[i].Key)} '{lines[i].Value}' as it is. " +
                    "Use another value."));
        }
        return section;
    }

    /// <summary>Puts a section in place of the section at an index of the list document, and gives the old
    /// section.</summary>
    public Section Replace(int index, Section section)
    {
        var list = ListDocument();
        var sections = list.Working.ToList();
        var old = sections[index];
        sections[index] = section;
        d.SetFile(list, sections, exists: true);
        return old;
    }

    /// <summary>Puts a new section into the list document at an index, or at the end. The list becomes a file of W when
    /// it was not.</summary>
    /// <returns>The index of the section.</returns>
    public int Insert(int? index, Section section)
    {
        var list = ListDocument();
        var sections = list.State.Exists ? list.Working.ToList() : [];
        var at = index ?? sections.Count;
        sections.Insert(at, section);
        d.SetFile(list, sections, exists: true);
        return at;
    }

    /// <summary>
    /// Removes the section at an index of the list document. When the list then has no section, the file goes too, unless
    /// the lower layer has a file at its path. When no link that the reader keeps has the nickname of the section after
    /// the remove, each <c>after</c> line that names it stays and shows "Missing" (decision D81). Unity keeps a reference
    /// to a deleted object in the same way. An Undo gives the link back, and the lines name a link again.
    /// </summary>
    /// <param name="script">The script of the link.</param>
    /// <param name="why">The reason of the delete in the result.</param>
    /// <param name="cause">The key of the line that names the item that goes, or null.</param>
    /// <returns>The inverse: a set of the lines of the section at its index.</returns>
    public MissionCommand Remove(ScriptRef script, int index, DeleteReason why, string? cause)
    {
        var list = ListDocument();
        var reference = d.RefOf(list, index);
        var sections = list.Working.ToList();
        var old = sections[index];
        var nickname = IsLink(old) && MissionLinkFields.Read(ListSection(old), ScriptExists).Fields.Nickname is { } name &&
                       HasLink(name)
            ? name
            : null;
        sections.RemoveAt(index);
        d.SetFile(list, sections, exists: sections.Count > 0 || d.Session.LowerLayerHas(list.Path));
        d.Deletes.Add(new ResultDelete(reference, why, cause));
        // A line of a section that goes shows nothing, also when an earlier remove of the batch marked it.
        d.Missing.RemoveAll(m => m.Ref == reference);
        if (nickname != null && !HasLink(nickname))
            MarkWaiting(nickname);
        return new SetMissionLink(script) { Lines = MissionDraft.RawOf(old), Index = index };
    }

    /// <summary>The consequence of an <c>after</c> line that names a link that goes.</summary>
    private const string WaitingConsequence =
        "No link has this nickname, so the game never starts the mission of this link.";

    /// <summary>True when a link that the reader keeps has the nickname. Upper-case and lower-case letters are the
    /// same.</summary>
    public bool HasLink(string nickname) =>
        All().Any(r => !r.Skipped && string.Equals(r.Fields.Nickname, nickname, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Marks each <c>after</c> line of the lists that names a link that goes as "Missing" (decision D81). The plugin and
    /// the engine reader keep such a link, but they never start its mission (rule L04 of the link checks). A line of the
    /// list of the active mod stops the save. A line of another list does not, because its problem is a warning.
    /// </summary>
    private void MarkWaiting(string nickname)
    {
        d.GoneNames.Add(nickname);
        var paths = d.Session.WorkingMissionLists().Select(l => l.Path).ToList();
        if (!paths.Contains(ListPath, VfsPath.Comparer))
            paths.Add(ListPath);
        foreach (var path in paths)
        {
            if (d.Session.OpenDocument(path) is not { State.Exists: true } document)
                continue;
            var own = VfsPath.Comparer.Equals(path, ListPath);
            for (var i = 0; i < document.Working.Count; i++)
            {
                if (!IsLink(document.Working[i]))
                    continue;
                foreach (var entry in document.Working[i].Where(e =>
                             e.Name.Equals(MissionLinkFields.Keys.After, StringComparison.OrdinalIgnoreCase) &&
                             string.Join(", ", MissionValues.TextsOf(e)).Equals(nickname, StringComparison.OrdinalIgnoreCase)))
                    d.Missing.Add(new ResultMissing(d.RefOf(document, i), entry.Name, WaitingConsequence, own));
            }
        }
    }

    /// <summary>Notes the script of a link in the batch when it is a script of the active mod, so the result gives its
    /// version. The link is a part of the mission.</summary>
    public void TouchScript(string script)
    {
        if (d.Session.OpenDocument(script) is { HoldsScript: true, IsWholeFile: true, State.Exists: true })
            d.Script(script);
    }

    /// <summary>A section of the list document as the lines of a list. A line with more values has their texts with ", "
    /// between them, as the engine reader reads the line.</summary>
    public static MissionListSection ListSection(Section section) =>
        new(section.Select(e => new MissionListLine(e.Name, string.Join(", ", MissionValues.TextsOf(e))) { Line = e.Line })
            .ToList()) { Line = section.Line };

    /// <summary>The sections of the list document, or none when the file does not exist in W.</summary>
    private IReadOnlyList<Section> ActiveSections() =>
        d.Session.OpenDocument(ListPath) is { State.Exists: true } list ? list.Working : [];

    private bool Names(IReadOnlyList<Section> sections, int index, string script) =>
        index >= 0 && index < sections.Count && IsLink(sections[index]) &&
        Is(MissionLinkFields.Read(ListSection(sections[index]), ScriptExists), script);

    private static bool IsLink(Section section) =>
        section.Name.Equals(MissionListSection.Type, StringComparison.OrdinalIgnoreCase);

    private bool Is(MissionLinkRead read, string script) =>
        read.Fields.Script is { } value && VfsPath.Comparer.Equals(ScriptPath(value), script);

    /// <summary>The lists of the other mods in the order of the reader.</summary>
    private IReadOnlyList<MissionListFile> Others() =>
        others ??= d.Session.WorkingMissionLists().Where(l => !VfsPath.Comparer.Equals(l.Path, ListPath)).ToList();

    /// <summary>The read of each section of all lists in the order of the reader.</summary>
    private IEnumerable<MissionLinkRead> All() => Ordered().Select(o => o.Read);

    /// <summary>The read of each section of all lists in the order of the reader. The list of the active mod comes from
    /// its document, and each of its reads has the index of its section in the document.</summary>
    private IEnumerable<(MissionLinkRead Read, int? Active)> Ordered()
    {
        var sections = ActiveSections();
        var active = Enumerable.Range(0, sections.Count).Where(i => IsLink(sections[i]))
            .Select(i => (MissionLinkFields.Read(ListSection(sections[i]), ScriptExists), (int?)i)).ToList();
        var done = false;
        foreach (var list in d.Session.WorkingMissionLists())
        {
            if (VfsPath.Comparer.Equals(list.Path, ListPath))
            {
                done = true;
                foreach (var read in active)
                    yield return read;
                continue;
            }
            foreach (var read in list.Sections)
                yield return (read, null);
        }
        if (!done)
        {
            foreach (var read in active)
                yield return read;
        }
    }

    /// <summary>True when a section of the list document other than the section at an index has a line with the
    /// text.</summary>
    private bool OtherSectionNames(int? at, string text)
    {
        var sections = ActiveSections();
        for (var i = 0; i < sections.Count; i++)
        {
            if (i != at && sections[i].Any(e => string.Join(", ", MissionValues.TextsOf(e)) == text))
                return true;
        }
        return false;
    }
}
