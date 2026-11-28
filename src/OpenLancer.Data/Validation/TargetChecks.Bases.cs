using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Export;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Validation;

/// <summary>
/// The content checks of the bases for a retail target (section D of the bases design). They read the merged data of
/// the target, and they report only what the mods add.
/// </summary>
/// <remarks>
/// <para>Retail facts: the game makes a room id for each door, also for a room that the base does not have. One lookup
/// reads that room without a test. The game reads the first line of an <c>[MBase]</c> as its nickname. An
/// <c>[MBase]</c> whose nickname names no base stops the read of the blocks after it. The game copies the nickname of a
/// base into a buffer of 64 bytes to find its <c>[MBase]</c>. It drops a fixture whose character comes later in the
/// block. The id of a base is the FLHash of its nickname, and the game drops a second base with the same id.</para>
/// <para>Each check gives an error.</para>
/// </remarks>
public static partial class TargetChecks
{
    /// <summary>The most characters of a base nickname for which the game finds the <c>[MBase]</c>.</summary>
    private const int BarDataNameLength = 63;

    /// <summary>The doors, the names and the bar data of the bases.</summary>
    private static IEnumerable<Finding> Bases(Side side, Scope scope) =>
        BaseNames(side, scope).Concat(BarData(side, scope)).Concat(Doors(side, scope));

    /// <summary>The length of each base nickname, and two bases with one id, when the mods change
    /// <c>universe.ini</c>.</summary>
    private static IEnumerable<Finding> BaseNames(Side side, Scope scope)
    {
        if (side.UniversePath is not { } universe || !scope.Changed.Contains(universe))
            yield break;
        var first = new Dictionary<uint, string>();
        foreach (var entry in side.Bases)
        {
            var key = entry.Nickname.ToLowerInvariant();
            if (entry.Nickname.Length > BarDataNameLength)
                yield return new($"basename|{key}", Problem(true, universe, entry.Id, "nickname",
                    $"Base '{entry.Nickname}': the nickname has more than {BarDataNameLength} characters. The game then " +
                    "ignores the bar data of the base. Give the base a shorter nickname."));
            var hash = FLHash.CreateID(entry.Nickname);
            if (!first.TryAdd(hash, entry.Nickname))
                yield return new($"basehash|{hash}|{key}", Problem(true, universe, entry.Id, "nickname",
                    $"Base '{entry.Nickname}': the game already has the base '{first[hash]}' with the same nickname or " +
                    "the same id. The game drops one of the two bases. Give the base another nickname."));
        }
    }

