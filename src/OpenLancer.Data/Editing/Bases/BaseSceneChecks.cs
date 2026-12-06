using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Editing.Bases;

/// <summary>
/// The save checks of the base scene files (see <see cref="BaseFiles.IsBaseSceneFile"/>). For the save gate, the checks
/// read only the base scene files that the active mod adds or changes. Each message tells what the game does with the
/// data.
/// </summary>
/// <remarks>
/// <para>The checks give an error for each of these problems:</para>
/// <list type="bullet">
/// <item>The <c>Location</c> line names no base and room, or a base or a room that the game does not have. The scene
/// never plays.</item>
/// <item>A script of <c>[CharacterEncounter]</c> names a cutscene that no layer has, or a cutscene that only an
/// <c>Act_CallThorn</c> line plays. A base scene needs a room cutscene.</item>
/// <item>The game finds no character for a <c>[Char]</c>. The game first looks for a character of the room whose role
/// is the actor, for example the bartender of a retail bar. Such a character has a fixture of the room in
/// <c>mBases.ini</c>. Else the game takes the character of <c>specific_npc.ini</c> that <c>npc</c> names, else the one
/// with the name of the actor. Without one, the retail games stop when the scene starts. When the room is not known,
/// the check accepts each actor.</item>
/// <item>A value is longer than the retail games read: a script or the room at most 63 characters, the base or an
/// actor at most 31 characters. The retail games cut the value.</item>
/// <item>A spot of <c>[Reserve]</c> or <c>[Char]</c> is not a spot of the room (see <see cref="RoomSpots"/>). The game
/// drops a spot of the reserve. It reads a spot of a character as no spot.</item>
/// </list>
/// <para>The checks give a warning for each of these problems:</para>
/// <list type="bullet">
/// <item>The actor of a <c>[Char]</c> is not bound by a cutscene of the scene: no DEFORMABLE entity has the actor in
/// <c>userprops.Actor</c>. The character stands at its spot and does not act.</item>
/// <item>A <c>[Char]</c> of a character of <c>specific_npc.ini</c> has no actor. OpenLancer Play does not show
/// it.</item>
/// <item>The reserve has fewer spots than the characters without their own spot. OpenLancer Play does not put a
/// character without a free spot in the room. Many retail base scenes have a character without a spot, so this is not
/// an error.</item>
/// </list>
/// <para>The rule of the base game: a problem that the base game has too is a warning with the origin base game. That
/// is true when each line that the problem reads comes from the base game (see <see cref="EditSession.IsBaseGameKey"/>),
/// and the active mod changes no other file that the problem reads.</para>
/// </remarks>
internal static class BaseSceneChecks
{
    /// <summary>The most characters of a script of a base scene that the retail games read.</summary>
    public const int ScriptLength = 63;

    /// <summary>The most characters of the base of the <c>Location</c> line that the retail games read.</summary>
    public const int BaseLength = 31;

    /// <summary>The most characters of the room of the <c>Location</c> line that the retail games read.</summary>
    public const int RoomLength = 63;

    /// <summary>The most characters of the actor of a <c>[Char]</c> that the retail games read.</summary>
    public const int ActorLength = 31;

    /// <summary>The most spots that a message names.</summary>
    private const int ShownSpots = 20;

    /// <summary>The keys of <c>[CharacterEncounter]</c> that name a cutscene. Retail uses both <c>decline</c> and
    /// <c>reject</c>.</summary>
    private static readonly string[] ScriptKeys = ["action", "offer", "decision", "accept", "reject", "decline"];

    /// <summary>
    /// The errors and the warnings of the base scene files that the active mod adds or changes, for the save gate. A
    /// problem of the base game is a warning with the origin base game. Empty without an active mod.
    /// </summary>
    public static IReadOnlyList<Diagnostic> SaveProblems(EditSession session)
    {
        if (session.ActiveMod == null)
            return [];
        var changed = session.ActiveChangedPaths();
        return changed.Where(session.Bases.IsBaseSceneFile).SelectMany(p => Problems(session, p, changed)).ToList();
    }

    /// <summary>The errors and the warnings of one base scene file, also of a file of the base game or of a lower mod.
    /// A problem of the base game is a warning with the origin base game. Empty for another file.</summary>
    internal static IReadOnlyList<Diagnostic> ProblemsOf(EditSession session, string path) =>
        session.Bases.IsBaseSceneFile(path) ? Problems(session, path, session.ActiveChangedPaths()) : [];

