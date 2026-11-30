using System.Collections.Generic;
using System.Numerics;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.IO;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>
/// Counts the cubes of an asteroid field near the player, with the rules of the asteroid field renderer of the engine.
/// The count needs the models of the cube asteroids, and only the engine reads models. So the hosts give the session
/// the counter of the engine (see <see cref="EditSession.CubeCounter"/>). Without a counter, the volume checks give
/// no problem of the cube count.
/// </summary>
public interface IFieldCubeCounter
{
    /// <summary>The most cubes of one field that OpenLancer Play draws in one frame.</summary>
    int MaxDrawnCubes { get; }

    /// <summary>The largest counts of the cubes of a field near the player, or null when the counter cannot read a
    /// model of the cube asteroids.</summary>
    FieldCubeCount? Count(FieldCubes field);
}

/// <summary>The values of an asteroid field that the count of its cubes reads, as the engine reads them.</summary>
/// <param name="Files">The file system that holds the models.</param>
/// <param name="Zone">The zone of the field, as the engine builds it.</param>
/// <param name="CubeSize">The cube size, 1 or more.</param>
/// <param name="FillDist">The fill distance in meters.</param>
/// <param name="EmptyCubeFrequency">The share of the cubes without asteroids.</param>
/// <param name="Asteroids">The asteroids of one cube.</param>
public sealed record FieldCubes(FileSystem Files, Zone Zone, int CubeSize, int FillDist, float EmptyCubeFrequency,
    IReadOnlyList<CubeModel> Asteroids);

/// <summary>One asteroid of the cube of a field.</summary>
/// <param name="ModelPath">The install path of the model of the asteroid archetype.</param>
/// <param name="Position">The position in the cube, as in the file: a share of half the cube size. The engine clamps
/// each value to -1..1.</param>
/// <param name="Rotation">The rotation in degrees.</param>
public sealed record CubeModel(string ModelPath, Vector3 Position, Vector3 Rotation);

/// <summary>The largest counts of the cubes of a field near the player, over a fixed set of camera points of its
/// zone.</summary>
/// <param name="Places">The most cube places at one camera point. A place counts when its mesh can touch the sphere of
/// the fill distance and its center is in the zone. The view, the fog and the holes are left out, so the count is an
/// upper bound of what the renderer keeps there.</param>
/// <param name="Filled">The most cube places with asteroids at one camera point. The renderer keeps only such places
/// in its array, so this count is an upper bound of the array use.</param>
public readonly record struct FieldCubeCount(int Places, int Filled);
