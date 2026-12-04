using System.Collections.Generic;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Ini;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    private VolumeChecks.State? volumeChecks;

    /// <summary>
    /// Counts the cubes of an asteroid field near the player with the rules of the engine (see
    /// <see cref="IFieldCubeCounter"/>). The hosts set the counter of the engine. Without a counter, the volume checks
    /// give no problem of the cube count.
    /// </summary>
    public IFieldCubeCounter? CubeCounter { get; set; }

    /// <summary>The checks of the nebulae and the asteroid fields at the current state of W. A change of W or of the
    /// counter starts a new state, so the checks of a volume run once for each state.</summary>
    internal VolumeChecks.State VolumeCheckState =>
        volumeChecks is { } known && known.Revision == CacheRevision && ReferenceEquals(known.Counter, CubeCounter)
            ? known
            : volumeChecks = new VolumeChecks.State(this, CacheRevision, CubeCounter);

    /// <summary>
    /// The users of a nebula file or an asteroid field file. These are the <c>[Nebula]</c> and <c>[Asteroids]</c>
    /// sections of the system files whose last <c>file</c> line names the file. They come in the order of the system
    /// files and their sections. A file with two or more users is shared. Empty for another file. The Scene builds each
    /// user in the open system again when the file changes.
    /// </summary>
    /// <param name="path">The install path of the file.</param>
    public IReadOnlyList<SectionRef> VolumeUsers(string path) => FieldFiles.UsersOf(path);

    /// <summary>
    /// The text of a nebula file or an asteroid field file in W, in canonical INI lines. It has the sections of the file
    /// as the game reads them with the active mod. The text holds the unsaved edits, also of a new file of the active
    /// mod before its save. Null when the file does not exist, or when no <c>[Nebula]</c> or <c>[Asteroids]</c> section
    /// names it. The Scene builds a nebula or a field from this text.
    /// </summary>
    /// <param name="path">The install path of the file.</param>
    public string? VolumeFileText(string path) =>
        FieldFiles.IsVolumeFile(path) && WorkingSections(path) is { } sections ? IniLines.Text(sections) : null;
}