    /// <summary>The problems of <see cref="ProblemsOf"/> of the file of a section whose target is that section, for the
    /// problems of one section. Empty for a section of another file.</summary>
    internal static IReadOnlyList<Diagnostic> Check(EditSession session, SectionRef section) =>
        ProblemsOf(session, section.Path).Where(p => section.Equals(p.Target)).ToList();

    /// <summary>The other sections whose problems of <see cref="Check"/> read a section: each other section of its base
    /// scene file. A character reads the room and the scripts of the <c>[CharacterEncounter]</c>, and the count of the
    /// free spots reads each <c>[Char]</c> and each <c>[Reserve]</c>. Empty for a section of another file.</summary>
    internal static IReadOnlyList<SectionRef> Linked(EditSession session, SectionRef section) =>
        session.Bases.IsBaseSceneFile(section.Path)
            ? session.Sections(section.Path).Where(s => !s.Equals(section)).ToList()
            : [];

    /// <summary>Each error of each base scene file of the list <c>base_scene</c>, also of the lower layer. The retail
    /// tests read it to prove that the checks report no error that the games do not have. It gives no
    /// warnings.</summary>
    internal static IReadOnlyList<Diagnostic> AllErrors(EditSession session) =>
        (session.Lists.List("base_scene")?.Entries ?? [])
        .Select(e => e.Detail).OfType<string>()
        .SelectMany(p => new Run(session, p).Check())
        .Select(f => f.Problem).Where(p => p.Severity == DiagnosticSeverity.Error).ToList();

