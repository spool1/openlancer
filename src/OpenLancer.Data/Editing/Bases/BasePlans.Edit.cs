using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;

namespace OpenLancer.Data.Editing.Bases;

/// <summary>The parts of one base that a delete removes (see <see cref="BasePlans.Delete"/>). A delete of a system
/// that the active mod adds removes the same parts for each base of the system (see
/// <see cref="Universe.SystemPlans.Delete"/>).</summary>
/// <param name="Nickname">The nickname of the base.</param>
/// <param name="Sections">The sections that the delete removes with their own commands. These are the <c>[Base]</c>,
/// the <c>[MBase]</c> with its children, and the <c>[BaseGood]</c> sections and news items of the active mod.</param>
/// <param name="Files">The files that go: the base file and the room copies that no other base uses.</param>
/// <param name="Lines">The news lines that go from a news item that names more bases. Each one has the section and the
/// index of the line among all lines of the section.</param>
/// <param name="Deletes">The rows of the sections that go, the <c>[Base]</c> first.</param>
/// <param name="Fixes">A fix for each news line that goes.</param>
/// <param name="Warnings">The warning of the save games, then the reasons of the files that stay and of the news items
/// that the editor cannot change.</param>
internal sealed record BaseRemoval(string Nickname, IReadOnlyList<SectionRef> Sections, IReadOnlyList<string> Files,
    IReadOnlyList<(SectionRef Section, int Line)> Lines, IReadOnlyList<PlannedDelete> Deletes,
    IReadOnlyList<PlannedFix> Fixes, IReadOnlyList<Diagnostic> Warnings);

public static partial class BasePlans
{
    /// <summary>The detail code of a base that the active mod does not add. In this version, the editor deletes and
    /// renames only a base that the active mod adds, and changes the characters only of such a base (see
    /// <see cref="SetCharacters"/>).</summary>
    public const string LowerBase = "LowerBase";

