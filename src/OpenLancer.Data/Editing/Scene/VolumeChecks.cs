using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>
/// The save checks of the nebulae and the asteroid fields (content phase C6). They read W, so an unsaved edit counts.
/// A volume is a <c>[Nebula]</c> or an <c>[Asteroids]</c> section of a system file, with its file and the zones of its
/// system. The rules work on the sections of a layer (see <see cref="FileFindings"/>), so the target checks of the
/// retail games use the same rules on the merged files.
/// </summary>
/// <remarks>
/// <para>Three kinds of problems are errors, because the game can stop: a cube size below 1, a zone name of a volume
/// section with more than 63 characters, and far asteroids without <c>[Field]</c> with a fill distance of 1 or more.
/// An error comes only from the active mod: a problem that the lower layer does not have. The same problem of the base
/// game or of a lower mod is a warning, so it does not stop the save. Each other problem is a warning.</para>
/// <para>The gate reads only the errors (see <see cref="SaveErrors"/>). The warnings show in the checks of each section
/// (see <see cref="Check"/>). A volume file of the active mod that no section names gives a warning of the save (see
/// <see cref="UnusedFiles"/>).</para>
/// </remarks>
internal static partial class VolumeChecks
{
    /// <summary>
    /// The most cube places near the player of a retail field, by the rule of <see cref="IFieldCubeCounter"/>. The
    /// St03b nomad field of HD Edition 0.7.1 has this count. The largest vanilla 1.1 count is 766, in the Ew06 nomad
    /// field.
    /// </summary>
    public const int RetailMaxCubePlaces = 4896;

    /// <summary>
    /// The problems of a section, also of a lower layer. The section is a <c>[Nebula]</c> or an <c>[Asteroids]</c> of a
    /// system file, or a section of a nebula file or an asteroid field file. Each problem has one target section, so
    /// one fault gives one problem. A section of a file with two users can have the problems of each user. Empty for
    /// another section.
    /// </summary>
    /// <param name="onlyActiveMod">True to check the section only when the active mod adds or changes it.</param>
    public static IReadOnlyList<Diagnostic> Check(EditSession session, SectionRef section, bool onlyActiveMod = true)
    {
        if (session.Get(section) is not { } view || onlyActiveMod && !view.IsChanged)
            return [];
        var state = session.VolumeCheckState;
        IReadOnlyList<SectionRef> volumes = IsVolume(session, section) ? [section] : session.FieldFiles.UsersOf(section.Path);
        return volumes.SelectMany(state.Problems).Concat(state.UnusedFiles())
            .Where(p => section.Equals(p.Target))
            .DistinctBy(p => (p.Severity, p.Key?.ToLowerInvariant(), p.EntryIndex, p.Message))
            .ToList();
    }

    /// <summary>
    /// The other sections whose problems of <see cref="Check"/> read a section. A volume section links to the sections
    /// of its file. A section of a volume file links to the volume sections that name the file and to the other
    /// sections of the file. A zone links to each volume of its system whose zone or hole it is, and to the sections of
    /// the file of that volume. The outer puffs of a system read each nebula of the system, so a nebula also links to
    /// the other nebulae of its system. Empty for another section.
    /// </summary>
    public static IReadOnlyList<SectionRef> Linked(EditSession session, SectionRef section)
    {
        if (session.Get(section) == null)
            return [];
        var state = session.VolumeCheckState;
        var linked = new List<SectionRef>();
        void AddVolume(SectionRef volume)
        {
            linked.Add(volume);
            if (state.FilePathOf(volume) is { } file)
                linked.AddRange(session.Sections(file));
            if (KindOf(volume.Id.Type) == true)
                linked.AddRange(session.Sections(volume.Path).Where(s => KindOf(s.Id.Type) == true));
        }

        if (IsVolume(session, section))
            AddVolume(section);
        else if (session.FieldFiles.IsVolumeFile(section.Path))
        {
            foreach (var user in session.FieldFiles.UsersOf(section.Path))
                AddVolume(user);
        }
        else if (Is(section.Id.Type, SceneSections.ZoneType) && section.Id.Key is { } zone && session.IsSystemFile(section.Path))
        {
            foreach (var volume in session.Sections(section.Path).Where(s => KindOf(s.Id.Type) != null))
            {
                if (state.Uses(volume, zone))
                    AddVolume(volume);
            }
        }
        return linked.Where(s => !s.Equals(section)).Distinct().ToList();
    }

