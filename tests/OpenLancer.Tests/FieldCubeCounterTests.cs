using System;
using System.IO;
using System.Linq;
using System.Numerics;
using LibreLancer;
using LibreLancer.ContentEdit;
using LibreLancer.ContentEdit.Model;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.IO;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Runtime.Scene;
using SimpleMesh;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>The count of the cubes of an asteroid field near the player (content phase C6). The retail values are in
/// the retail tests of the volume spike. The data is invented.</summary>
public sealed class FieldCubeCounterTests
{
    private static Zone Sphere(float radius) => new()
    {
        Nickname = "zone_count",
        Position = Vector3.Zero,
        RotationMatrix = Matrix4x4.Identity,
        Shape = ShapeKind.Sphere,
        Size = new Vector3(radius),
    };

    /// <summary>The count keeps a cube place of the grid around the camera when its cube can touch the fill sphere. Its
    /// center must also be in the zone. A larger cube mesh radius keeps more places. The counts come from the grid by
    /// hand.</summary>
    [Fact]
    public void TheCountKeepsTheGridPlacesInTheFillSphereAndTheZone()
    {
        // The grid around the origin has its centers at 50 + 100 n on each axis. With a radius of 86.6, a cube can
        // touch the fill sphere when its center is nearer than 236.6 to the camera. The places are 8 at (50, 50, 50),
        // 24 with one value of 150 and 24 with two.
        var halfDiagonal = 50 * MathF.Sqrt(3);
        Assert.Equal(56, FieldCubeCounter.CubePlaces(Sphere(100000), 100, 150, halfDiagonal, Vector3.Zero).Count);
        // With a radius of 120, the limit is 270. The 8 places with three values of 150 also count. So do the 12 places
        // with one value of 250, because the grid goes to 250 on the positive side. Each of these places is at 259.8.
        Assert.Equal(76, FieldCubeCounter.CubePlaces(Sphere(100000), 100, 150, 120, Vector3.Zero).Count);
        // A zone with a radius of 100 holds only the 8 places nearest to the origin.
        Assert.Equal(8, FieldCubeCounter.CubePlaces(Sphere(100), 100, 150, halfDiagonal, Vector3.Zero).Count);
        // A cube size below 1 gives no cube grid, so no places.
        Assert.Empty(FieldCubeCounter.CubePlaces(Sphere(100000), 0, 150, halfDiagonal, Vector3.Zero));
        Assert.Equal(7, FieldCubeCounter.CameraPoints(Sphere(1000)).Count());
        Assert.Contains(new Vector3(500, 0, 0), FieldCubeCounter.CameraPoints(Sphere(1000)));
    }

    /// <summary>The largest counts take the camera point with the most places. The count of the places with asteroids
    /// leaves out the empty cubes, so all cubes empty gives 0.</summary>
    [Fact]
    public void TheLargestCountsLeaveOutTheEmptyCubes()
    {
        var full = FieldCubeCounter.Largest(Sphere(100000), 100, 150, 0, 120);
        Assert.Equal(new FieldCubeCount(76, 76), full);
        Assert.Equal(new FieldCubeCount(76, 0), FieldCubeCounter.Largest(Sphere(100000), 100, 150, 1, 120));
        var half = FieldCubeCounter.Largest(Sphere(100000), 100, 150, 0.5f, 120);
        Assert.InRange(half.Filled, 1, 75);
    }

    /// <summary>The radius of a cube asteroid is the distance from the cube center to its farthest vertex, after the
    /// move and the turn of the asteroid in the cube.</summary>
    [Fact]
    public void TheMeshRadiusIsTheFarthestVertexOfTheAsteroid()
    {
        Vector3[] vertices = [new(1, 0, 0), new(-1, 0, 0), new(0, 2, 0)];

        Assert.Equal(2, FieldCubeCounter.MeshRadius(vertices, Vector3.Zero, Quaternion.Identity), 3);
        Assert.Equal(12, FieldCubeCounter.MeshRadius(vertices, new Vector3(0, 10, 0), Quaternion.Identity), 3);
        // A turn of 90 degrees about X puts the vertex (0, 2, 0) on the Z axis, so a move along Z gives 8 or 12. The
        // vertex without the turn is at 10.2.
        var turn = MathHelper.QuatFromEulerDegrees(new Vector3(90, 0, 0));
        Assert.Contains(MathF.Round(FieldCubeCounter.MeshRadius([new Vector3(0, 2, 0)], new Vector3(0, 0, 10), turn), 3),
            new[] { 8f, 12f });
    }

