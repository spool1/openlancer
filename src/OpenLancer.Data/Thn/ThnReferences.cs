using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Thn;

/// <summary>A value of an INI file that names a cutscene script.</summary>
/// <param name="File">The install path of the INI file.</param>
/// <param name="Section">The name of the section, as the file has it.</param>
/// <param name="Key">The key, as the file has it.</param>
/// <param name="Value">The value, as the file has it, for example <c>missions\\m01a\\m01a_fp7_01.thn</c>.</param>
/// <param name="SectionIndex">The place of the section in the file, from 0.</param>
/// <param name="KeyLine">The place of the line among the lines of the key in the section, from 0.</param>
/// <param name="ValueIndex">The place of the value in the line, from 0.</param>
public sealed record ThnReference(string File, string Section, string Key, string Value, int SectionIndex,
    int KeyLine = 0, int ValueIndex = 0);

/// <summary>How a room plays a cutscene script.</summary>
public enum ThnRoomRole
{
    /// <summary><c>[Room_Info] set_script</c>: the room set. The game makes its entities and never runs its events
    /// (Cutscene.cs:279-283).</summary>
    Set,

    /// <summary><c>[Room_Info] scene</c>: an ambient script of the room.</summary>
    Scene,

    /// <summary><c>[Room_Info] goodscart_script</c>. The game does not play it (ResourceLoadExtensions.cs:63 has no
    /// caller).</summary>
    Cart,

    /// <summary><c>[CharacterPlacement] start_script</c>: the script when the player enters the room.</summary>
    Start,

    /// <summary><c>[PlayerShipPlacement] landing_script</c>.</summary>
    Landing,

    /// <summary><c>[PlayerShipPlacement] launching_script</c>.</summary>
    Launching,

    /// <summary>A story cutscene of <c>[CharacterEncounter]</c>, at its <c>location</c>.</summary>
    Encounter,

    /// <summary>A mission ambient of <c>[Trigger] Act_AddAmbient</c>. The game plays it after the ambient scripts of
    /// the room (RoomGameplay.cs:1053).</summary>
    Ambient,

    /// <summary>The fidget of a room NPC of <c>[MRoom] fixture</c>, at its stand marker.</summary>
    Fixture,
}

/// <summary>A room that plays a cutscene script.</summary>
/// <param name="Base">The nickname of the base, as the data names it.</param>
/// <param name="Room">The nickname of the room.</param>
/// <param name="Role">How the room plays the script.</param>
/// <param name="File">The INI file that names the script: the room file, <c>mbases.ini</c>, an RTC file or a mission
/// file.</param>
/// <param name="Spot">The stand marker of a <see cref="ThnRoomRole.Fixture"/>, else null.</param>
public sealed record ThnRoomUse(string Base, string Room, ThnRoomRole Role, string File, string? Spot = null);

/// <summary>
/// The INI values of a view of the game data that name cutscene scripts, and the rooms that play each script (section
/// 7.2 of the M8 design).
/// </summary>
/// <remarks>
/// <para>A value names a script below the data folder, with either separator and in any case. Some values double the
/// backslash, for example 67 of the 70 retail <c>Act_CallThorn</c> values. The engine reads such a value through its
/// file system, which drops the empty part. So <see cref="PathOf"/> gives each value the normal form of
/// <see cref="VfsPath.Normalize"/>, and the spellings of one script give one path.</para>
/// <para>The rooms come from the INI files too: <c>[Base] file</c> names the file of a base, <c>[Room] file</c> in that
/// file names the file of a room, and the room file names its scripts. <c>[MRoom] fixture</c> of <c>mbases.ini</c>,
/// <c>[CharacterEncounter] location</c> and <c>[Trigger] Act_AddAmbient</c> name the base and the room
/// directly.</para>
/// </remarks>
public sealed class ThnReferences
{
    /// <summary>The folder that the values are relative to, as retail <c>freelancer.ini</c> gives it.</summary>
    private const string DataFolder = "DATA";

    private const string ScriptExtension = ".thn";