    /// <summary>
    /// Plans the delete of bases that the active mod adds, as one entry of the edit history, by the Unity rules
    /// (decision D81). The entry removes the <c>[Base]</c>, the base file and each own room copy that no other base
    /// uses. It also removes the <c>[MBase]</c> with its children and each <c>[BaseGood]</c> of the active mod for the
    /// base. Each news item of the active mod that names only the deleted bases goes too. A news item that names other
    /// bases too loses only the lines of the deleted bases.
    /// </summary>
    /// <remarks>
    /// <para>The <c>dock_with</c> and <c>base</c> lines of the dock objects go as safe fixes. The objects stay, as Unity
    /// keeps a GameObject when its asset goes. The mission lines that name the base stay and show "Missing". A
    /// line that the editor cannot change shows "Missing" too. The texts of the mod that only the removed sections use
    /// go from <c>strings.json</c>. The name of the base stays while a dock object shows it.</para>
    /// <para>The plan always asks before it runs, because a save game that ended at the base does not find it after
    /// the delete. A file stays when the active mod does not add it in its folder, or when another base uses it. A
    /// warning then tells why.</para>
    /// <para>The plan refuses a base of the game or of a lower mod with the detail <see cref="LowerBase"/>.</para>
    /// </remarks>
    /// <param name="bases">The nicknames of the bases.</param>
    public static BasePlan Delete(EditSession session, IReadOnlyList<string> bases)
    {
        var names = bases.Select(b => b.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var plan = new BasePlan(names.Count == 1 ? $"Delete base {names[0]}" : $"Delete {names.Count} bases");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (names.Count == 0)
            return plan.Refuse("", "Name at least one base to delete.");
        var views = new List<BaseView>();
        foreach (var name in names)
        {
            if (session.Base(name) is not { } view)
                return plan.Refuse(session.UniversePath ?? "", $"No [Base] of universe.ini has the nickname {name}. Get " +
                                                               "the bases from list_bases.", detail: MissionErrors.ItemNotFound);
            if (EditRefusal(session, view, "deletes") is { } refusal)
                return plan.Refuse(view.Entry.Path, refusal.Message, view.Entry, refusal.Rule);
            views.Add(view);
        }
        if (views.Count > 1)
            plan.Label = $"Delete base {views[0].Nickname} and {views.Count - 1} more";
        else
            plan.Label = $"Delete base {views[0].Nickname}";

        var deleting = views.Select(v => v.Nickname).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removals = views.Select(v => Removal(session, v, deleting, null)).ToList();
        var gone = Gone(session, removals);
        var scene = ScenePlans.Delete(session, new ScenePlan(SceneAction.Delete, plan.Label), [], [], gone);
        if (!scene.CanRun)
        {
            plan.Refusals = scene.Refusals;
            return plan;
        }

        plan.Deletes = removals.SelectMany(r => r.Deletes).ToList();
        plan.Fixes = [.. scene.Fixes, .. removals.SelectMany(r => r.Fixes)];
        plan.Missing = scene.Missing;
        plan.MissionMissing = session.Missions.References.Missing([MissionValueKind.Base], deleting);
        plan.Mentions = Mentions(session, removals, scene, []).ToList();
        plan.Warnings = [.. removals.SelectMany(r => r.Warnings), .. scene.Warnings];
        plan.RemovedFiles = removals.SelectMany(r => r.Files).Distinct(VfsPath.Comparer).ToList();
        plan.NeedsConfirmation = true;
        plan.Command = EditCommand.Group(plan.Label,
            [scene.Command!, .. Commands(session, removals), .. UnusedTexts(session, gone, gone)],
            session.Snapshot());
        return plan;
    }

    /// <summary>
    /// The parts of a base that a delete removes. The caller checks the base first (see <see cref="EditRefusal"/>).
    /// A section that the editor cannot change stays, and the plan of the delete shows its line that names the base
    /// as "Missing".
    /// </summary>
    /// <param name="deleting">The nicknames of the bases that the same entry deletes, with this base. A file that only
    /// these bases use goes. A news item that names only these bases goes too.</param>
    /// <param name="cause">The cause of the delete of the <c>[Base]</c>, for example the line of the system that goes
    /// too. Null when the user deletes the base.</param>
    internal static BaseRemoval Removal(EditSession session, BaseView view, IReadOnlySet<string> deleting, string? cause)
    {
        var name = view.Nickname;
        var sections = new List<SectionRef> { view.Entry };
        var deletes = new List<PlannedDelete>
        {
            new(view.Entry, 0, cause == null ? DeleteReason.Target : DeleteReason.Cascade, cause),
        };
        void Remove(SectionRef section, string line)
        {
            if (sections.Contains(section) || session.Get(section) is not { ReadOnlyReason: null })
                return;
            sections.Add(section);
            deletes.Add(new PlannedDelete(section, session.ChildCount(section), DeleteReason.Cascade, line));
        }
        foreach (var reference in session.Lists.ReferencesTo("base", name))
        {
            var section = reference.Section;
            if (SceneSections.Is(section.Id.Type, "MBase") && session.IsMBasesFile(section.Path))
                Remove(section, $"nickname = {name}");
            else if (SceneSections.Is(section.Id.Type, "BaseGood") && session.Get(section)?.IsNew == true)
                Remove(section, $"base = {name}");
        }

        var warnings = new List<Diagnostic>();
        var lines = new List<(SectionRef, int)>();
        var fixes = new List<PlannedFix>();
        foreach (var (item, view2, indexes) in NewsOf(session, name))
        {
            if (NewsLock(view2) is { } reason)
            {
                warnings.Add(Diagnostic.Warning(item.Path, $"The news item {item.Id} of news.ini names {name}. {reason}") with
                {
                    Target = item,
                });
                continue;
            }
            // A base line of another base of the same entry goes too. The removal of the first such base of the item
            // removes an item without other bases, so the item goes one time.
            var named = view2.Lines("base").Where(l => l.Values.Count > 0).Select(Value).ToList();
            if (named.All(deleting.Contains))
            {
                if (SceneSections.Is(named.First(deleting.Contains), name))
                    Remove(item, $"base = {name}");
                continue;
            }
            foreach (var index in indexes)
                lines.Add((item, index));
            fixes.Add(new PlannedFix(item, "base", $"news.ini: the base line of {name} in the news item {item.Id}. The news " +
                                                   "item stays for its other bases."));
        }

        var files = new List<string>();
        var kept = new List<string>();
        if (view.File is { } found)
        {
            var file = session.StoredPath(found);
            if (FileStays(session, file, session.Bases.BasesOfBaseFile(file), deleting) is { } why)
                kept.Add($"The base file {file} stays, because {why}.");
            else
                files.Add(file);
        }
        foreach (var (_, room) in OwnRooms(session, view))
        {
            if (FileStays(session, room, session.Bases.BasesOfRoomFile(room), deleting) is { } why)
                kept.Add($"The room file {room} stays, because {why}.");
            else
                files.Add(room);
        }
        var goes = files.Count switch
        {
            0 => "",
            1 => $" The file {files[0]} goes too.",
            _ => $" The files {SceneSections.Join(files)} go too.",
        };
        warnings.Insert(0, Diagnostic.Warning(view.Entry.Path,
            $"A save game that ended at {name} does not find the base after the delete.{goes}" +
            string.Concat(kept.Select(k => " " + k))) with { Target = view.Entry });
        foreach (var section in sections)
        {
            foreach (var mod in session.LaterModsThatChangeSection(section))
                warnings.Add(Diagnostic.Warning(section.Path, $"The mod {mod} loads later and changes {section.Id}. Its " +
                                                              "patch cannot find the section after the delete.") with
                {
                    Target = section,
                });
        }
        return new BaseRemoval(name, sections, files, lines, deletes, fixes, warnings);
    }

    /// <summary>The sections that go with the removals: their sections with their child sections, and each section of
    /// their files. The delete of the Scene checks the lines that name them (see <see cref="ScenePlans.Delete(EditSession,
    /// ScenePlan, IReadOnlyList{SectionRef}, IReadOnlyList{ValueTuple{SectionRef, string}}, IReadOnlyList{SectionRef})"/>).
    /// </summary>
    internal static List<SectionRef> Gone(EditSession session, IEnumerable<BaseRemoval> removals)
    {
        var all = removals.ToList();
        var sections = all.SelectMany(r => r.Sections).ToList();
        return sections
            .Concat(sections.SelectMany(s => session.Sections(s.Path).Where(c => c.Id.Parent == s.Id)))
            .Concat(all.SelectMany(r => r.Files).Distinct(VfsPath.Comparer).SelectMany(session.Sections))
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// The commands of removals, in an order in which each section reference stays valid. The news lines go first.
    /// Then the sections of each file go from the last to the first. A news item and a <c>[BaseGood]</c> have no key,
    /// so the delete of one section changes the number of each later one. The files go last.
    /// </summary>
    internal static IEnumerable<EditCommand> Commands(EditSession session, IReadOnlyList<BaseRemoval> removals)
    {
        foreach (var group in removals.SelectMany(r => r.Lines).GroupBy(l => l.Section))
        {
            foreach (var line in group.Select(l => l.Line).Distinct().OrderByDescending(l => l))
                yield return EditCommand.RemoveEntries(group.Key, line, 1);
        }
        foreach (var file in removals.SelectMany(r => r.Sections).Distinct().GroupBy(s => s.Path, VfsPath.Comparer))
        {
            var order = session.Sections(file.Key).ToList();
            foreach (var section in file.OrderByDescending(s => order.IndexOf(s)))
                yield return EditCommand.DeleteSection(section);
        }
        foreach (var path in removals.SelectMany(r => r.Files).Distinct(VfsPath.Comparer))
            yield return EditCommand.DeleteFile(path);
    }

    /// <summary>
    /// The commands that remove the texts of the active mod that only removed sections use. A text is a candidate when
    /// a line of a section of <paramref name="sections"/> holds its placeholder. It goes when each section that uses it
    /// goes. So the name of a base stays while a dock object shows it.
    /// </summary>
    /// <param name="sections">The sections whose texts can go.</param>
    /// <param name="gone">Each section that goes with the entry, also the sections of the files that go.</param>
    internal static IEnumerable<EditCommand> UnusedTexts(EditSession session, IEnumerable<SectionRef> sections,
        IEnumerable<SectionRef> gone)
    {
        static SectionRef Normal(SectionRef s) => s with { Path = VfsPath.Normalize(s.Path) ?? s.Path };
        var removed = gone.Select(Normal).ToHashSet();
        var uses = session.TextUses();
        var candidates = sections.Distinct()
            .SelectMany(s => session.WorkingSection(s) ?? Enumerable.Empty<Entry>())
            .SelectMany(e => e)
            .Select(v => StringPlaceholder.TryParse(v, out var p) ? p : (StringPlaceholder?)null)
            .OfType<StringPlaceholder>()
            .Distinct();
        foreach (var placeholder in candidates)
        {
            if (session.Text(placeholder) != null &&
                uses[placeholder].All(u => u != null && removed.Contains(Normal(u))))
                yield return EditCommand.SetText(placeholder.Kind, placeholder.Key, null);
        }
    }

    /// <summary>
    /// Plans a new nickname for a base that the active mod adds, as one entry of the edit history. The entry changes the
    /// <c>[Base]</c> key, the <c>[BaseInfo]</c> nickname and the <c>[MBase]</c> key. It also changes the <c>base</c>
    /// lines of the <c>[BaseGood]</c> sections and the news items of the active mod, and the mission lines. The
    /// <c>dock_with</c> and <c>base</c> lines of the objects change in each layer. The text key of the name stays.
    /// </summary>
    /// <remarks>
    /// <para>The base file and the own room copies that no other base uses move to the places of the new nickname (see
    /// <see cref="ContentPaths.NewBaseFile"/> and <see cref="ContentPaths.NewRoomFile"/>). The <c>[Base]</c> names the
    /// new base file, and each <c>[Room]</c> names the new room copy. Another file keeps its path.</para>
    /// <para>The name rules of a new base apply. The plan always warns, because a save game that ended at the base does
    /// not find it after the rename. It asks before it runs when it changes mission lines or when a line keeps the old
    /// nickname. It also asks when another file names the old nickname as text.</para>
    /// <para>The plan refuses a base of the game or of a lower mod with the detail <see cref="LowerBase"/>.</para>
    /// </remarks>
    public static BasePlan Rename(EditSession session, string baseNickname, string newNickname)
    {
        var name = newNickname.Trim();
        var plan = new BasePlan($"Rename {baseNickname.Trim()} to {name}");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (session.ActiveMod is not { } active)
            return plan.Refuse("", "The profile has no active mod.");
        if (session.Base(baseNickname) is not { } view)
            return plan.Refuse(session.UniversePath ?? "", $"No [Base] of universe.ini has the nickname " +
                                                           $"{baseNickname.Trim()}. Get the bases from list_bases.",
                detail: MissionErrors.ItemNotFound);
        var old = view.Nickname;
        var entry = view.Entry;
        plan.Label = $"Rename {old} to {name}";
        if (EditRefusal(session, view, "renames") is { } refusal)
            return plan.Refuse(entry.Path, refusal.Message, entry, refusal.Rule);
        if (RenameProblem(session, old, name) is { } problem)
            return plan.Refuse(entry.Path, problem.Message, problem.Target ?? entry, problem.Rule, "new_name");

        var warnings = new List<Diagnostic>();
        var commands = new List<EditCommand>();
        var changes = new List<SectionRef>();
        void Changed(SectionRef section)
        {
            if (!changes.Contains(section))
                changes.Add(section);
        }
        void CannotChange(SectionRef section, string key, string reason) =>
            warnings.Add(Diagnostic.Warning(section.Path,
                $"{section.Id}: the editor cannot change the '{key}' line: {reason} The line names the old nickname, " +
                "and the save stops until you fix it.") with { Target = section, Key = key });

        SectionRef? mbase = null;
        foreach (var reference in session.Lists.ReferencesTo("base", old))
        {
            var section = reference.Section;
            var sectionView = session.Get(section);
            if (SceneSections.Is(section.Id.Type, "MBase") && SceneSections.Is(reference.Key, "nickname"))
            {
                if (sectionView is { IsNew: true, ReadOnlyReason: null })
                    mbase = section;
                else
                    CannotChange(section, reference.Key, sectionView?.ReadOnlyReason ??
                                                         "A patch cannot give an [MBase] of the lower layer a new key.");
                continue;
            }
            if (sectionView?.ReadOnlyReason is { } reason)
            {
                CannotChange(section, reference.Key, reason);
                continue;
            }
            commands.Add(EditCommand.SetValueAt(section, reference.Key, reference.Line, reference.Index,
                new StringValue(name)));
            Changed(section);
        }
        foreach (var (item, newsView, _) in NewsOf(session, old))
        {
            if (NewsLock(newsView) is { } reason)
            {
                warnings.Add(Diagnostic.Warning(item.Path, $"The news item {item.Id} of news.ini names {old}. {reason} Its " +
                                                           "line keeps the old nickname.") with { Target = item, Key = "base" });
                continue;
            }
            var lines = newsView.Lines("base");
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].Values.Count > 0 && SceneSections.Is(Value(lines[i]), old))
                    commands.Add(EditCommand.SetValueAt(item, "base", i, 0, new StringValue(name)));
            }
            Changed(item);
        }
        var missionSections = new List<SectionRef>();
        if (session.Missions.References.Rename([MissionValueKind.Base], old, name, warnings, missionSections) is { } mission)
            commands.Add(mission);
        changes.AddRange(missionSections.Where(s => !changes.Contains(s)));

