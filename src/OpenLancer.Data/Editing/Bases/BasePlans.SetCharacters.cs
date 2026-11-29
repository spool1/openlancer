using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;

namespace OpenLancer.Data.Editing.Bases;

public static partial class BasePlans
{
    /// <summary>The detail code of a dealer row whose room has no fixture of its role. No other base with the room file or
    /// the scene of the room has a place for that role either.</summary>
    public const string NoFixturePlace = "NoFixturePlace";

    /// <summary>The detail code of a row without <c>look_from</c> that does not give a head, a body and a voice.</summary>
    public const string NoLook = "NoLook";

    /// <summary>The detail code of a row without a name, when the character of <c>look_from</c> gives no name
    /// either.</summary>
    public const string NoName = "NoName";

    /// <summary>The detail code of two rows that add a dealer of one role to one room.</summary>
    public const string RepeatedRole = "RepeatedRole";

    /// <summary>The role of the fixture of each role of a dealer, as the retail fixtures spell it.</summary>
    private static readonly Dictionary<CharacterRole, string> FixtureRoles = new()
    {
        [CharacterRole.Bartender] = "bartender",
        [CharacterRole.Trader] = "trader",
        [CharacterRole.Equipment] = "Equipment",
        [CharacterRole.ShipDealer] = "ShipDealer",
    };

    /// <summary>The lines of the look of a character, in the order of a new character.</summary>
    private static readonly string[] LookLines = ["base_appr", "body", "head", "lefthand", "righthand", "accessory"];

    /// <summary>The <c>fixture</c> lines of an <c>[MRoom]</c> of the block of a base, or the <c>npc</c> lines of a
    /// <c>[BaseFaction]</c>. A plan of the characters changes them.</summary>
    private sealed class PartLines(SectionRef section, SectionView view, string key)
    {
        public SectionRef Section { get; } = section;

        public SectionView View { get; } = view;

        /// <summary>The key of the lines: <c>fixture</c> or <c>npc</c>.</summary>
        public string Key { get; } = key;

        /// <summary>The values of each line, as they become.</summary>
        public List<IReadOnlyList<ValueBase>> Lines { get; } = view.Lines(key).Select(l => l.Values).ToList();

        public bool Changed { get; set; }

        /// <summary>The number of new characters of the crowd in the room of an <c>[MRoom]</c>.</summary>
        public int Crowd { get; set; }

        /// <summary>The <c>character_density</c> of an <c>[MRoom]</c>, or 0 when it has no number.</summary>
        public int Density =>
            View.Lines("character_density").LastOrDefault() is { Values.Count: > 0 } line &&
            int.TryParse(line.Values[0].ToString().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                out var density)
                ? density
                : 0;

        /// <summary>The nickname of an <c>[MRoom]</c>, or the faction of a <c>[BaseFaction]</c>.</summary>
        public string Name => SceneSections.Last(View, Key == "fixture" ? "nickname" : "faction") ?? "";

        /// <summary>True when a line names the character.</summary>
        public bool Names(string character) => Lines.Any(l => Is(First(l), character));
    }

    /// <summary>A new <c>[MRoom]</c> of a plan of the characters: its fixtures, and the number of new characters of the
    /// crowd in its room.</summary>
    private sealed class NewRoom(string room)
    {
        public string Room { get; } = room;

        public List<IReadOnlyList<ValueBase>> Fixtures { get; } = [];

        public int Crowd { get; set; }
    }