    /// <summary>
    /// The actors that a cutscene binds, without letter case: the <c>userprops.Actor</c> value of each DEFORMABLE
    /// entity in W. The OpenLancer engine binds the object of a <c>[Char]</c> through that value. The name of the entity
    /// does not count. Null when the session cannot read the cutscene.
    /// </summary>
    /// <param name="thn">The install path of the cutscene.</param>
    internal static HashSet<string>? ActorsOf(EditSession session, string thn)
    {
        if (session.Cutscene(thn) is not { } model)
            return null;
        var actors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entity in model.Entities)
        {
            if (ThnSchema.TypeOf(ThnElementKind.Entity, entity.Table, session.ThnSymbols) == "DEFORMABLE" &&
                ThnTemplateRules.UserProp(entity.Table, "Actor") is ThnText { Value.Length: > 0 } actor)
                actors.Add(actor.Value);
        }
        return actors;
    }

    private static IReadOnlyList<Diagnostic> Problems(EditSession session, string path, IReadOnlyList<string> changed)
    {
        var run = new Run(session, path);
        return run.Check().Select(f => IsBaseGame(session, f, changed) ? EditSession.BaseGameWarning(f.Problem) : f.Problem)
            .ToList();
    }

    /// <summary>True when the base game has the problem too (see the rule of the base game of
    /// <see cref="BaseSceneChecks"/>).</summary>
    private static bool IsBaseGame(EditSession session, Finding finding, IReadOnlyList<string> changed) =>
        finding.Keys.All(k => session.IsBaseGameKey(k.Section, k.Key)) &&
        finding.Files.All(p => p.EndsWith(".thn", StringComparison.OrdinalIgnoreCase)
            ? session.CutsceneSource(p).Kind == ThnFileKind.Lower && !session.HasUnsavedCutsceneEdits(p)
            : !changed.Contains(p, VfsPath.Comparer));

    /// <summary>A problem and what it reads, for the rule of the base game.</summary>
    /// <param name="Keys">The lines of the base scene file that the problem reads: each section and the name of its
    /// lines.</param>
    /// <param name="Files">The install paths of the other files that the problem reads.</param>
    private sealed record Finding(Diagnostic Problem, IReadOnlyList<(SectionRef Section, string Key)> Keys,
        IReadOnlyList<string> Files);

    /// <summary>A <c>[Char]</c> of a base scene and the place of its section.</summary>
    private sealed record Character(SectionRef Section, string? Npc, string? Actor, string? Spot)
    {
        /// <summary>The name of the character in a message: its NPC, else its actor.</summary>
        public string Name => Npc ?? Actor ?? "?";
    }

    /// <summary>The checks of one base scene file.</summary>
    /// <param name="path">The install path of the base scene file.</param>
    private sealed class Run(EditSession session, string path)
    {
        private readonly List<Finding> findings = [];

        /// <summary>The install path of the file in the letter case that the session stores, for the messages.</summary>
        private string file = "";

        public List<Finding> Check()
        {
            if (session.OpenDocument(path) is not { State.Exists: true } document)
                return findings;
            file = document.Path;
            var refs = Enumerable.Range(0, document.Working.Count).Select(i => new SectionRef(file, document.IdentityAt(i)))
                .ToList();
            var sections = document.Working;
            var encounter = sections.Select((s, i) => (Section: s, Index: i))
                .FirstOrDefault(s => Is(s.Section.Name, BaseFiles.BaseSceneType));
            if (encounter.Section == null)
                return findings;
            var encounterRef = refs[encounter.Index];
            var room = Room(encounterRef, encounter.Section);
            var actors = Scripts(encounterRef, encounter.Section);
            IReadOnlyList<string>? spots = null;
            string[] roomFiles = [];
            if (room is { } place)
            {
                var setScript = RoomSpots.SetScriptOf(session, place.File.File);
                spots = RoomSpots.Of(session, setScript);
                roomFiles = setScript == null ? [place.File.File] : [place.File.File, setScript];
            }

            var free = 0;
            for (var i = 0; i < sections.Count; i++)
            {
                if (!Is(sections[i].Name, "Reserve"))
                    continue;
                for (var e = 0; e < sections[i].Count; e++)
                {
                    var entry = sections[i][e];
                    if (!Is(entry.Name, "spot") || Value(entry, 0) is not { } spot)
                        continue;
                    if (spots == null || Has(spots, spot))
                        free++;
                    else
                        Add(refs[i], $"{NoSpot(room!.Value, spot)} The game drops the spot. {SpotsText(spots)}",
                            [(refs[i], "spot")], roomFiles, "spot", e);
                }
            }

            var npcs = SpecificNpcs(session);
            var waiting = new List<Character>();
            for (var i = 0; i < sections.Count; i++)
            {
                if (!Is(sections[i].Name, "Char"))
                    continue;
                var character = new Character(refs[i], Last(sections[i], "npc"), Last(sections[i], "actor"),
                    Last(sections[i], "spot"));
                var shows = CheckCharacter(character, npcs, actors, room);
                var spot = character.Spot;
                if (spot != null && spots != null && !Has(spots, spot))
                {
                    Add(character.Section,
                        $"{NoSpot(room!.Value, spot)} The game reads it as no spot, so the character takes the " +
                        $"next free spot of the reserve. {SpotsText(spots)}",
                        [(character.Section, "spot")], roomFiles, "spot");
                    spot = null;
                }
                if (shows && spot == null)
                    waiting.Add(character);
            }
            if (waiting.Count > free)
            {
                var first = waiting[free];
                Add(first.Section,
                    $"The base scene {file} has {Count(waiting.Count, "character")} without a spot and only " +
                    $"{Count(free, "spot")} in its reserve. OpenLancer Play does not put a character without a free " +
                    "spot in the room. Add a spot for each character.",
                    [.. waiting.Select(c => (c.Section, "spot")), .. ReserveKeys(refs, sections)],
                    [.. roomFiles, .. NpcFiles()], "spot", severity: DiagnosticSeverity.Warning);
            }
            return findings;
        }

        /// <summary>Checks the <c>Location</c> line, and gives the room that it names, or null.</summary>
        private (string Base, string Room, BaseRoomFile File)? Room(SectionRef target, Section encounter)
        {
            const string key = "location";
            var line = encounter.LastOrDefault(e => Is(e.Name, key));
            if (line == null || Value(line, 0) is not { } baseName || Value(line, 1) is not { } room)
            {
                Add(target, $"The base scene {file} has no Location line with a base and a room. The game does not play " +
                            "the scene.", [(target, key)], [], key);
                return null;
            }
            if (baseName.Length > BaseLength)
                TooLong(target, key, $"the base {baseName}", baseName.Length, BaseLength, "of the base",
                    "so the scene never plays. Use a base with a shorter nickname.");
            if (room.Length > RoomLength)
                TooLong(target, key, $"the room {room}", room.Length, RoomLength, "of the room",
                    "so the scene never plays. Use a room with a shorter nickname.");
            string?[] files = [session.UniversePath, session.Bases.FileOf(baseName)];
            if (!session.Bases.Has(baseName))
            {
                Add(target, $"The base scene {file} plays in the base {baseName}, and the game has no such base. The scene " +
                            "never plays.", [(target, key)], files, key);
                return null;
            }
            if (session.Bases.RoomsOf(baseName).FirstOrDefault(r => Is(r.Nickname, room)) is not { } found)
            {
                Add(target, $"The base scene {file} plays in the room {room} of the base {baseName}, and the game has no " +
                            "such room. The scene never plays.", [(target, key)], files, key);
                return null;
            }
            return (baseName, room, found);
        }

        /// <summary>Checks the scripts of <c>[CharacterEncounter]</c>, and gives the actors of their character entities
        /// with the values and the install paths of the cutscenes that the session reads. Null when the session can read
        /// no cutscene of the scene.</summary>
        private (HashSet<string> Actors, List<(string Value, string Path)> Scripts)? Scripts(SectionRef target,
            Section encounter)
        {
            var actors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scripts = new List<(string Value, string Path)>();
            foreach (var entry in encounter)
            {
                if (!ScriptKeys.Any(k => Is(entry.Name, k)) || Value(entry, 0) is not { } script)
                    continue;
                var key = entry.Name.Trim();
                if (script.Length > ScriptLength)
                    TooLong(target, key, $"the cutscene {script}", script.Length, ScriptLength, "of this path",
                        "so the scene never plays. Give the cutscene a shorter name.");
                if (ThnReferences.PathOf(script) is not { } thn || !session.HasCutsceneFile(thn))
                {
                    Add(target, $"The base scene {file} names the cutscene {script}, and no mod and no game folder has " +
                                "it. The game cannot play the scene.", [(target, key)], [], key);
                    continue;
                }
                if (session.PlaysOnlyInSpace(thn, except: file))
                {
                    Add(target, $"The base scene {file} names the space cutscene {script}. A base scene needs a room " +
                                "cutscene.", [(target, key)], [thn], key);
                    continue;
                }
                if (ActorsOf(session, thn) is not { } bound)
                    continue;
                scripts.Add((script, thn));
                actors.UnionWith(bound);
            }
            return scripts.Count > 0 ? (actors, scripts) : null;
        }

        /// <summary>Checks the NPC and the actor of a <c>[Char]</c>. True when the game shows the character in
        /// OpenLancer Play: it has an actor and a character of <c>specific_npc.ini</c>.</summary>
        private bool CheckCharacter(Character c, HashSet<string> npcs,
            (HashSet<string> Actors, List<(string Value, string Path)> Scripts)? actors,
            (string Base, string Room, BaseRoomFile File)? room)
        {
            var known = c.Npc != null && npcs.Contains(c.Npc) || c.Actor != null && npcs.Contains(c.Actor);
            // The game first finds a character of the room whose role is the actor. Without a known room, the check
            // cannot tell the roles, so it accepts the actor.
            var roomRole = c.Actor != null &&
                           (room is not { } place || BasePlans.FixtureOf(session, place.Base, place.Room, c.Actor) != null);
            if (!known && !roomRole)
            {
                Add(c.Section, $"{NoCharacter(c, room?.Room)} The game finds no character for the [Char], and the retail " +
                               "games stop when the scene starts. OpenLancer Play does not show it.",
                    [(c.Section, "npc"), (c.Section, "actor")], [.. NpcFiles(), session.Bases.MBasesPath],
                    c.Npc != null ? "npc" : "actor");
            }
            if (c.Actor == null)
            {
                if (known)
                    Add(c.Section, $"The character {c.Name} of the base scene {file} has no actor. No cutscene can move it, " +
                                   "and OpenLancer Play does not show it.", [(c.Section, "actor")], [], "actor",
                        severity: DiagnosticSeverity.Warning);
                return false;
            }
            if (c.Actor.Length > ActorLength)
                TooLong(c.Section, "actor", $"the actor {c.Actor}", c.Actor.Length, ActorLength, "of the actor",
                    "so no cutscene can move the character.");
            if (actors is { } bound && !bound.Actors.Contains(c.Actor))
            {
                var scripts = string.Join(" and ", bound.Scripts.Select(s => s.Value));
                var subject = bound.Scripts.Count == 1 ? $"The cutscene {scripts} has" : $"The cutscenes {scripts} have";
                Add(c.Section, $"{subject} no character entity with the actor {c.Actor}. The character {c.Name} stands at " +
                               "its spot and does not act in the scene.", [(c.Section, "actor")],
                    [.. bound.Scripts.Select(s => s.Path)], "actor", severity: DiagnosticSeverity.Warning);
            }
            return known;
        }

        /// <summary>The start of the message of a <c>[Char]</c> for which the game finds no character. The room is not
        /// null when the <c>[Char]</c> has an actor.</summary>
        private string NoCharacter(Character c, string? room) => (c.Npc, c.Actor) switch
        {
            (null, null) => $"A [Char] of the base scene {file} has no npc line and no actor.",
            ({ } npc, null) => $"The character {npc} of the base scene {file} is not in specific_npc.ini, and its [Char] " +
                               "has no actor.",
            (null, { } actor) => $"The actor {actor} of a [Char] of the base scene {file} is not a character of " +
                                 $"specific_npc.ini. No character of the room {room} has the role {actor} either.",
            ({ } npc, { } actor) => $"The character {npc} of the base scene {file} is not in specific_npc.ini. The actor " +
                                    $"{actor} is not such a character, and no character of the room {room} has it as its " +
                                    "role.",
        };

        private string[] NpcFiles() => session.Bases.SpecificNpcPath is { } npcFile ? [npcFile] : [];

        private void TooLong(SectionRef target, string key, string what, int length, int most, string part,
            string consequence) =>
            Add(target, $"The base scene {file} names {what} with {length.ToString(CultureInfo.InvariantCulture)} " +
                        $"characters. The retail games read at most {most} characters {part}, {consequence}",
                [(target, key)], [], key);

        private void Add(SectionRef target, string message, IReadOnlyList<(SectionRef, string)> keys,
            IReadOnlyList<string?> files, string key, int entry = -1,
            DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
            findings.Add(new Finding(
                new Diagnostic(severity, target.Path, message) { Target = target, Key = key, EntryIndex = entry },
                keys.Distinct().ToList(), files.OfType<string>().Distinct(VfsPath.Comparer).ToList()));
    }

    /// <summary>The nicknames of the <c>[NPC]</c> sections of <c>specific_npc.ini</c> in W, without letter
    /// case.</summary>
    internal static HashSet<string> SpecificNpcs(EditSession session)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (session.Bases.SpecificNpcPath is { } npcFile && session.WorkingSections(npcFile) is { } sections)
        {
            foreach (var section in sections.Where(s => Is(s.Name, "NPC")))
            {
                if (Last(section, "nickname") is { } nickname)
                    result.Add(nickname);
            }
        }
        return result;
    }

    /// <summary>The spot lines of each <c>[Reserve]</c> of a base scene file.</summary>
    private static IEnumerable<(SectionRef, string)> ReserveKeys(IReadOnlyList<SectionRef> refs,
        IReadOnlyList<Section> sections) =>
        Enumerable.Range(0, sections.Count).Where(i => Is(sections[i].Name, "Reserve")).Select(i => (refs[i], "spot"));

    /// <summary>The start of the message of a spot that the room does not have.</summary>
    private static string NoSpot((string Base, string Room, BaseRoomFile File) room, string spot) =>
        $"The room {room.Room} of the base {room.Base} has no spot {spot}.";

    /// <summary>The spots of a room for a message: at most <see cref="ShownSpots"/> names.</summary>
    private static string SpotsText(IReadOnlyList<string> spots) =>
        spots.Count == 0 ? "The room has no spots."
        : spots.Count <= ShownSpots ? $"The spots of the room are: {string.Join(", ", spots)}."
        : $"The spots of the room are: {string.Join(", ", spots.Take(ShownSpots))} and {spots.Count - ShownSpots} more.";

    private static string Count(int n, string noun) =>
        $"{n.ToString(CultureInfo.InvariantCulture)} {noun}{(n == 1 ? "" : "s")}";

    private static bool Has(IReadOnlyList<string> spots, string spot) =>
        spots.Contains(spot, StringComparer.OrdinalIgnoreCase);

    /// <summary>The value at an index of a line, trimmed, or null when it is missing or empty.</summary>
    private static string? Value(Entry entry, int index) =>
        entry.Count > index && entry[index].ToString()?.Trim() is { Length: > 0 } value ? value : null;

    private static string? Last(Section section, string key) => BaseTemplate.Last(section, key);

    private static bool Is(string a, string b) => SceneSections.Is(a, b);
}