    /// <summary>
    /// The errors of the volumes that the active mod adds or changes, for the save gate. These are the volume sections
    /// that the active mod adds or changes, and the users of each volume file that it adds or changes. The gate reads
    /// only errors, so the warnings do not reach it.
    /// </summary>
    public static IEnumerable<Diagnostic> SaveErrors(EditSession session)
    {
        var volumes = new List<SectionRef>();
        foreach (var path in session.ActiveChangedPaths())
        {
            if (session.IsSystemFile(path))
                volumes.AddRange(session.Sections(path).Where(s => KindOf(s.Id.Type) != null && session.Get(s) is { IsChanged: true }));
            volumes.AddRange(session.FieldFiles.UsersOf(path));
        }
        var state = session.VolumeCheckState;
        return volumes.Distinct().SelectMany(state.Problems).Where(p => p.Severity == DiagnosticSeverity.Error).ToList();
    }

    /// <summary>
    /// A warning for each nebula file or asteroid field file of the active mod that no section names. Such a file is
    /// an INI file in the folder <c>SOLAR\NEBULA</c> or <c>SOLAR\ASTEROIDS</c> of the mod that is not a shape file. The
    /// export still copies it. Unity keeps a material asset in the same way when its last user goes.
    /// </summary>
    public static IReadOnlyList<Diagnostic> UnusedFiles(EditSession session) => session.VolumeCheckState.UnusedFiles();

    /// <summary>True for a <c>[Nebula]</c> or an <c>[Asteroids]</c> section of a system file.</summary>
    private static bool IsVolume(EditSession session, SectionRef section) =>
        KindOf(section.Id.Type) != null && session.IsSystemFile(section.Path);

    private static Diagnostic Diagnostic(VolumeFinding finding, bool error) =>
        new(error ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, finding.Path, finding.Message)
        {
            Target = new SectionRef(finding.Path, finding.Section),
            Key = finding.Key,
            EntryIndex = finding.EntryIndex,
        };

    /// <summary>The checks of the volumes at one state of W.</summary>
    internal sealed class State(EditSession session, int revision, IFieldCubeCounter? counter)
    {
        private readonly Dictionary<SectionRef, IReadOnlyList<Diagnostic>> problems = [];
        private readonly Dictionary<string, VolumeSystem?> systems = new(VfsPath.Comparer);
        private readonly Dictionary<(string Path, bool Nebula), IReadOnlyList<VolumeFinding>> files = [];
        private readonly Dictionary<string, IReadOnlyList<VolumeFinding>> puffs = new(VfsPath.Comparer);
        private IReadOnlyList<Diagnostic>? unused;
        private EditSession.SessionCheckView? lower;

        /// <summary>The state of W that the results are for (<see cref="EditSession.CacheRevision"/>).</summary>
        public int Revision => revision;

        /// <summary>The counter of the cubes that the results use.</summary>
        public IFieldCubeCounter? Counter => counter;

        /// <summary>All problems of a volume: of its section, of the sections of its file and of the outer puffs of its
        /// system. Empty for another section.</summary>
        public IReadOnlyList<Diagnostic> Problems(SectionRef volume)
        {
            if (!problems.TryGetValue(volume, out var result))
                problems[volume] = result = Run(volume);
            return result;
        }

        /// <summary>The install path of the file of a volume in W, or null.</summary>
        public string? FilePathOf(SectionRef volume) =>
            session.Get(volume) is { } view && SceneSections.Last(view, "file") is { } value ? session.DataPath(value) : null;

        /// <summary>True when a zone is the zone of a volume or a hole of its file.</summary>
        public bool Uses(SectionRef volume, string zone)
        {
            if (session.Get(volume) is not { } view)
                return false;
            if (SceneSections.Last(view, "zone") is { } own && Is(own, zone))
                return true;
            return FilePathOf(volume) is { } path && session.WorkingSections(path) is { } sections &&
                   sections.Where(s => Is(s.Name, ExclusionHoles.SectionType))
                       .Any(s => ExclusionHoles.Runs(s, zone).Count > 0);
        }

        public IReadOnlyList<Diagnostic> UnusedFiles() => unused ??= FindUnusedFiles();

        /// <summary>
        /// The cubes of a field near the player by the counter of the engine (see <see cref="IFieldCubeCounter"/>), or
        /// null. Null also for a nebula, without a counter, and for a field without <c>[Field]</c>, without cube
        /// asteroids or with an asteroid that names no model.
        /// </summary>
        public FieldCubeCount? CubeCount(SectionRef volume)
        {
            if (System(volume.Path) is not { } system)
                return null;
            var index = Array.IndexOf(system.Ids, volume.Id);
            return index >= 0 && KindOf(system.Sections[index].Name) == false &&
                   FileOf(system, index, false, session.WorkingSections) is { } file
                ? Cubes(system, index, file)
                : null;
        }

