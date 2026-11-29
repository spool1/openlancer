using OpenLancer.Data.Editing.Scene;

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
}
