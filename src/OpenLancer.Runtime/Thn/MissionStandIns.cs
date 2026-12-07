using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Resources;
using LibreLancer.World;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Thn;

namespace OpenLancer.Runtime.Thn;

/// <summary>What the model of a stand-in comes from (see <see cref="MissionStandIns"/>).</summary>
public enum StandInKind
{
    /// <summary>A ship archetype of the game data.</summary>
    Ship,

    /// <summary>A solar archetype of the game data.</summary>
    Solar,
}

/// <summary>A mission object that a stage world shows at a pose (see <see cref="MissionStandIns"/>).</summary>
/// <param name="Nickname">The nickname of the mission object.</param>
/// <param name="Kind">What the model comes from.</param>
/// <param name="Archetype">The nickname of the ship archetype or of the solar archetype.</param>
/// <param name="Pose">The pose in the system.</param>
public sealed record StandIn(string Nickname, StandInKind Kind, string Archetype, SpacePose Pose);

/// <summary>Why the stand-ins leave out a mission object.</summary>
public enum StandInGap
{
    /// <summary>W gives no archetype: a ship without the ship build of its NPC, or a solar without an archetype.</summary>
    NoArchetype,

    /// <summary>The loaded game data has no archetype of that nickname, for example a new ship that is not saved
    /// yet.</summary>
    UnknownArchetype,

    /// <summary>No rule finds the start pose of the object.</summary>
    NoStart,

    /// <summary>The model of the archetype does not load.</summary>
    NoModel,
}

/// <summary>A mission object that the stand-ins leave out, and the reason.</summary>
/// <param name="Nickname">The nickname of the mission object.</param>
/// <param name="Gap">The reason.</param>
/// <param name="Archetype">The archetype that W gives, or null.</param>
public sealed record StandInNote(string Nickname, StandInGap Gap, string? Archetype);

/// <summary>The stand-ins of the mission objects of a space use, and a note for each object that they leave out.</summary>
public sealed record StandInPlan(IReadOnlyList<StandIn> StandIns, IReadOnlyList<StandInNote> Notes);

/// <summary>
/// The stand-ins of the mission objects of a space cutscene (section E.8 of the space cutscene design). A stand-in is
/// the model of a ship or a solar of the mission at its start pose in the world of a stage. The Cutscene tab and the
/// tool <c>render_cutscene</c> show them. The stand-ins stand still: in the game, the ships fly their orders. The class has
/// two parts. <see cref="Plan(IReadOnlyList{SpaceMissionObject}, string, SpacePose, Func{StandInKind, string, bool})"/>
/// reads the facts of the mission objects. <see cref="Make"/> adds the objects of a plan to a world, and
/// <see cref="Dispose"/> removes them. The stand-ins never change the other objects of the world.
/// </summary>
public sealed class MissionStandIns : IDisposable
{
    private readonly GameWorld world;
    private readonly List<GameObject> objects;

    private MissionStandIns(GameWorld world, List<GameObject> objects, IReadOnlyList<StandInNote> notes)
    {
        this.world = world;
        this.objects = objects;
        Notes = notes;
    }

    /// <summary>The note of a view that shows the stand-ins: the banner of the Cutscene tab.</summary>
    public const string StandStillNote =
        "The mission objects stand still at their start poses. In the game, they fly their orders.";

    /// <summary>The objects of the stand-ins in the world, in the order of the plan. Each object has the nickname of
    /// its mission object. A stand-in whose model does not load has no object. Empty after
    /// <see cref="Dispose"/>.</summary>
    public IReadOnlyList<GameObject> Objects => objects;

    /// <summary>The notes of the plan, then a note for each stand-in whose model does not load.</summary>
    public IReadOnlyList<StandInNote> Notes { get; }

    /// <summary>
    /// The stand-ins of the mission objects in the system of a space use (see <see cref="SpaceMissionObjects.Of"/>).
    /// The facts read W, so an unsaved line and an unsaved object count at once.
    /// </summary>
    /// <param name="session">The edit session that gives W.</param>
    /// <param name="use">The space use.</param>
    /// <param name="anchorAt">A pose for the anchor of the use in place of its start pose, or null.</param>
    /// <param name="known">True when the loaded game data has an archetype (see <see cref="KnownIn"/>).</param>
    public static StandInPlan Plan(EditSession session, SpaceUse use, SpacePose? anchorAt,
        Func<StandInKind, string, bool> known) =>
        Plan(SpaceMissionObjects.Of(session, use).InSystem(), use.MainObject, anchorAt, known);