    /// <summary>A cube asteroid sits at its position of the file as a share of half the cube size. The engine clamps
    /// each value to -1..1, so the value 2 gives the face of a cube of 1000, 500 m from the center.</summary>
    [Fact]
    public void ACubeAsteroidSitsAtAShareOfHalfTheCubeSize()
    {
        Vector3[] vertex = [Vector3.Zero];

        Assert.Equal(500, FieldCubeCounter.AsteroidRadius(vertex, new CubeModel("rock.3db", new(2, 0, 0), Vector3.Zero),
            1000), 3);
        Assert.Equal(250, FieldCubeCounter.AsteroidRadius(vertex, new CubeModel("rock.3db", new(0, -0.5f, 0),
            Vector3.Zero), 1000), 3);
    }

    /// <summary>The count puts each cube asteroid where the engine puts it. The invented model is one triangle with its
    /// corners at (0, 0, 0), (1, 0, 0) and (0, 1, 0). The value 2 in a cube of 100 puts the model on the face of the
    /// cube, so the cube mesh radius is 51. With the full cube size, the radius was 201, and the count kept more
    /// places.</summary>
    [Fact]
    public void TheCountPutsACubeAsteroidAtAShareOfHalfTheCubeSize()
    {
        using var folder = new TestWorkspace();
        WriteTriangleModel(Path.Combine(folder.Base, "SOLAR", "ASTEROIDS", "rock.3db"));
        var files = FileSystem.FromPath(folder.Base);

        var count = FieldCubeCounter.Instance.Count(new FieldCubes(files, Sphere(100000), 100, 150, 0,
            [new CubeModel(@"SOLAR\ASTEROIDS\rock.3db", new Vector3(2, 0, 0), Vector3.Zero)]));

        Assert.Equal(FieldCubeCounter.Largest(Sphere(100000), 100, 150, 0, 51), count);
        Assert.NotEqual(FieldCubeCounter.Largest(Sphere(100000), 100, 150, 0, 201), count);
    }

    /// <summary>Writes a model with one triangle and one level. Its corners are (0, 0, 0), (1, 0, 0) and (0, 1, 0).
    /// </summary>
    internal static void WriteTriangleModel(string path)
    {
        var vertices = new VertexArray(VertexAttributes.None, 3);
        vertices.Position[1] = new Vector3(1, 0, 0);
        vertices.Position[2] = new Vector3(0, 1, 0);
        var geometry = new Geometry(vertices, Indices.FromBuffer([0, 1, 2]))
        {
            Groups = [new TriangleGroup(new SimpleMesh.Material { Name = "rock" }) { IndexCount = 3 }],
        };
        var model = new EditableUtf();
        var library = new LUtfNode { Name = "VMeshLibrary", Parent = model.Root, Children = [] };
        var mesh = new LUtfNode { Name = "rock.lod0.vms", Parent = library, Children = [] };
        mesh.Children.Add(new LUtfNode { Name = "VMeshData", Parent = mesh, Data = GeometryWriter.VMeshData(geometry, false) });
        library.Children.Add(mesh);
        var part = new LUtfNode { Name = "VMeshPart", Parent = model.Root, Children = [] };
        part.Children.Add(new LUtfNode { Name = "VMeshRef", Parent = part, Data = GeometryWriter.VMeshRef(geometry, mesh.Name) });
        model.Root.Children!.AddRange([library, part]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Assert.True(model.Save(path).IsSuccess);
    }

    /// <summary>A model that the file system does not have gives no count.</summary>
    [Fact]
    public void AMissingModelGivesNoCount()
    {
        using var folder = new TestWorkspace();
        var files = FileSystem.FromPath(folder.Base);

        Assert.Null(FieldCubeCounter.Level0Vertices(files, @"SOLAR\ASTEROIDS\missing.3db"));
        Assert.Null(FieldCubeCounter.Instance.Count(new FieldCubes(files, Sphere(1000), 100, 150, 0,
            [new CubeModel(@"SOLAR\ASTEROIDS\missing.3db", Vector3.Zero, Vector3.Zero)])));
        Assert.Equal(4000, FieldCubeCounter.Instance.MaxDrawnCubes);
    }
}