        private IReadOnlyList<Diagnostic> Run(SectionRef volume)
        {
            if (System(volume.Path) is not { } system)
                return [];
            var index = Array.IndexOf(system.Ids, volume.Id);
            if (index < 0 || KindOf(system.Sections[index].Name) is not { } nebula)
                return [];
            var file = FileOf(system, index, nebula, session.WorkingSections);
            var findings = new List<VolumeFinding>();
            if (file != null)
                findings.AddRange(FileFindingsOf(file));
            findings.AddRange(VolumeFindings(system, index, file));
            if (nebula)
                findings.AddRange(Puffs(system).Where(f => f.Section.Equals(volume.Id)));
            else if (file != null && CubeFinding(system, index, file) is { } cubes)
                findings.Add(cubes);

            HashSet<string>? lowerKeys = null;
            var seen = new HashSet<(string, int)>();
            var result = new List<Diagnostic>();
            // Two holes of one zone give the same problem on two lines, and each line keeps its mark.
            foreach (var finding in findings.Where(f => seen.Add((f.CompareKey, f.EntryIndex))))
            {
                var error = finding.Error && !(lowerKeys ??= LowerKeys(system, index, file)).Contains(finding.CompareKey);
                result.Add(Diagnostic(finding, error));
            }
            return result;
        }

        /// <summary>The problems of the rules in the lower layer for the same volume, by their compare keys. Each
        /// problem of the lower layer is not of the active mod. Without an active mod, nothing is of the active mod, so
        /// the result holds each problem of W.</summary>
        private HashSet<string> LowerKeys(VolumeSystem system, int index, VolumeFile? file)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (session.ActiveMod is not { } active)
            {
                keys.UnionWith(VolumeFindings(system, index, file).Select(f => f.CompareKey));
                if (file != null)
                    keys.UnionWith(FileFindingsOf(file).Select(f => f.CompareKey));
                return keys;
            }
            lower ??= new EditSession.SessionCheckView(session, active);
            var nebula = KindOf(system.Sections[index].Name) == true;
            if (file != null && lower.Sections(file.Path, false) is { } lowerFile)
                keys.UnionWith(FileFindings(new VolumeFile(nebula, file.Path, lowerFile), IsMovingAsteroid)
                    .Select(f => f.CompareKey));
            if (lower.Sections(system.Path, false) is { } lowerSections)
            {
                var lowerSystem = new VolumeSystem(system.Path, lowerSections);
                var lowerIndex = Array.IndexOf(lowerSystem.Ids, system.Ids[index]);
                if (lowerIndex >= 0)
                    keys.UnionWith(VolumeFindings(lowerSystem, lowerIndex,
                        FileOf(lowerSystem, lowerIndex, nebula, path => lower.Sections(path, false))).Select(f => f.CompareKey));
            }
            return keys;
        }

        private VolumeSystem? System(string path)
        {
            if (!systems.TryGetValue(path, out var system))
                systems[path] = system = session.WorkingSections(path) is { } sections
                    ? new VolumeSystem(path, sections, session.SystemNicknameOf(path))
                    : null;
            return system;
        }

        /// <summary>The file of a volume section in a layer, or null when the section names no file that
        /// exists.</summary>
        private VolumeFile? FileOf(VolumeSystem system, int index, bool nebula, Func<string, IReadOnlyList<Section>?> read) =>
            Value(system.Sections[index], "file") is { } value && session.DataPath(value) is { } path &&
            read(path) is { } sections
                ? new VolumeFile(nebula, path, sections)
                : null;

        private IReadOnlyList<VolumeFinding> FileFindingsOf(VolumeFile file)
        {
            if (!files.TryGetValue((file.Path, file.Nebula), out var result))
                files[(file.Path, file.Nebula)] = result = FileFindings(file, IsMovingAsteroid).ToList();
            return result;
        }

        private IReadOnlyList<VolumeFinding> Puffs(VolumeSystem system)
        {
            if (!puffs.TryGetValue(system.Path, out var result))
                puffs[system.Path] = result =
                    SystemFindings(system, i => FileOf(system, i, true, session.WorkingSections)).ToList();
            return result;
        }

        /// <summary>True for a moving asteroid of the data lists.</summary>
        private bool IsMovingAsteroid(string name) => session.Lists.List("dynamic_asteroid")?.Find(name) != null;