        // The files move only with the base file, because its [Room] lines name the room copies.
        var moved = new Dictionary<string, string>(VfsPath.Comparer);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { old };
        string? newFile = null;
        if (view.File is { } found && session.StoredPath(found) is var file &&
            FileStays(session, file, session.Bases.BasesOfBaseFile(file), keep) == null)
        {
            newFile = ContentPaths.FreePath(session, ContentPaths.NewBaseFile(active.Id, name));
            foreach (var (room, path) in OwnRooms(session, view))
            {
                if (FileStays(session, path, session.Bases.BasesOfRoomFile(path), keep) == null)
                    moved[path] = ContentPaths.FreePath(session, ContentPaths.NewRoomFile(active.Id, name, room));
            }
            foreach (var (from, to) in moved)
                commands.AddRange(Move(session, from, to, s => s));
            commands.AddRange(Move(session, file, newFile, section => Moved(session, section, old, name, moved)));
            commands.Add(EditCommand.SetLines(entry, "file", [[new StringValue(ContentPaths.DataValue(newFile)!)]]));
            moved[file] = newFile;
        }
        else if (view.Info is { } info && session.Get(info) is { ReadOnlyReason: null } infoView &&
                 SceneSections.Is(SceneSections.Last(infoView, "nickname") ?? "", old))
        {
            // The key of [BaseInfo] is its nickname, so a section of the active mod changes it in place.
            commands.Add(EditCommand.Rename(info, name));
            Changed(info);
        }
        if (mbase != null)
            commands.Add(EditCommand.RenameAdded(mbase, name));
        commands.Add(EditCommand.RenameAdded(entry, name));