    /// <summary>
    /// Plans a change of the characters of a base that the active mod adds (section C.5 of the bases design, owner
    /// decision O29). The plan is one entry of the edit history "Set characters of &lt;base&gt;". The entry adds
    /// characters, removes characters and sets the faction that owns the base.
    /// </summary>
    /// <remarks>
    /// <para>Each new <c>[GF_NPC]</c> goes before the <c>[MRoom]</c> sections of the block of the base. The retail games
    /// show no character for a fixture that names a character after it. A new character copies the look and the voice of
    /// <see cref="CharacterRow.LookFrom"/>. A part of the row takes the place of a part of that look. A row without
    /// <see cref="CharacterRow.LookFrom"/> gives the head, the body and the voice. Its hands are the hands of the first
    /// character of <c>mBases.ini</c> with the same head, else with the same body.</para>
    /// <para>The name of a new character is a text of the mod. A dealer has three lines: the name of its faction, its
    /// title and the name of the person. Its title is the name of the base and the word of its role, as a copy of
    /// <see cref="Create"/> has. A character of the crowd has two lines: the name of its faction and the name of the
    /// person. The names of the bar crowd of the game have the same two lines.</para>
    /// <para>A dealer row takes the place of the character of the fixture of its role in its room. The old character
    /// goes when no other line names it. Without such a fixture, the row adds a fixture with the place and the idle
    /// script of the same role in another base. That base has the room file of the room, or a room file with the same
    /// scene. A character of the crowd gets a <c>room</c> line and an <c>npc</c> line in the <c>[BaseFaction]</c> of
    /// its faction. A faction without a <c>[BaseFaction]</c> gets a new one with the largest weight of the faction rows
    /// of the block (see <see cref="NewFactionWeight"/>). A room without an <c>[MRoom]</c> gets a new one, with a crowd
    /// density of its characters of the crowd. An <c>[MRoom]</c> without a crowd density gets one in the same way,
    /// because the games show no crowd in a room without it.</para>
    /// <para>The plan addresses the sections of the block of the base by their parent. Two new bases of one mod can both
    /// have an <c>[MRoom]</c> Bar, and a change of one base leaves the other one as it is.</para>
    /// <para>A removed character goes with its fixture lines and its <c>npc</c> lines as safe fixes. The texts of the
    /// mod that only it uses go too. These lines are parts of the character, so the plan does not ask. A new faction
    /// that owns the base sets <c>local_faction</c> of the <c>[MBase]</c> and the <c>reputation</c> of each dock object.
    /// A base without an <c>[MBase]</c> gets one.</para>
    /// <para>The plan refuses a base of the game or of a lower mod with the detail <see cref="LowerBase"/>.</para>
    /// </remarks>
    public static BasePlan SetCharacters(EditSession session, CharacterSpec spec)
    {
        var plan = new BasePlan($"Set characters of {spec.Base.Trim()}");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (session.ActiveMod == null)
            return plan.Refuse("", "The profile has no active mod.");
        if (session.Base(spec.Base) is not { } view)
            return plan.Refuse(session.UniversePath ?? "", $"No [Base] of universe.ini has the nickname {spec.Base.Trim()}. " +
                                                           "Get the bases from list_bases.",
                detail: MissionErrors.ItemNotFound, part: "base");
        var name = view.Nickname;
        plan.Label = $"Set characters of {name}";
        if (session.Get(view.Entry) is not { IsNew: true })
            return plan.Refuse(view.Entry.Path, $"The active mod does not add the base {name}. In this version, the editor " +
                                                "changes the characters only of a base that the active mod adds.",
                view.Entry, LowerBase);
        var localFaction = spec.LocalFaction?.Trim() is { Length: > 0 } given ? given : null;
        if (spec.Add.Count == 0 && spec.Remove.Count == 0 && localFaction == null)
            return plan.Refuse(view.Entry.Path, "The request changes nothing. Give add, remove or local_faction.",
                view.Entry, MarketPlans.NoChange);
        if (session.Bases.MBasesPath is not { } path || session.OpenDocument(path) is not { State.Exists: true } document)
            return plan.Refuse(view.Entry.Path, "The game data has no mBases.ini, so the bases have no bar data.");
        if (document.ReadOnlyReason is { } fileReason)
            return plan.Refuse(path, $"{SceneSections.FileName(path)}: {fileReason}");
        SectionView? mbaseView = null;
        if (view.MBase is { } existing)
        {
            mbaseView = session.Get(existing);
            if (mbaseView == null || mbaseView.ReadOnlyReason != null)
                return plan.Refuse(path, LockText(existing, mbaseView), existing);
            if (!mbaseView.IsNew && !document.IsWholeFile)
                return plan.Refuse(path, $"The [MBase] of {name} is a section of the game or of a lower mod. A patch cannot " +
                                         "add a character in the middle of its block.", existing);
        }

        var parts = new List<PartLines>();
        foreach (var part in view.MBaseParts)
        {
            if (session.Get(part) is not { } partView)
                continue;
            if (Is(part.Id.Type, "MRoom"))
                parts.Add(new PartLines(part, partView, "fixture"));
            else if (Is(part.Id.Type, "BaseFaction"))
                parts.Add(new PartLines(part, partView, "npc"));
        }
        var removed = new List<BaseCharacter>();
        for (var i = 0; i < spec.Remove.Count; i++)
        {
            var nickname = spec.Remove[i].Trim();
            if (view.Characters.FirstOrDefault(c => Is(c.Nickname, nickname)) is not { } character)
                return plan.Refuse(path, view.Characters.Count == 0
                        ? $"The base {name} has no characters."
                        : $"The base {name} has no character {nickname}. Its characters are " +
                          $"{SceneSections.Join(view.Characters.Select(c => c.Nickname))}.",
                    view.MBase, MissionErrors.FieldValue, $"remove[{i}]");
            if (!removed.Contains(character))
                removed.Add(character);
        }

        var binary = session.IsBinaryFile(path);
        var owner = localFaction ?? (mbaseView == null ? null : SceneSections.Last(mbaseView, "local_faction"));
        var mbaseId = view.MBase?.Id ?? new SectionIdentity("MBase", name);
        var baseName = TextOf(session, spec.Text, view.Entry, "strid_name") ?? "";
        var problems = new List<string>();
        var texts = new SectionCopies(session, problems.Add);
        var taken = session.Sections(path).Where(s => Is(s.Id.Type, "GF_NPC") && s.Id.Key != null)
            .Select(s => s.Id.Key!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var characters = new List<(string Key, List<EntryView> Entries)>();
        var newRooms = new List<NewRoom>();
        var newFactions = new List<(string Faction, List<string> Npcs)>();
        var replaced = new List<(string Character, string Cause)>();
        var dealers = new HashSet<(CharacterRole, string)>();
        for (var i = 0; i < spec.Add.Count; i++)
        {
            var row = spec.Add[i];
            var at = $"add[{i}]";
            if (view.Rooms.FirstOrDefault(r => r.Nickname.Length > 0 && Is(r.Nickname, row.Room.Trim())) is not { } room)
                return plan.Refuse(path, $"The base {name} has no room {row.Room.Trim()}. Its rooms are " +
                                         $"{SceneSections.Join(view.Rooms.Select(r => r.Nickname).Where(r => r.Length > 0))}.",
                    view.Entry, RoomUnknown, $"{at}.room");
            var faction = row.Faction?.Trim() is { Length: > 0 } rowFaction ? rowFaction : owner;
            if (faction == null)
                return plan.Refuse(path, $"No faction owns the base {name}. Give the faction of the character in faction, " +
                                         "or give local_faction.", view.Entry, MissionErrors.FieldValue, $"{at}.faction");
            Section? look = null;
            if (row.LookFrom is { } from)
            {
                if (!session.IsCharacterSection(from) || session.WorkingSection(from) is not { } found)
                    return plan.Refuse(path, $"{from.Id} is not a character of the bar data of a base.", from,
                        MissionErrors.FieldValue, $"{at}.look_from");
                look = found;
            }
            else if (row.Head == null || row.Body == null || row.Voice == null)
                return plan.Refuse(path, "Give look_from, or give head, body and voice. The game does not show a character " +
                                         "without a body, a head and a voice.", view.Entry, NoLook, at);
            var lookLines = row.LookFrom is { } source && TextOf(session, spec.Text, source, "individual_name") is { } text
                ? NameLines(text)
                : null;
            var person = row.Name?.Trim() is { Length: > 0 } rowName ? rowName : lookLines is { } known ? Person(known) : null;
            if (string.IsNullOrWhiteSpace(person))
                return plan.Refuse(path, "Give the name of the character in name. The game does not show a character " +
                                         "without a name.", view.Entry, NoName, $"{at}.name");

            string key;
            string? title;
            if (row.Role == CharacterRole.Crowd)
            {
                key = Enumerable.Range(1, int.MaxValue).Select(n => $"{name}_npc_{n}").First(n => !taken.Contains(n));
                title = null;
                if (parts.FirstOrDefault(p => p.Key == "npc" && Is(p.Name, faction)) is { } factionRow)
                {
                    factionRow.Lines.Add([new StringValue(key)]);
                    factionRow.Changed = true;
                }
                else if (newFactions.FindIndex(f => Is(f.Faction, faction)) is >= 0 and var index)
                    newFactions[index].Npcs.Add(key);
                else
                    newFactions.Add((faction, [key]));
                if (parts.FirstOrDefault(p => p.Key == "fixture" && Is(p.Name, room.Nickname)) is { } roomPart)
                    roomPart.Crowd++;
                else
                    NewRoomOf(newRooms, room.Nickname).Crowd++;
            }
            else
            {
                var role = FixtureRoles[row.Role];
                if (!dealers.Add((row.Role, room.Nickname.ToLowerInvariant())))
                    return plan.Refuse(path, $"Two rows add the {RoleWords[role.ToLowerInvariant()].ToLowerInvariant()} to " +
                                             $"the room {room.Nickname}. A room has one character of each role.",
                        view.Entry, RepeatedRole, $"{at}.role");
                key = FreeName(taken, $"{name}_{role.ToLowerInvariant()}");
                title = Title(baseName, role);
                if (Place(parts, room.Nickname, role, key) is { } old)
                    replaced.Add((old, $"fixture = {key}"));
                else if (FixturePlace(session, view, room, role) is { } place)
                {
                    IReadOnlyList<ValueBase> line =
                        [new StringValue(key), .. place.Skip(1).Select(v => SectionCopies.Stored(v, binary))];
                    if (parts.FirstOrDefault(p => p.Key == "fixture" && Is(p.Name, room.Nickname)) is { } roomPart)
                    {
                        roomPart.Lines.Add(line);
                        roomPart.Changed = true;
                    }
                    else
                        NewRoomOf(newRooms, room.Nickname).Fixtures.Add(line);
                }
                else
                    return plan.Refuse(path, $"No base with the room file of the room {room.Nickname} has a place for the " +
                                             $"{RoleWords[role.ToLowerInvariant()].ToLowerInvariant()}. Pick a room whose " +
                                             "scene has such a place.", view.Entry, NoFixturePlace, $"{at}.room");
            }
            taken.Add(key);

            var lookFaction = look == null ? null : BaseTemplate.Last(look, "affiliation");
            var factionName = FactionName(session, spec.Text, faction) ??
                              (lookLines is { Length: >= 3 } lines3 && Is(lookFaction, faction) ? lines3[0] : null);
            var characterId = new SectionIdentity("GF_NPC", key, mbaseId);
            if (texts.New(StringKind.String, NameText(factionName, title, person!), characterId, "individual_name") is not
                { } nameValue)
                return plan.Refuse(path, problems[0]);
            if (CharacterEntries(session, path, row, look, key, nameValue, faction, binary, out var lineError) is not
                { } entries)
                return plan.Refuse(path, lineError!, view.Entry, MissionErrors.FieldValue, at);
            if (row.Role == CharacterRole.Crowd)
                entries.Add(new EntryView("room", [new StringValue(room.Nickname)]));
            characters.Add((key, entries));
        }

        // A removed character loses its fixture lines and its npc lines. Then an old character of a fixture goes when no
        // line names it.
        var fixes = new List<PlannedFix>();
        foreach (var character in removed)
        {
            foreach (var part in parts.Where(p => p.Names(character.Nickname)))
            {
                part.Lines.RemoveAll(l => Is(First(l), character.Nickname));
                part.Changed = true;
                fixes.Add(CharacterLineFix(part.Section, part.Key, character.Nickname));
            }
        }
        var deletes = removed.Select(c => new PlannedDelete(c.Section, 0, DeleteReason.Target, null)).ToList();
        foreach (var (old, cause) in replaced)
        {
            if (view.Characters.FirstOrDefault(c => Is(c.Nickname, old)) is { } character &&
                !removed.Contains(character) && !parts.Any(p => p.Names(old)))
                deletes.Add(new PlannedDelete(character.Section, 0, DeleteReason.Cascade, cause));
        }
        foreach (var delete in deletes)
        {
            if (session.Get(delete.Section) is not { ReadOnlyReason: null })
                return plan.Refuse(path, LockText(delete.Section, session.Get(delete.Section)), delete.Section);
        }

        var gone = deletes.Select(d => d.Section).ToHashSet();
        // The games fill a room with characters of the crowd only up to its crowd density. A room whose [MRoom]
        // sections give no density gets the number of its characters of the crowd.
        var densities = parts.Where(p => p.Crowd > 0 && !parts.Any(q => q.Key == "fixture" && Is(q.Name, p.Name) &&
                                                                         q.Density > 0)).ToList();
        var commands = new List<EditCommand>();
        var changes = new List<SectionRef>();
        foreach (var part in parts.Where(p => p.Changed || densities.Contains(p)))
        {
            if (part.View.ReadOnlyReason != null)
                return plan.Refuse(path, LockText(part.Section, part.View), part.Section);
            if (part.Changed)
                commands.Add(EditCommand.SetLines(part.Section, part.Key, part.Lines));
            if (densities.Contains(part))
                commands.Add(EditCommand.SetLinesFromText(part.Section, "character_density",
                    [(CrowdOf(view, part.Name, gone) + part.Crowd).ToString(CultureInfo.InvariantCulture)]));
            changes.Add(part.Section);
        }
        commands.AddRange(deletes.Select(d => EditCommand.DeleteSection(d.Section)));

        var adds = new List<SectionRef>();
        var mbaseRef = new SectionRef(path, mbaseId);
        if (view.MBase == null && (characters.Count > 0 || localFaction != null))
        {
            List<(string, string)> mbaseLines = [("nickname", name)];
            if (localFaction != null)
                mbaseLines.Add(("local_faction", localFaction));
            if (ScenePlans.Entries(mbaseLines, binary, out var mbaseError) is not { } mbaseEntries)
                return plan.Refuse(path, mbaseError!);
            commands.Add(EditCommand.AddSection(path, "MBase", mbaseEntries));
            adds.Add(mbaseRef);
        }
        else if (view.MBase != null && localFaction != null &&
                 !Is(SceneSections.Last(mbaseView!, "local_faction"), localFaction))
        {
            commands.Add(EditCommand.SetLines(mbaseRef, "local_faction", [[new StringValue(localFaction)]]));
            changes.Add(mbaseRef);
        }

        var firstRoom = view.MBaseParts.FirstOrDefault(p => Is(p.Id.Type, "MRoom"));
        foreach (var (key, entries) in characters)
        {
            commands.Add(firstRoom != null
                ? EditCommand.InsertChild("GF_NPC", entries, firstRoom)
                : EditCommand.AddSection(path, "GF_NPC", entries, mbaseRef));
            adds.Add(new SectionRef(path, new SectionIdentity("GF_NPC", key, mbaseId)));
        }
        // A new faction row goes after the faction rows of the block, before its characters, as in the retail files. The
        // new characters go directly before the first [MRoom], so the faction row goes before them when no character
        // stays before that room.
        var beforeFactions = view.MBaseParts.FirstOrDefault(p => Is(p.Id.Type, "MRoom") ||
                                                                 Is(p.Id.Type, "GF_NPC") && !gone.Contains(p));
        if (characters.Count > 0 && (beforeFactions == null || beforeFactions.Equals(firstRoom)))
            beforeFactions = new SectionRef(path, new SectionIdentity("GF_NPC", characters[0].Key, mbaseId));
        var factionCount = view.MBaseParts.Count(p => Is(p.Id.Type, "BaseFaction"));
        var factionAdds = new List<SectionRef>();
        var weight = NewFactionWeight(parts.Where(p => p.Key == "npc").Select(p => p.View));
        foreach (var (faction, npcs) in newFactions)
        {
            if (ScenePlans.Entries([("faction", faction), ("weight", weight), .. npcs.Select(n => ("npc", n))], binary,
                    out var factionError) is not { } entries)
                return plan.Refuse(path, factionError!);
            commands.Add(beforeFactions != null
                ? EditCommand.InsertChild("BaseFaction", entries, beforeFactions)
                : EditCommand.AddSection(path, "BaseFaction", entries, mbaseRef));
            factionAdds.Add(new SectionRef(path, new SectionIdentity("BaseFaction", null, mbaseId, factionCount++)));
        }
        foreach (var room in newRooms)
        {
            var crowd = CrowdOf(view, room.Room, gone) + room.Crowd;
            List<(string, string)> roomLines = [("nickname", room.Room)];
            if (crowd > 0)
                roomLines.Add(("character_density", crowd.ToString(CultureInfo.InvariantCulture)));
            if (ScenePlans.Entries(roomLines, binary, out var roomError) is not { } entries)
                return plan.Refuse(path, roomError!);
            entries.AddRange(room.Fixtures.Select(f => new EntryView("fixture", f)));
            commands.Add(EditCommand.AddSection(path, "MRoom", entries, mbaseRef));
            var ordinal = view.MBaseParts.Count(p => Is(p.Id.Type, "MRoom") && Is(p.Id.Key, room.Room));
            adds.Add(new SectionRef(path, new SectionIdentity("MRoom", room.Room, mbaseId, ordinal)));
        }
        // The adds come in the order of the file: the faction rows before the characters.
        adds.InsertRange(adds.Count > 0 && adds[0].Equals(mbaseRef) && view.MBase == null ? 1 : 0, factionAdds);

        if (localFaction != null)
        {
            foreach (var dock in view.DockObjects)
            {
                if (session.Get(dock.Section) is not { } dockView ||
                    Is(SceneSections.Last(dockView, "reputation"), localFaction))
                    continue;
                if (dockView.ReadOnlyReason != null)
                    return plan.Refuse(dock.Section.Path, LockText(dock.Section, dockView), dock.Section);
                commands.Add(EditCommand.SetLines(dock.Section, "reputation", [[new StringValue(localFaction)]]));
                changes.Add(dock.Section);
            }
        }
        if (problems.Count > 0)
            return plan.Refuse(path, problems[0]);
        if (commands.Count == 0)
            return plan.Refuse(view.Entry.Path, $"The request changes nothing. The base {name} already has these values.",
                view.Entry, MarketPlans.NoChange);

        plan.Base = view.Entry;
        plan.MBase = mbaseRef;
        plan.Characters = adds.Where(a => Is(a.Id.Type, "GF_NPC")).ToList();
        plan.Adds = adds;
        plan.Changes = changes;
        plan.Deletes = deletes;
        plan.Fixes = fixes;
        plan.SelectAfter = plan.Characters.FirstOrDefault() ?? mbaseRef;
        plan.Command = EditCommand.Group(plan.Label,
            [.. commands, .. texts.Commands, .. UnusedTexts(session, gone, gone)], session.Snapshot());
        return plan;
    }

    /// <summary>
    /// The lines of a new character, in the order of the retail characters: its nickname, its look, its name, its
    /// faction and its voice. A part that the row gives takes the place of the part of the character of
    /// <see cref="CharacterRow.LookFrom"/>. A row with a head or a body takes no costume of that character. A
    /// costume takes the place of the body and the head. Without <see cref="CharacterRow.LookFrom"/>, the hands are the
    /// hands of the first character of the file with the same head, else with the same body. Null when the file cannot
    /// hold a value. The error then tells why.
    /// </summary>
    private static List<EntryView>? CharacterEntries(EditSession session, string path, CharacterRow row, Section? look,
        string key, ValueBase name, string faction, bool binary, out string? error)
    {
        var given = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["body"] = row.Body?.Trim(),
            ["head"] = row.Head?.Trim(),
            ["accessory"] = row.Accessory?.Trim(),
            ["voice"] = row.Voice?.Trim(),
        };
        var hands = look == null && row.Head != null && row.Body != null
            ? Hands(session, path, row.Head.Trim(), row.Body.Trim())
            : null;
        IEnumerable<(string Name, string Text)> Lines(IEnumerable<string> names)
        {
            foreach (var line in names)
            {
                if (given.GetValueOrDefault(line) is { Length: > 0 } value)
                    yield return (line, value);
                else if (hands != null && line is "lefthand" or "righthand")
                    yield return (line, line == "lefthand" ? hands.Value.Left : hands.Value.Right);
                else if (look != null && !(line == "base_appr" && (row.Head != null || row.Body != null)))
                {
                    foreach (var entry in look.Where(e => Is(e.Name, line) && e.Count > 0))
                        yield return (line, string.Join(", ", entry.Select(v => SectionCopies.Stored(v, binary))));
                }
            }
        }
        if (ScenePlans.Entries([("nickname", key), .. Lines(LookLines)], binary, out error) is not { } entries ||
            ScenePlans.Entries([("affiliation", faction), .. Lines(["voice"])], binary, out error) is not { } rest)
            return null;
        return [.. entries, new EntryView("individual_name", [name]), .. rest];
    }

