using System;
using System.Collections.Generic;
using System.Numerics;
using LibreLancer;
using LibreLancer.Data.GameData.World;
using LibreLancer.Render;
using LibreLancer.Resources;
using LibreLancer.Thn;
using LibreLancer.World;
using OpenLancer.Editor.Scene;
using OpenLancer.Runtime.Thn;

namespace OpenLancer.Editor.Cutscene;

/// <summary>
/// The star system behind a space script of the Cutscene tab (decisions D640, D646, D647 and D653 of the space context
/// design). It is a world of its own with the render path of the Scene view. The players of the preview make the
/// objects of their scripts in this world, the stand-ins of the mission objects stand in it, and the stage draws it.
/// The stage never shares a world or a renderer with the Scene view, and it never changes the system.
/// </summary>
/// <remarks>
/// The stage outlives each player and each set of stand-ins that uses its world. So the workspace always disposes the
/// clock of the preview and the stand-ins before it disposes the stage. A Debug build ends the process when a physics
/// world is not disposed (OL-0021).
/// </remarks>
internal sealed class SpaceStage : IDisposable
{
    // The objects of the system, which always show and which the stage updates.
    private readonly HashSet<GameObject> systemObjects;

    // The objects of the player and the stand-ins of the last draw, as sets.
    private ObjectSet script, standIns;

    // The sky camera of the current draw, for the starsphere pass.
    private ICamera? sky;

    private readonly SystemRenderer renderer;

    private SpaceStage(SystemRenderer renderer, GameWorld world)
    {
        this.renderer = renderer;
        World = world;
        systemObjects = new HashSet<GameObject>(world.Objects);
        renderer.OpaqueHook = DrawSky;
    }

    /// <summary>The world of the system. The players make the objects of their scripts in it.</summary>
    public GameWorld World { get; }

    /// <summary>
    /// Loads a system of the loaded game data as <c>SceneView.Load</c> does, without the clone, because the stage
    /// changes nothing in the system. The starsphere draws with a sky camera, as in the Scene view. The objects use the
    /// equipment type of the editor, so the stations look as they look in the Scene view.
    /// </summary>
    public static SpaceStage Load(StarSystem system, GameDataManager data, GameResourceManager resources, Game game)
    {
        var renderer = new SystemRenderer(new LensCamera(), resources, game) { DrawStarsphere = false };
        GameWorld? world = null;
        try
        {
            // The world needs its physics, because the projectile renderer of LoadSystem reads the projectile manager.
            world = new GameWorld(renderer, null, resources, null, true) { DefaultObjectType = EquipmentType.Editor };
            // The world sets a debug draw of the physics, which the stage does not show.
            renderer.PhysicsHook = null;
            data.LoadAllSystem(system);
            world.LoadSystem(system, resources, null, false);
            // The lights of the system include its ambient.
            renderer.LoadLights(system);
            renderer.LoadStarspheres(system);
            renderer.LoadZones(system.AsteroidFields, system.Nebulae);
            renderer.BackgroundOverride = system.BackgroundColor;
            return new SpaceStage(renderer, world);
        }
        catch
        {
            world?.Dispose();
            renderer.Dispose();
            throw;
        }
    }

    /// <summary>Advances the objects of the system only (decision D647). Each player steps the objects of its own
    /// script.</summary>
    public void Update(double seconds)
    {
        foreach (var obj in systemObjects)
        {
            obj.Update(seconds, World);
        }
    }

    /// <summary>
    /// Shows the objects of the system always. Each other object of the world shows only when it belongs to the drawn
    /// view: an object of the shown player while the script objects show (rule S-7 of the cutscene fixes plan), or a
    /// stand-in of the view while the mission objects show. So the stand-ins of one view stay hidden in the draw of
    /// another view. The flags of the system objects do not change.
    /// </summary>
    /// <param name="objects">The objects of the world.</param>
    /// <param name="system">The objects of the system.</param>
    /// <param name="shown">The objects of the player that the view draws, or null.</param>
    /// <param name="scriptObjects">The toggle "Script objects".</param>
    /// <param name="standIns">The stand-ins of the mission objects of the view, or null.</param>
    /// <param name="missionObjects">The toggle "Mission objects".</param>
    internal static void ApplyVisibility(IReadOnlyList<GameObject> objects, ISet<GameObject> system,
        ISet<GameObject>? shown, bool scriptObjects, ISet<GameObject>? standIns, bool missionObjects)
    {
        foreach (var obj in objects)
        {
            if (system.Contains(obj))
            {
                continue;
            }

            if (scriptObjects && shown != null && shown.Contains(obj) ||
                missionObjects && standIns != null && standIns.Contains(obj))
            {
                obj.Flags &= ~GameObjectFlags.Hidden;
            }
            else
            {
                obj.Flags |= GameObjectFlags.Hidden;
            }
        }
    }

    /// <summary>Draws the system and the objects of one view through a camera, into the current viewport.</summary>
    /// <param name="view">The objects of the view besides the system, and its toggles.</param>
    /// <param name="camera">The camera of the view.</param>
    /// <param name="skyCamera">The camera of the starsphere, with the pose of the view camera.</param>
    /// <param name="viewport">The viewport, in pixels.</param>
    /// <param name="seconds">The script time of this frame. The effects advance by it.</param>
    public void Draw(StageView view, ICamera camera, ICamera skyCamera, Rectangle viewport, double seconds)
    {
        ApplyVisibility(World.Objects, systemObjects, script.Of(view.Script), view.ScriptOn, standIns.Of(view.StandIns),
            view.StandInsOn);
        sky = skyCamera;
        renderer.Camera = camera;
        World.RenderUpdate(seconds);
        renderer.Draw(viewport.Width, viewport.Height);
    }

