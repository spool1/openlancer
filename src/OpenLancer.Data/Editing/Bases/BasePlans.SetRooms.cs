using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;

namespace OpenLancer.Data.Editing.Bases;

public static partial class BasePlans
{
    /// <summary>The detail code of a new room from a base of another kind: a station and a planet do not share
    /// rooms.</summary>
    public const string KindMismatch = "KindMismatch";

    /// <summary>The detail code of a new room that a room of the base already shows as a virtual room. An example is
    /// the ship dealer inside the deck of a station.</summary>
    public const string VirtualRoomExists = "VirtualRoomExists";

    /// <summary>The detail code of a remove of the start room without a new start room.</summary>
    public const string StartRoomGoes = "StartRoomGoes";

    /// <summary>The detail code of a new room with the nickname of a room that the base keeps, or of a room that comes
    /// from the base itself.</summary>
    public const string RoomExists = "RoomExists";

    /// <summary>The detail code of a room that two rows add.</summary>
    public const string RepeatedRoom = "RepeatedRoom";

    /// <summary>The detail code of a room that needs a door, but has no door name. No door of the rooms of the base or
    /// of the start room of the base of the room leads to it, and the retail rooms have no usual door name for its
    /// nickname.</summary>
    public const string NoDoor = "NoDoor";