    /// <summary>The hands of the first character of a file with a head, else with a body. Null when no character with
    /// hands has either part.</summary>
    private static (string Left, string Right)? Hands(EditSession session, string path, string head, string body)
    {
        var withHands = (session.WorkingSections(path) ?? [])
            .Where(s => Is(s.Name, "GF_NPC") && BaseTemplate.Last(s, "lefthand") != null &&
                        BaseTemplate.Last(s, "righthand") != null)
            .ToList();
        var match = withHands.FirstOrDefault(s => Is(BaseTemplate.Last(s, "head"), head)) ??
                    withHands.FirstOrDefault(s => Is(BaseTemplate.Last(s, "body"), body));
        return match == null ? null : (BaseTemplate.Last(match, "lefthand")!, BaseTemplate.Last(match, "righthand")!);
    }

    /// <summary>
    /// Gives the fixture of a role in a room of the block to a new character, and returns the old character of the
    /// fixture. Null when no <c>[MRoom]</c> of the room has a fixture of the role.
    /// </summary>
    private static string? Place(List<PartLines> parts, string room, string role, string character)
    {
        foreach (var part in parts.Where(p => p.Key == "fixture" && Is(p.Name, room)))
        {
            var index = part.Lines.FindIndex(l => l.Count > 3 && Is(l[3].ToString().Trim(), role));
            if (index < 0)
                continue;
            var old = First(part.Lines[index]);
            part.Lines[index] = [new StringValue(character), .. part.Lines[index].Skip(1)];
            part.Changed = true;
            return old;
        }
        return null;
    }