    /// <summary>The <c>[MBase]</c> blocks, when the mods change <c>mBases.ini</c> or <c>universe.ini</c>: the first
    /// line, the base of the nickname and the order of the fixtures.</summary>
    private static IEnumerable<Finding> BarData(Side side, Scope scope)
    {
        if (side.MBasesPath is not { } path ||
            !scope.Changed.Contains(path) && (side.UniversePath is not { } universe || !scope.Changed.Contains(universe)) ||
            side.Sections(path) is not { } sections)
            yield break;
        var bases = side.Bases.Select(b => b.Nickname).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = SectionIdentity.Identify(sections);
        string? block = null;
        var characters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (Is(section.Name, "MBase"))
            {
                block = ItemIndex.First(section, "nickname");
                characters.Clear();
                var label = block ?? ids[i].ToString();
                if (section.Count > 0 && !Is(section[0].Name, "nickname"))
                    yield return new($"mbasefirst|{label.ToLowerInvariant()}", Problem(true, path, ids[i], "nickname",
                        $"[MBase] {label}: the first line is not the nickname line. The game reads the first line as the " +
                        "nickname. Put the nickname line first."));
                if (block != null && !bases.Contains(block))
                    yield return new($"mbasenobase|{block.ToLowerInvariant()}", Problem(true, path, ids[i], "nickname",
                        $"[MBase] {block}: no base has this nickname. The game stops reading the bar data of the bases " +
                        "after this block."));
                continue;
            }
            if (block == null)
                continue;
            if (Is(section.Name, "GF_NPC") && ItemIndex.First(section, "nickname") is { } character)
                characters.Add(character);
            else if (Is(section.Name, "MRoom"))
            {
                var room = ItemIndex.First(section, "nickname");
                foreach (var fixture in section.Where(e => Is(e.Name, "fixture") && e.Count > 0)
                             .Select(e => e[0].ToString()?.Trim()).OfType<string>()
                             .Where(f => f.Length > 0 && !characters.Contains(f)))
                    yield return new(string.Join("|", "fixture", block, room, fixture).ToLowerInvariant(),
                        Problem(true, path, ids[i], "fixture",
                            $"[MBase] {block}: the fixture {fixture} in the room {room} names no [GF_NPC] before it. The " +
                            "game shows no character at this place."));
            }
        }
    }

    /// <summary>The doors of the rooms of the bases that the mods can change (see <see cref="Scope.DoorBases"/>): each
    /// door must lead to a room of the base. A door without <c>room_switch</c> gives no finding.</summary>
    private static IEnumerable<Finding> Doors(Side side, Scope scope)
    {
        foreach (var entry in side.Bases.Where(b => b.File != null && scope.DoorBases.Contains(b.Nickname)))
        {
            var rooms = side.Rooms(entry.File!);
            var names = rooms.Select(r => r.Nickname).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var room in rooms.Where(r => r.File != null))
            {
                foreach (var (door, target) in side.Doors(room.File!).Where(d => !names.Contains(d.Target)))
                    yield return new(
                        string.Join("|", "door", entry.Nickname, room.Nickname, door, target).ToLowerInvariant(),
                        Problem(true, entry.File!, room.Id, "file",
                            $"Base '{entry.Nickname}': the door {door} in the room {room.Nickname} leads to {target}, but " +
                            $"the base has no room {target}. The game can crash when the player uses the door."));
            }
        }
    }

    /// <summary>One <c>[Base]</c> of <c>universe.ini</c>.</summary>
    /// <param name="File">The install path of the base file of the last <c>file</c> line, or null.</param>
    /// <param name="Lines">The text of all lines of the section, to compare the two sides.</param>
    private sealed record BaseEntry(string Nickname, SectionIdentity Id, string? File, string Lines);

    /// <summary>One <c>[Room]</c> of a base file.</summary>
    /// <param name="File">The install path of the room file of the last <c>file</c> line, or null.</param>
    private sealed record RoomEntry(string Nickname, SectionIdentity Id, string? File);

    private sealed partial class Side
    {
        private IReadOnlyList<BaseEntry>? bases;
        private readonly Dictionary<string, IReadOnlyList<RoomEntry>> rooms = new(VfsPath.Comparer);

        /// <summary>The install path of <c>universe.ini</c>, or null.</summary>
        public string? UniversePath => Editing.SystemFiles.ReadUniversePath(FreelancerIni);

        /// <summary>The install path of <c>mBases.ini</c>, or null. The game reads it at a fixed path.</summary>
        public string? MBasesPath => DataPath(BaseFiles.MBasesValue);

        /// <summary>The <c>[Base]</c> sections of <c>universe.ini</c> with a nickname, in file order.</summary>
        public IReadOnlyList<BaseEntry> Bases => bases ??= ReadBases();

        private List<BaseEntry> ReadBases()
        {
            if (UniversePath is not { } universe)
                return [];
            return Each(universe, "Base")
                .Select(b => (b.Section, b.Id, Nickname: ItemIndex.First(b.Section, "nickname")?.Trim()))
                .Where(b => !string.IsNullOrEmpty(b.Nickname))
                .Select(b => new BaseEntry(b.Nickname!, b.Id, Last(b.Section, "file") is { } file ? DataPath(file) : null,
                    string.Join("\n", b.Section.Select(IniSectionDiff.LineKey))))
                .ToList();
        }

        /// <summary>The <c>[Room]</c> sections of a base file with a nickname, in file order.</summary>
        public IReadOnlyList<RoomEntry> Rooms(string baseFile)
        {
            if (!rooms.TryGetValue(baseFile, out var result))
                rooms[baseFile] = result = Each(baseFile, "Room")
                    .Where(r => Last(r.Section, "nickname") != null)
                    .Select(r => new RoomEntry(Last(r.Section, "nickname")!, r.Id,
                        Last(r.Section, "file") is { } file ? DataPath(file) : null))
                    .ToList();
            return result;
        }

        /// <summary>The doors of a room file: the name and the <c>room_switch</c> of each <c>[Hotspot]</c> with the
        /// behavior <c>ExitDoor</c> and a <c>room_switch</c>.</summary>
        public IEnumerable<(string Name, string Target)> Doors(string roomFile) =>
            Each(roomFile, "Hotspot")
                .Where(h => Is(Last(h.Section, "behavior"), "ExitDoor") && Last(h.Section, "room_switch") != null)
                .Select(h => (Last(h.Section, "name") ?? "", Last(h.Section, "room_switch")!));

        /// <summary>True when a file has a <c>[Hotspot]</c> section, so its doors can change.</summary>
        public bool HasHotspot(string path) => Each(path, "Hotspot").Any();

        /// <summary>The first value of the last line of a key with a value, trimmed, or null.</summary>
        private static string? Last(Section section, string key) =>
            section.LastOrDefault(e => Is(e.Name, key) && e.Count > 0)?[0].ToString()?.Trim() is { Length: > 0 } value
                ? value
                : null;
    }

    private sealed partial class Scope
    {
        private HashSet<string>? doorBases;

        /// <summary>
        /// The bases whose doors the checks read on both sides. These are the bases whose <c>[Base]</c>, base file or
        /// room file the mods add or change. Only a changed file with a <c>[Hotspot]</c> can change a door. So the
        /// checks read the base files of all bases only for such a file.
        /// </summary>
        public IReadOnlySet<string> DoorBases => doorBases ??= FindDoorBases();

        private HashSet<string> FindDoorBases()
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var before = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in without.Bases)
                before.TryAdd(entry.Nickname, entry.Lines);
            foreach (var entry in with.Bases)
            {
                if (!before.TryGetValue(entry.Nickname, out var lines) || lines != entry.Lines)
                    result.Add(entry.Nickname);
            }
            var roomFiles = Changed.Where(p => without.HasHotspot(p) || with.HasHotspot(p)).ToHashSet(VfsPath.Comparer);
            foreach (var side in new[] { without, with })
            {
                foreach (var entry in side.Bases.Where(b => b.File != null))
                {
                    if (Changed.Contains(entry.File!) ||
                        roomFiles.Count > 0 && side.Rooms(entry.File!).Any(r => r.File != null && roomFiles.Contains(r.File)))
                        result.Add(entry.Nickname);
                }
            }
            return result;
        }
    }
}