        /// <summary>
        /// The problem of the cubes of a field near the player, or null. The count uses the counter of the engine (see
        /// <see cref="IFieldCubeCounter"/>). A count above the largest retail count gives a warning. So does a count of
        /// cubes with asteroids above the array of the renderer.
        /// </summary>
        private VolumeFinding? CubeFinding(VolumeSystem system, int index, VolumeFile file)
        {
            if (counter == null || Cubes(system, index, file) is not { } count)
                return null;
            var most = counter.MaxDrawnCubes;
            if (count.Places <= RetailMaxCubePlaces && count.Filled <= most)
                return null;
            var text = $"This field fills up to {count.Places} cubes near the player.";
            if (count.Places > RetailMaxCubePlaces)
                text += $" No retail field fills more than {RetailMaxCubePlaces}.";
            text += count.Filled > most
                ? $" Up to {count.Filled} of these cubes hold asteroids, and OpenLancer Play draws at most {most} cubes " +
                  "near the player. Use a larger cube size, a smaller fill distance or a larger empty cube share."
                : " Test the field in the retail games.";
            return new VolumeFinding(VolumeRule.CubeCount, false, system.Path, system.Ids[index], "file", -1, text);
        }

        /// <summary>The cubes of a field near the player by the counter of the engine, or null. Null comes without a
        /// counter, a <c>[Field]</c>, a zone, cube asteroids or a model of each cube asteroid.</summary>
        private FieldCubeCount? Cubes(VolumeSystem system, int index, VolumeFile file)
        {
            var fieldIndex = file.IndexOf(VolumeSections.FieldType);
            if (counter == null || fieldIndex < 0 || system.Zone(Value(system.Sections[index], "zone")) is not { } zoneSection ||
                ZoneShapes.Read(zoneSection) is not { } zone)
                return null;
            var field = file.Sections[fieldIndex];
            // The engine reads the cube size and the fill distance as integers, with 100 for a missing line.
            var cubeSize = Whole(field, "cube_size") ?? 100;
            var fillDist = Whole(field, "fill_dist") ?? 100;
            if (cubeSize < 1)
                return null;
            var empty = Last(field, "empty_cube_frequency") is { Count: > 0 } line && line[0].TryToSingle(out var share) ? share : 0;
            var models = new List<CubeModel>();
            foreach (var asteroid in file.All(VolumeSections.CubeType).SelectMany(i => file.Sections[i])
                         .Where(e => Is(e.Name, "asteroid") && e.Count >= 7))
            {
                if (ModelOf(asteroid[0].ToString()?.Trim() ?? "") is not { } model)
                    return null;
                models.Add(new CubeModel(model, new(asteroid[1].ToSingle(), asteroid[2].ToSingle(), asteroid[3].ToSingle()),
                    new(asteroid[4].ToSingle(), asteroid[5].ToSingle(), asteroid[6].ToSingle())));
            }
            return models.Count == 0
                ? null
                : counter.Count(new FieldCubes(session.EditViewFiles, ZoneShapes.Build(zone), cubeSize, fillDist, empty,
                    models));
        }

        /// <summary>The install path of the model of a cube asteroid, or null when the lists have no such asteroid or
        /// mine, or it names no model.</summary>
        private string? ModelOf(string name)
        {
            var entry = session.Lists.List("asteroid")?.Find(name) ?? session.Lists.List("asteroid_mine")?.Find(name);
            return entry?.Section is { } section && session.Get(section) is { } view &&
                   SceneSections.Last(view, "DA_archetype") is { } model
                ? session.DataPath(model)
                : null;
        }

        private IReadOnlyList<Diagnostic> FindUnusedFiles()
        {
            if (session.ActiveMod is not { } active)
                return [];
            var paths = active.Files.Keys.Concat(session.ModFolderDocuments().Select(d => d.Path))
                .Select(p => VfsPath.Normalize(p) ?? p)
                .Where(p => ContentPaths.InVolumeFolder(p, active.Id))
                .Distinct(VfsPath.Comparer).Order(StringComparer.OrdinalIgnoreCase);
            var result = new List<Diagnostic>();
            foreach (var path in paths)
            {
                if (session.FieldFiles.IsVolumeFile(path) || session.WorkingSections(path) is not { } sections ||
                    VolumeSections.IsShapeFile(sections))
                    continue;
                result.Add(new Diagnostic(DiagnosticSeverity.Warning, path,
                    $"No nebula or asteroid field uses the file {path}. The export still copies it. Name this file in the " +
                    "file line of a nebula or an asteroid field. Or delete it with the agent tool scene_delete_volume_file, " +
                    "or close the editor and delete it from the files folder of the mod.")
                {
                    Target = sections.Count > 0 ? new SectionRef(path, SectionIdentity.Identify(sections)[0]) : null,
                });
            }
            return result;
        }

        /// <summary>The value of the last line of a key as the engine reads an integer, or null.</summary>
        private static int? Whole(Section section, string key) =>
            Last(section, key) is { Count: > 0 } line && line[0].TryToSingle(out var value) ? (int)value : null;
    }
}
