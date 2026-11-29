using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Validation;

/// <summary>
/// The content checks of the nebulae and the asteroid fields for a retail target (section D of the fields design). They
/// run the rules of the volume checks of the editor on the merged files (see <see cref="VolumeChecks"/>), so they see
/// the order of the sections of a lower file. They report only what the mods add. Each check gives a warning.
/// </summary>
public static partial class TargetChecks
{
    /// <summary>The section types that only a nebula file or an asteroid field file has. A changed file with such a
    /// section can be a volume file, so the checks look for the systems that name it.</summary>
    private static readonly HashSet<string> VolumeTypes = new(
        VolumeSections.Nebula.Concat(VolumeSections.Field).Select(s => s.Type)
            .Where(t => !t.Equals(VolumeSections.PanelsType, StringComparison.OrdinalIgnoreCase) &&
                        !t.Equals("properties", StringComparison.OrdinalIgnoreCase)),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>The volumes of the systems that the mods can change (see <see cref="Scope.VolumeSystems"/>).</summary>
    private static IEnumerable<Finding> Volumes(Side side, Scope scope)
    {
        foreach (var nickname in scope.VolumeSystems)
        {
            if (side.SystemPath(nickname) is not { } path || side.Sections(path) is not { } sections)
                continue;
            var system = new VolumeSystem(path, sections, nickname);
            foreach (var index in system.Volumes)
            {
                var file = side.VolumeFile(system, index);
                var findings = VolumeChecks.VolumeFindings(system, index, file);
                if (file != null)
                    findings = findings.Concat(VolumeChecks.FileFindings(file, side.MovingAsteroids is { } names ? names.Contains : null));
                foreach (var finding in findings.Where(f => VolumeChecks.TargetRules.Contains(f.Rule)))
                {
                    var label = VfsPath.Comparer.Equals(finding.Path, path) ? $"System '{nickname}'"
                        : $"{(file!.Nebula ? "Nebula file" : "Asteroid field file")} '{SceneSections.FileName(finding.Path)}'";
                    yield return new($"volume|{finding.CompareKey}",
                        Problem(false, finding.Path, finding.Section, finding.Key, $"{label}: {finding.Message}"));
                }
            }
        }
    }

    private sealed partial class Side
    {
        private HashSet<string>? movingAsteroids;
        private bool movingRead;

        /// <summary>The file of a volume section of a system, or null when it names no file that exists.</summary>
        public VolumeFile? VolumeFile(VolumeSystem system, int index) =>
            VolumeChecks.Value(system.Sections[index], "file") is { } value && DataPath(value) is { } path &&
            Sections(path) is { } sections
                ? new VolumeFile(VolumeChecks.KindOf(system.Sections[index].Name) == true, path, sections)
                : null;

        /// <summary>The nicknames of the moving asteroid archetypes of the asteroid files, or null when the data names
        /// no asteroid file.</summary>
        public HashSet<string>? MovingAsteroids
        {
            get
            {
                if (movingRead)
                    return movingAsteroids;
                movingRead = true;
                var files = DataFiles("asteroids");
                if (files.Count > 0)
                    movingAsteroids = files.SelectMany(p => Each(p, "DynamicAsteroid"))
                        .Select(s => ItemIndex.First(s.Section, "nickname")).OfType<string>()
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                return movingAsteroids;
            }
        }
    }

    private sealed partial class Scope
    {
        private IReadOnlyList<string>? volumeSystems;

        /// <summary>
        /// The systems whose volumes the checks read on both sides: the systems that the mods can change (see
        /// <see cref="Systems"/>), and the systems whose sections name a volume file that the mods change. Only a
        /// changed file with a section of a volume file can be such a file. So the checks read all system files only
        /// for such a file.
        /// </summary>
        public IReadOnlyList<string> VolumeSystems => volumeSystems ??= FindVolumeSystems();

        private List<string> FindVolumeSystems()
        {
            var result = Systems.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = Changed.Where(p => new[] { without, with }.Any(side =>
                side.Sections(p)?.Any(s => VolumeTypes.Contains(s.Name)) == true)).ToHashSet(VfsPath.Comparer);
            if (files.Count > 0)
            {
                foreach (var side in new[] { without, with })
                {
                    foreach (var (nickname, path) in side.SystemFiles)
                    {
                        if (path == null || result.Contains(nickname) || side.Sections(path) is not { } sections)
                            continue;
                        var system = new VolumeSystem(path, sections);
                        if (system.Volumes.Any(i => VolumeChecks.Value(sections[i], "file") is { } value &&
                                                    side.DataPath(value) is { } file && files.Contains(file)))
                            result.Add(nickname);
                    }
                }
            }
            return result.Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