        var renamed = entry with { Id = entry.Id with { Key = name } };
        var changedPaths = changes.Select(c => c.Path).Append(entry.Path).Concat(moved.Keys)
            .Concat(mbase == null ? [] : [mbase.Path])
            .Select(p => VfsPath.Normalize(p) ?? p).ToHashSet(VfsPath.Comparer);
        var mentions = session.StoryMentions(old)
            .Where(m => !changedPaths.Contains(VfsPath.Normalize(m.Path) ?? m.Path))
            .Select(m => new NamedMention(old, m.Path, m.Count))
            .ToList();
        foreach (var mod in session.LaterModsThatChangeSection(entry))
            warnings.Add(Diagnostic.Warning(entry.Path, $"The mod {mod} loads later and changes {entry.Id}. Its patch " +
                                                        "cannot find the section after the rename.") with { Target = entry });

        plan.Base = renamed;
        plan.File = newFile ?? (view.File is { } kept ? session.StoredPath(kept) : null);
        plan.Files = moved.Values.ToList();
        plan.RemovedFiles = moved.Keys.ToList();
        plan.MBase = mbase is { } m ? m with { Id = m.Id with { Key = name } } : null;
        plan.Changes = [renamed, .. plan.MBase is { } renamedBar ? new[] { renamedBar } : [], .. changes];
        plan.Mentions = mentions;
        plan.SelectAfter = renamed;
        plan.NeedsConfirmation = missionSections.Count > 0 || warnings.Count > 0 || mentions.Count > 0;
        plan.Warnings =
        [
            Diagnostic.Warning(entry.Path, $"A save game that ended at {old} does not find the base after the rename." +
                                           (newFile != null ? $" The base file moves to {newFile}." : "")) with
            {
                Target = renamed,
            },
            .. warnings,
        ];
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>Why a text cannot be the new nickname of a base, with the detail code and the section that takes the
    /// nickname, or null. The rules of a new base apply (see <see cref="Create"/>).</summary>
    /// <param name="old">The nickname of the base now.</param>
    internal static Diagnostic? RenameProblem(EditSession session, string old, string newNickname)
    {
        var name = newNickname.Trim();
        var path = session.UniversePath ?? "";
        if (string.Equals(old, name, StringComparison.OrdinalIgnoreCase))
            return Diagnostic.Error(path, EditCommand.SameKeyReason(new SectionIdentity("Base", old))) with
            {
                Rule = MissionErrors.NameInvalid,
            };
        if (NicknameProblem(name) is { } problem)
            return Diagnostic.Error(path, problem) with { Rule = MissionErrors.NameInvalid };
        return TakenBy(session, name) is var (text, taken)
            ? Diagnostic.Error(path, text) with { Rule = MissionErrors.NameTaken, Target = taken }
            : null;
    }

