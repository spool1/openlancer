using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using LibreLancer;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.IO;
using LibreLancer.Utf.Cmp;
using OpenLancer.Data.Editing.Scene;

namespace OpenLancer.Runtime.Scene;

/// <summary>
/// The count of the cubes of an asteroid field near the player, with the culls of the asteroid field renderer of the
/// engine that need no GPU (see <see cref="IFieldCubeCounter"/>). The culls are the cube grid around the camera, the
/// fill distance and the zone. The renderer subtracts the cube mesh radius from the distance to a cube center (see
/// <see cref="MeshRadius"/>). The count leaves out the view, the fog and the holes. So at one camera point, it is an
/// upper bound of the cubes that the renderer keeps.
/// </summary>
/// <remarks>The counter reads each model one time for each file system, so a later count of the same edit view reads no
/// model again.</remarks>
public sealed class FieldCubeCounter : IFieldCubeCounter
{
    /// <summary>The counter of the hosts.</summary>
    public static readonly FieldCubeCounter Instance = new();

    private readonly ConditionalWeakTable<FileSystem, ConcurrentDictionary<string, Vector3[]?>> models = new();

    public int MaxDrawnCubes => AsteroidFieldShared.MaxDrawnCubes;

    public FieldCubeCount? Count(FieldCubes field)
    {
        var known = models.GetValue(field.Files, _ => new ConcurrentDictionary<string, Vector3[]?>(StringComparer.OrdinalIgnoreCase));
        var radius = 0f;
        foreach (var asteroid in field.Asteroids)
        {
            if (known.GetOrAdd(asteroid.ModelPath, path => Level0Vertices(field.Files, path)) is not { } vertices)
                return null;
            radius = MathF.Max(radius, AsteroidRadius(vertices, asteroid, field.CubeSize));
        }
        return Largest(field.Zone, field.CubeSize, field.FillDist, field.EmptyCubeFrequency, radius);
    }

    /// <summary>The largest counts of the cube places of a field over its camera points (see
    /// <see cref="CameraPoints"/>). A cube size that gives no cube grid gives no places.</summary>
    /// <param name="radius">The cube mesh radius (see <see cref="MeshRadius"/>).</param>
    public static FieldCubeCount Largest(Zone zone, int cubeSize, float fillDist, float emptyCubeFrequency, float radius)
    {
        var places = 0;
        var filled = 0;
        foreach (var camera in CameraPoints(zone))
        {
            var found = CubePlaces(zone, cubeSize, fillDist, radius, camera);
            places = Math.Max(places, found.Count);
            filled = Math.Max(filled, found.Count(c => AsteroidFieldShared.CubeExists(c, emptyCubeFrequency, out _)));
        }
        return new FieldCubeCount(places, filled);
    }

    /// <summary>
    /// The cube places of a field around one camera point, as the renderer finds them without the view, the fog, the
    /// empty cubes and the holes. A place counts when its mesh can touch the sphere of the fill distance and its center
    /// is in the zone.
    /// </summary>
    /// <returns>The centers of the cube places.</returns>
    public static List<Vector3> CubePlaces(Zone zone, int cubeSize, float fillDist, float radius, Vector3 camera)
    {
        var places = new List<Vector3>();
        if (!AsteroidFieldShared.TryGetCloseCube(camera, cubeSize, out var close))
            return places;
        var amount = AsteroidFieldShared.CubeSteps(fillDist, cubeSize);
        for (var x = -amount; x <= amount; x++)
        {
            for (var y = -amount; y <= amount; y++)
            {
                for (var z = -amount; z <= amount; z++)
                {
                    var center = close + new Vector3(x, y, z) * cubeSize;
                    if (Vector3.Distance(center, camera) - radius < fillDist && zone.ContainsPoint(center))
                        places.Add(center);
                }
            }
        }
        return places;
    }

    /// <summary>The camera points of a zone: its center, and six points on the axes of the zone. Each of these points
    /// is halfway between the center and the edge of the zone.</summary>
    public static IEnumerable<Vector3> CameraPoints(Zone zone)
    {
        yield return zone.Position;
        var size = zone.Size;
        var half = zone.Shape switch
        {
            ShapeKind.Sphere => new Vector3(size.X),
            ShapeKind.Ellipsoid => size,
            ShapeKind.Box => size / 2,
            _ => new Vector3(size.X, size.Y / 2, size.X),
        } / 2;
        foreach (var axis in new[] { new Vector3(half.X, 0, 0), new Vector3(0, half.Y, 0), new Vector3(0, 0, half.Z) })
        {
            var offset = Vector3.Transform(axis, zone.RotationMatrix);
            yield return zone.Position + offset;
            yield return zone.Position - offset;
        }
    }

    /// <summary>
    /// The part of the cube mesh radius of one cube asteroid, as the cube mesh builder of the engine computes it. The
    /// builder puts the asteroid at its position in the cube, with its rotation. The radius is the distance from the
    /// cube center to the farthest vertex. The radius of a field is the largest radius of its cube asteroids.
    /// </summary>
    /// <param name="vertices">The vertices of the level 0 meshes of the model (see
    /// <see cref="Level0Vertices"/>).</param>
    /// <param name="position">The position in meters from the cube center.</param>
    public static float MeshRadius(IEnumerable<Vector3> vertices, Vector3 position, Quaternion rotation)
    {
        var transform = new Transform3D(position, rotation).Matrix();
        var radius = 0f;
        foreach (var vertex in vertices)
            radius = MathF.Max(radius, Vector3.Transform(vertex, transform).Length());
        return radius;
    }

    /// <summary>The part of the cube mesh radius of one cube asteroid of a field (see <see cref="MeshRadius"/>). The
    /// engine puts the asteroid at <see cref="AsteroidFieldShared.CubeOffset"/> of its position in the file.</summary>
    /// <param name="vertices">The vertices of the level 0 meshes of the model (see
    /// <see cref="Level0Vertices"/>).</param>
    public static float AsteroidRadius(IEnumerable<Vector3> vertices, CubeModel asteroid, int cubeSize) =>
        MeshRadius(vertices, AsteroidFieldShared.CubeOffset(asteroid.Position, cubeSize),
            MathHelper.QuatFromEulerDegrees(asteroid.Rotation));

    /// <summary>The vertices of the level 0 meshes of a model that the cube mesh builder uses, read on the CPU. Null
    /// when the file system has no such model, or the model does not read or holds no mesh of its level 0.</summary>
    public static Vector3[]? Level0Vertices(FileSystem files, string path)
    {
        try
        {
            if (!files.FileExists(path))
                return null;
            using var stream = files.Open(path);
            var model = new ModelFile(path, stream);
            if (model.Levels.Length == 0 || model.Levels[0] is not { } level ||
                model.VMeshLibrary?.Meshes.GetValueOrDefault(level.MeshCrc) is not { } mesh)
                return null;
            var result = new List<Vector3>();
            for (var i = level.StartMesh; i < level.StartMesh + level.MeshCount; i++)
            {
                var part = mesh.Meshes[i];
                var first = level.StartVertex + part.StartVertex;
                for (var j = part.TriangleStart; j < part.TriangleStart + part.NumRefVertices; j++)
                    result.Add(mesh.GetPosition(first + mesh.Indices[j]));
            }
            return result.ToArray();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or IndexOutOfRangeException or
                                      ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
