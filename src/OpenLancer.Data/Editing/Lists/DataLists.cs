using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Editing.Lists;

/// <summary>
/// The data lists of a session (milestone M21): the entries that a reference key can name, from the sections that the
/// engine reads, in W of the edit view. Mods extend a list when they add sections. Only engine-fixed sets come from C#
/// enums.
/// </summary>
/// <remarks>
/// <para>The rule data (see <see cref="ListRules"/>) maps a value of a key of a section type to a list. A list is
/// available when its files have at least one file in the edit view, or when it is an enum. An unavailable list gives
/// no result, so a synthetic profile without the files of a role gets no list check.</para>
/// <para>Each cache keeps the revision of W at its last check (see <see cref="EditSession.CacheRevision"/>). A call at
/// the same revision returns at once. At a new revision, a cache compares the W states of its own files only, so an edit of one
/// file builds again only the lists and the reverse index parts of that file.</para>
/// <para>"Missing" is a pure function of W: no state stores it. So an undo of a delete heals each referrer at once
/// (decision D81). "Unusable" is a pure function of W too, so one undo of the edit that made an entry unusable heals
/// each line that names it.</para>
/// <para>A file that the active mod replaces with a whole file has its lower data in W. The lists read such a file as
/// the edit view gives it, so they hold its entries. A whole file of the active mod that the editor edits (see
/// <see cref="EditDocument.EditsWholeFile"/>) is a document of the kind "whole file". Its W has the data of the mod, so
/// the lists read its W. This is also true for a saved new file of the folder of the mod, and for a new mission file
/// of the mod.</para>
/// </remarks>
public sealed class DataLists
{
    /// <summary>The id of the list of the comm lines. The detail of an entry is its voice (see
    /// <see cref="Audio.VoiceIndex.VoiceOf"/>).</summary>
    private const string CommLineList = "comm_line";

    private readonly EditSession session;
    private readonly ListRules rules;
    private readonly Dictionary<(string Ids, string? Scope), CachedView> views = [];
    private readonly Dictionary<string, ReferencePart> parts = new(VfsPath.Comparer);
    private readonly Dictionary<string, MergedReferences> merged = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<SectionRef, IReadOnlyList<ListProblem>> problems = [];
    private readonly Dictionary<SectionRef, ListProblem?> unusable = [];
    private readonly HashSet<SectionRef> unusableInProgress = [];
    private readonly Dictionary<string, (ModOverlay View, FileTable? Table)> wholeFiles = new(VfsPath.Comparer);
    private readonly Dictionary<string, RemovedPart> removedParts = new(VfsPath.Comparer);
    private readonly AnimationList animations;
    private int checksRevision = int.MinValue;

    // The table and the index of the section that gives each entry of a sections list, as the lists read its file (see
    // SectionOf).
    private readonly ConditionalWeakTable<ListEntry, EntrySource> entrySources = new();

    /// <summary>The last <see cref="ReferencePart.Id"/>.</summary>
    private long partIds;

    // The files of the edit view of each files list source, by its extensions, its folders and its file filter. The edit
    // view changes only with a save.
    private readonly Dictionary<string, (ModOverlay View, List<string> Paths)> editViewFiles = [];

    // The file system of the edit view, for the file test of a rule with the flag exists.
    private (ModOverlay View, FileSystem Files)? editViewSystem;
    private (int Revision, IReadOnlyList<RemovedEntry> Entries, Dictionary<(string, string, string), RemovedEntry> Keys)? removed;

    // The result of the search of the referrer errors, for the revision of W that gave it (see Walk).
    private (int Revision, IReadOnlyList<ListProblem> Errors, IReadOnlyList<(string List, string Name)> Entries)? walk;

    // The values that the lower layer gives to each values list, with the files of the list that gave them. The lower
    // layer does not change in a session.
    private readonly Dictionary<string, (IReadOnlyList<string> Paths, HashSet<string> Values)> lowerValues =
        new(StringComparer.OrdinalIgnoreCase);

    // The sections of the lower layer of a whole file by their identity (see LowerSectionOf). The lower layer does not
    // change in a session.
    private readonly Dictionary<string, Dictionary<SectionIdentity, Section>> lowerSections = new(VfsPath.Comparer);

    internal DataLists(EditSession session, ListRules rules)
    {
        this.session = session;
        this.rules = rules;
        animations = new AnimationList(session);
    }

    internal ListRules RuleData => rules;

    private DataFiles Files => session.DataFiles;

    /// <summary>The rules of a key of a section, by value index. Empty when no rule of the roles of its file has the
    /// key.</summary>
    public IReadOnlyList<ListRule> Rules(SectionRef section, string key)
    {
        var roles = Files.RolesOf(section.Path);
        return roles.Count switch
        {
            0 => [],
            1 => rules.Rules(roles[0], section.Id.Type, key),
            _ => roles.SelectMany(r => rules.Rules(r, section.Id.Type, key)).OrderBy(r => r.Index).ToList(),
        };
    }

    /// <summary>
    /// The list of a rule for a line of a section, or null when the list is not available: its files are not in the
    /// edit view, or a <c>systemOf:N</c> scope names no known system.
    /// </summary>
    /// <param name="context">The section of the line.</param>
    /// <param name="line">The values of the line, for a scope that another value gives, or null.</param>
    public ListView? List(ListRule rule, SectionRef context, IReadOnlyList<ValueBase>? line) =>
        ScopeOf(rule, context.Path, line, out var scope) ? View(rule.Lists, scope) : null;

    /// <summary>A list that has no scope, or null when it is not available or the rule data has no such list.</summary>
    public ListView? List(string id) => View([id], null);

    /// <summary>The view of lists without a scope in order, as for a rule with more than one list: the first list with a
    /// name gives the entry. Null when none of the lists is available.</summary>
    public ListView? List(IReadOnlyList<string> ids) => View(ids, null);

    /// <summary>A scoped list of the sections of one file, for example the objects of a system file.</summary>
    public ListView? List(string id, string scopeFile) => View([id], VfsPath.Normalize(scopeFile));

    /// <summary>
    /// A list of the scope <c>panels</c> for a referrer file, for example the shapes that a nebula file can name. The
    /// entries come from the shape files that the <c>[TexturePanels] file</c> lines of the file name. Null when the list
    /// is not a list of that scope, or when the file names no shape file.
    /// </summary>
    /// <param name="file">The install path of the referrer file.</param>
    public ListView? PanelsList(string id, string file) =>
        IsPanels(id) && PanelScope(file) is { } scope ? View([id], scope) : null;

    /// <summary>
    /// The animation clips of W, with all their files, and the skeletons of bodyparts.ini, from the cache of the list
    /// <c>animation</c> (see <see cref="AnimationList"/>). The clip picker of a START_MOTION event reads them. Null when
    /// the edit view has no bodyparts.ini.
    /// </summary>
    public AnimationData? Animations() => animations.Get();

    /// <summary>True when the lower layer has a clip with the name (see <see cref="AnimationList.LowerLayerHas"/>).</summary>
    internal bool LowerLayerHasClip(string clip) => animations.LowerLayerHas(clip);

    /// <summary>The clips that the lower layer has and W does not have (see
    /// <see cref="AnimationList.RemovedClips"/>).</summary>
    internal IReadOnlyList<string> RemovedClips() => animations.RemovedClips();

    /// <summary>
    /// True when the lower layer gives a value to a values list, for example a room of petalDB, without letter case.
    /// <see cref="Removed"/> does not give the names of a values list. So the method reads the lower sections of the
    /// files of the role of the list, once for each session. It reads them only when the active mod changes a file of
    /// the role, also in the open transaction or batch. Else W has the values of the lower layer, so the method gives
    /// false and reads no file.
    /// </summary>
    internal bool LowerLayerHasValue(string list, string value) => LowerValues(list)?.Contains(value) == true;