    /// <summary>
    /// Aims the cameras of a shot of a space script through the THN camera of a player (see
    /// <see cref="AimShot(ShotPose, LensCamera, LensCamera, Rectangle, float)"/>).
    /// </summary>
    /// <returns>False when the player shows no THN camera. The cameras then do not change.</returns>
    public static bool AimShot(CutscenePlayer player, LensCamera shot, LensCamera sky, Rectangle viewport,
        float screenAspect)
    {
        if (player.CameraPose() is not { } pose)
        {
            return false;
        }

        AimShot(pose, shot, sky, viewport, screenAspect);
        return true;
    }

    /// <summary>
    /// Aims the cameras of a shot of a space script at the pose of its THN camera. The game takes only that pose in
    /// space, so the shot camera has the space lens of the game (<see cref="ThnLens.Space"/>). The sky camera has the
    /// same pose and field of view with the planes of the starsphere. The Cutscene tab and the images of the agent use
    /// the same lens.
    /// </summary>
    internal static void AimShot(ShotPose pose, LensCamera shot, LensCamera sky, Rectangle viewport,
        float screenAspect)
    {
        var lens = ThnLens.Space;
        shot.Update(viewport.Width, viewport.Height, pose.Position, pose.Orientation, lens.FovH, screenAspect,
            new Vector2(lens.Znear, lens.Zfar));
        sky.Update(viewport.Width, viewport.Height, pose.Position, pose.Orientation, lens.FovH, screenAspect,
            StarspherePass.SkyRange);
    }

    /// <summary>The starsphere at the place of the engine starsphere pass (see <see cref="StarspherePass"/>).</summary>
    private void DrawSky()
    {
        if (sky != null)
        {
            StarspherePass.Draw(renderer, sky, true);
        }
    }

    /// <summary>Frees the physics world (OL-0021) and the meshes of the asteroid fields (OL-0022).</summary>
    public void Dispose()
    {
        renderer.OpaqueHook = null;
        World.Dispose();
        renderer.Dispose();
    }

    /// <summary>A list of objects as a set. The set builds again only for another list, because a draw gives the same
    /// list in each frame.</summary>
    private struct ObjectSet
    {
        private IReadOnlyCollection<GameObject>? list;
        private HashSet<GameObject>? set;

        /// <summary>The set of a list, or null for no list.</summary>
        public HashSet<GameObject>? Of(IReadOnlyCollection<GameObject>? objects)
        {
            if (!ReferenceEquals(list, objects))
            {
                (list, set) = (objects, objects == null ? null : new HashSet<GameObject>(objects));
            }

            return set;
        }
    }
}

/// <summary>The objects that one view of a stage draws besides the system, and the toggles of the view.</summary>
/// <param name="Script">The objects of the player that the view draws, or null.</param>
/// <param name="ScriptOn">The toggle "Script objects".</param>
/// <param name="StandIns">The stand-ins of the mission objects of the view, or null (see
/// <see cref="OpenLancer.Runtime.Thn.MissionStandIns"/>).</param>
/// <param name="StandInsOn">The toggle "Mission objects".</param>
internal readonly record struct StageView(IReadOnlyCollection<GameObject>? Script, bool ScriptOn,
    IReadOnlyCollection<GameObject>? StandIns, bool StandInsOn);

/// <summary>
/// Holds at most one stage and its key: the nickname of the system and the load of the game data (decision D646). A
/// script of the same system and the same data uses the same stage. The factory makes the stage, so a test can give a
/// fake.
/// </summary>
internal sealed class StageCache<TStage> where TStage : class, IDisposable
{
    /// <summary>The stage, or null.</summary>
    public TStage? Stage { get; private set; }

    /// <summary>The system and the game data of the stage, or null.</summary>
    public (string System, object Data)? Key { get; private set; }

    /// <summary>True when the stage is the stage of a system of the data.</summary>
    public bool Holds(string system, object data) =>
        Stage != null && Key is { } key && key.System.Equals(system, StringComparison.OrdinalIgnoreCase) &&
        ReferenceEquals(key.Data, data);

    /// <summary>
    /// The stage of a system of the data. Another key disposes the old stage before the factory loads the new one. A
    /// factory that throws leaves no stage.
    /// </summary>
    public TStage Get(string system, object data, Func<TStage> load)
    {
        if (Holds(system, data))
        {
            return Stage!;
        }

        Reset();
        var stage = load();
        (Stage, Key) = (stage, (system, data));
        return stage;
    }

    /// <summary>Disposes the stage when it belongs to other game data, for example after a reload of the data.</summary>
    public void ForgetOtherData(object data)
    {
        if (Key is { } key && !ReferenceEquals(key.Data, data))
        {
            Reset();
        }
    }

    /// <summary>Runs before the cache disposes its stage. A user of the stage that the cache does not know, for example
    /// an image of the agent, frees its objects in the world of the stage then. So it never touches a freed
    /// world.</summary>
    public event Action<TStage>? Freeing;

    /// <summary>Disposes the stage, after <see cref="Freeing"/>.</summary>
    public void Reset()
    {
        var stage = Stage;
        (Stage, Key) = (null, null);
        if (stage == null)
        {
            return;
        }

        try
        {
            Freeing?.Invoke(stage);
        }
        finally
        {
            stage.Dispose();
        }
    }
}