    /// <summary>
    /// The stand-ins of mission objects: one for each ship and solar with an archetype that the game data has and a
    /// start pose. A formation has no model of its own, so its ships are its stand-ins. Each other object gets a note.
    /// </summary>
    /// <param name="objects">The facts of the mission objects.</param>
    /// <param name="anchor">The nickname of the anchor of the use, or null.</param>
    /// <param name="anchorAt">A pose for the anchor in place of its start pose, or null. It applies only when the
    /// anchor is a ship or a solar of <paramref name="objects"/>.</param>
    /// <param name="known">True when the loaded game data has an archetype (see <see cref="KnownIn"/>).</param>
    public static StandInPlan Plan(IReadOnlyList<SpaceMissionObject> objects, string? anchor, SpacePose? anchorAt,
        Func<StandInKind, string, bool> known)
    {
        var standIns = new List<StandIn>();
        var notes = new List<StandInNote>();
        foreach (var obj in objects.Where(o => o.Kind != SpaceMissionObjectKind.Formation))
        {
            var kind = obj.Kind == SpaceMissionObjectKind.Solar ? StandInKind.Solar : StandInKind.Ship;
            var isAnchor = anchor != null && obj.Nickname.Trim().Equals(anchor.Trim(), StringComparison.OrdinalIgnoreCase);
            var pose = isAnchor && anchorAt != null ? anchorAt : obj.Start;
            if (obj.Archetype is not { } archetype)
                notes.Add(new StandInNote(obj.Nickname, StandInGap.NoArchetype, null));
            else if (!known(kind, archetype))
                notes.Add(new StandInNote(obj.Nickname, StandInGap.UnknownArchetype, archetype));
            else if (pose == null)
                notes.Add(new StandInNote(obj.Nickname, StandInGap.NoStart, archetype));
            else
                standIns.Add(new StandIn(obj.Nickname, kind, archetype, pose));
        }
        return new StandInPlan(standIns, notes);
    }

    /// <summary>True when the game data has a ship archetype or a solar archetype of a nickname.</summary>
    public static Func<StandInKind, string, bool> KnownIn(GameItemDb items) => (kind, name) =>
        kind == StandInKind.Ship ? items.Ships.Get(name) != null : items.Archetypes.Get(name) != null;

    /// <summary>
    /// Adds the objects of the stand-ins of a plan to a world, at their poses. The objects have no physics. They draw
    /// only in a world with a renderer. A stand-in whose model does not load gets a note.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="world">The world of the stage.</param>
    /// <param name="items">The loaded game data.</param>
    /// <param name="resources">The resources of the world.</param>
    public static MissionStandIns Make(StandInPlan plan, GameWorld world, GameItemDb items, ResourceManager resources)
    {
        var draw = world.Renderer != null;
        var made = new List<GameObject>();
        var notes = plan.Notes.ToList();
        foreach (var standIn in plan.StandIns)
        {
            if (Model(standIn, items, resources, draw) is not { } obj)
            {
                notes.Add(new StandInNote(standIn.Nickname, StandInGap.NoModel, standIn.Archetype));
                continue;
            }
            // The object has the nickname of its mission object, so a caller finds the object of a mission object.
            obj.Nickname = standIn.Nickname;
            obj.Name = new ObjectName(standIn.Nickname);
            obj.SetTransform(new Transform3D(standIn.Pose.Position, standIn.Pose.Orientation));
            // The add and the register are a pair, as Dispose removes and unregisters the object.
            world.AddObject(obj);
            obj.Register(world);
            made.Add(obj);
        }
        return new MissionStandIns(world, made, notes);
    }

    /// <summary>The object of a stand-in without physics, or null when the game data has no such archetype or its
    /// model does not load.</summary>
    private static GameObject? Model(StandIn standIn, GameItemDb items, ResourceManager resources, bool draw)
    {
        if (standIn.Kind == StandInKind.Ship)
        {
            return items.Ships.Get(standIn.Archetype) is { } ship && ship.ModelFile?.LoadFile(resources) != null
                ? new GameObject(ship, resources, draw, false)
                : null;
        }
        return items.Archetypes.Get(standIn.Archetype) is { } archetype &&
               archetype.ModelFile?.LoadFile(resources, MeshLoadMode.GPU | MeshLoadMode.NoCollision) != null
            ? new GameObject(archetype, null, resources, draw, false)
            : null;
    }

    /// <summary>Removes the objects of the stand-ins from the world. A second call does nothing.</summary>
    public void Dispose()
    {
        foreach (var obj in objects)
        {
            world.RemoveObject(obj);
            obj.Unregister(world);
        }
        objects.Clear();
    }
}