    /// <summary>
    /// The values of a fixture of a role in a room of another base, or null. The room of that base uses the room file of
    /// the room first. Then a room with the same scene script counts, because the places of the fixtures are parts of
    /// the scene. An example is a copy of a room file without a door. The bases come in the order of
    /// <c>universe.ini</c>.
    /// </summary>
    private static IReadOnlyList<ValueBase>? FixturePlace(EditSession session, BaseView view, BaseRoomView room,
        string role)
    {
        if (room.File is not { } file)
            return null;
        var rooms = session.BaseSections()
            .Select(e => e.Id.Key!)
            .Where(b => !Is(b, view.Nickname))
            .SelectMany(b => session.Bases.RoomsOf(b).Select(r => (Base: b, Room: r)))
            .ToList();
        var sameFile = rooms.Where(r => VfsPath.Comparer.Equals(r.Room.File, file));
        var script = SetScript(session, file);
        var sameScene = script == null
            ? []
            : rooms.Where(r => !VfsPath.Comparer.Equals(r.Room.File, file) && Is(SetScript(session, r.Room.File), script));
        return sameFile.Concat(sameScene)
            .Select(r => FixtureOf(session, r.Base, r.Room.Nickname, role))
            .FirstOrDefault(f => f != null);
    }

    /// <summary>The values of the first fixture of a role in the <c>[MRoom]</c> sections of a room of a base, or
    /// null.</summary>
    private static IReadOnlyList<ValueBase>? FixtureOf(EditSession session, string baseNickname, string room, string role)
    {
        if (!session.MBaseBlocks.TryGetValue(baseNickname, out var block))
            return null;
        return block.Parts
            .Where(p => Is(p.Section.Name, "MRoom") && Is(BaseTemplate.Last(p.Section, "nickname"), room))
            .SelectMany(p => p.Section.Where(e => Is(e.Name, "fixture") && e.Count > 3 && Is(e[3].ToString().Trim(), role)))
            .Select(e => (IReadOnlyList<ValueBase>)e.ToArray())
            .FirstOrDefault();
    }