    /// <summary>
    /// Plans the delete of characters of bases that the active mod adds, as one entry of the edit history. Each
    /// <c>[GF_NPC]</c> goes. Its fixture lines and its <c>npc</c> lines of the <c>[BaseFaction]</c> sections of its
    /// <c>[MBase]</c> go as safe fixes. These lines are parts of the character, so the plan does not ask. The texts of
    /// the mod that only the characters use go too, for example the name of a copied bartender.
    /// </summary>
    /// <remarks>The plan refuses a character of a base of the game or of a lower mod with the detail
    /// <see cref="LowerBase"/>.</remarks>
    /// <param name="characters">The <c>[GF_NPC]</c> sections of <c>mBases.ini</c>.</param>
    public static BasePlan DeleteCharacters(EditSession session, IReadOnlyList<SectionRef> characters)
    {
        var targets = characters.Distinct().ToList();
        var first = targets.Count > 0 ? targets[0].Id.Key ?? targets[0].Id.ToString() : "";
        var plan = new BasePlan(targets.Count > 1 ? $"Delete {first} and {targets.Count - 1} more" : $"Delete {first}");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (targets.Count == 0)
            return plan.Refuse("", "Name at least one character to delete.");
        var lines = new Dictionary<SectionRef, List<int>>();
        var fixes = new List<PlannedFix>();
        var deletes = new List<PlannedDelete>();
        foreach (var character in targets)
        {
            if (!session.IsCharacterSection(character) || session.Get(character) is not { } view ||
                BaseView.BaseOf(character) is not { } baseName)
                return plan.Refuse(character.Path, $"{character.Id} is not a character of the bar data of a base.",
                    character, MissionErrors.ItemNotFound);
            if (session.Base(baseName) is not { } baseView)
                return plan.Refuse(character.Path, $"No [Base] of universe.ini has the nickname {baseName}.", character,
                    MissionErrors.ItemNotFound);
            if (session.Get(baseView.Entry) is not { IsNew: true })
                return plan.Refuse(character.Path, $"The active mod does not add the base {baseView.Nickname}. In this " +
                                                   "version, the editor deletes a character only of a base that the active " +
                                                   "mod adds.", character, LowerBase);
            if (view.ReadOnlyReason is { } reason)
                return plan.Refuse(character.Path, $"{character.Id}: {reason}", character);
            var nickname = character.Id.Key ?? "";
            deletes.Add(new PlannedDelete(character, 0, DeleteReason.Target, null));
            foreach (var part in baseView.MBaseParts)
            {
                var key = SceneSections.Is(part.Id.Type, "MRoom") ? "fixture"
                    : SceneSections.Is(part.Id.Type, "BaseFaction") ? "npc"
                    : null;
                if (key == null || session.Get(part) is not { } partView)
                    continue;
                var found = Indexes(partView, key, nickname).ToList();
                if (found.Count == 0)
                    continue;
                if (partView.ReadOnlyReason is { } partReason)
                    return plan.Refuse(part.Path, $"{part.Id} names {nickname} in its '{key}' line, and the editor cannot " +
                                                  $"change that line: {partReason}", part);
                if (!lines.TryGetValue(part, out var list))
                    lines[part] = list = [];
                list.AddRange(found);
                fixes.Add(CharacterLineFix(part, key, nickname));
            }
        }

        var commands = new List<EditCommand>();
        foreach (var (section, indexes) in lines)
        {
            foreach (var index in indexes.Distinct().OrderByDescending(i => i))
                commands.Add(EditCommand.RemoveEntries(section, index, 1));
        }
        foreach (var file in targets.GroupBy(s => s.Path, VfsPath.Comparer))
        {
            var order = session.Sections(file.Key).ToList();
            commands.AddRange(file.OrderByDescending(s => order.IndexOf(s)).Select(EditCommand.DeleteSection));
        }
        plan.Deletes = deletes;
        plan.Fixes = fixes;
        plan.Command = EditCommand.Group(plan.Label, [.. commands, .. UnusedTexts(session, targets, targets)],
            session.Snapshot());
        return plan;
    }

