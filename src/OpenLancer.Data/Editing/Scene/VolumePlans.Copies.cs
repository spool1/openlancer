using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LibreLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;

namespace OpenLancer.Data.Editing.Scene;

public static partial class VolumePlans
{
    /// <summary>The rule of the name of a new nebula or field file without <c>.ini</c>: 1 to 48 letters, digits or
    /// <c>_</c>.</summary>
    public const string FileNamePattern = "^[A-Za-z0-9_]{1,48}$";

    private static readonly Regex FileNameRule = new(FileNamePattern, RegexOptions.CultureInvariant);

    /// <summary>The keys of a hole zone that the copy of a plain hole zone keeps (section C.3 of the fields design).
    /// The <c>property_flags</c> line keeps only its hole bits.</summary>
    private static readonly HashSet<string> HoleZoneKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "pos", "rotate", "shape", "size", "edge_fraction", FlagsKey, "property_fog_color", "visit", "sort",
    };

    /// <summary>The keys that give a zone another role than a hole: a trade lane, encounters or damage.</summary>
    private static readonly string[] OtherRoleKeys = ["lane_id", "tradelane_attack", "encounter", "damage"];

    /// <summary>
    /// The sections of a copy of a volume file, in their order, for a new whole file (see
    /// <see cref="SectionCopies.CopyTo"/>). Each hole of an <c>[Exclusion Zones]</c> section goes through
    /// <paramref name="holeZone"/>, and each <c>[LootableZone]</c> with a zone goes through <paramref name="lootZone"/>.
    /// The same name keeps the hole or the section, another name renames its zone, and null leaves it out. The lines
    /// before the first hole stay, and so does each other section.
    /// </summary>
    /// <param name="leftHoles">Gets the zone of each hole that the copy leaves out, in file order.</param>
    /// <param name="leftLoot">Gets the zone of each <c>[LootableZone]</c> that the copy leaves out, in file
    /// order.</param>
    internal static List<SectionCopy> FileCopy(IReadOnlyList<Section> source, Func<string, string?> holeZone,
        Func<string, string?> lootZone, List<string> leftHoles, List<string> leftLoot)
    {
        var copies = new List<SectionCopy>(source.Count);
        foreach (var section in source)
        {
            if (SceneSections.Is(section.Name, ExclusionHoles.SectionType))
            {
                var lines = SectionRuns.Lines(section);
                var holes = ExclusionHoles.All(lines);
                var entries = lines.Take(holes.Count > 0 ? holes[0].First : lines.Count).Select(Line).ToList();
                foreach (var (first, count, zone) in holes)
                {
                    if (holeZone(zone) is not { } name)
                    {
                        leftHoles.Add(zone);
                        continue;
                    }
                    entries.Add(Renamed(lines[first], name));
                    entries.AddRange(lines.Skip(first + 1).Take(count - 1).Select(Line));
                }
                copies.Add(new SectionCopy(SectionEdits.Build(section.Name, entries)));
                continue;
            }
            if (SceneSections.Is(section.Name, VolumeSections.LootType) && VolumeChecks.Value(section, "zone") is { } loot)
            {
                if (lootZone(loot) is not { } name)
                {
                    leftLoot.Add(loot);
                    continue;
                }
                copies.Add(new SectionCopy(name == loot
                    ? section
                    : SectionEdits.WithLines(section, "zone", [[new StringValue(name)]])));
                continue;
            }
            copies.Add(new SectionCopy(section));
        }
        return copies;
    }

    /// <summary>
    /// The install path of a new nebula or field file of the active mod (section C.4 of the fields design). A file name
    /// of the request must follow <see cref="FileNamePattern"/>, and no file can have its path. Without a file name, the
    /// path is the first free <c>&lt;system&gt;_&lt;stem&gt;_&lt;n&gt;</c> in lowercase, with n from 1. The stem is
    /// the name of the source file without the system at its start and without a number at its end. A path compares
    /// without letter case. Null with the refusal for a file name that is not valid or that a file has.
    /// </summary>
    /// <param name="type">The section type of the system file: <c>Nebula</c> or <c>Asteroids</c>.</param>
    /// <param name="reserved">The paths that other files of the plan take, or null.</param>
    internal static string? NewFilePath(EditSession session, string modId, string type, string system, string sourcePath,
        string? fileName, IReadOnlySet<string>? reserved, out Refusal? refusal)
    {
        refusal = null;
        bool Free(string path) => !ContentPaths.Taken(session, path) && reserved?.Contains(path) != true;
        if (fileName != null)
        {
            var name = fileName.Trim();
            if (!FileNameRule.IsMatch(name))
            {
                refusal = new Refusal($"The file name '{name}' is not valid. Use 1 to 48 letters, digits or '_', without " +
                                      "'.ini'.", MissionErrors.NameInvalid);
                return null;
            }
            var path = ContentPaths.NewVolumeFile(modId, type, name);
            if (Free(path))
                return path;
            refusal = new Refusal($"The active mod has a file {path} already. Give another file name.", MissionErrors.NameTaken);
            return null;
        }
        var stem = FileStem(sourcePath, system, type);
        for (var n = 1; ; n++)
        {
            var path = ContentPaths.NewVolumeFile(modId, type, Safe($"{system}_{stem}_{n}"));
            if (Free(path))
                return path;
        }
    }

    /// <summary>The stem of a new file name from the name of its source file, in lowercase. The stem has no system and
    /// <c>_</c> at its start, and no <c>_</c> and number at its end. A source file name without other letters gives
    /// the word of the kind.</summary>
    private static string FileStem(string sourcePath, string system, string type)
    {
        var name = SceneSections.FileName(sourcePath);
        var stem = Safe(name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name);
        var prefix = Safe(system) + "_";
        if (stem.StartsWith(prefix, StringComparison.Ordinal))
            stem = stem[prefix.Length..];
        var at = stem.LastIndexOf('_');
        if (at > 0 && at < stem.Length - 1 && stem[(at + 1)..].All(char.IsAsciiDigit))
            stem = stem[..at];
        return stem.Length > 0 ? stem : VolumeChecks.KindOf(type) == true ? "nebula" : "field";
    }

    /// <summary>A text in lowercase with <c>_</c> for each character that is not a letter or a digit.</summary>
    private static string Safe(string text) =>
        new(text.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_').ToArray());

    /// <summary>The start line of a hole with another zone.</summary>
    private static EntryView Renamed(Entry start, string zone) =>
        new(start.Name, [new StringValue(zone), .. start.Skip(1)]);

    private static EntryView Line(Entry entry) => new(entry.Name, entry.ToArray());

    /// <summary>
    /// The files of the copies of the nebulae and the asteroid fields of one Duplicate (see
    /// <see cref="ScenePlans.Duplicate"/>). With <see cref="VolumeFileMode.Share"/>, a copy keeps the file of its
    /// original, and a warning tells it. With <see cref="VolumeFileMode.Copy"/>, a copy gets a new whole file of the
    /// active mod (see <see cref="NewFilePath"/>), as <see cref="MakeUnique"/> makes it.
    /// </summary>
    /// <remarks>
    /// <para>In a file copy, a hole of a zone that the Duplicate copies names its copy. A plain hole zone of the system
    /// gets a copy at the place of its original. So the offset of the Duplicate moves it too. Only the keys of a hole go
    /// into such a copy. Each hole zone gets one copy, also when two files name it. A hole zone with another role does
    /// not get a copy, and its hole leaves the new file. The other roles are a trade lane, a nebula or a field,
    /// encounters and damage. A hole of another system that uses the file leaves the new file too. A warning names the
    /// holes that the copy leaves out.</para>
    /// <para>A loot zone of the copy names the copy of a copied zone, else it keeps a zone of the system.</para>
    /// </remarks>
    /// <param name="zones">The new names of the zones of the Duplicate, by their old names.</param>
    /// <param name="reserved">The nicknames that the Duplicate takes. A hole zone copy adds its nickname.</param>
    internal sealed class Copies(EditSession session, VolumeFileMode mode, SectionCopies texts,
        IReadOnlyDictionary<string, string> zones, HashSet<string> reserved)
    {
        private readonly Dictionary<string, string> holeCopies = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> paths = new(VfsPath.Comparer);

        /// <summary>The commands of the new files and of the copies of the hole zones.</summary>
        public List<EditCommand> Commands { get; } = [];

        /// <summary>The copies of the hole zones, in order.</summary>
        public List<SectionRef> Adds { get; } = [];

        /// <summary>The install paths of the new files, in order.</summary>
        public List<string> NewFiles { get; } = [];

        public List<Diagnostic> Warnings { get; } = [];

        /// <summary>The lines of the copy of a nebula or a field. These are the lines of <paramref name="entries"/>. In
        /// the mode <see cref="VolumeFileMode.Copy"/>, the <c>file</c> line names the new file.</summary>
        /// <param name="original">The section of the original.</param>
        /// <param name="copy">The section of the copy.</param>
        /// <param name="entries">The lines of the copy that the copy builder of the Scene gives.</param>
        public List<EntryView> Of(SectionRef original, SectionRef copy, List<EntryView> entries)
        {
            var view = session.Get(original)!;
            if (FileOf(session, view) is not var (path, sections))
                return entries;
            if (mode == VolumeFileMode.Share)
            {
                Warnings.Add(Diagnostic.Warning(original.Path, $"The copy of {Label(original)} uses the file {path} of the " +
                                                               "original. A change of the file changes both.") with { Target = copy });
                return entries;
            }
            var system = session.SystemNicknameOf(original.Path) ?? SceneSections.FileName(original.Path);
            var newPath = NewFilePath(session, session.ActiveMod!.Id, original.Id.Type, system, path, null, paths, out _)!;
            paths.Add(newPath);

            var own = ZoneNames(session, original.Path);
            var others = session.FieldFiles.OwnersOf(path)
                .Where(o => !VfsPath.Comparer.Equals(o, original.Path))
                .Select(o => (Path: o, Zones: ZoneNames(session, o)))
                .ToList();
            var otherRole = new List<string>();
            string? HoleZone(string zone)
            {
                if (zones.TryGetValue(zone, out var copied) || holeCopies.TryGetValue(zone, out copied))
                    return copied;
                if (!own.Contains(zone))
                    return others.Any(o => o.Zones.Contains(zone)) ? null : zone;
                if (HoleCopy(original.Path, zone) is { } hole)
                    return hole;
                otherRole.Add(zone);
                return null;
            }
            string? LootZone(string zone) =>
                zones.TryGetValue(zone, out var copied) || holeCopies.TryGetValue(zone, out copied) ? copied
                : own.Contains(zone) || !others.Any(o => o.Zones.Contains(zone)) ? zone
                : null;

            var leftHoles = new List<string>();
            var leftLoot = new List<string>();
            Commands.Add(texts.CopyTo(newPath, FileCopy(sections, HoleZone, LootZone, leftHoles, leftLoot), newFile: true));
            NewFiles.Add(newPath);
            if (otherRole.Count > 0)
                Warnings.Add(Diagnostic.Warning(original.Path, $"The copy of {Label(original)} leaves out the holes " +
                                                               $"{SceneSections.Join(otherRole)}. Their zones also have " +
                                                               "another role: a trade lane, a nebula or an asteroid field, " +
                                                               "encounters or damage.") with { Target = copy });
            Warnings.AddRange(OtherSystemWarnings(session, copy, others, leftHoles.Except(otherRole).ToList(), leftLoot));
            var value = new StringValue(ContentPaths.DataValue(newPath)!);
            return entries.Select(e => SceneSections.Is(e.Name, "file") ? new EntryView(e.Name, [value]) : e).ToList();
        }

        /// <summary>The nickname of the copy of a plain hole zone, or null for a zone with another role. The first call
        /// for a zone adds the copy with the keys of a hole at the place of its original.</summary>
        private string? HoleCopy(string path, string zone)
        {
            if (session.Sections(path).FirstOrDefault(s => SceneSections.Is(s.Id.Type, SceneSections.ZoneType) &&
                                                          SceneSections.Is(s.Id.Key ?? "", zone)) is not { } section ||
                session.Get(section) is not { } view ||
                OtherRoleKeys.Any(k => view.Lines(k).Count > 0) || ScenePlans.HoldsVolume(session, section))
                return null;
            var name = session.Nicknames.CopyName(section.Id.Key!, reserved);
            reserved.Add(name);
            holeCopies[zone] = name;
            var binary = session.IsBinaryFile(path);
            var entries = new List<EntryView> { new("nickname", [new StringValue(name)]) };
            foreach (var line in view.Entries.Where(e => HoleZoneKeys.Contains(e.Name)))
            {
                if (SceneSections.Is(line.Name, FlagsKey))
                {
                    var holes = Flags(line.Values) & (MapLook.NebulaHole | MapLook.FieldHole);
                    if (holes != 0)
                        entries.Add(FlagsLine(holes, binary));
                    continue;
                }
                entries.Add(new EntryView(line.Name, line.Values.Select(v => SectionCopies.Stored(v, binary)).ToList()));
            }
            Commands.Add(EditCommand.AddSection(path, SceneSections.ZoneType, entries));
            Adds.Add(new SectionRef(path, new SectionIdentity(SceneSections.ZoneType, name)));
            return name;
        }
    }
}