    /// <summary>The <c>set_script</c> of the <c>[Room_Info]</c> of a room file, or null.</summary>
    private static string? SetScript(EditSession session, string roomFile) =>
        session.WorkingSections(roomFile)?.FirstOrDefault(s => Is(s.Name, "Room_Info")) is { } info
            ? BaseTemplate.Last(info, "set_script")
            : null;

    /// <summary>The number of the characters of the crowd of a base in a room, without the characters that go.</summary>
    private static int CrowdOf(BaseView view, string room, HashSet<SectionRef> gone) =>
        view.Characters.Count(c => c.Role == null && Is(c.Room, room) && !gone.Contains(c.Section));

    /// <summary>
    /// The weight of a new <c>[BaseFaction]</c> of a block, as text. It is the largest weight of the faction rows of the
    /// block, as its line gives it, or 1 when no row has a weight above 0. For each character of the crowd, the games
    /// pick a faction row by its weight, then a character of that row. So with weight 1 beside a row of weight 77, the
    /// new characters almost never show. With the largest weight, the new faction shows as often as the faction of the
    /// largest row.
    /// </summary>
    private static string NewFactionWeight(IEnumerable<SectionView> rows)
    {
        string? text = null;
        var largest = 0f;
        foreach (var row in rows)
        {
            if (row.Lines("weight").LastOrDefault() is { Values.Count: > 0 } line &&
                line.Values[0].TryToSingle(out var weight) && float.IsFinite(weight) && weight > largest)
            {
                largest = weight;
                text = line.Values[0].ToString().Trim();
            }
        }
        return text ?? "1";
    }