    /// <summary>
    /// The values that the lower layer gives to a values list and W does not give, sorted by name (see
    /// <see cref="LowerLayerHasValue"/>). Empty for a list that is not a values list, and when the active mod changes no
    /// file of the role of the list.
    /// </summary>
    internal IReadOnlyList<string> RemovedValues(string list) =>
        LowerValues(list) is { } lower && List(list) is { } now
            ? lower.Where(v => now.Find(v) == null).Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    /// <summary>The values that the lower layer gives to a values list without a scope. Null when the list is not such
    /// a list, or when the active mod changes no file of its role.</summary>
    private HashSet<string>? LowerValues(string list)
    {
        if (!rules.Lists.TryGetValue(list, out var definition) ||
            definition.Source is not { Values: not null, Scoped: false, Role: { } role } source)
            return null;
        var paths = Files.Paths(role);
        var changed = session.ActiveChangedPathsWithOpen();
        if (!paths.Any(p => changed.Contains(p, VfsPath.Comparer)))
            return null;
        if (lowerValues.TryGetValue(definition.Id, out var known) && known.Paths.SequenceEqual(paths, VfsPath.Comparer))
            return known.Values;
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            foreach (var section in session.LowerSections(path) ?? [])
            {
                if (source.SectionTypes.Any(t => Is(section.Name, t)) && Matches(section, source.Where))
                    result.UnionWith(Names(section, source));
            }
        }
        lowerValues[definition.Id] = (paths.ToList(), result);
        return result;
    }

    /// <summary>The number of animation files that the list <c>animation</c> read in the session.</summary>
    internal int AnimationReads => animations.Reads;

    /// <summary>The number of times that the list <c>animation</c> read the clips of the lower layer in the
    /// session.</summary>
    internal int LowerClipReads => animations.LowerReads;

    /// <summary>
    /// Each line value that names an entry of a list, in all referrer files of the list, also files that the session
    /// did not open yet. A scoped list needs <paramref name="scopeFile"/>, the file of the entry, to tell the entries of
    /// different files apart. Without it, the result has the references of all files.
    /// </summary>
    public IReadOnlyList<ListReference> ReferencesTo(string list, string value, string? scopeFile = null)
    {
        var map = Merged(list);
        var normal = scopeFile == null ? null : VfsPath.Normalize(scopeFile);
        var lower = ValueKey(list, value);
        if (normal != null || !IsScoped(list))
            return map.GetValueOrDefault((normal?.ToLowerInvariant(), lower)) ?? [];
        return map.Where(p => p.Key.Value == lower).SelectMany(p => p.Value).ToList();
    }

    /// <summary>The key of a value of a list in the reverse index: the value without letter case, or for a files list
    /// its path below the data folder without letter case, so the spellings of one path give one key.</summary>
    private string ValueKey(string list, string value)
    {
        var trimmed = value.Trim();
        var files = rules.Lists.TryGetValue(list, out var definition) && definition.Source?.Files != null;
        return (files && ThnReferences.PathOf(trimmed) is { } path ? path : trimmed).ToLowerInvariant();
    }

    /// <summary>The number of line values that name an entry (see <see cref="ReferencesTo"/>).</summary>
    public int CountReferences(string list, string value, string? scopeFile = null) =>
        ReferencesTo(list, value, scopeFile).Count;

    /// <summary>
    /// The entries that the lower layer has and the active mod removes: a delete, an <c>ol.delete</c> patch, a whole
    /// file without the entry, or a rename. Only files that the active mod changes can remove an entry. A delete or a
    /// rename in the open transaction or batch counts too, so a check before the commit sees it. A name that another
    /// file of the list still gives is not removed.
    /// </summary>
    public IReadOnlyList<RemovedEntry> Removed() => RemovedState().Entries;

    /// <summary>The list problems of a section (layer 2 of roadmap section 5.4), with the severities of section 11.1
    /// of the M21 design. Empty when the edit view has no such section.</summary>
    public IReadOnlyList<ListProblem> Problems(SectionRef target)
    {
        RefreshChecks();
        if (!problems.TryGetValue(target, out var result))
        {
            result = ListChecks.Check(session, this, target);
            problems[target] = result;
        }
        return result;
    }

    /// <summary>
    /// Why the engine cannot use an entry, or null when it can (decision D82, as the user decided it on 2026-10-18).
    /// An entry is unusable when its list says so (<see cref="ListEntry.Usable"/>), or when the list checks of its
    /// section give an error whose effect drops the item or stops the load (<see cref="ListRule.MakesUnusable"/>). An
    /// error with the effect crash stays on its own line. An error of a list check is always a change of the active
    /// mod, so the active mod made such an entry unusable.
    /// </summary>
    internal Unusability? Unusable(ListEntry entry)
    {
        if (!entry.Usable)
            return new Unusability(ListChecks.Lower(entry.Problem ?? "the game cannot use it."), null,
                entry.UnusableByActiveMod);
        return entry.Section is { } section && UnusableProblem(section) is { } problem
            ? new Unusability(problem.Reason, problem.Consequence, true)
            : null;
    }

    /// <summary>
    /// The errors of the lines of any layer, under a closed rule, that name an entry that the active mod removes
    /// (decision D81) or makes unusable (decision D82, as decided on 2026-10-18). The save gate reads them. A line
    /// whose effect makes its own section unusable makes the entries of that section unusable in turn, so the search
    /// follows it: a munition without its explosion makes each gun that fires it unusable, and so each loadout line
    /// that names such a gun is an error.
    /// </summary>
    /// <remarks>The search also starts from the sections of the open transaction or batch. The lists keep its result
    /// for each <see cref="EditSession.CacheRevision"/>, and <see cref="WalkedEntries"/> shares it.</remarks>
    internal IReadOnlyList<ListProblem> ReferrerErrors() => Walk().Errors;

    /// <summary>
    /// Each list entry that the search of <see cref="ReferrerErrors"/> visits, as the list id and the name. These are
    /// the entries of the sections that the active mod adds or changes, also in the open transaction or batch. They are
    /// also the entries of each section that names a removed or an unusable entry. The answer of such an entry can
    /// change because of the active mod. So the save gate reads these entries to find the cutscenes that a change of
    /// the active mod can break (see <see cref="EditSession.BrokenCutsceneItems"/>).
    /// </summary>
    internal IReadOnlyList<(string List, string Name)> WalkedEntries() => Walk().Entries;

    /// <summary>The number of searches of <see cref="ReferrerErrors"/> in the session. A test reads it to check the
    /// cache.</summary>
    internal int Walks { get; private set; }

    /// <summary>The search of <see cref="ReferrerErrors"/>, one time for each revision of W.</summary>
    private (IReadOnlyList<ListProblem> Errors, IReadOnlyList<(string List, string Name)> Entries) Walk()
    {
        if (walk is { } known && known.Revision == session.CacheRevision)
            return (known.Errors, known.Entries);
        Walks++;
        var result = new List<ListProblem>();
        var visited = new List<(string List, string Name)>();
        var sections = new Queue<SectionRef>();
        var seenSections = new HashSet<SectionRef>();
        var seenEntries = new HashSet<(string List, string? Scope, string Value)>();

        void Follow(IEnumerable<ListReference> references, ListProblemKind kind)
        {
            foreach (var reference in references.Where(r => r.Rule.Closed))
            {
                result.AddRange(Problems(reference.Section).Where(p => p.Kind == kind && p.IsError));
                sections.Enqueue(reference.Section);
            }
        }

        foreach (var entry in Removed())
            Follow(ReferencesTo(entry.List, entry.Value, IsScoped(entry.List) ? entry.LowerSection.Path : null),
                ListProblemKind.Removed);
        // Only a section that the active mod adds or changes, or a section that names an unusable entry, can make an
        // entry unusable. A section of the open transaction or batch counts too.
        foreach (var path in session.ActiveChangedPathsWithOpen())
        {
            if (TableOf(path) is not { } table)
                continue;
            for (var i = 0; i < table.Working.Count; i++)
            {
                if (ChangedByActiveMod(table, i))
                    sections.Enqueue(table.Ref(i));
            }
        }
        while (sections.TryDequeue(out var section))
        {
            if (!seenSections.Add(section) || TableOf(section.Path) is not { } table ||
                IndexOf(table, section.Id) is not (>= 0 and var index))
                continue;
            foreach (var definition in SourcesOf(table.Path, table.Working[index].Name))
            {
                var source = definition.Source!;
                if (!Matches(table.Working[index], source.Where))
                    continue;
                var scope = source.Scoped ? table.Path : null;
                foreach (var name in Names(table.Working[index], source))
                {
                    if (!seenEntries.Add((definition.Id.ToLowerInvariant(), scope?.ToLowerInvariant(),
                            name.ToLowerInvariant())))
                        continue;
                    visited.Add((definition.Id, name));
                    if (View([definition.Id], scope)?.Find(name) is not { } entry ||
                        Unusable(entry) is not { ByActiveMod: true })
                        continue;
                    Follow(ReferencesTo(definition.Id, name, scope), ListProblemKind.Unusable);
                }
            }
        }
        walk = (session.CacheRevision, result, visited);
        return (result, visited);
    }

    /// <summary>The first error of a section whose effect makes the section unusable, from the rules with such an
    /// effect only, or null.</summary>
    private ListProblem? UnusableProblem(SectionRef section)
    {
        RefreshChecks();
        if (unusable.TryGetValue(section, out var known))
            return known;
        // A cycle of such rules: the section in progress counts as usable, so the check ends. A section of the cycle can
        // then miss an unusable entry of the cycle. The rule data of the retail game has no such cycle.
        if (!unusableInProgress.Add(section))
            return null;
        try
        {
            known = ListChecks.Check(session, this, section, unusableOnly: true)
                .FirstOrDefault(p => p.IsError && ListRule.MakesUnusable(p.Effect));
        }
        finally
        {
            unusableInProgress.Remove(section);
        }
        unusable[section] = known;
        return known;
    }

    /// <summary>Clears the check results of an older revision of W.</summary>
    private void RefreshChecks()
    {
        if (checksRevision == session.CacheRevision)
            return;
        problems.Clear();
        unusable.Clear();
        checksRevision = session.CacheRevision;
    }

    /// <summary>True when the active mod adds or changes the section at an index of a table: a section of W that is
    /// not the section of the lower layer, or a section of a whole file of the active mod. B of a document of the kind
    /// "whole file" is the file of the active mod, so each of its sections counts.</summary>
    internal bool ChangedByActiveMod(FileTable table, int index) =>
        session.ActiveMod != null && (table.Document is not { } document || document.IsWholeFile ||
                                      document.BaseSection(table.Ids[index]) is not { } lower ||
                                      !ReferenceEquals(lower, table.Working[index]));

    private static int IndexOf(FileTable table, SectionIdentity id) =>
        table.Document?.IndexOf(id) ?? Array.IndexOf(table.Ids, id);

    /// <summary>The entry of the list that the active mod removes, or null (see <see cref="Removed"/>).</summary>
    /// <param name="scope">The file of a scoped list, or null.</param>
    internal RemovedEntry? RemovedOf(string list, string? scope, string value)
    {
        var keys = RemovedState().Keys;
        var name = value.Trim().ToLowerInvariant();
        if (!IsScoped(list))
            return keys.GetValueOrDefault((list.ToLowerInvariant(), "", name));
        // A scope of more than one file removes the entry when one of its files removes it.
        return (scope == null ? [""] : ScopeFiles(scope))
            .Select(file => keys.GetValueOrDefault((list.ToLowerInvariant(), file.ToLowerInvariant(), name)))
            .FirstOrDefault(r => r != null);
    }

    /// <summary>
    /// The scope file of a rule for a line, or false when the scope names no known system. Null for a list without a
    /// scope. The scope <c>owner</c> gives the system files that name the file of the line, joined with
    /// <see cref="ScopeSeparator"/>, or false when no system file names it (milestone M3). The scope <c>panels</c>
    /// gives the shape files that the file of the line names, in the same form (see <see cref="PanelScope"/>). It is
    /// false when the file names no shape file.
    /// </summary>
    internal bool ScopeOf(ListRule rule, string path, IReadOnlyList<ValueBase>? line, out string? scope)
    {
        scope = null;
        if (rule.PanelsScope)
        {
            scope = PanelScope(path);
            return scope != null;
        }
        if (rule.OwnerScope)
        {
            var owners = Files.OwnersOf(path);
            if (owners.Count == 0)
                return false;
            scope = string.Join(ScopeSeparator, owners);
            return true;
        }
        if (rule.SystemValue is >= 0 and var index)
        {
            if (line == null || index >= line.Count || session.SystemPath(line[index].ToString()) is not { } system)
                return false;
            scope = system;
            return true;
        }
        if (rule.Scope == "file" || rule.Lists.Any(IsScoped))
            scope = VfsPath.Normalize(path);
        return true;
    }

    /// <summary>True for a list whose rule gives the file.</summary>
    internal bool IsScoped(string list) => rules.Lists.TryGetValue(list, out var d) && d.Source is { Scoped: true };

    /// <summary>True for a list of the scope <c>panels</c> (see <see cref="ListSource.Panels"/>).</summary>
    internal bool IsPanels(string list) => rules.Lists.TryGetValue(list, out var d) && d.Source is { Panels: true };

    /// <summary>The section type whose <c>file</c> lines name the shape files of a file.</summary>
    private const string PanelsSection = "TexturePanels";

    private const string PanelsKey = "file";

    /// <summary>
    /// The scope <c>panels</c> of a file: the install paths of the shape files of the file, joined with
    /// <see cref="ScopeSeparator"/>. Each <c>file</c> line of its <c>[TexturePanels]</c> sections names a shape file.
    /// The paths are in file order, each once. The engine reads each such line relative to the data folder, as it reads
    /// the file of a <c>[Nebula]</c>. Null when the edit view has no such file, or when the file names no shape
    /// file.
    /// </summary>
    /// <param name="path">The install path of the file in any form.</param>
    internal string? PanelScope(string path) =>
        VfsPath.Normalize(path) is { } normal && TableOf(normal) is { } table ? PanelScope(table) : null;

    /// <summary>The scope <c>panels</c> of the sections of a file (see <see cref="PanelScope(string)"/>).</summary>
    private static string? PanelScope(FileTable table)
    {
        var files = new List<string>();
        foreach (var index in table.OfType(PanelsSection))
        {
            foreach (var line in table.Working[index].Where(e => Is(e.Name, PanelsKey) && e.Count > 0))
            {
                if (ThnReferences.PathOf(line[0].ToString().Trim()) is { } file && !files.Contains(file, VfsPath.Comparer))
                    files.Add(file);
            }
        }
        return files.Count == 0 ? null : string.Join(ScopeSeparator, files);
    }

    /// <summary>The separator of the files of a scope with more than one file. A path cannot hold it.</summary>
    internal const char ScopeSeparator = '|';

    /// <summary>The files of a scope: none for null, else each file of a scope with more than one file.</summary>
    private static string[] ScopeFiles(string? scope) => scope == null ? [] : scope.Split(ScopeSeparator);

    /// <summary>The definitions of the lists whose entries a section of a file can give.</summary>
    internal IEnumerable<ListDefinition> SourcesOf(string path, string sectionType)
    {
        var roles = Files.RolesOf(path);
        var isSystem = session.IsSystemFile(path);
        bool Gives(ListSource s) => GivesEntries(s, roles, isSystem) && s.Values == null &&
                                    s.Sections.Contains(sectionType, StringComparer.OrdinalIgnoreCase);
        return rules.Lists.Values.Where(d => d.Source is { } s && Gives(s));
    }

    /// <summary>
    /// True when the sections of a file can give entries of a list source. A scoped source without a role reads a
    /// system file. Each other source reads the files of its role. A scoped source with a role reads one file of its
    /// role, for example one mission script (section 14.1 of the M6a design).
    /// </summary>
    /// <param name="roles">The roles of the file.</param>
    /// <param name="isSystem">True when the file is a system file.</param>
    private static bool GivesEntries(ListSource source, IReadOnlyList<string> roles, bool isSystem) =>
        source is { Scoped: true, Role: null }
            ? isSystem
            : source.Role != null && roles.Contains(source.Role, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The names of a list that the base folder without mods (B) gives and the edit view does not give (decision
    /// D551). Only a file that a mod changes can lose a name. So the method reads only the
    /// files of the list that a mod changes, in their version of the base folder. Each name has the last mod that
    /// changes its file. A files list, an enum and a scoped list give no names.
    /// </summary>
    /// <param name="baseFiles">The file system of the base folder.</param>
    /// <param name="modOf">Gives the last mod that changes a file, or null for a file that no mod changes.</param>
    internal IReadOnlyDictionary<string, string> NamesOnlyInBase(string id, FileSystem baseFiles, Func<string, string?> modOf)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!rules.Lists.TryGetValue(id, out var definition) ||
            definition.Source is not { Files: null, Scoped: false, AnimationScripts: false, Role: { } role } source)
            return result;
        var current = List(id);
        foreach (var path in Files.Paths(role))
        {
            if (modOf(path) is not { } mod || BaseSections(baseFiles, path) is not { } sections)
                continue;
            var table = new FileTable(path, sections);
            foreach (var index in source.SectionTypes.SelectMany(table.OfType))
            {
                var section = table.Working[index];
                if (!Matches(section, source.Where))
                    continue;
                foreach (var name in Names(section, source).Where(n => current?.Find(n) == null))
                    result.TryAdd(name, mod);
            }
        }
        return result;
    }

    /// <summary>The sections of a file of the base folder. Null when the base folder has no such INI file or the file
    /// does not parse.</summary>
    internal static IReadOnlyList<Section>? BaseSections(FileSystem baseFiles, string path)
    {
        try
        {
            return baseFiles.FileExists(path) ? IniDocument.Parse(path, baseFiles.ReadAllBytes(path)).Sections : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The view of one or more lists in order, for a scope, or null when none is available.</summary>
    private ListView? View(IReadOnlyList<string> ids, string? scope)
    {
        var key = (string.Join("+", ids).ToLowerInvariant(), scope?.ToLowerInvariant());
        if (!views.TryGetValue(key, out var cached))
            views[key] = cached = new CachedView();
        if (cached.Revision == session.CacheRevision)
            return cached.View;
        cached.Revision = session.CacheRevision;
        var paths = new List<string>();
        var other = new List<object?>();
        foreach (var id in ids)
        {
            if (!rules.Lists.TryGetValue(id, out var definition) || definition.Source is not { } source)
                continue;
            if (source.Files != null)
            {
                // The files of the edit view change only with a save. The new cutscenes of W and the whole files of the
                // active mod in W change with each edit.
                other.Add(session.EditView);
                other.AddRange(session.NewCutsceneDocuments.Select(d => d.State));
                other.AddRange(session.WholeFileDocuments().Select(d => d.State));
                continue;
            }
            // The clips follow the [Animations] lines of bodyparts.ini and the files of the edit view.
            if (source.AnimationScripts)
                other.Add(session.EditView);
            paths.AddRange(source.Scoped ? ScopeFiles(scope) : Files.Paths(source.Role!));
        }
        var states = paths.Select(StateOf).Concat(other).ToArray();
        if (cached.Built && cached.Paths.SequenceEqual(paths, VfsPath.Comparer) && cached.States.Length == states.Length &&
            cached.States.Zip(states).All(p => ReferenceEquals(p.First, p.Second)))
            return cached.View;
        cached.Built = true;
        cached.Paths = paths;
        cached.States = states;
        cached.View = Build(ids, scope);
        return cached.View;
    }

    /// <summary>Builds the view of lists in order. The first list with a name gives the entry.</summary>
    private ListView? Build(IReadOnlyList<string> ids, string? scope)
    {
        var definitions = ids.Select(id => rules.Lists.GetValueOrDefault(id)).OfType<ListDefinition>().ToList();
        if (definitions.Count == 0)
            return null;
        var entries = new List<ListEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var available = false;
        var closed = true;
        var collisions = new List<IReadOnlyList<string>>();
        foreach (var definition in definitions)
        {
            var one = BuildOne(definition, scope);
            if (one == null)
                continue;
            available = true;
            closed &= one.Value.Closed;
            collisions.AddRange(one.Value.Collisions);
            foreach (var entry in one.Value.Entries)
            {
                if (seen.Add(entry.Value))
                    entries.Add(entry);
            }
        }
        if (!available)
            return null;
        var first = definitions[0];
        // The values of a files list compare as paths below the data folder, as the engine finds the files.
        Func<string, string?>? keyOf = definitions.Any(d => d.Source?.Files != null) ? ThnReferences.PathOf : null;
        return new ListView(definitions.Count == 1 ? first.Id : string.Join("+", definitions.Select(d => d.Id)),
            definitions.Count == 1 ? first.Label : string.Join(" or ", definitions.Select(d => d.Label)), first.Kind,
            closed, definitions.All(d => d.Enum != null), entries, collisions, keyOf);
    }

    /// <summary>The entries of one list for a scope, or null when the list is not available.</summary>
    private (IReadOnlyList<ListEntry> Entries, bool Closed, IReadOnlyList<IReadOnlyList<string>> Collisions)? BuildOne(
        ListDefinition definition, string? scope)
    {
        if (definition.Enum != null)
        {
            var type = typeof(FLHash).Assembly.GetType(definition.Enum);
            return type is { IsEnum: true } ? (ListView.Of(type).Entries, true, []) : null;
        }
        if (definition.Source is not { } source)
            return null;
        if (source.Files != null)
            return (FileEntries(source), true, []);
        if (source.AnimationScripts)
            return animations.Get() is { } data ? (data.Entries, Files.Engine(source.Role!), []) : null;
        IReadOnlyList<string> paths = source.Scoped ? ScopeFiles(scope) : Files.Paths(source.Role!);
        var order = new List<string>();
        var byName = new Dictionary<string, (ListEntry Entry, int Count, bool AnyChanged)>(StringComparer.OrdinalIgnoreCase);
        var available = false;
        foreach (var path in paths)
        {
            if (TableOf(path) is not { } table)
                continue;
            available = true;
            foreach (var type in source.SectionTypes)
            {
                foreach (var index in table.OfType(type))
                {
                    var section = table.Working[index];
                    if (!Matches(section, source.Where))
                        continue;
                    foreach (var (name, line) in NamedLines(section, source))
                    {
                        var entry = Entry(table, index, name, definition, line);
                        // Only a repeated name of a unique list needs to know if the active mod changed a section.
                        var changed = definition.Unique && ChangedByActiveMod(table, index);
                        if (byName.TryGetValue(name, out var known))
                        {
                            // The last section with the name gives the entry, as in the engine. A values list keeps the
                            // first section, because each section only shares the value.
                            byName[name] = (source.Values == null ? entry : known.Entry, known.Count + 1,
                                known.AnyChanged || changed);
                        }
                        else
                        {
                            byName[name] = (entry, 1, changed);
                            order.Add(name);
                        }
                    }
                }
            }
        }
        if (!available)
            return null;
        var entries = order.Select(n =>
        {
            var (entry, count, anyChanged) = byName[n];
            if (!definition.Unique || count <= 1)
                return entry;
            var unusable = entry with
            {
                Usable = false,
                Problem = $"{count} sections have the name '{entry.Value}', so the game finds none of them.",
                UnusableByActiveMod = anyChanged,
            };
            if (entrySources.TryGetValue(entry, out var source))
                entrySources.AddOrUpdate(unusable, source);
            return unusable;
        }).ToList();
        var collisions = definition.Hash ? Collisions(order) : [];
        var closed = source.Scoped || source.Role == null || Files.Engine(source.Role);
        return (entries, closed, collisions);
    }

    /// <summary>
    /// The entries of a files list (section 5.6 of the M8b design). They are the files of the edit view with the
    /// extension, in the folder and of the class of the list (milestone M22). The value of an entry is its path below
    /// the data folder, in the letter case of the file, as an INI line names it. The name is the file name without the
    /// extension.
    /// </summary>
    /// <remarks>W decides for each new cutscene and for each whole INI file of the active mod that the session has
    /// (see <see cref="EditSession.WholeFileDocuments"/>). Such a file is an entry when it exists in W. It
    /// must also pass the filters of a file of the edit view, with the sections of W. So a new file is an entry before
    /// its save. A file that W deleted is not an entry, and neither is a new cutscene after an undo of New cutscene. The
    /// next save writes or deletes the file, and the list stays the same, in the same order.</remarks>
    private IReadOnlyList<ListEntry> FileEntries(ListSource source)
    {
        var extensions = source.Files!;
        var view = session.EditView;
        var key = string.Join("|", string.Join(",", extensions), source.Folder, source.ModFolders, source.FileClass,
            string.Join(",", source.FileSections ?? [])).ToLowerInvariant();
        if (!editViewFiles.TryGetValue(key, out var known) || !ReferenceEquals(known.View, view))
        {
            known = (view, FindFiles(view.CreateFileSystem(), source).ToList());
            editViewFiles[key] = known;
        }

        // True for each file of W that is an entry, false for each other file of W.
        var inW = new Dictionary<string, bool>(VfsPath.Comparer);
        if (extensions.Contains(".thn", StringComparer.OrdinalIgnoreCase))
        {
            foreach (var cutscene in session.NewCutsceneDocuments)
                inW[cutscene.Path] = cutscene.State.Exists && InSource(source, cutscene.Path);
        }
        foreach (var document in session.WholeFileDocuments())
        {
            inW[document.Path] = document.State.Exists && InSource(source, document.Path) &&
                                 OfFileClass(source, document.Working);
        }
        var paths = known.Paths.Where(p => !inW.ContainsKey(p)).ToList();
        if (inW.Count > 0)
        {
            paths.AddRange(inW.Where(p => p.Value).Select(p => p.Key));
            paths.Sort(VfsFiles.CompareInFindOrder);
        }

        var entries = new List<ListEntry>(paths.Count);
        foreach (var path in paths)
        {
            if (ContentPaths.DataValue(path) is not { } value)
                continue;
            var (origin, mod, unsaved) = session.FileOrigin(path);
            entries.Add(new ListEntry(value, null, origin, mod, path)
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(path),
                Unsaved = unsaved,
            });
        }
        if (source.First.Count == 0)
            return entries;
        // The first values come first, in their order. OrderBy keeps the order of the files for the other entries.
        int Rank(ListEntry e)
        {
            for (var i = 0; i < source.First.Count; i++)
            {
                if (ThnReferences.PathOf(source.First[i]) is { } first && VfsPath.Comparer.Equals(first, e.Detail))
                    return i;
            }
            return source.First.Count;
        }
        return entries.OrderBy(Rank).ToList();
    }

    /// <summary>
    /// The install paths of the files of a files list source in a view. These are the files with an extension of the
    /// source below the folder of the source, or below the install root without a folder. With a file class, only the
    /// files of the class (see <see cref="OfFileClass"/>). A source with mod folders also finds the files of its folder
    /// below the folder of each mod (see <see cref="ListSource.ModFolders"/>).
    /// </summary>
    private IEnumerable<string> FindFiles(FileSystem view, ListSource source)
    {
        var folders = new List<string> { FolderOf(source) };
        if (source.ModFolders)
        {
            foreach (var mod in view.GetDirectories(ModsFolder))
                folders.Add(ModFolderOf(source, mod));
        }
        var found = folders.SelectMany(f => VfsFiles.Find(view, source.Files!, f));
        // The files of more folders take the order of one find of their common folder, as a new file of W takes it (see
        // FileEntries). So a save does not change the order of the list.
        if (folders.Count > 1)
            found = found.Order(Comparer<string>.Create(VfsFiles.CompareInFindOrder));
        foreach (var path in found)
        {
            if (source.FileClassType == null && source.FileSections == null)
            {
                yield return path;
                continue;
            }
            IReadOnlyList<Section>? sections;
            try
            {
                sections = session.EditViewSections(path);
            }
            catch (Exception)
            {
                // A file that the parser cannot read is no entry. The engine cannot read it either.
                continue;
            }
            if (sections != null && OfFileClass(source, sections))
                yield return path;
        }
    }

    /// <summary>The install path of the folder of a files list source, or an empty string for the install
    /// root.</summary>
    private static string FolderOf(ListSource source) =>
        source.Folder == null ? "" : ThnReferences.PathOf(source.Folder) ?? "";

    /// <summary>The install path of the folder of the mods, <c>DATA\MODS</c> (see
    /// <see cref="ContentPaths.OwnFolder"/>).</summary>
    private static readonly string ModsFolder = ThnReferences.PathOf("MODS")!;

    /// <summary>The folder of a files list source below the folder of a mod (see
    /// <see cref="ListSource.ModFolders"/>).</summary>
    private static string ModFolderOf(ListSource source, string mod) =>
        ThnReferences.PathOf($@"MODS\{mod}\{source.Folder}") ?? "";

    /// <summary>True when an install path has an extension of a files list source and is below its folder. With mod
    /// folders, a path below the folder of the source in the folder of a mod is true too. <see cref="FindFiles"/> finds
    /// the files of the edit view with the same rule.</summary>
    private static bool InSource(ListSource source, string path)
    {
        if (!source.Files!.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            return false;
        var folder = FolderOf(source);
        if (folder.Length == 0 || Below(path, folder))
            return true;
        if (!source.ModFolders || !Below(path, ModsFolder))
            return false;
        // DATA\MODS\<mod id>\<folder of the source>\...
        var rest = path[(ModsFolder.Length + 1)..];
        var slash = rest.IndexOf('\\');
        return slash > 0 && Below(path, ModFolderOf(source, rest[..slash]));
    }

    /// <summary>True when an install path is below a folder, without letter case.</summary>
    private static bool Below(string path, string folder) =>
        folder.Length > 0 && path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the sections of a file make it a file of the class of a files list source. A source without
    /// a class and without file sections takes each file. With a class, the file has a section, and each section is a
    /// section of the class. So the texture files of <c>SOLAR\NEBULA</c> are not nebula files. With file sections, the
    /// file has a section, and each section has one of the types.</summary>
    private static bool OfFileClass(ListSource source, IReadOnlyList<Section> sections)
    {
        if (source.FileSections is { } types)
            return sections.Count > 0 && sections.All(s => types.Any(t => Is(s.Name, t)));
        return source.FileClassType is not { } type ||
               sections.Count > 0 && sections.All(s => SchemaCatalog.Section(type, s.Name) != null);
    }

    /// <summary>
    /// True when the file that a value names exists. The value is a path below the data folder, as a <c>file</c> line
    /// of a <c>[Nebula]</c> names it. A rule with the flag exists accepts such a value outside its list (see
    /// <see cref="ListRule.Exists"/>). W decides for a whole INI file of the active mod that the session has, as in
    /// the files lists (see <see cref="FileEntries"/>). So a check accepts a new file of the mod before its
    /// save, and refuses a file that W deleted. The edit view decides for each other file.
    /// </summary>
    public bool FileExists(string value)
    {
        if (value.Trim() is not { Length: > 0 } text || ThnReferences.PathOf(text) is not { } path)
            return false;
        if (session.WholeFileDocuments().FirstOrDefault(d => VfsPath.Comparer.Equals(d.Path, path)) is { } document)
            return document.State.Exists;
        var view = session.EditView;
        if (editViewSystem is not { } known || !ReferenceEquals(known.View, view))
        {
            known = (view, view.CreateFileSystem());
            editViewSystem = known;
        }
        return known.Files.FileExists(path);
    }

    /// <summary>The entry of a name of a section.</summary>
    /// <param name="line">The line that gives the name of a values list, or null for a sections list.</param>
    private ListEntry Entry(FileTable table, int index, string name, ListDefinition definition, Entry? line)
    {
        var section = table.Working[index];
        var id = table.Ids[index];
        var keyName = SectionKeys.For(section.Name).KeyEntry ?? SectionKeys.DefaultKey;
        var (origin, mod, inW, unsaved) = session.EntryOrigin(table, index, keyName);
        var missing = definition.Requires.Where(k => !HasLine(section, k)).ToList();
        var entry = new ListEntry(name, inW ? new SectionRef(table.Path, id) : null, origin, mod,
            EntryDetail(table, index, definition, line))
        {
            Usable = missing.Count == 0,
            Problem = missing.Count == 0 ? null : $"The [{section.Name}] '{name}' has no '{missing[0]}' line.",
            Unsaved = unsaved,
            // A lower section without a required line made the entry unusable before the active mod.
            UnusableByActiveMod = missing.Count > 0 &&
                ProblemByActiveMod(table, index, lower => definition.Requires.Any(k => !HasLine(lower, k))),
        };
        entrySources.AddOrUpdate(entry, new EntrySource(table, index));
        return entry;
    }

    /// <summary>True when a section has a line of the key with a value.</summary>
    private static bool HasLine(Section section, string key) => section.Any(e => Is(e.Name, key) && e.Count > 0);

    /// <summary>
    /// The section that gives an entry of a list, as the lists read its file: W, or the edit view of a whole file of the
    /// active mod (see <see cref="TableOf"/>). <see cref="ListEntry.Section"/> names a section of W, and W has the lower
    /// data of such a whole file. Null for an entry of a files list or of an enum, and for an entry of another session.
    /// Do not change the section.
    /// </summary>
    internal Section? SectionOf(ListEntry entry) =>
        entrySources.TryGetValue(entry, out var source) ? source.Table.Working[source.Index] : null;

    /// <summary>
    /// True when the active mod causes a problem of the section that gives an entry of a list (see
    /// <see cref="SectionOf"/>). The active mod must add or change the section (see
    /// <see cref="ChangedByActiveMod(FileTable, int)"/>), and the lower section must not have the problem. So an edit
    /// of another line does not make a problem of the lower data a problem of the active mod. False for an entry
    /// without such a section.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="hasProblem">True when a section has the problem.</param>
    internal bool ProblemByActiveMod(ListEntry entry, Func<Section, bool> hasProblem) =>
        entrySources.TryGetValue(entry, out var source) && ProblemByActiveMod(source.Table, source.Index, hasProblem);

    /// <summary>True when the active mod causes a problem of the section at an index of a table (see
    /// <see cref="ProblemByActiveMod(ListEntry, Func{Section, bool})"/>).</summary>
    private bool ProblemByActiveMod(FileTable table, int index, Func<Section, bool> hasProblem) =>
        ChangedByActiveMod(table, index) && (LowerSectionOf(table, index) is not { } lower || !hasProblem(lower));

    /// <summary>
    /// The section of the lower layer with the identity of the section at an index of a table. Null when the lower
    /// layer has no such section, for example a section that the active mod adds. B of a patch is the lower layer. B of
    /// a document of the kind "whole file" is the file of the active mod. A whole file that the editor shows read-only
    /// has no document. So the method reads the lower layer of such a file, once for each session.
    /// </summary>
    private Section? LowerSectionOf(FileTable table, int index)
    {
        if (table.Document is { IsWholeFile: false } document)
            return document.BaseSection(table.Ids[index]);
        if (!lowerSections.TryGetValue(table.Path, out var byId))
        {
            var sections = session.LowerSections(table.Path) ?? [];
            var ids = SectionIdentity.Identify(sections);
            byId = new Dictionary<SectionIdentity, Section>();
            for (var i = 0; i < sections.Count; i++)
                byId[ids[i]] = sections[i];
            lowerSections[table.Path] = byId;
        }
        return byId.GetValueOrDefault(table.Ids[index]);
    }

    /// <summary>The detail text of an entry (see <see cref="Detail"/>). An entry of the comm lines also gives the voice
    /// of its line: the <c>[Voice]</c> before its <c>[Sound]</c>.</summary>
    private string EntryDetail(FileTable table, int index, ListDefinition definition, Entry? line)
    {
        var text = Detail(table, index, definition, line);
        if (definition.Id != CommLineList || session.Voices.VoiceOf(table, index) is not { } voice)
            return text;
        return text.Length == 0 ? $"voice = {voice}" : $"{text}, voice = {voice}";
    }

    /// <summary>
    /// The detail text of an entry: the first line of each detail key, as "key = values". The entry of a values list
    /// takes the last line of each detail key before its own line. For example, a shape of a <c>[Texture]</c> takes the
    /// <c>texture_name</c> line before its <c>shape_name</c> line. A section of a values list that is not of the values
    /// type takes the last line of each detail key of the last section of the values type before it. For example, a
    /// <c>[Shape]</c> takes the texture of the <c>[Texture]</c> before it, as the game reads a shape file.
    /// </summary>
    /// <param name="line">The line that gives the name of a values list, or null for another section.</param>
    private static string Detail(FileTable table, int index, ListDefinition definition, Entry? line)
    {
        var text = new StringBuilder();
        var section = table.Working[index];
        IReadOnlyList<Entry>? before = null;
        if (line != null)
            before = section.TakeWhile(e => !ReferenceEquals(e, line)).ToList();
        else if (definition.Source?.Values is { } values)
        {
            var owner = table.OfType(values.Section).LastOrDefault(i => i < index, -1);
            before = owner < 0 ? [] : table.Working[owner].ToList();
        }
        foreach (var key in definition.Detail)
        {
            var entry = before == null ? section.FirstOrDefault(e => Is(e.Name, key)) : before.LastOrDefault(e => Is(e.Name, key));
            if (entry == null)
                continue;
            if (text.Length > 0)
                text.Append(", ");
            text.Append(entry.Name).Append(" = ").Append(string.Join(", ", entry.Select(v => v.ToString())));
        }
        return text.ToString();
    }

    /// <summary>The groups of distinct names with one FLHash. The engine compares the names without letter
    /// case.</summary>
    private static List<IReadOnlyList<string>> Collisions(IEnumerable<string> names) =>
        names.Where(n => n.Length > 0)
            .GroupBy(FLHash.CreateID)
            .Select(g => (IReadOnlyList<string>)g.Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            .Where(g => g.Count > 1)
            .ToList();

    /// <summary>True when the section has each key value of a filter: the first value of the last line of the key,
    /// without letter case.</summary>
    private static bool Matches(Section section, IReadOnlyDictionary<string, string> where)
    {
        foreach (var (key, value) in where)
        {
            if (section.LastOrDefault(e => Is(e.Name, key) && e.Count > 0) is not { } line ||
                !Is(line[0].ToString().Trim(), value))
                return false;
        }
        return true;
    }

    /// <summary>The names that a section gives to a list: the first value of the last line of each name key. A section
    /// of the values type of a values list gives the value of each line of its keys.</summary>
    internal static IEnumerable<string> Names(Section section, ListSource source) =>
        NamedLines(section, source).Select(n => n.Name);

    /// <summary>The names that a section gives to a list (see <see cref="Names"/>). Each name of a section of the values
    /// type has its line, in file order. A name of another section has no line.</summary>
    private static IEnumerable<(string Name, Entry? Line)> NamedLines(Section section, ListSource source)
    {
        if (source.Values is { } values && Is(section.Name, values.Section))
        {
            foreach (var line in section.Where(e => values.Keys.Any(k => Is(e.Name, k))))
            {
                if (line.Count > values.Index && line[values.Index].ToString().Trim() is { Length: > 0 } value)
                    yield return (value, line);
            }
            yield break;
        }
        var keys = source.Keys ?? [SectionKeys.For(section.Name).KeyEntry ?? SectionKeys.DefaultKey];
        foreach (var key in keys)
        {
            if (section.LastOrDefault(e => Is(e.Name, key) && e.Count > 0) is { } line &&
                line[0].ToString().Trim() is { Length: > 0 } name)
                yield return (name, null);
        }
    }

    /// <summary>The sections of a file for the lists: W, or the edit view of a whole file of the active mod that the
    /// editor shows read-only. Null when the edit view has no such INI file.</summary>
    internal FileTable? TableOf(string path)
    {
        if (session.ActiveMod is { } active && active.Files.ContainsKey(path) && !EditDocument.EditsWholeFile(path, active.Id))
            return WholeFile(path);
        return session.Table.File(path);
    }

    /// <summary>The object that changes when the sections of a file for the lists change.</summary>
    private object? StateOf(string path) => TableOf(path);

    /// <summary>A whole file of the active mod as the edit view gives it. The edit view changes only at a save.</summary>
    private FileTable? WholeFile(string path)
    {
        var view = session.EditView;
        if (wholeFiles.TryGetValue(path, out var known) && ReferenceEquals(known.View, view))
            return known.Table;
        var sections = session.EditViewSections(path);
        var table = sections == null ? null : new FileTable(VfsPath.Normalize(path) ?? path, sections);
        wholeFiles[path] = (view, table);
        return table;
    }

    private (IReadOnlyList<RemovedEntry> Entries, Dictionary<(string, string, string), RemovedEntry> Keys) RemovedState()
    {
        if (removed is { } known && known.Revision == session.CacheRevision)
            return (known.Entries, known.Keys);
        var entries = new List<RemovedEntry>();
        if (session.ActiveMod is { } active)
        {
            foreach (var path in session.ActiveChangedPathsWithOpen())
            {
                if (session.OpenDocument(path) is not { } document || TableOf(document.Path) is not { } now)
                    continue;
                var modPath = active.Patches.GetValueOrDefault(document.Path) ??
                              active.Files.GetValueOrDefault(document.Path) ?? document.Path;
                foreach (var (definition, name, lower) in RemovedPartOf(document, now).Names)
                {
                    // A name that another file of the list still gives is not removed.
                    if (definition.Source!.Scoped || View([definition.Id], null)?.Find(name) == null)
                        entries.Add(new RemovedEntry(definition.Id, name, lower, modPath));
                }
            }
        }
        var keys = new Dictionary<(string, string, string), RemovedEntry>();
        foreach (var e in entries)
            keys.TryAdd((e.List.ToLowerInvariant(), IsScoped(e.List) ? e.LowerSection.Path.ToLowerInvariant() : "",
                e.Value.ToLowerInvariant()), e);
        removed = (session.CacheRevision, entries, keys);
        return (entries, keys);
    }

    /// <summary>
    /// The names of each list that B of a file gives and the sections of the file for the lists do not give. The part is
    /// built again only when one of these states changes, or when the file becomes or stops being a system file. So a
    /// new revision reads again only the files that changed (review finding R7).
    /// </summary>
    private RemovedPart RemovedPartOf(EditDocument document, FileTable now)
    {
        var isSystem = session.IsSystemFile(document.Path);
        var roles = Files.RolesOf(document.Path);
        if (removedParts.TryGetValue(document.Path, out var part) && ReferenceEquals(part.Now, now) &&
            ReferenceEquals(part.Base, document.Base) && part.IsSystem == isSystem)
            return part;
        var lower = new FileTable(document.Path, document.Base);
        var names = new List<(ListDefinition, string, SectionRef)>();
        foreach (var definition in rules.Lists.Values)
        {
            // A files list has no sections, so an INI file removes none of its entries.
            if (definition.Source is not { Values: null, Files: null, AnimationScripts: false } source ||
                !GivesEntries(source, roles, isSystem))
                continue;
            var current = NamesOf(now, source);
            foreach (var (name, index) in NamesWithIndex(lower, source))
            {
                if (!current.Contains(name))
                    names.Add((definition, name, lower.Ref(index)));
            }
        }
        part = new RemovedPart(now, document.Base, isSystem, names);
        removedParts[document.Path] = part;
        return part;
    }

    private static HashSet<string> NamesOf(FileTable table, ListSource source) =>
        NamesWithIndex(table, source).Select(n => n.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<(string Name, int Index)> NamesWithIndex(FileTable table, ListSource source)
    {
        foreach (var type in source.Sections)
        {
            foreach (var index in table.OfType(type))
            {
                if (!Matches(table.Working[index], source.Where))
                    continue;
                foreach (var name in Names(table.Working[index], source))
                    yield return (name, index);
            }
        }
    }

    /// <summary>
    /// The merged reverse index of a list, built from the parts of its referrer files. The files can stay the same
    /// while one part changes. Then only the values that the part names, or named, get their references again, in the
    /// order of the files. So a create in a large system does not merge the parts of all files again. A batch of
    /// creates then runs in one frame of the editor (section 13.4 of the MCP1 design).
    /// </summary>
    private Dictionary<(string? Scope, string Value), List<ListReference>> Merged(string list)
    {
        if (!merged.TryGetValue(list, out var cached))
            merged[list] = cached = new MergedReferences();
        if (cached.Revision == session.CacheRevision)
            return cached.Map;
        cached.Revision = session.CacheRevision;
        var roles = rules.All.Where(r => r.Lists.Contains(list, StringComparer.OrdinalIgnoreCase))
            .Select(r => r.Role).Distinct(StringComparer.OrdinalIgnoreCase);
        var paths = roles.SelectMany(Files.Paths).Distinct(VfsPath.Comparer).ToList();
        var fileParts = paths.Select(Part).ToArray();
        var lower = list.ToLowerInvariant();
        if (cached.Parts != null && cached.Paths.SequenceEqual(paths, VfsPath.Comparer))
        {
            var changed = Enumerable.Range(0, fileParts.Length)
                .Where(i => !ReferenceEquals(cached.Parts[i], fileParts[i])).ToList();
            if (changed.Count == 0)
                return cached.Map;
            if (changed.Count == 1)
            {
                var at = changed[0];
                var keys = fileParts[at] is { FromId: > 0 } made && made.FromId == cached.Parts[at]?.Id
                    ? made.ChangedKeys.Where(k => k.List == lower).Select(k => (k.Scope, k.Value)).ToList()
                    : ChangedKeys(lower, cached.Parts[at], fileParts[at]);
                cached.Parts = fileParts;
                foreach (var key in keys)
                {
                    var references = fileParts.OfType<ReferencePart>()
                        .SelectMany(p => p.Map.GetValueOrDefault((lower, key.Scope, key.Value)) ?? []).ToList();
                    if (references.Count == 0)
                        cached.Map.Remove(key);
                    else
                        cached.Map[key] = references;
                }
                return cached.Map;
            }
        }
        cached.Parts = fileParts;
        cached.Paths = paths;
        var map = new Dictionary<(string?, string), List<ListReference>>();
        foreach (var part in fileParts.OfType<ReferencePart>())
        {
            foreach (var ((id, scope, value), references) in part.Map)
            {
                if (id != lower)
                    continue;
                if (!map.TryGetValue((scope, value), out var all))
                    map[(scope, value)] = all = [];
                all.AddRange(references);
            }
        }
        cached.Map = map;
        return map;
    }

    /// <summary>The keys of a list whose references differ between the old and the new part of one file.</summary>
    /// <param name="list">The id of the list in lowercase.</param>
    private static List<(string? Scope, string Value)> ChangedKeys(string list, ReferencePart? old, ReferencePart? made)
    {
        var keys = new List<(string?, string)>();
        foreach (var ((id, scope, value), references) in old?.Map ?? [])
        {
            if (id == list && (made?.Map.GetValueOrDefault((id, scope, value)) is not { } now ||
                               !references.SequenceEqual(now)))
                keys.Add((scope, value));
        }
        if (made == null)
            return keys;
        foreach (var (id, scope, value) in made.Map.Keys)
        {
            if (id == list && old?.Map.ContainsKey((id, scope, value)) != true)
                keys.Add((scope, value));
        }
        return keys;
    }

    /// <summary>The reverse index part of one referrer file, built again only when W of the file changes, or when W of
    /// universe.ini changes for a file with <c>systemOf</c> references. A whole file of the active mod gives the
    /// lines of the edit view, as for the lists. A reference of such a file names a section that W does not have, so
    /// it gives no check result: the editor cannot change a whole file (review finding R22).</summary>
    private ReferencePart? Part(string path)
    {
        var table = TableOf(path);
        if (table == null)
        {
            parts.Remove(path);
            return null;
        }
        var universe = session.UniversePath is { } u ? session.Table.File(u) : null;
        var owners = Files.FieldFilesState;
        if (parts.TryGetValue(path, out var part) && ReferenceEquals(part.Table, table) &&
            (!part.UsesSystems || ReferenceEquals(part.Universe, universe)) &&
            (!part.UsesOwners || ReferenceEquals(part.Owners, owners)))
            return part;
        part = BuildPart(table, universe, owners, part);
        parts[path] = part;
        return part;
    }

    /// <param name="owners">The state of the nebula and field files when the part is built (milestone M3). A part with
    /// <c>owner</c> references is built again when it changes.</param>
    /// <param name="old">The part of an older W state of the file, or null. The old state can have a section at the same
    /// place with the same identity. While universe.ini and the owners stay the same, that section names the same
    /// values. So it takes its references from the old part, and a create in a large system reads only the new
    /// section.</param>
    private ReferencePart BuildPart(FileTable table, FileTable? universe, object owners, ReferencePart? old)
    {
        var map = new Dictionary<(string, string?, string), List<ListReference>>();
        var usesSystems = false;
        var usesOwners = false;
        var usesPanels = false;
        var roles = Files.RolesOf(table.Path);
        // The scope panels of a line follows the [TexturePanels] lines of the same file.
        var panels = PanelScope(table);
        var reuse = old != null && ReferenceEquals(old.Universe, universe) && ReferenceEquals(old.Owners, owners) &&
                    (!old.UsesPanels || string.Equals(old.Panels, panels, StringComparison.OrdinalIgnoreCase));
        // The rules of each section type, by key. A system file has hundreds of sections of a few types.
        var rulesOfType = new Dictionary<string, Dictionary<string, List<ListRule>>>(StringComparer.OrdinalIgnoreCase);
        var sections = new SectionReferences[table.Working.Count];
        var kept = new bool[reuse ? old!.Sections.Length : 0];
        var changed = new HashSet<(string, string?, string)>();
        for (var i = 0; i < table.Working.Count; i++)
        {
            var section = table.Working[i];
            SectionReferences own;
            if (reuse && i < old!.Sections.Length && ReferenceEquals(old.Table.Working[i], section) &&
                old.Table.Ids[i].Equals(table.Ids[i]))
            {
                own = old.Sections[i];
                kept[i] = true;
            }
            else
            {
                if (!rulesOfType.TryGetValue(section.Name, out var byKey))
                {
                    rulesOfType[section.Name] = byKey = roles.SelectMany(r => rules.ByRoleAndSection.GetValueOrDefault((
                            r.ToLowerInvariant(), section.Name.ToLowerInvariant())) ?? [])
                        .GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
                }
                own = byKey.Count == 0 ? SectionReferences.None : References(table, i, byKey);
                changed.UnionWith(own.References.Select(r => r.Key));
            }
            sections[i] = own;
            usesSystems |= own.UsesSystems;
            usesOwners |= own.UsesOwners;
            usesPanels |= own.UsesPanels;
            foreach (var (key, reference) in own.References)
            {
                if (!map.TryGetValue(key, out var all))
                    map[key] = all = [];
                all.Add(reference);
            }
        }
        for (var i = 0; i < kept.Length; i++)
        {
            if (!kept[i])
                changed.UnionWith(old!.Sections[i].References.Select(r => r.Key));
        }
        return new ReferencePart(table, universe, usesSystems, map, sections)
        {
            Owners = owners,
            UsesOwners = usesOwners,
            Panels = panels,
            UsesPanels = usesPanels,
            Id = ++partIds,
            FromId = reuse ? old!.Id : 0,
            ChangedKeys = changed,
        };
    }

    /// <summary>The line values of one section that name entries of lists, with the keys of the reverse index.</summary>
    /// <param name="byKey">The rules of the type of the section, by key.</param>
    private SectionReferences References(FileTable table, int index, Dictionary<string, List<ListRule>> byKey)
    {
        var result = new List<((string, string?, string) Key, ListReference Reference)>();
        var usesSystems = false;
        var usesOwners = false;
        var usesPanels = false;
        var target = table.Ref(index);
        var lineOfKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in table.Working[index])
        {
            if (!byKey.TryGetValue(entry.Name, out var keyRules))
                continue;
            var line = lineOfKey.GetValueOrDefault(entry.Name);
            lineOfKey[entry.Name] = line + 1;
            foreach (var rule in keyRules)
            {
                if (rule.IndexIn(entry) is not (>= 0 and var at) ||
                    entry[at].ToString().Trim() is not { Length: > 0 } value)
                    continue;
                usesSystems |= rule.SystemValue >= 0;
                usesOwners |= rule.OwnerScope;
                usesPanels |= rule.PanelsScope;
                if (!ScopeOf(rule, table.Path, entry.ToList(), out var scope))
                    continue;
                var reference = new ListReference(target, entry.Name, line, at, rule);
                // A line of a file with more than one owner names a zone of each owner.
                var files = scope == null ? new string?[] { null } : ScopeFiles(scope);
                foreach (var list in rule.Lists)
                {
                    foreach (var file in files)
                        result.Add(((list.ToLowerInvariant(), file?.ToLowerInvariant(), ValueKey(list, value)), reference));
                }
            }
        }
        return new SectionReferences(result, usesSystems, usesOwners) { UsesPanels = usesPanels };
    }

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A cached view and the states of its files when it was built.</summary>
    private sealed class CachedView
    {
        public int Revision = int.MinValue;
        public bool Built;
        public List<string> Paths = [];
        public object?[] States = [];
        public ListView? View;
    }

    /// <summary>The line values of one section that name entries of lists, with the keys of the reverse index.</summary>
    /// <param name="UsesSystems">True when a line of the section has a <c>systemOf</c> scope.</param>
    /// <param name="UsesOwners">True when a line of the section has an <c>owner</c> scope.</param>
    private sealed record SectionReferences(
        IReadOnlyList<((string List, string? Scope, string Value) Key, ListReference Reference)> References,
        bool UsesSystems, bool UsesOwners)
    {
        /// <summary>A section without references.</summary>
        public static readonly SectionReferences None = new([], false, false);

        /// <summary>True when a line of the section has a <c>panels</c> scope.</summary>
        public bool UsesPanels { get; init; }
    }

    private sealed class MergedReferences
    {
        public int Revision = int.MinValue;
        public ReferencePart?[]? Parts;

        /// <summary>The referrer files of the list when the map was merged, in the order of <see cref="Parts"/>.</summary>
        public List<string> Paths = [];

        public Dictionary<(string? Scope, string Value), List<ListReference>> Map = [];
    }

    /// <summary>The table and the index of the section that gives an entry of a list.</summary>
    private sealed record EntrySource(FileTable Table, int Index);

    /// <param name="Now">The sections of the file for the lists when the part was built.</param>
    /// <param name="Base">B of the file when the part was built.</param>
    /// <param name="IsSystem">True when the file was a system file when the part was built.</param>
    /// <param name="Names">The names that B gives and <paramref name="Now"/> does not, with their lists and their
    /// sections in B.</param>
    private sealed record RemovedPart(FileTable Now, IReadOnlyList<Section> Base, bool IsSystem,
        IReadOnlyList<(ListDefinition Definition, string Name, SectionRef Lower)> Names);

    /// <param name="Universe">The table of universe.ini when the part was built.</param>
    /// <param name="UsesSystems">True when a line of the file has a <c>systemOf</c> scope, so the part depends on
    /// universe.ini.</param>
    /// <param name="Sections">The references of each section of the table, by index.</param>
    private sealed record ReferencePart(FileTable Table, FileTable? Universe, bool UsesSystems,
        Dictionary<(string List, string? Scope, string Value), List<ListReference>> Map, SectionReferences[] Sections)
    {
        /// <summary>The state of the nebula and field files when the part was built.</summary>
        public object? Owners { get; init; }

        /// <summary>True when a line of the file has an <c>owner</c> scope, so the part depends on the owners of the
        /// file.</summary>
        public bool UsesOwners { get; init; }

        /// <summary>The scope <c>panels</c> of the file when the part was built (see <see cref="PanelScope(string)"/>), or
        /// null.</summary>
        public string? Panels { get; init; }

        /// <summary>True when a line of the file has a <c>panels</c> scope, so the part depends on the
        /// <c>[TexturePanels]</c> lines of the file.</summary>
        public bool UsesPanels { get; init; }

        /// <summary>A number of the part that no other part of the session has.</summary>
        public long Id { get; init; }

        /// <summary>The <see cref="Id"/> of the part of the older W state that this part reused, or 0. The part keeps
        /// the number, not the old part, so the old parts do not stay in memory.</summary>
        public long FromId { get; init; }

        /// <summary>The keys whose references can differ from the part of <see cref="FromId"/>: the keys of each
        /// section that the part did not reuse.</summary>
        public IReadOnlySet<(string List, string? Scope, string Value)> ChangedKeys { get; init; } =
            new HashSet<(string, string?, string)>();
    }
}
