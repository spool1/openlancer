using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Editor.Cutscene;

namespace OpenLancer.Editor.Agent;

/// <summary>
/// The stages of the cutscene images of the agent (section E.8 of the space cutscene design). An image of a space
/// script uses the stage of the Cutscene tab when the preview of the user holds the system of the image with the same
/// game data. Else the image loads a stage of its own and frees it after the image. At most one stage of the images
/// exists at a time.
/// </summary>
/// <remarks>
/// <para>A stage can go away during an image, for example when the user picks another context or the game data loads
/// again. The image then hears it before the stage goes, so it can free its objects in the world of the stage. It never
/// touches a freed world.</para>
/// <para>The images step one at a time (see <see cref="FrameJobs"/>), so two stages of the images do not occur. A take
/// of a stage of its own still frees the stage of the image before it, with the same notice.</para>
/// </remarks>
/// <typeparam name="TStage">The stage. The tests give a fake.</typeparam>
internal sealed class ShotStages<TStage> : IDisposable where TStage : class, IDisposable
{
    private readonly StageCache<TStage> preview;
    private readonly List<Lease> leases = [];

    /// <param name="preview">The stage of the preview of the user.</param>
    public ShotStages(StageCache<TStage> preview)
    {
        this.preview = preview;
        preview.Freeing += Freeing;
    }

    /// <summary>The number of stages of the images that exist now.</summary>
    public int Owned => leases.Count(l => !l.Shared);

    /// <summary>
    /// The stage of a system of the game data for one image: the stage of the preview when it holds them, else a stage
    /// of the image. A stage of the image frees the stage of the image before it.
    /// </summary>
    /// <param name="load">Loads a stage of the image.</param>
    /// <param name="lost">Runs before the stage goes away during the image. The image then frees its objects in the
    /// world of the stage.</param>
    /// <returns>The stage for the image. Dispose it after the image.</returns>
    public Lease Take(string system, object data, Func<TStage> load, Action lost)
    {
        Lease lease;
        if (preview.Holds(system, data))
        {
            lease = new Lease(this, preview.Stage!, true, lost);
        }
        else
        {
            foreach (var other in leases.Where(l => !l.Shared).ToList())
            {
                Lose(other);
            }

            lease = new Lease(this, load(), false, lost);
        }

        leases.Add(lease);
        return lease;
    }

    /// <summary>Gives the notice to each image that holds a stage and frees each stage of the images.</summary>
    public void Dispose()
    {
        preview.Freeing -= Freeing;
        foreach (var lease in leases.ToList())
        {
            Lose(lease);
        }
    }

    /// <summary>The preview frees its stage: each image of that stage gets the notice first.</summary>
    private void Freeing(TStage stage)
    {
        foreach (var lease in leases.Where(l => l.Shared && ReferenceEquals(l.Stage, stage)).ToList())
        {
            Lose(lease);
        }
    }

    private void Lose(Lease lease)
    {
        leases.Remove(lease);
        try
        {
            lease.Lose();
        }
        finally
        {
            if (!lease.Shared)
            {
                lease.Stage.Dispose();
            }
        }
    }

    private void Release(Lease lease)
    {
        if (leases.Remove(lease) && !lease.Shared)
        {
            lease.Stage.Dispose();
        }
    }

    /// <summary>The stage of one image. Its dispose frees a stage of the image. The stage of the preview
    /// stays.</summary>
    internal sealed class Lease : IDisposable
    {
        private readonly ShotStages<TStage> owner;
        private readonly Action lost;

        internal Lease(ShotStages<TStage> owner, TStage stage, bool shared, Action lost)
        {
            this.owner = owner;
            this.lost = lost;
            Stage = stage;
            Shared = shared;
        }

        /// <summary>The stage. Do not use it after <see cref="Lost"/>.</summary>
        public TStage Stage { get; }

        /// <summary>True for the stage of the preview of the user.</summary>
        public bool Shared { get; }

        /// <summary>True after the stage went away during the image.</summary>
        public bool Lost { get; private set; }

        public void Dispose() => owner.Release(this);

        internal void Lose()
        {
            Lost = true;
            lost();
        }
    }
}