    /// <summary>The new <c>[MRoom]</c> of a room in a list, made when the list has none.</summary>
    private static NewRoom NewRoomOf(List<NewRoom> rooms, string room)
    {
        if (rooms.FirstOrDefault(r => Is(r.Room, room)) is { } known)
            return known;
        var made = new NewRoom(room);
        rooms.Add(made);
        return made;
    }

    /// <summary>The fix of a line of a character in a part of its <c>[MBase]</c>: a fixture line or an <c>npc</c>
    /// line. The line is a part of the character, so the fix alone does not make the editor ask.</summary>
    internal static PlannedFix CharacterLineFix(SectionRef part, string key, string character) =>
        new(part, key, $"mBases.ini: the '{key}' line of {character} in {part.Id}", Part: true);

    /// <summary>Why the editor cannot change a section, as a sentence that names the section.</summary>
    private static string LockText(SectionRef section, SectionView? view) =>
        view?.PatchLock is { } clause
            ? $"{section.Id}: the active mod cannot change it, because {clause}"
            : $"{section.Id}: {view?.ReadOnlyReason ?? "the edit view has no such section."}";

    /// <summary>The first value of a line, trimmed, or an empty text.</summary>
    private static string First(IReadOnlyList<ValueBase> line) => line.Count > 0 ? line[0].ToString().Trim() : "";

    private static bool Is(string? a, string? b) => SceneSections.Is(a ?? "", b ?? "");
}