    /// <summary>The room keys of a room file, by the section and the key.</summary>
    private static readonly Dictionary<string, ThnRoomRole> RoomKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        [Key("Room_Info", "set_script")] = ThnRoomRole.Set,
        [Key("Room_Info", "scene")] = ThnRoomRole.Scene,
        [Key("Room_Info", "goodscart_script")] = ThnRoomRole.Cart,
        [Key("CharacterPlacement", "start_script")] = ThnRoomRole.Start,
        [Key("PlayerShipPlacement", "landing_script")] = ThnRoomRole.Landing,
        [Key("PlayerShipPlacement", "launching_script")] = ThnRoomRole.Launching,
    };

    /// <summary>The keys of <c>[CharacterEncounter]</c> that name a story cutscene. Retail uses both <c>decline</c> and
    /// <c>reject</c> (StoryCutsceneIni.cs:46).</summary>
    private static readonly HashSet<string> EncounterKeys =
        new(["action", "offer", "decision", "accept", "decline", "reject"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The sections of a room file whose <c>name</c> names an entity of the scripts of the room. The game
    /// finds these entities by name (RoomGameplay.cs:1406-1427, :1467-1487).</summary>
    private static readonly HashSet<string> NameSections =
        new(["Camera", "CharacterPlacement", "PlayerShipPlacement", "ForSaleShipPlacement"], StringComparer.OrdinalIgnoreCase);

    private const string NameKey = "name";

    /// <summary>The key of a mission trigger that plays a script in space (CGameSession.Space.cs:565-594).</summary>
    private const string SpaceKey = "Act_CallThorn";

    /// <summary>The key of a mission trigger that adds an RTC file. Its first value is the INI path of the RTC
    /// file.</summary>
    private const string RtcKey = "Act_AddRTC";

    private static readonly IReadOnlyList<ThnReference> NoReferences = [];
    private static readonly IReadOnlyList<ThnRoomUse> NoRooms = [];

    private readonly IReadOnlyList<FileLines> files;
    private readonly Dictionary<string, List<ThnReference>> byPath = new(VfsPath.Comparer);
    private readonly Dictionary<string, List<ThnRoomUse>> rooms = new(VfsPath.Comparer);
    private readonly HashSet<string> fidgets = new(VfsPath.Comparer);
    private readonly Dictionary<string, List<ThnReference>> roomNames = new(VfsPath.Comparer);
    private readonly List<(string Base, string Room, ThnReference Spot)> fixtureSpots = [];

    /// <summary>Joins the lines of the files, in the order of the files. A room file gets its rooms from the
    /// <c>[Room] file</c> lines of each base file that a <c>[Base] file</c> line names.</summary>
    private ThnReferences(IReadOnlyList<FileLines> files, IReadOnlyList<Diagnostic> problems)
    {
        this.files = files;
        Problems = problems;
        var all = new List<ThnReference>();
        var rtcLines = new List<ThnReference>();
        // The nickname of the base of each base file. The first line wins.
        var baseFiles = new Dictionary<string, string>(VfsPath.Comparer);
        foreach (var lines in files)
        {
            foreach (var (reference, path) in lines.Values)
            {
                all.Add(reference);
                if (path == null)
                    continue;
                if (!byPath.TryGetValue(path, out var list))
                    byPath[path] = list = [];
                list.Add(reference);
            }
            rtcLines.AddRange(lines.RtcLines);
            fidgets.UnionWith(lines.Fidgets);
            foreach (var (baseFile, baseName) in lines.BaseFiles)
                baseFiles.TryAdd(baseFile, baseName);
            if (lines.RoomNames.Count > 0)
                roomNames[lines.File] = lines.RoomNames;
            fixtureSpots.AddRange(lines.FixtureSpots);
        }
        All = all;
        RtcLines = rtcLines;

        var roomsOfFile = files
            .Where(f => baseFiles.ContainsKey(f.File))
            .SelectMany(f => f.RoomFiles.Select(r => (r.RoomFile, Base: baseFiles[f.File], r.Room)))
            .ToLookup(r => r.RoomFile, r => (r.Base, r.Room), VfsPath.Comparer);
        foreach (var lines in files)
        {
            foreach (var (path, role, use) in lines.Uses)
            {
                var found = use != null
                    ? [use]
                    : roomsOfFile[lines.File].Select(r => new ThnRoomUse(r.Base, r.Room, role, lines.File));
                foreach (var room in found)
                {
                    if (!rooms.TryGetValue(path, out var list))
                        rooms[path] = list = [];
                    list.Add(room);
                }
            }
        }
    }

    /// <summary>Each value that names a script, in the order of the files and of their lines.</summary>
    public IReadOnlyList<ThnReference> All { get; }

    /// <summary>
    /// Each <c>[Trigger] Act_AddRTC</c> line, in scan order. The value is the first value of the line: the INI path of
    /// the RTC file, as the file has it. <see cref="PathOf"/> gives its install path. The cutscene list orders the
    /// scripts of a story mission by these lines (decision D604 of the cutscene categories design).
    /// </summary>
    public IReadOnlyList<ThnReference> RtcLines { get; }

    /// <summary>The scripts that the values name, as install paths in normal form, each once.</summary>
    public IReadOnlyCollection<string> Paths => byPath.Keys;

    /// <summary>The INI files that the engine parser cannot read. The scan skips them.</summary>
    public IReadOnlyList<Diagnostic> Problems { get; }

    /// <summary>
    /// The install path of the script that an INI value names, in normal form: the value below the data folder, with
    /// <c>/</c> as <c>\</c> and without empty parts. Null when the value leaves the install root. The engine resolves a
    /// room script through the data folder (GameItemDb.cs:122-138). <see cref="Editing.ContentPaths.DataValue"/> gives
    /// the value of an install path.
    /// </summary>
    public static string? PathOf(string value) => VfsPath.Normalize(DataFolder + "\\" + value);

    /// <summary>
    /// The scripts that the room keys of a room file name and that the game plays in the room: the set script, the
    /// scene scripts, the start script and the landing and launching scripts. The cart script is not in the result,
    /// because the game does not play it. The result has install paths in normal form, each once, in file order.
    /// </summary>
    public static IReadOnlyList<string> RoomScripts(IEnumerable<Section> roomFile)
    {
        var result = new List<string>();
        foreach (var section in roomFile)
        {
            foreach (var entry in section)
            {
                if (!RoomKeys.TryGetValue(Key(section.Name, entry.Name), out var role) || role == ThnRoomRole.Cart)
                    continue;
                foreach (var value in entry)
                {
                    if (value.ToString() is { } text && IsScript(text) && PathOf(text) is { } path &&
                        !result.Contains(path, VfsPath.Comparer))
                        result.Add(path);
                }
            }
        }
        return result;
    }

    /// <summary>Reads each INI file of a view of the game data, in the order of the paths.</summary>
    public static ThnReferences Scan(FileSystem view)
    {
        var files = new List<FileLines>();
        var problems = new List<Diagnostic>();
        foreach (var file in VfsFiles.Find(view, ".ini"))
        {
            IReadOnlyList<Section> sections;
            try
            {
                sections = IniDocument.Parse(file, view.ReadAllBytes(file)).Sections;
            }
            catch (Exception e)
            {
                // The game cannot read the file either, and the load or the merge of the data reports it.
                problems.Add(Diagnostic.Warning(file, "The engine cannot parse this file: " + e.Message));
                continue;
            }
            files.Add(new FileLines(file, sections));
        }
        return new ThnReferences(files, problems);
    }

    /// <summary>
    /// A copy of these references in which the sections of some INI files replace the lines of the files with the same
    /// path. The edit session gives the INI files of W that a command changed. A file without sections removes the
    /// lines of its file. A file that these references do not have comes after the other files, in the order of the
    /// parameter. The rooms join again, so a changed base file or room file changes the rooms of the scripts. The copy
    /// does not have the problems of a replaced file. Without files, the result is these references.
    /// </summary>
    /// <param name="changed">The INI files and their sections.</param>
    /// <param name="previous">An earlier result of this method on these references, or null. When it gives the same
    /// lines and problems as the new copy, the result is that earlier result. So an edit that changes no line that
    /// names a script does not join the lines of all files again.</param>
    public ThnReferences With(IEnumerable<(string File, IReadOnlyList<Section> Sections)> changed,
        ThnReferences? previous = null)
    {
        var given = new Dictionary<string, FileLines>(VfsPath.Comparer);
        var order = new List<string>();
        foreach (var (file, sections) in changed)
        {
            if (!given.ContainsKey(file))
                order.Add(file);
            given[file] = new FileLines(file, sections);
        }
        if (given.Count == 0)
            return this;

        var known = files.Select(f => f.File).ToHashSet(VfsPath.Comparer);
        var added = order.Where(f => !known.Contains(f)).ToList();
        var problems = Problems.Where(p => !given.ContainsKey(p.Source)).ToList();
        if (previous != null && Gives(previous, given, added, problems))
            return previous;
        var merged = files.Select(f => given.GetValueOrDefault(f.File) ?? f).ToList();
        merged.AddRange(added.Select(f => given[f]));
        return new ThnReferences(merged, problems);
    }

    /// <summary>
    /// True when an earlier result of <see cref="With"/> on these references gives the same lines as a new copy. Each
    /// file of the new copy has the same lines in the earlier result. The earlier result adds the same files in the
    /// same order, and it has the same problems.
    /// </summary>
    /// <param name="previous">The earlier result.</param>
    /// <param name="given">The lines of the changed files of the new copy.</param>
    /// <param name="added">The changed files that these references do not have, in their order.</param>
    /// <param name="problems">The problems of the new copy.</param>
    private bool Gives(ThnReferences previous, Dictionary<string, FileLines> given, List<string> added,
        List<Diagnostic> problems)
    {
        if (previous.files.Count != files.Count + added.Count || !previous.Problems.SequenceEqual(problems))
            return false;
        for (var i = 0; i < previous.files.Count; i++)
        {
            var had = previous.files[i];
            var now = i < files.Count ? given.GetValueOrDefault(files[i].File) ?? files[i] : given[added[i - files.Count]];
            if (!VfsPath.Comparer.Equals(had.File, now.File) || !had.SameAs(now))
                return false;
        }
        return true;
    }

    /// <summary>The values that name a script, in scan order. Empty when no value names it.</summary>
    public IReadOnlyList<ThnReference> UsedBy(string thnPath) =>
        VfsPath.Normalize(thnPath) is { } path && byPath.TryGetValue(path, out var list) ? list : NoReferences;

    /// <summary>The rooms that play a script, and how, in scan order.</summary>
    public IReadOnlyList<ThnRoomUse> Rooms(string thnPath) =>
        VfsPath.Normalize(thnPath) is { } path && rooms.TryGetValue(path, out var list) ? list : NoRooms;

    /// <summary>True when the game plays the script only in space: each value that names it is an
    /// <c>Act_CallThorn</c>, and at least one value names it. The space scene makes no COMPOUND of the script, and uses
    /// the objects of the mission in their place (Cutscene.cs:101-113).</summary>
    public bool OnlyInSpace(string thnPath) => OnlyInSpace(UsedBy(thnPath));

    /// <summary>True when the values that name a script make the game play it only in space: each value is an
    /// <c>Act_CallThorn</c>, and there is at least one value (see <see cref="OnlyInSpace(string)"/>).</summary>
    public static bool OnlyInSpace(IEnumerable<ThnReference> uses)
    {
        var any = false;
        foreach (var use in uses)
        {
            if (!IsSpace(use))
                return false;
            any = true;
        }
        return any;
    }

    /// <summary>True when at least one <c>Act_CallThorn</c> value names the script, so a mission plays it in space. A
    /// room can play it too.</summary>
    public bool PlaysInSpace(string thnPath) => UsedBy(thnPath).Any(IsSpace);

    /// <summary>True for an <c>Act_CallThorn</c> value, so a mission plays the script in space.</summary>
    public static bool IsSpace(ThnReference reference) => IsSpaceKey(reference.Key);

    /// <summary>True for the key of an <c>Act_CallThorn</c> line. <see cref="IsSpace"/> and the space uses of a section
    /// read the key with this method.</summary>
    private static bool IsSpaceKey(string key) => Same(key, SpaceKey);

    /// <summary>
    /// True when two states of the sections of one INI file give each script the same space uses. Each script then
    /// has the same number of <c>Act_CallThorn</c> values and the same number of other values that name it. So the
    /// file does not change <see cref="PlaysInSpace"/> or <see cref="OnlyInSpace(string)"/> of a script. The method
    /// reads only the sections that one state has and the other state does not have. An edit puts a new section object
    /// in place of a changed section. So a section object of both states has the same lines in both states.
    /// </summary>
    /// <param name="before">The sections of the earlier state.</param>
    /// <param name="after">The sections of the later state.</param>
    internal static bool SameSpaceUses(IReadOnlyList<Section> before, IReadOnlyList<Section> after)
    {
        if (ReferenceEquals(before, after))
            return true;
        // The number of times that each section of the earlier state is not in the later state.
        var removed = new Dictionary<Section, int>(before.Count, ReferenceEqualityComparer.Instance);
        foreach (var section in before)
            removed[section] = removed.GetValueOrDefault(section) + 1;
        var added = new Dictionary<(string Path, bool Space), int>();
        foreach (var section in after)
        {
            if (removed.TryGetValue(section, out var count) && count > 0)
            {
                removed[section] = count - 1;
                continue;
            }
            foreach (var use in SpaceUses(section))
                added[use] = added.GetValueOrDefault(use) + 1;
        }
        foreach (var (section, count) in removed)
        {
            for (var i = 0; i < count; i++)
            {
                foreach (var use in SpaceUses(section))
                {
                    if (added.GetValueOrDefault(use) == 0)
                        return false;
                    added[use]--;
                }
            }
        }
        return added.Values.All(n => n == 0);
    }

    /// <summary>The space uses of the values of a section that name a script. Each use has the install path of the
    /// script, and true for an <c>Act_CallThorn</c> value. A value that leaves the install root gives nothing, as in
    /// <see cref="UsedBy"/>.</summary>
    private static IEnumerable<(string Path, bool Space)> SpaceUses(Section section)
    {
        foreach (var entry in section)
        {
            foreach (var value in ScriptValues(entry))
            {
                if (value.Path is { } path)
                    yield return (path, IsSpaceKey(entry.Name));
            }
        }
    }

    /// <summary>
    /// The values of a line that name a script, in value order. Each value has its index in the line, its text, and
    /// the install path of the script. The path is null when the value leaves the install root. The references and
    /// the space uses read the lines with this method, so they agree on the values that name a script.
    /// </summary>
    private static IEnumerable<(int At, string Text, string? Path)> ScriptValues(Entry entry)
    {
        for (var at = 0; at < entry.Count; at++)
        {
            if (entry[at].ToString() is { } text && IsScript(text))
                yield return (at, text, PathOf(text));
        }
    }

    /// <summary>
    /// True when the game plays the script as a fidget: <c>[MRoom] fixture</c>, <c>[Char] fidget</c>, or a script of
    /// the <c>fidget</c> segment of <c>[GenericScripts]</c> (BaseNpcPopulation.cs:181). The game runs only its
    /// START_MOTION events, on a character (Cutscene.cs:229-241).
    /// </summary>
    public bool IsFidget(string thnPath) => VfsPath.Normalize(thnPath) is { } path && fidgets.Contains(path);

    /// <summary>
    /// The INI lines of other files that name an entity of a script, for a rename (section 7.5 of the M8 design): the
    /// <c>name</c> of <c>[Camera]</c>, <c>[CharacterPlacement]</c>, <c>[PlayerShipPlacement]</c> and
    /// <c>[ForSaleShipPlacement]</c> of each room whose set script or scene script is the script, and the stand markers
    /// of <c>[MRoom] fixture</c> in those rooms. The game finds these entities by name, without letter case
    /// (RoomGameplay.cs:1406-1427, :1467-1487, ThnRoomHandler.cs:112). For a fixture, the value is the stand marker.
    /// </summary>
    public IReadOnlyList<ThnReference> EntityNameUses(string thnPath, string entityName)
    {
        var result = new List<ThnReference>();
        foreach (var room in PlayingRooms(thnPath))
        {
            result.AddRange(roomNames.GetValueOrDefault(room.File)?.Where(r =>
                r.Value.Equals(entityName, StringComparison.OrdinalIgnoreCase)) ?? []);
            result.AddRange(fixtureSpots.Where(f => Same(f.Base, room.Base) && Same(f.Room, room.Room) &&
                                                    f.Spot.Value.Equals(entityName, StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Spot));
        }
        return result.Distinct().ToList();
    }

    /// <summary>
    /// The other scripts that play in the rooms whose set script or scene script is the script, in scan order: their
    /// set, scene and cart scripts, and the scripts that the rooms play as a cutscene or a fidget. A REFERENCE entity of
    /// such a script uses the object of the same name in the scene (ThnScriptInstance.cs:70-71).
    /// </summary>
    public IReadOnlyList<string> OtherRoomScripts(string thnPath)
    {
        var path = VfsPath.Normalize(thnPath);
        var playing = PlayingRooms(thnPath).Select(r => (r.Base, r.Room)).ToList();
        return rooms.Where(p => !VfsPath.Comparer.Equals(p.Key, path) &&
                                p.Value.Any(u => playing.Any(r => Same(r.Base, u.Base) && Same(r.Room, u.Room))))
            .Select(p => p.Key).ToList();
    }

    /// <summary>The rooms whose set script or scene script is the script.</summary>
    private IEnumerable<ThnRoomUse> PlayingRooms(string thnPath) =>
        Rooms(thnPath).Where(r => r.Role is ThnRoomRole.Set or ThnRoomRole.Scene);

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static string Key(string section, string key) => section + "\n" + key;

    private static bool IsScript(string value) => value.EndsWith(ScriptExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The text of a value, or null for a value that is not there.</summary>
    private static string? Text(Entry? entry, int index) =>
        entry != null && index < entry.Count ? entry[index].ToString() : null;

    /// <summary>The references and the room data of one INI file. The constructor of the references joins the
    /// files.</summary>
    private sealed class FileLines
    {
        public FileLines(string file, IReadOnlyList<Section> sections)
        {
            File = file;
            // [MRoom] follows its [MBase] in mbases.ini.
            string? mbase = null;
            for (var index = 0; index < sections.Count; index++)
            {
                var section = sections[index];
                string? segment = null;
                for (var line = 0; line < section.Count; line++)
                {
                    var entry = section[line];
                    if (section.Name.Equals("GenericScripts", StringComparison.OrdinalIgnoreCase) &&
                        entry.Name.Equals("set_segment", StringComparison.OrdinalIgnoreCase))
                        segment = Text(entry, 0);
                    // One record for each line, also when the value is not a script.
                    if (section.Name.Equals("Trigger", StringComparison.OrdinalIgnoreCase) && Same(entry.Name, RtcKey) &&
                        Text(entry, 0) is { } rtc)
                        RtcLines.Add(new ThnReference(file, section.Name, entry.Name, rtc, index,
                            KeyLine(section, line)));
                    foreach (var (at, text, path) in ScriptValues(entry))
                        Add(new ThnReference(file, section.Name, entry.Name, text, index, KeyLine(section, line), at),
                            path, section, entry, segment, mbase);
                }

                var name = section.Name;
                if (NameSections.Contains(name) && First(section, NameKey) is { } nameLine && Text(nameLine, 0) is { } entity)
                    RoomNames.Add(new ThnReference(file, name, nameLine.Name, entity, index));

                if (name.Equals("Base", StringComparison.OrdinalIgnoreCase) &&
                    Value(section, "nickname") is { } baseName && Value(section, "file") is { } baseFile &&
                    PathOf(baseFile) is { } basePath)
                    BaseFiles.Add((basePath, baseName));
                else if (name.Equals("Room", StringComparison.OrdinalIgnoreCase) &&
                         Value(section, "nickname") is { } room && Value(section, "file") is { } roomFile &&
                         PathOf(roomFile) is { } roomPath)
                    RoomFiles.Add((room, roomPath));
                else if (name.Equals("MBase", StringComparison.OrdinalIgnoreCase))
                    mbase = Value(section, "nickname");
            }
        }

        /// <summary>The install path of the INI file.</summary>
        public string File { get; }

        /// <summary>Each value that names a script, in file order, with the install path of the script, or null when
        /// the value leaves the install root.</summary>
        public List<(ThnReference Reference, string? Path)> Values { get; } = [];

        public List<ThnReference> RtcLines { get; } = [];

        /// <summary>The scripts that the file plays as a fidget.</summary>
        public List<string> Fidgets { get; } = [];

        /// <summary>The <c>[Base] file</c> lines: the base file and the nickname of the base.</summary>
        public List<(string BaseFile, string Base)> BaseFiles { get; } = [];

        /// <summary>The <c>[Room] file</c> lines, when the file is a base file: the nickname of the room and the room
        /// file.</summary>
        public List<(string Room, string RoomFile)> RoomFiles { get; } = [];

        /// <summary>The room uses in file order. A use without a <see cref="ThnRoomUse"/> is a room key of this file.
        /// The join finds its base and its room.</summary>
        public List<(string Path, ThnRoomRole Role, ThnRoomUse? Use)> Uses { get; } = [];

        /// <summary>The entity names of the file, when it is a room file.</summary>
        public List<ThnReference> RoomNames { get; } = [];

        /// <summary>The stand markers of the fixtures.</summary>
        public List<(string Base, string Room, ThnReference Spot)> FixtureSpots { get; } = [];

        /// <summary>True when the other lines have the same values, rooms, fidgets and names as these lines.</summary>
        public bool SameAs(FileLines other) =>
            ReferenceEquals(this, other) ||
            Values.SequenceEqual(other.Values) && RtcLines.SequenceEqual(other.RtcLines) &&
            Fidgets.SequenceEqual(other.Fidgets) && BaseFiles.SequenceEqual(other.BaseFiles) &&
            RoomFiles.SequenceEqual(other.RoomFiles) && Uses.SequenceEqual(other.Uses) &&
            RoomNames.SequenceEqual(other.RoomNames) && FixtureSpots.SequenceEqual(other.FixtureSpots);

        private void Add(ThnReference reference, string? path, Section section, Entry entry, string? segment,
            string? mbase)
        {
            Values.Add((reference, path));
            if (path == null)
                return;

            var (name, key, file) = (section.Name, entry.Name, reference.File);
            if (RoomKeys.TryGetValue(Key(name, key), out var role))
                Uses.Add((path, role, null));
            else if (name.Equals("CharacterEncounter", StringComparison.OrdinalIgnoreCase) &&
                     EncounterKeys.Contains(key) && First(section, "location") is { Count: >= 2 } location)
                Uses.Add((path, ThnRoomRole.Encounter,
                    new ThnRoomUse(Text(location, 0)!, Text(location, 1)!, ThnRoomRole.Encounter, file)));
            else if (name.Equals("Trigger", StringComparison.OrdinalIgnoreCase) &&
                     key.Equals("Act_AddAmbient", StringComparison.OrdinalIgnoreCase) && entry.Count >= 3)
                // Act_AddAmbient = script, room, base
                Uses.Add((path, ThnRoomRole.Ambient,
                    new ThnRoomUse(Text(entry, 2)!, Text(entry, 1)!, ThnRoomRole.Ambient, file)));
            else if (name.Equals("MRoom", StringComparison.OrdinalIgnoreCase) &&
                     key.Equals("fixture", StringComparison.OrdinalIgnoreCase))
            {
                Fidgets.Add(path);
                // fixture = npc, stand marker, fidget script, role
                if (mbase != null && Value(section, "nickname") is { } room)
                {
                    Uses.Add((path, ThnRoomRole.Fixture,
                        new ThnRoomUse(mbase, room, ThnRoomRole.Fixture, file, Text(entry, 1))));
                    if (Text(entry, 1) is { } spot)
                        FixtureSpots.Add((mbase, room, reference with { Value = spot, ValueIndex = 1 }));
                }
            }
            else if (name.Equals("Char", StringComparison.OrdinalIgnoreCase) &&
                     key.Equals("fidget", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("GenericScripts", StringComparison.OrdinalIgnoreCase) &&
                     key.Equals("script", StringComparison.OrdinalIgnoreCase) &&
                     segment?.Equals("fidget", StringComparison.OrdinalIgnoreCase) == true)
                Fidgets.Add(path);
        }

        /// <summary>The first value of the first line of a key in a section, or null.</summary>
        private static string? Value(Section section, string key) => Text(First(section, key), 0);

        /// <summary>The place of a line among the lines of its key in a section, from 0. The scan calls it only for a
        /// line that it keeps, so it counts the earlier lines then.</summary>
        private static int KeyLine(Section section, int line)
        {
            var count = 0;
            for (var i = 0; i < line; i++)
            {
                if (Same(section[i].Name, section[line].Name))
                    count++;
            }
            return count;
        }

        /// <summary>The first line of a key in a section, or null. The engine reads the keys without case, and the
        /// retail RTC files write <c>Location</c>.</summary>
        private static Entry? First(Section section, string key) =>
            section.FirstOrDefault(e => e.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }
}