    /// <summary>
    /// The name of the door to a room in the retail room files, by the nickname of the room. A door is a hotspot with
    /// the behavior <c>ExitDoor</c>. The nav bar of the base screens shows a button only for a known name. Retail fact:
    /// each door to such a room in the room files of the game has this name. The exceptions are doors to a deck or a
    /// planetscape with the name of a dealer room and a virtual room.
    /// </summary>
    private static readonly Dictionary<string, string> DoorNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bar"] = "IDS_HOTSPOT_BAR",
        ["Cityscape"] = "IDS_HOTSPOT_EXIT",
        ["Deck"] = "IDS_HOTSPOT_DECK",
        ["Equipment"] = "IDS_HOTSPOT_EQUIPMENTDEALER_ROOM",
        ["Planetscape"] = "IDS_HOTSPOT_PLANETSCAPE",
        ["ShipDealer"] = "IDS_HOTSPOT_SHIPDEALER_ROOM",
        ["Trader"] = "IDS_HOTSPOT_COMMODITYTRADER_ROOM",
    };

    /// <summary>The dealer of each virtual room of the retail room files, by the nickname of the virtual room.</summary>
    private static readonly Dictionary<string, BaseDealer> VirtualDealers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Trader"] = BaseDealer.CommodityTrader,
        ["Equipment"] = BaseDealer.EquipmentDealer,
        ["ShipDealer"] = BaseDealer.ShipDealer,
    };

    /// <summary>A new room of a plan of the rooms: the room of another base, and the door to it from the start
    /// room.</summary>
    /// <param name="Index">The place of the row in the request, for the part of a refusal.</param>
    /// <param name="Room">The nickname of the room, as the base of the room spells it.</param>
    /// <param name="From">The base of the room.</param>
    /// <param name="Source">The room in the base of the room.</param>
    /// <param name="Replaces">The room of the base with the same nickname that the request removes, or null. The new
    /// room then takes its place.</param>
    private sealed record AddedRoom(int Index, string Room, BaseView From, BaseRoomView Source, BaseRoomView? Replaces)
    {
        /// <summary>The door to the room for another room of the base, or null when the room has no door name (see
        /// <see cref="DoorTo"/>).</summary>
        public Section? Door { get; set; }

        /// <summary>The change of the room file of the room.</summary>
        public RoomFileChange? Change { get; set; }
    }

    /// <summary>
    /// A room file of a base that a plan of the rooms changes. The doors to the rooms that the base does not have go. A
    /// door can lead to another room, and new doors can come. The file changes in its place when the active mod adds it
    /// in its folder for this base only. Else the room gets a copy of the file.
    /// </summary>
    private sealed class RoomFileChange(string path, IReadOnlyList<Section> sections)
    {
        /// <summary>The install path of the room file.</summary>
        public string Path { get; } = path;

        /// <summary>The sections of the room file, as W has them.</summary>
        public IReadOnlyList<Section> Sections { get; } = sections;

        /// <summary>The indexes of the sections that go.</summary>
        public SortedSet<int> Drop { get; } = [];

        /// <summary>The doors that lead to another room: the new <c>room_switch</c> and <c>set_virtual_room</c> of each
        /// one, by the index of its section.</summary>
        public Dictionary<int, (string Room, string? Virtual)> Led { get; } = [];

        /// <summary>The new doors.</summary>
        public List<Section> Doors { get; } = [];

        /// <summary>The rooms of the doors that go, because the base has no such room.</summary>
        public List<string> Lost { get; } = [];

        /// <summary>The doors that lead to another room: the old room and the new room.</summary>
        public List<(string From, string To)> LedRooms { get; } = [];

        /// <summary>The doors that go because their room has no such virtual room: the room and the virtual room.</summary>
        public List<(string Room, string Virtual)> NoVirtual { get; } = [];

        public bool Changed => Drop.Count > 0 || Led.Count > 0 || Doors.Count > 0;

        /// <summary>The sentences of the fix that tell the change, in one text.</summary>
        public string Words() => string.Join(" ",
            DoorSentences(Doors.Select(d => BaseTemplate.Last(d, "room_switch") ?? "").ToList(), Lost, LedRooms, NoVirtual));

        /// <summary>The rooms of the doors of the file after the change.</summary>
        public IEnumerable<string> Targets() =>
            Sections.Select((s, i) => (Section: s, Index: i))
                .Where(p => !Drop.Contains(p.Index) && IsDoor(p.Section))
                .Select(p => Led.TryGetValue(p.Index, out var led) ? led.Room : BaseTemplate.Last(p.Section, "room_switch"))
                .Concat(Doors.Select(d => BaseTemplate.Last(d, "room_switch")))
                .OfType<string>();

        /// <summary>The sections of the file after the change. The new doors go after the last door or virtual room of
        /// the file, else at the end.</summary>
        public List<Section> Result()
        {
            var result = new List<Section>();
            for (var i = 0; i < Sections.Count; i++)
            {
                if (Drop.Contains(i))
                    continue;
                result.Add(Led.TryGetValue(i, out var led) ? LedDoor(Sections[i], led.Room, led.Virtual) : Sections[i]);
            }
            result.InsertRange(DoorPlace(result), Doors);
            return result;
        }

        /// <summary>True when a door of the file after the change leads to a room.</summary>
        public bool HasDoorTo(string room) => Targets().Any(t => Is(t, room));
    }

    /// <summary>
    /// Plans a change of the rooms of a base that the active mod adds (section C.5 of the bases design, owner decision
    /// O28). The plan is one entry of the edit history "Set rooms of &lt;base&gt;". The entry adds rooms of other bases,
    /// removes or replaces rooms and sets the start room. The doors follow the rooms. So each door of the base leads to a
    /// room of the base, and the player can walk from the start room to each room and back.
    /// </summary>
    /// <remarks>
    /// <para>A removed room goes with its <c>[MRoom]</c> sections and with the characters that stand only in it. Their
    /// <c>npc</c> lines go as safe fixes. Each door to the room goes. The start room goes only with a new start room. A
    /// room in the remove list and in the add list is a replace. Its <c>[Room]</c> stays in its place and names the room
    /// file of the new room, and the doors to it stay.</para>
    /// <para>A new room comes from another base of the same kind as the base before the change. No other room of the base
    /// can show it as a virtual room, and it cannot show another room of the base as a virtual room. Its room file stays
    /// shared with the other base when no door must change. Else the room gets a copy of the file. In the copy, a door to
    /// a room that this base does not have goes. A door to the start room of the other base leads to the start room of
    /// this base instead. This applies only when the two start rooms are of one kind, for example a cityscape and a
    /// planetscape. A door that sets a virtual room that its room does not have goes too.</para>
    /// <para>The start room of the base gets a door to each new room. The door is a copy of the door to the room in the
    /// start room of the other base. Without such a door, the door has the usual retail name of a door to the room (see
    /// <see cref="DoorNames"/>). The dealers of the room come with the copy rule of <see cref="Create"/>. When a scene of
    /// the room shows a <c>$terrain_*</c> template, the base gets the <c>terrain_*</c> line of the other base.</para>
    /// <para>A remove or a new start room can cut the way to a room. So the start room gets a door to each room that it
    /// reached before the change and does not reach after it. A room that the player can enter gets a door to the start
    /// room when it has no way back. This applies to a new room and to a room that had a way back before the change.
    /// Such a door is a copy of a door of the rooms of the base, the old start room first. Without such a door, it has
    /// the usual door name. A new start room that changes the kind of the base gives a warning.</para>
    /// <para>A room file changes in its place only when the active mod adds it in its folder and no other base uses it.
    /// Else the plan makes a copy at <see cref="ContentPaths.NewRoomFile"/>, and the <c>[Room]</c> names the copy. A mod
    /// in the OpenLancer repo gets no copy (decision D70). A room file of the active mod that only the removed rooms
    /// use goes.</para>
    /// <para>The plan refuses a base of the game or of a lower mod with the detail <see cref="LowerBase"/>.</para>
    /// </remarks>
    public static BasePlan SetRooms(EditSession session, RoomSpec spec)
    {
        var plan = new BasePlan($"Set rooms of {spec.Base.Trim()}");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (session.ActiveMod is not { } active)
            return plan.Refuse("", "The profile has no active mod.");
        if (session.Base(spec.Base) is not { } view)
            return plan.Refuse(session.UniversePath ?? "", $"No [Base] of universe.ini has the nickname {spec.Base.Trim()}. " +
                                                           "Get the bases from list_bases.",
                detail: MissionErrors.ItemNotFound, part: "base");
        var name = view.Nickname;
        plan.Label = $"Set rooms of {name}";
        if (session.Get(view.Entry) is not { IsNew: true } entryView)
            return plan.Refuse(view.Entry.Path, $"The active mod does not add the base {name}. In this version, the editor " +
                                                "changes the rooms only of a base that the active mod adds.",
                view.Entry, LowerBase);
        var startGiven = spec.StartRoom?.Trim() is { Length: > 0 } given ? given : null;
        if (spec.Add.Count == 0 && spec.Remove.Count == 0 && startGiven == null)
            return plan.Refuse(view.Entry.Path, "The request changes nothing. Give add, remove or start_room.", view.Entry,
                MarketPlans.NoChange);
        if (entryView.ReadOnlyReason != null)
            return plan.Refuse(view.Entry.Path, LockText(view.Entry, entryView), view.Entry);
        if (view.File is not { } found || view.Info is not { } info)
            return plan.Refuse(view.Entry.Path, $"The base {name} has no base file with a [BaseInfo]. A base without a base " +
                                                "file has no rooms to change.", view.Entry);
        var baseFile = session.StoredPath(found);
        var only = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
        if (FileStays(session, baseFile, session.Bases.BasesOfBaseFile(baseFile), only) is { } why)
            return plan.Refuse(baseFile, $"The base file {baseFile} of {name} cannot change, because {why}. The editor " +
                                         "changes the rooms only in a base file that the active mod adds for the base.", info);

        var rooms = view.Rooms.Where(r => r.Nickname.Length > 0).ToList();
        string RoomList(IEnumerable<string> names) => SceneSections.Join(names);
        var removed = new List<(int Index, BaseRoomView Room)>();
        for (var i = 0; i < spec.Remove.Count; i++)
        {
            var nickname = spec.Remove[i].Trim();
            if (rooms.FirstOrDefault(r => Is(r.Nickname, nickname)) is not { } room)
                return plan.Refuse(baseFile, $"The base {name} has no room {nickname}. Its rooms are " +
                                             $"{RoomList(rooms.Select(r => r.Nickname))}.", info, RoomUnknown, $"remove[{i}]");
            if (removed.All(r => r.Room != room))
                removed.Add((i, room));
        }
        var removedRooms = removed.Select(r => r.Room).ToList();
        var kept = rooms.Where(r => !removedRooms.Contains(r)).ToList();

        var added = new List<AddedRoom>();
        for (var i = 0; i < spec.Add.Count; i++)
        {
            var row = spec.Add[i];
            var at = $"add[{i}]";
            if (session.Base(row.From) is not { } from)
                return plan.Refuse(baseFile, $"No [Base] of universe.ini has the nickname {row.From.Trim()}. Get the bases " +
                                             "from list_bases.", info, MissionErrors.ItemNotFound, $"{at}.from");
            var fromRooms = from.Rooms.Where(r => r.Nickname.Length > 0).ToList();
            if (fromRooms.FirstOrDefault(r => Is(r.Nickname, row.Room.Trim())) is not { } source)
                return plan.Refuse(baseFile, fromRooms.Count == 0
                        ? $"The base {from.Nickname} has no rooms."
                        : $"The base {from.Nickname} has no room {row.Room.Trim()}. Its rooms are " +
                          $"{RoomList(fromRooms.Select(r => r.Nickname))}.",
                    from.Entry, RoomUnknown, $"{at}.room");
            var room = source.Nickname;
            if (Is(from.Nickname, name))
                return plan.Refuse(baseFile, $"The room {room} is a room of {name} itself. Take the room from another base.",
                    info, RoomExists, $"{at}.from");
            if (kept.Any(r => Is(r.Nickname, room)))
                return plan.Refuse(baseFile, $"The base {name} already has a room {room}.", info, RoomExists, $"{at}.room");
            if (added.Any(a => Is(a.Room, room)))
                return plan.Refuse(baseFile, $"Two rows add the room {room}. A base has one room with a nickname.", info,
                    RepeatedRoom, $"{at}.room");
            if (from.Kind != view.Kind)
                return plan.Refuse(baseFile, $"{name} is {KindText(view.Kind)}, and {from.Nickname} is " +
                                             $"{KindText(from.Kind)}. Take the room from a base of the same kind.",
                    from.Entry, KindMismatch, $"{at}.from");
            if (kept.FirstOrDefault(r => r.VirtualRooms.Any(v => Is(v, room))) is { } inside)
                return plan.Refuse(baseFile, $"{name} already has the {DealerWords(room)} inside the room {inside.Nickname}, " +
                                             $"so it cannot have a room {room} too.", inside.Section, VirtualRoomExists,
                    $"{at}.room");
            if (added.FirstOrDefault(a => a.Source.VirtualRooms.Any(v => Is(v, room))) is { } newInside)
                return plan.Refuse(baseFile, $"The new room {newInside.Room} of {newInside.From.Nickname} has the " +
                                             $"{DealerWords(room)} inside it, so {name} cannot have a room {room} too.",
                    newInside.Source.Section, VirtualRoomExists, $"{at}.room");
            if (source.VirtualRooms.FirstOrDefault(v => !Is(v, room) &&
                                                        (kept.Any(r => Is(r.Nickname, v)) || added.Any(a => Is(a.Room, v)))) is
                { } shown)
                return plan.Refuse(baseFile, $"The room {room} of {from.Nickname} has the {DealerWords(shown)} inside it, so " +
                                             $"{name} cannot also have a room {shown}.", source.Section, VirtualRoomExists,
                    $"{at}.room");
            if (source.File is not { } file || !session.HasFile(file))
                return plan.Refuse(baseFile, $"The room {room} of {from.Nickname} names no room file of the edit view.",
                    source.Section, MissionErrors.FieldValue, $"{at}.room");
            added.Add(new AddedRoom(i, room, from, source, removedRooms.FirstOrDefault(r => Is(r.Nickname, room))));
        }
        foreach (var (index, room) in removed)
        {
            if (Is(room.Nickname, view.StartRoom) && added.All(a => a.Replaces != room) &&
                (startGiven == null || Is(startGiven, room.Nickname)))
                return plan.Refuse(baseFile, $"The start room {room.Nickname} cannot go. Give another start room in " +
                                             $"start_room, or replace the room with a room {room.Nickname} of another base.",
                    info, StartRoomGoes, $"remove[{index}]");
        }

        // The rooms after the change: a replaced room keeps its place, and the other new rooms come last.
        var final = rooms.Where(r => !removedRooms.Contains(r) || added.Any(a => a.Replaces == r)).Select(r => r.Nickname)
            .Concat(added.Where(a => a.Replaces == null).Select(a => a.Room)).ToList();
        string? startRoom;
        if (startGiven != null)
        {
            startRoom = final.FirstOrDefault(r => Is(r, startGiven));
            if (startRoom == null)
                return plan.Refuse(baseFile, $"The start room {startGiven} is not a room of {name} after the change. Its rooms " +
                                             $"are {RoomList(final)}.", info, RoomUnknown, "start_room");
        }
        else
            startRoom = final.FirstOrDefault(r => Is(r, view.StartRoom));
        if (startRoom == null && added.Count > 0)
            return plan.Refuse(baseFile, $"The base {name} has no start room, so a new room gets no door. Give the start " +
                                         "room in start_room.", info, RoomUnknown, "start_room");
        foreach (var room in added)
            room.Door = DoorTo(session, room.From, room.Room);

        // The doors of the rooms that stay. Each door to a removed room goes. A door to a replaced room goes when the new
        // room does not have its virtual room.
        var gone = removedRooms.Where(r => added.All(a => a.Replaces != r)).Select(r => r.Nickname)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var finalSet = final.ToHashSet(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> VirtualRoomsOf(string room) =>
            kept.FirstOrDefault(r => Is(r.Nickname, room))?.VirtualRooms ??
            added.FirstOrDefault(a => Is(a.Room, room))?.Source.VirtualRooms ?? [];
        var keptFiles = new List<(RoomFileChange Change, List<BaseRoomView> Rooms)>();
        foreach (var room in kept.Where(r => r.File != null))
        {
            var file = session.StoredPath(room.File!);
            if (keptFiles.FirstOrDefault(k => VfsPath.Comparer.Equals(k.Change.Path, file)) is { Change: not null } known)
                known.Rooms.Add(room);
            else
                keptFiles.Add((new RoomFileChange(file, session.WorkingSections(file) ?? []), [room]));
        }
        foreach (var (change, _) in keptFiles)
        {
            for (var i = 0; i < change.Sections.Count; i++)
            {
                var section = change.Sections[i];
                if (!IsDoor(section) || BaseTemplate.Last(section, "room_switch") is not { } target)
                    continue;
                if (gone.Contains(target))
                {
                    change.Drop.Add(i);
                    change.Lost.Add(target);
                }
                else if (added.Any(a => a.Replaces != null && Is(a.Room, target)) &&
                         BaseTemplate.Last(section, "set_virtual_room") is { } setVirtual && !Is(setVirtual, target) &&
                         !VirtualRoomsOf(target).Any(v => Is(v, setVirtual)))
                {
                    change.Drop.Add(i);
                    change.NoVirtual.Add((target, setVirtual));
                }
            }
        }

        // The room file of each new room. A door to a room that this base does not have goes. A door to the start room
        // of the base of the room leads to the start room of this base, when the two start rooms are of one kind.
        foreach (var room in added)
        {
            var file = session.StoredPath(room.Source.File!);
            var change = new RoomFileChange(file, session.WorkingSections(file) ?? []);
            for (var i = 0; i < change.Sections.Count; i++)
            {
                var section = change.Sections[i];
                if (!IsDoor(section) || BaseTemplate.Last(section, "room_switch") is not { } target)
                    continue;
                var to = !finalSet.Contains(target) && startRoom != null && !Is(startRoom, room.Room) &&
                         Is(target, room.From.StartRoom) && SameKind(target, startRoom)
                    ? startRoom
                    : target;
                var setVirtual = BaseTemplate.Last(section, "set_virtual_room");
                var newVirtual = setVirtual != null && Is(setVirtual, target) ? to : setVirtual;
                if (!finalSet.Contains(to))
                {
                    change.Drop.Add(i);
                    change.Lost.Add(target);
                    continue;
                }
                if (newVirtual != null && !Is(newVirtual, to) && !VirtualRoomsOf(to).Any(v => Is(v, newVirtual)))
                {
                    change.Drop.Add(i);
                    change.NoVirtual.Add((to, newVirtual));
                    continue;
                }
                if (!string.Equals(to, target, StringComparison.Ordinal) ||
                    !string.Equals(newVirtual, setVirtual, StringComparison.Ordinal))
                {
                    change.Led[i] = (to, newVirtual);
                    change.LedRooms.Add((target, to));
                }
            }
            room.Change = change;
        }

        // The new doors. A room that the change cuts off names the new start room, or else the first removed room.
        var cutPart = startGiven != null && !Is(startRoom, view.StartRoom) ? "start_room"
            : removed.Count > 0 ? $"remove[{removed[0].Index}]"
            : null;
        if (startRoom != null && AddDoors(session, view, baseFile, added, keptFiles, final, startRoom, cutPart) is { } doorRefusal)
            return plan.Refuse(doorRefusal.Path, doorRefusal.Message, doorRefusal.Target, doorRefusal.Detail, doorRefusal.Part);

        // The new files: a copy for each changed file that the base cannot change in its place.
        var chosen = new HashSet<string>(VfsPath.Comparer);
        string NewPath(string room)
        {
            var path = ContentPaths.FreePath(session, ContentPaths.NewRoomFile(active.Id, name, room));
            for (var n = 2; chosen.Contains(path); n++)
                path = ContentPaths.FreePath(session, ContentPaths.NewRoomFile(active.Id, name, $"{room}_{n}"));
            chosen.Add(path);
            return path;
        }
        var copies = new List<(RoomFileChange Change, string Path, string Room)>();
        var inPlace = new List<(RoomFileChange Change, string Room)>();
        var roomFiles = new Dictionary<SectionRef, string>();
        foreach (var (change, users) in keptFiles.Where(k => k.Change.Changed))
        {
            if (FileStays(session, change.Path, session.Bases.BasesOfRoomFile(change.Path), only) == null)
                inPlace.Add((change, users[0].Nickname));
            else
            {
                var path = NewPath(users[0].Nickname);
                copies.Add((change, path, users[0].Nickname));
                foreach (var user in users)
                    roomFiles[user.Section] = path;
            }
        }
        foreach (var room in added.Where(a => a.Change!.Changed))
            copies.Add((room.Change!, NewPath(room.Room), room.Room));
        foreach (var (_, path, _) in copies)
        {
            if (EditSession.WholeIniFileInRepo(active, path) is { } inRepo)
                return plan.Refuse(path, inRepo);
        }

        // The characters of the removed rooms, and the dealers of the new rooms.
        var bar = CharacterChanges(session, spec, view, removedRooms, added);
        if (bar.Refusal is { } barRefusal)
            return plan.Refuse(barRefusal.Path, barRefusal.Message, barRefusal.Target, barRefusal.Detail, barRefusal.Part);

        var problems = bar.Problems;
        var texts = bar.Texts;
        var commands = new List<EditCommand>();
        var adds = new List<SectionRef>();
        var changes = new List<SectionRef>();
        var deletes = new List<PlannedDelete>();
        var fixes = new List<PlannedFix>();
        var files = new List<string>();
        foreach (var (change, path, room) in copies)
        {
            commands.Add(texts.CopyTo(path, change.Result().Select(s => new SectionCopy(s)).ToList(), newFile: true));
            files.Add(path);
            var source = added.FirstOrDefault(a => a.Change == change);
            var roomRef = source?.Replaces?.Section ?? new SectionRef(baseFile, new SectionIdentity("Room", room));
            fixes.Add(new PlannedFix(roomRef, "file", source == null
                ? $"The room {room} uses a copy of its room file at {path}. {change.Words()}"
                : $"The room {room} uses a copy of the room file of {source.From.Nickname} at {path}. {change.Words()}"));
        }
        foreach (var (change, room) in inPlace)
        {
            var (fileCommands, fileAdds, fileDeletes) = InPlace(change);
            commands.AddRange(fileCommands);
            adds.AddRange(fileAdds);
            deletes.AddRange(fileDeletes);
            fixes.Add(new PlannedFix(new SectionRef(baseFile, new SectionIdentity("Room", room)), "file",
                $"The room file {change.Path} of the room {room} changes. {change.Words()}"));
        }

        // The base file: the removed rooms go, a room with a copy names the copy, the new rooms come, a replaced room
        // names its new room file, and the start room can change.
        foreach (var room in removedRooms.Where(r => added.All(a => a.Replaces != r)))
        {
            commands.Add(EditCommand.DeleteSection(room.Section));
            deletes.Add(new PlannedDelete(room.Section, 0, DeleteReason.Target, null));
        }
        foreach (var (section, path) in roomFiles)
        {
            commands.Add(EditCommand.SetLines(section, "file", [[new StringValue(ContentPaths.DataValue(path)!)]]));
            changes.Add(section);
        }
        foreach (var room in added)
        {
            var copy = copies.FirstOrDefault(c => c.Change == room.Change).Path;
            var value = copy != null
                ? ContentPaths.DataValue(copy)!
                : session.Get(room.Source.Section) is { } sourceView && SceneSections.Last(sourceView, "file") is { } line
                    ? line
                    : ContentPaths.DataValue(room.Change!.Path)!;
            if (room.Replaces is { } old)
            {
                commands.Add(EditCommand.SetLines(old.Section, "file", [[new StringValue(value)]]));
                changes.Add(old.Section);
                continue;
            }
            commands.Add(EditCommand.AddSection(baseFile, "Room",
                [new EntryView("nickname", [new StringValue(room.Room)]), new EntryView("file", [new StringValue(value)])]));
            adds.Add(new SectionRef(baseFile, new SectionIdentity("Room", room.Room)));
        }
        if (startRoom != null && startGiven != null && session.Get(info) is { } infoView &&
            !string.Equals(SceneSections.Last(infoView, "start_room"), startRoom, StringComparison.Ordinal))
        {
            if (infoView.ReadOnlyReason != null)
                return plan.Refuse(baseFile, LockText(info, infoView), info);
            commands.Add(EditCommand.SetLines(info, "start_room", [[new StringValue(startRoom)]]));
            changes.Add(info);
        }

        commands.AddRange(bar.Commands);
        adds.AddRange(bar.Adds);
        changes.AddRange(bar.Changes);
        deletes.AddRange(bar.Deletes);
        fixes.AddRange(bar.Fixes);

        // The terrain lines of the scenes of the new rooms.
        var binary = session.IsBinaryFile(view.Entry.Path);
        var terrain = view.Terrain.Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var room in added)
        {
            foreach (var key in session.BaseCheckState.TerrainKeys(room.Source.File!).Where(k => !terrain.Contains(k)))
            {
                if (session.WorkingSection(room.From.Entry)?.LastOrDefault(e => Is(e.Name, key) && e.Count > 0) is not
                    { } line)
                    continue;
                terrain.Add(key);
                commands.Add(EditCommand.SetLines(view.Entry, key,
                    [line.Select(v => SectionCopies.Stored(v, binary)).ToList()]));
                fixes.Add(new PlannedFix(view.Entry, key,
                    $"The base gets the line {key} of {room.From.Nickname}, because a scene of the room {room.Room} shows " +
                    $"the template ${key}."));
            }
        }
        if (terrain.Count > view.Terrain.Count)
            changes.Add(view.Entry);

        // A room file of the active mod goes when only the removed rooms use it. A new room that keeps the file uses it
        // too.
        var removedFiles = new List<string>();
        foreach (var room in removedRooms.Where(r => r.Own && r.File != null))
        {
            var file = session.StoredPath(room.File!);
            if (removedFiles.Contains(file, VfsPath.Comparer) ||
                kept.Any(k => k.File != null && VfsPath.Comparer.Equals(session.StoredPath(k.File), file)) ||
                added.Any(a => !a.Change!.Changed && VfsPath.Comparer.Equals(a.Change.Path, file)) ||
                FileStays(session, file, session.Bases.BasesOfRoomFile(file), only) != null)
                continue;
            commands.Add(EditCommand.DeleteFile(file));
            removedFiles.Add(file);
        }
        if (problems.Count > 0)
            return plan.Refuse(baseFile, problems[0]);
        if (commands.Count == 0)
            return plan.Refuse(view.Entry.Path, $"The request changes nothing. The base {name} already has these rooms.",
                view.Entry, MarketPlans.NoChange);

        plan.Base = view.Entry;
        plan.File = baseFile;
        plan.Files = files;
        plan.RemovedFiles = removedFiles;
        plan.MBase = bar.MBase;
        plan.Characters = bar.Adds.Where(a => Is(a.Id.Type, "GF_NPC")).ToList();
        plan.Adds = adds;
        plan.Changes = changes.Distinct().ToList();
        plan.Deletes = deletes;
        plan.Fixes = fixes;
        plan.Warnings = bar.Warnings;
        if (startGiven != null && startRoom != null && BaseView.KindOf(startRoom) is var kind && kind != view.Kind)
            plan.Warnings = [.. bar.Warnings, Diagnostic.Warning(baseFile,
                $"The start room {startRoom} makes {name} {KindText(kind)}. Before, it was {KindText(view.Kind)}. A new room " +
                "must come from a base of the same kind.") with { Target = info }];
        plan.SelectAfter = adds.FirstOrDefault(a => Is(a.Id.Type, "Room")) ??
                           added.FirstOrDefault(a => a.Replaces != null)?.Replaces!.Section ?? view.Entry;
        var goneSections = bar.Deletes.Select(d => d.Section).ToList();
        plan.Command = EditCommand.Group(plan.Label,
            [.. commands, .. texts.Commands, .. UnusedTexts(session, goneSections, goneSections)], session.Snapshot());
        return plan;
    }

    /// <summary>The changes of the bar data of a plan of the rooms, or a refusal.</summary>
    private sealed record RoomBarPlan(SectionCopies Texts, List<EditCommand> Commands, List<SectionRef> Adds,
        List<SectionRef> Changes, List<PlannedDelete> Deletes, List<PlannedFix> Fixes, List<Diagnostic> Warnings,
        List<string> Problems, SectionRef? MBase, Refusal? Refusal = null);

    /// <summary>
    /// The changes of the bar data of a plan of the rooms (see <see cref="SetRooms"/>). The <c>[MRoom]</c> sections of the
    /// removed rooms go, with each character that stands only in those rooms and its <c>npc</c> lines. Each dealer of a
    /// new room comes with the copy rule of <see cref="Create"/>. It is a new character before the <c>[MRoom]</c>
    /// sections of the block, with a name text of three lines. The room gets a new <c>[MRoom]</c> at the end of the
    /// block. A base without an <c>[MBase]</c> gets one when a new room has dealers.
    /// </summary>
    private static RoomBarPlan CharacterChanges(EditSession session, RoomSpec spec, BaseView view,
        IReadOnlyList<BaseRoomView> removed, IReadOnlyList<AddedRoom> added)
    {
        var problems = new List<string>();
        var texts = new SectionCopies(session, problems.Add);
        var result = new RoomBarPlan(texts, [], [], [], [], [], [], problems, null);
        var name = view.Nickname;
        var gone = removed.Select(r => r.Nickname).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The rooms of each character: its room line and the rooms of the fixtures that name it.
        var parts = view.MBaseParts.Select(p => (Ref: p, View: session.Get(p))).Where(p => p.View != null).ToList();
        var roomsOf = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, partView) in parts.Where(p => Is(p.Ref.Id.Type, "MRoom")))
        {
            var room = SceneSections.Last(partView!, "nickname") ?? "";
            foreach (var line in partView!.Lines("fixture").Where(l => l.Values.Count > 0))
                RoomsOf(roomsOf, First(line.Values)).Add(room);
        }
        foreach (var character in view.Characters.Where(c => c.Room != null))
        {
            if (session.Get(character.Section) is { } characterView && SceneSections.Last(characterView, "room") is { } room)
                RoomsOf(roomsOf, character.Nickname).Add(room);
        }
        var goneCharacters = view.Characters
            .Where(c => roomsOf.TryGetValue(c.Nickname, out var r) && r.Count > 0 && r.All(gone.Contains))
            .ToList();
        var goneRooms = parts.Where(p => Is(p.Ref.Id.Type, "MRoom") && gone.Contains(SceneSections.Last(p.View!, "nickname") ?? ""))
            .Select(p => p.Ref).ToList();

        // The dealers of the new rooms, from the bar data of the base of each room.
        var path = session.Bases.MBasesPath;
        var dealers = new List<(AddedRoom Room, List<(MBasePart Character, IReadOnlyList<ValueBase> Fixture)> Fixtures,
            List<Section> Rooms)>();
        foreach (var room in added)
        {
            if (!session.MBaseBlocks.TryGetValue(room.From.Nickname, out var block))
                continue;
            var roomParts = block.Parts.Where(p => Is(p.Section.Name, "MRoom") &&
                                                   Is(BaseTemplate.Last(p.Section, "nickname"), room.Room))
                .Select(p => p.Section).ToList();
            var fixtures = new List<(MBasePart, IReadOnlyList<ValueBase>)>();
            foreach (var line in roomParts.SelectMany(r => r.Where(e => Is(e.Name, "fixture") && e.Count > 0)))
            {
                var character = block.Parts.FirstOrDefault(p => Is(p.Section.Name, "GF_NPC") &&
                                                                Is(p.Ref.Id.Key ?? BaseTemplate.Last(p.Section, "nickname"),
                                                                    line[0].ToString().Trim()));
                if (character.Section != null && !fixtures.Any(f => f.Item1.Ref.Equals(character.Ref)))
                    fixtures.Add((character, line.ToArray()));
            }
            if (fixtures.Count > 0)
                dealers.Add((room, fixtures, roomParts));
        }
        if (goneCharacters.Count == 0 && goneRooms.Count == 0 && dealers.Count == 0)
            return result;

        if (path == null || session.OpenDocument(path) is not { State.Exists: true } document)
            return result with { Refusal = new Refusal(view.Entry.Path, "The game data has no mBases.ini, so the bases " +
                                                                        "have no bar data.") };
        if (document.ReadOnlyReason is { } fileReason)
            return result with { Refusal = new Refusal(path, $"{SceneSections.FileName(path)}: {fileReason}") };
        if (view.MBase is { } existing && session.Get(existing) is var mbaseView &&
            (mbaseView == null || mbaseView.ReadOnlyReason != null || !mbaseView.IsNew && !document.IsWholeFile))
            return result with
            {
                Refusal = new Refusal(path, mbaseView is { ReadOnlyReason: null }
                    ? $"The [MBase] of {name} is a section of the game or of a lower mod. A patch cannot change the " +
                      "characters in the middle of its block."
                    : LockText(existing, mbaseView), Target: existing),
            };
        var binary = session.IsBinaryFile(path);
        var mbaseId = view.MBase?.Id ?? new SectionIdentity("MBase", name);
        var mbaseRef = new SectionRef(path, mbaseId);
        result = result with { MBase = mbaseRef };

        // The npc lines of the characters that go.
        foreach (var (part, partView) in parts.Where(p => Is(p.Ref.Id.Type, "BaseFaction")))
        {
            var lines = new PartLines(part, partView!, "npc");
            foreach (var character in goneCharacters.Where(c => lines.Names(c.Nickname)))
            {
                lines.Lines.RemoveAll(l => Is(First(l), character.Nickname));
                result.Fixes.Add(CharacterLineFix(part, "npc", character.Nickname));
                lines.Changed = true;
            }
            if (!lines.Changed)
                continue;
            if (partView!.ReadOnlyReason != null)
                return result with { Refusal = new Refusal(path, LockText(part, partView), Target: part) };
            result.Commands.Add(EditCommand.SetLines(part, "npc", lines.Lines));
            result.Changes.Add(part);
        }
        var order = session.Sections(path).ToList();
        foreach (var section in goneCharacters.Select(c => c.Section).Concat(goneRooms).OrderByDescending(order.IndexOf))
        {
            if (session.Get(section) is not { ReadOnlyReason: null })
                return result with { Refusal = new Refusal(path, LockText(section, session.Get(section)), Target: section) };
            var cause = Is(section.Id.Type, "MRoom") ? $"nickname = {section.Id.Key}" : CauseOf(session, section, gone);
            result.Commands.Add(EditCommand.DeleteSection(section));
            result.Deletes.Add(new PlannedDelete(section, 0, DeleteReason.Cascade, cause));
        }

        if (dealers.Count > 0)
        {
            if (view.MBase == null)
            {
                result.Commands.Add(EditCommand.AddSection(path, "MBase", [new EntryView("nickname", [new StringValue(name)])]));
                result.Adds.Add(mbaseRef);
            }
            var baseName = TextOf(session, spec.Text, view.Entry, "strid_name") ?? "";
            var taken = session.Sections(path).Where(s => Is(s.Id.Type, "GF_NPC") && s.Id.Key != null)
                .Select(s => s.Id.Key!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var firstRoom = view.MBaseParts.FirstOrDefault(p => Is(p.Id.Type, "MRoom") && !goneRooms.Contains(p));
            var roomAdds = new List<SectionRef>();
            foreach (var (room, fixtures, roomParts) in dealers)
            {
                var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (character, fixture) in fixtures)
                {
                    var role = fixture.Count > 3 ? fixture[3].ToString().Trim() : null;
                    var key = FreeName(taken, $"{name}_{(role ?? "fixture").ToLowerInvariant()}");
                    taken.Add(key);
                    var old = character.Ref.Id.Key ?? BaseTemplate.Last(character.Section, "nickname") ?? "";
                    renames[old] = key;
                    var id = new SectionIdentity("GF_NPC", key, mbaseId);
                    var nameText = NameText(session, spec.Text, baseName, room.From.Nickname, character.Ref,
                        character.Section, old, role, result.Warnings);
                    var newName = nameText == null ? null : texts.New(StringKind.String, nameText, id, "individual_name");
                    var entries = new List<EntryView> { new("nickname", [new StringValue(key)]) };
                    foreach (var line in character.Section.Where(e => CharacterLines.Contains(e.Name, StringComparer.OrdinalIgnoreCase)))
                    {
                        entries.Add(newName != null && Is(line.Name, "individual_name")
                            ? new EntryView(line.Name, [newName])
                            : CopiedLine(line, id, texts, binary));
                    }
                    result.Commands.Add(firstRoom != null
                        ? EditCommand.InsertChild("GF_NPC", entries, firstRoom)
                        : EditCommand.AddSection(path, "GF_NPC", entries, mbaseRef));
                    result.Adds.Add(new SectionRef(path, id));
                }

                // One [MRoom] of the room, with each line of the [MRoom] sections of the other base. A fixture names the
                // copy of its character.
                var roomEntries = new List<EntryView>();
                foreach (var line in roomParts.SelectMany(r => r))
                {
                    if (!Is(line.Name, "fixture"))
                    {
                        if (!roomEntries.Any(e => Is(e.Name, line.Name)) || !Is(line.Name, "nickname"))
                            roomEntries.Add(new EntryView(line.Name, line.Select(v => SectionCopies.Stored(v, binary)).ToList()));
                    }
                    else if (line.Count > 0 && renames.TryGetValue(line[0].ToString().Trim(), out var renamed))
                        roomEntries.Add(new EntryView(line.Name,
                            [new StringValue(renamed), .. line.Skip(1).Select(v => SectionCopies.Stored(v, binary))]));
                }
                result.Commands.Add(EditCommand.AddSection(path, "MRoom", roomEntries, mbaseRef));
                var ordinal = view.MBaseParts.Count(p => Is(p.Id.Type, "MRoom") && Is(p.Id.Key, room.Room) &&
                                                         !goneRooms.Contains(p)) +
                              roomAdds.Count(a => Is(a.Id.Key, room.Room));
                var key2 = BaseTemplate.Last(roomParts[0], "nickname") ?? room.Room;
                roomAdds.Add(new SectionRef(path, new SectionIdentity("MRoom", key2, mbaseId, ordinal)));
            }
            result.Adds.AddRange(roomAdds);
        }
        return result;
    }

    /// <summary>The rooms of a character in a map, made when the map has none.</summary>
    private static HashSet<string> RoomsOf(Dictionary<string, HashSet<string>> map, string character)
    {
        if (!map.TryGetValue(character, out var rooms))
            map[character] = rooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return rooms;
    }

    /// <summary>The line that makes a character go with its room, for the cause of its delete. It is its <c>room</c>
    /// line, or else the fixture that names it in a removed room.</summary>
    private static string CauseOf(EditSession session, SectionRef character, IReadOnlySet<string> gone) =>
        session.Get(character) is { } view && SceneSections.Last(view, "room") is { } room && gone.Contains(room)
            ? $"room = {room}"
            : $"fixture = {character.Id.Key}";

    /// <summary>
    /// The commands that change a room file of the active mod in its place (see <see cref="RoomFileChange"/>), the
    /// new doors and the doors that go. The doors that lead to another room change first. Then the sections go from the
    /// last to the first, so each reference stays valid. The new doors come last, each one before the section after the
    /// last door, as the identities of the file are after the deletes.
    /// </summary>
    private static (List<EditCommand> Commands, List<SectionRef> Adds, List<PlannedDelete> Deletes) InPlace(
        RoomFileChange change)
    {
        var commands = new List<EditCommand>();
        var ids = SectionIdentity.Identify(change.Sections);
        foreach (var (index, (room, setVirtual)) in change.Led)
        {
            var section = new SectionRef(change.Path, ids[index]);
            commands.Add(EditCommand.SetLines(section, "room_switch", [[new StringValue(room)]]));
            if (setVirtual != null)
                commands.Add(EditCommand.SetLines(section, "set_virtual_room", [[new StringValue(setVirtual)]]));
        }
        var deletes = new List<PlannedDelete>();
        foreach (var index in change.Drop.Reverse())
        {
            var section = new SectionRef(change.Path, ids[index]);
            commands.Add(EditCommand.DeleteSection(section));
            deletes.Add(new PlannedDelete(section, 0, DeleteReason.Cascade,
                $"room_switch = {BaseTemplate.Last(change.Sections[index], "room_switch")}"));
        }
        var kept = change.Sections.Where((_, i) => !change.Drop.Contains(i)).ToList();
        var place = DoorPlace(kept);
        var adds = new List<SectionRef>();
        foreach (var door in change.Doors)
        {
            var entries = door.Select(e => new EntryView(e.Name, e.ToArray())).ToList();
            commands.Add(place < kept.Count
                ? EditCommand.InsertSection(change.Path, door.Name, entries,
                    new SectionRef(change.Path, SectionIdentity.Identify(kept)[place]))
                : EditCommand.AddSection(change.Path, door.Name, entries));
            kept.Insert(place, door);
            adds.Add(new SectionRef(change.Path, SectionIdentity.Identify(kept)[place]));
            place++;
        }
        return (commands, adds, deletes);
    }

    /// <summary>The place of a new door in the sections of a room file: after the last door or virtual room, else at
    /// the end.</summary>
    private static int DoorPlace(IReadOnlyList<Section> sections)
    {
        for (var i = sections.Count - 1; i >= 0; i--)
        {
            if (Is(sections[i].Name, "Hotspot") &&
                BaseTemplate.Last(sections[i], "behavior") is { } behavior &&
                (Is(behavior, "ExitDoor") || Is(behavior, "VirtualRoom")))
                return i + 1;
        }
        return sections.Count;
    }

    /// <summary>
    /// The door to a room for the start room of another base. It is a copy of the first door to the room in the start
    /// room of the base. Without such a door, it is a door with the usual retail name of a door to the room. Null when
    /// the retail rooms have no usual name for it.
    /// </summary>
    private static Section? DoorTo(EditSession session, BaseView from, string room)
    {
        var start = from.Rooms.FirstOrDefault(r => r.Nickname.Length > 0 && Is(r.Nickname, from.StartRoom));
        if (start?.File is { } file &&
            session.WorkingSections(file)?.FirstOrDefault(s => IsDoor(s) && Is(BaseTemplate.Last(s, "room_switch"), room))
                is { } door)
            return SectionEdits.WithLines(door, "room_switch", [[new StringValue(room)]]);
        return UsualDoor(room);
    }

    /// <summary>A door with the usual retail name of a door to a room (see <see cref="DoorNames"/>), or null when the
    /// retail rooms have no usual name for it.</summary>
    private static Section? UsualDoor(string room) =>
        DoorNames.TryGetValue(room, out var name)
            ? SectionEdits.Build("Hotspot",
            [
                new EntryView("name", [new StringValue(name)]), new EntryView("behavior", [new StringValue("ExitDoor")]),
                new EntryView("room_switch", [new StringValue(room)]),
            ])
            : null;

    /// <summary>
    /// Adds the new doors of a plan of the rooms (see <see cref="SetRooms"/>), so the player can walk from the start room
    /// to each room and back. First the start room gets a door to each new room. Then it gets a door to each room that it
    /// reached before the change and does not reach after it. Last, a room that the player can enter gets a door to the
    /// start room when it has no way back. This applies to a new room and to a room that had a way back before the
    /// change. A room that the player could not enter or leave before the change stays so.
    /// </summary>
    /// <param name="keptFiles">The changes of the room files of the rooms that the base keeps.</param>
    /// <param name="final">The rooms of the base after the change, in order.</param>
    /// <param name="cutPart">The part of the request that a refusal of a room without a way names, or null.</param>
    /// <returns>A refusal when a room needs a door and the plan has no door name for it, else null.</returns>
    private static Refusal? AddDoors(EditSession session, BaseView view, string baseFile, IReadOnlyList<AddedRoom> added,
        IReadOnlyList<(RoomFileChange Change, List<BaseRoomView> Rooms)> keptFiles, IReadOnlyList<string> final,
        string startRoom, string? cutPart)
    {
        var rooms = view.Rooms.Where(r => r.Nickname.Length > 0).ToList();
        var finalSet = final.ToHashSet(StringComparer.OrdinalIgnoreCase);
        RoomFileChange? ChangeOf(string room) =>
            added.FirstOrDefault(a => Is(a.Room, room))?.Change ??
            keptFiles.FirstOrDefault(k => k.Rooms.Any(r => Is(r.Nickname, room))).Change;
        IEnumerable<string> Before(string room) =>
            rooms.Where(r => Is(r.Nickname, room)).SelectMany(r => r.Doors).Select(d => d.Target).OfType<string>();
        IEnumerable<string> After(string room) =>
            finalSet.Contains(room) && ChangeOf(room) is { } change ? change.Targets().Where(finalSet.Contains) : [];

        // A door to a room. A new room has its door of DoorTo. Else the door is a copy of a door of the rooms of the base
        // that sets no virtual room, the old start room first. Else it is the usual door.
        Section? DoorFor(string target)
        {
            if (added.FirstOrDefault(a => Is(a.Room, target)) is { } room)
                return room.Door;
            foreach (var source in rooms.Where(r => r.File != null).OrderBy(r => Is(r.Nickname, view.StartRoom) ? 0 : 1))
            {
                if (session.WorkingSections(source.File!)?.FirstOrDefault(s => IsDoor(s) &&
                        Is(BaseTemplate.Last(s, "room_switch"), target) && BaseTemplate.Last(s, "set_virtual_room") == null) is
                    { } door)
                    return door;
            }
            return UsualDoor(target);
        }

        var start = ChangeOf(startRoom);
        foreach (var room in added.Where(a => !Is(a.Room, startRoom)))
        {
            if (start == null || start.HasDoorTo(room.Room))
                continue;
            if (room.Door == null)
                return new Refusal(baseFile, $"No door of the start room of {room.From.Nickname} leads to the room " +
                                             $"{room.Room}, and the room has no usual door name. The player cannot walk to " +
                                             "the room. Pick another room.", NoDoor, $"add[{room.Index}].room",
                    room.Source.Section);
            start.Doors.Add(room.Door);
        }

        var reachedBefore = view.StartRoom is { } oldStart ? Reach(oldStart, Before) : [];
        while (start != null)
        {
            var reached = Reach(startRoom, After);
            if (final.FirstOrDefault(r => !reached.Contains(r) && reachedBefore.Contains(r)) is not { } cut)
                break;
            if (DoorFor(cut) is not { } door)
                return new Refusal(baseFile, $"No door of the rooms of {view.Nickname} leads to the room {cut}, and the room " +
                                             $"has no usual door name. After the change, the player cannot walk from the " +
                                             $"start room {startRoom} to the room.", NoDoor, cutPart);
            start.Doors.Add(door);
        }

        var entered = Reach(startRoom, After);
        foreach (var room in final.Where(r => !Is(r, startRoom) && entered.Contains(r)))
        {
            var hadWayBack = view.StartRoom is { } old && Reach(room, Before).Contains(old);
            if (!hadWayBack && added.All(a => !Is(a.Room, room)) || Reach(room, After).Contains(startRoom) ||
                ChangeOf(room) is not { } change)
                continue;
            if (DoorFor(startRoom) is not { } door)
                return new Refusal(baseFile, $"No door of the rooms of {view.Nickname} leads to the start room {startRoom}, " +
                                             $"and the room has no usual door name. After the change, the player cannot " +
                                             $"walk back from the room {room} to the start room.", NoDoor,
                    cutPart ?? "start_room");
            change.Doors.Add(door);
        }
        return null;
    }

    /// <summary>The rooms that a walk through the doors reaches from a room, the room too.</summary>
    /// <param name="doors">The rooms of the doors of a room.</param>
    private static HashSet<string> Reach(string from, Func<string, IEnumerable<string>> doors)
    {
        var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { from };
        var next = new Queue<string>([from]);
        while (next.TryDequeue(out var room))
        {
            foreach (var target in doors(room))
            {
                if (reached.Add(target))
                    next.Enqueue(target);
            }
        }
        return reached;
    }

    /// <summary>True when two start rooms give a base one kind, a station or a planet. An example is a cityscape and a
    /// planetscape.</summary>
    private static bool SameKind(string room, string other) =>
        BaseView.KindOf(room) is var kind && kind != BaseKind.Other && kind == BaseView.KindOf(other);

    /// <summary>A copy of a door that leads to another room. A <c>set_virtual_room</c> line takes its new value.</summary>
    private static Section LedDoor(Section door, string room, string? setVirtual)
    {
        var result = SectionEdits.WithLines(door, "room_switch", [[new StringValue(room)]]);
        return setVirtual == null ? result : SectionEdits.WithLines(result, "set_virtual_room", [[new StringValue(setVirtual)]]);
    }

    /// <summary>The sentences of a fix that tell the doors of a changed room file.</summary>
    /// <param name="doors">The rooms of the new doors.</param>
    /// <param name="lost">The rooms of the doors that go, because the base has no such room.</param>
    /// <param name="led">The doors that lead to another room: the old room and the new room.</param>
    /// <param name="noVirtual">The doors that go because their room has no such virtual room: the room and the virtual
    /// room.</param>
    private static IEnumerable<string> DoorSentences(IReadOnlyList<string> doors, IReadOnlyList<string> lost,
        IReadOnlyList<(string From, string To)> led, IReadOnlyList<(string Room, string Virtual)> noVirtual)
    {
        if (doors.Count > 0)
            yield return $"It gets {(doors.Count == 1 ? "a door" : "doors")} to {SceneSections.Join(doors)}.";
        foreach (var (from, to) in led.Distinct())
            yield return $"Its door to {from} leads to {to}.";
        if (lost.Count > 0)
            yield return $"It has no door to {SceneSections.Join(lost)}, because the base has no such room.";
        foreach (var (room, virtualRoom) in noVirtual.Distinct())
            yield return $"It has no door to the {virtualRoom} of {room}, because that room of the base has no {virtualRoom}.";
    }

    /// <summary>True for a hotspot with the behavior <c>ExitDoor</c>: a door to a room of the base.</summary>
    private static bool IsDoor(Section section) =>
        Is(section.Name, "Hotspot") && Is(BaseTemplate.Last(section, "behavior"), "ExitDoor");

    /// <summary>The kind of a base in words, for example "a station base".</summary>
    private static string KindText(BaseKind kind) => kind switch
    {
        BaseKind.Station => "a station base",
        BaseKind.Planet => "a planet base",
        _ => "a base of another kind",
    };

    /// <summary>The words of the dealer of a virtual room, for example "ship dealer", or the room for another
    /// room.</summary>
    private static string DealerWords(string room) =>
        VirtualDealers.TryGetValue(room, out var dealer) ? BaseMarkets.NameOf(dealer) : $"room {room}";
}