    /// <summary>
    /// The name lines of the other sections that keep one name text with a section. The games link a base to its
    /// object only when both have the same name id. For the <c>strid_name</c> of a <c>[Base]</c>, these are the
    /// <c>ids_name</c> lines of its dock objects with the same value. For the <c>ids_name</c> of such an object, these
    /// are the <c>strid_name</c> of the base and the <c>ids_name</c> of its other dock objects with the value. A new
    /// text of the section goes to these lines too, so the key stays one key.
    /// </summary>
    /// <remarks>The <c>strid_name</c> of a base with a broken name link also gives the <c>ids_name</c> lines of
    /// <see cref="UnlinkedObjects"/>. So a new name of the base links these objects again.</remarks>
    /// <param name="key">The text key of the section, for example <c>strid_name</c>.</param>
    internal static IReadOnlyList<TextLine> SharedName(EditSession session, SectionRef section, string key)
    {
        if (session.Get(section) is not { } view)
            return [];
        var value = SceneSections.Last(view, key);
        var result = new List<TextLine>();
        IEnumerable<BaseView> bases;
        if (session.IsBaseSection(section) && SceneSections.Is(key, "strid_name"))
        {
            if (section.Id.Key is not { } nickname || session.Base(nickname) is not { } own)
                return [];
            result.AddRange(UnlinkedObjects(session, own).Select(o => new TextLine(o, "ids_name")));
            bases = [own];
        }
        else if (value != null && SceneSections.Is(section.Id.Type, "Object") && SceneSections.Is(key, "ids_name") &&
                 session.IsSystemFile(section.Path))
            bases = view.Lines("base").Concat(view.Lines("dock_with"))
                .Where(l => l.Values.Count > 0)
                .Select(l => Value(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(session.Base)
                .OfType<BaseView>()
                .Where(b => b.Name is { } name && SceneSections.Is(name, value));
        else
            return [];
        if (value == null)
            return result;
        foreach (var baseView in bases)
        {
            if (baseView.Name is not { } name || !SceneSections.Is(name, value))
                continue;
            foreach (var other in baseView.DockObjects.Select(d => d.Section).Prepend(baseView.Entry))
            {
                var line = new TextLine(other, other.Equals(baseView.Entry) ? "strid_name" : "ids_name");
                if (!other.Equals(section) && !result.Contains(line) && session.Get(other) is { } otherView &&
                    SceneSections.Is(SceneSections.Last(otherView, line.Key) ?? "", value))
                    result.Add(line);
            }
        }
        return result;
    }

    /// <summary>
    /// The objects that get the name text of a base again when its name link is broken. The link is broken when the
    /// active mod adds the base and no object with its <c>base</c> line shows its name (no
    /// <see cref="BaseView.NamedObject"/>). The base checks then warn that the trade lists of the game skip the base.
    /// The objects have a <c>base</c> line of the base and are in the file of its system. The active mod adds or sets
    /// their <c>ids_name</c>: a new object, or an object of a lower layer that the active mod gave a name. An example is
    /// the planet that base_create gives the name of the base.
    /// </summary>
    /// <remarks>The list is empty while an object shows the name of the base. So an object with another name on purpose
    /// keeps its name. An object with the name of the game or of a lower mod keeps its name too. So does an object that
    /// takes no edits.</remarks>
    internal static IReadOnlyList<SectionRef> UnlinkedObjects(EditSession session, BaseView view) =>
        view.Origin != ValueOrigin.ActiveMod || view.NamedObject != null
            ? []
            : view.DockObjects
                .Where(d => d.HasBaseLine && BaseView.InSystem(session, d.Section, view.System) &&
                            session.Get(d.Section) is { ReadOnlyReason: null } &&
                            session.Origin(d.Section, "ids_name").Origin == ValueOrigin.ActiveMod)
                .Select(d => d.Section)
                .ToList();

    /// <summary>Why the editor cannot delete or rename a base, with the detail code, or null. The editor changes only a
    /// base that the active mod adds, in a section that takes edits.</summary>
    /// <param name="verb">The verb of the text: "deletes" or "renames".</param>
    internal static Diagnostic? EditRefusal(EditSession session, BaseView view, string verb)
    {
        var entry = session.Get(view.Entry);
        if (session.ActiveMod == null)
            return Diagnostic.Error("", "The profile has no active mod.");
        if (entry is not { IsNew: true })
            return Diagnostic.Error(view.Entry.Path, $"The active mod does not add the base {view.Nickname}. In this " +
                                                     $"version, the editor {verb} only a base that the active mod adds.") with
            {
                Rule = LowerBase,
            };
        return entry.ReadOnlyReason is { } reason
            ? Diagnostic.Error(view.Entry.Path, $"{view.Nickname}: {reason}")
            : null;
    }

    /// <summary>
    /// Why a file of a base stays when the base goes or gets a new nickname, or null when it can go or move. A file
    /// stays when the active mod does not add it as a whole file in its folder, or when another base uses it.
    /// </summary>
    /// <param name="users">The bases that use the file.</param>
    /// <param name="bases">The bases of the edit. Only another base keeps the file.</param>
    private static string? FileStays(EditSession session, string path, IReadOnlyList<string> users,
        IReadOnlySet<string> bases)
    {
        if (session.ActiveMod is not { } active || session.OpenDocument(path) is not { State.Exists: true } document)
            return "the edit view has no such file";
        if (!document.IsWholeFile || !ContentPaths.IsOwnFile(document.Path, active.Id) ||
            session.LowerLayerHas(document.Path) || document.ReadOnlyReason != null)
            return $"the active mod does not add it in its folder {ContentPaths.OwnFolder(active.Id)}";
        return users.FirstOrDefault(u => !bases.Contains(u)) is { } other
            ? $"the base {other} uses it too"
            : null;
    }

    /// <summary>The room files of a base that the active mod adds in its folder, each one time, with the first room
    /// that names each file. A path has the letter case that the session stores.</summary>
    private static IEnumerable<(string Room, string Path)> OwnRooms(EditSession session, BaseView view) =>
        view.Rooms.Where(r => r.Own && r.File != null)
            .Select(r => (r.Nickname, session.StoredPath(r.File!)))
            .DistinctBy(r => r.Item2, VfsPath.Comparer);

    /// <summary>The commands that move a whole file of the active mod. A new file at the new place gets the sections of
    /// the old file, and the old file goes. Undo gives the old file back.</summary>
    /// <param name="change">Gives the lines of a section in the new file.</param>
    private static IEnumerable<EditCommand> Move(EditSession session, string from, string to, Func<Section, Section> change)
    {
        var sections = session.OpenDocument(from)!.Working
            .Select(change)
            .Select(s => new SectionEntries(s.Name, s.Select(e => new EntryView(e.Name, e.ToArray())).ToList()))
            .ToList();
        yield return EditCommand.NewFile(to, sections);
        yield return EditCommand.DeleteFile(from);
    }

    /// <summary>A section of a base file after a rename. The <c>[BaseInfo]</c> gets the new nickname, and a
    /// <c>[Room]</c> names the new place of its room copy.</summary>
    /// <param name="moved">The new place of each room copy that moves, by its old place.</param>
    private static Section Moved(EditSession session, Section section, string old, string name,
        IReadOnlyDictionary<string, string> moved)
    {
        if (SceneSections.Is(section.Name, "BaseInfo") &&
            SceneSections.Is(BaseTemplate.Last(section, "nickname") ?? "", old))
            return SectionEdits.WithLines(section, "nickname", [[new StringValue(name)]]);
        if (!SceneSections.Is(section.Name, "Room") || BaseTemplate.Last(section, "file") is not { } file)
            return section;
        return session.DataPath(file) is not { } path || !moved.TryGetValue(path, out var target)
            ? section
            : SectionEdits.WithLines(section, "file", [[new StringValue(ContentPaths.DataValue(target)!)]]);
    }

    /// <summary>The news items of W of <c>news.ini</c> that name a base in a <c>base</c> line. Each one comes with the
    /// index of each such line among all lines of the item.</summary>
    private static IEnumerable<(SectionRef Item, SectionView View, IReadOnlyList<int> Lines)> NewsOf(EditSession session,
        string baseName)
    {
        if (session.Bases.NewsPath is not { } path)
            yield break;
        foreach (var item in session.Sections(path).Where(s => SceneSections.Is(s.Id.Type, BaseTemplate.NewsType)))
        {
            if (session.Get(item) is not { } view)
                continue;
            var indexes = Indexes(view, "base", baseName).ToList();
            if (indexes.Count > 0)
                yield return (item, view, indexes);
        }
    }

    /// <summary>Why the editor cannot change a news item, as whole sentences, or null. A news item has no key, so a patch
    /// cannot find a news item of a lower layer. The editor changes only a news item that the active mod adds.</summary>
    private static string? NewsLock(SectionView view) =>
        !view.IsNew ? "A mod only adds news items, so the editor cannot change a news item of a lower layer."
        : view.ReadOnlyReason is { } reason ? $"The editor cannot change it: {reason}"
        : null;

    /// <summary>The indexes among all lines of a section of the lines of a key whose value 0 is a name, without letter
    /// case.</summary>
    private static IEnumerable<int> Indexes(SectionView view, string key, string name)
    {
        for (var i = 0; i < view.Entries.Count; i++)
        {
            var entry = view.Entries[i];
            if (SceneSections.Is(entry.Name, key) && entry.Values.Count > 0 && SceneSections.Is(Value(entry), name))
                yield return i;
        }
    }

    /// <summary>
    /// The files that name a removed base as text (see <see cref="EditSession.StoryMentions"/>). A file that the
    /// delete changes or removes is not a mention: the files of the removals, the files of the fixes of the Scene and
    /// <c>universe.ini</c>.
    /// </summary>
    /// <param name="scene">The delete of the Scene in the same entry.</param>
    /// <param name="changed">More files that the entry changes or removes, for example the file of a deleted
    /// system.</param>
    internal static IEnumerable<NamedMention> Mentions(EditSession session, IReadOnlyList<BaseRemoval> removals,
        EditPlan scene, IEnumerable<string> changed)
    {
        var paths = removals.SelectMany(r => r.Sections.Select(s => s.Path))
            .Concat(removals.SelectMany(r => r.Files))
            .Concat(removals.SelectMany(r => r.Lines.Select(l => l.Section.Path)))
            .Concat(scene.Fixes.Select(f => f.Section.Path))
            .Concat(changed)
            .Append(session.UniversePath ?? "")
            .Select(p => VfsPath.Normalize(p) ?? p)
            .ToHashSet(VfsPath.Comparer);
        return removals.Select(r => r.Nickname).SelectMany(n => session.StoryMentions(n)
            .Where(m => !paths.Contains(VfsPath.Normalize(m.Path) ?? m.Path))
            .Select(m => new NamedMention(n, m.Path, m.Count)));
    }

    /// <summary>The first value of a line, trimmed.</summary>
    private static string Value(EntryView line) => line.Values[0].ToString().Trim();
}
