using System;
using System.Numerics;
using OpenLancer.Data.Thn;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The look-at rotation of <see cref="ThnPose.LookAt"/> (test H.1 item 4 of the space cutscene design). The forward
/// vector comes from the matrix as the engine reads it from a script: the three rows give the rotation, and the camera
/// looks along its negative Z axis.
/// </summary>
public sealed class ThnPoseTests
{
    /// <summary>The direction that a camera with a rotation matrix looks in, after the matrix goes into a script and
    /// back, as the engine reads it.</summary>
    private static Vector3 Forward(Matrix4x4 rotation) =>
        Vector3.Transform(-Vector3.UnitZ, ThnPose.Orient(ThnPose.Orient(rotation))!.Value);

    private static Vector3 Up(Matrix4x4 rotation) =>
        Vector3.Transform(Vector3.UnitY, ThnPose.Orient(ThnPose.Orient(rotation))!.Value);

    /// <summary>A camera at (0, 0, 100) that looks at the origin has the forward vector (0, 0, -1) and no turn.</summary>
    [Fact]
    public void ACameraOnTheZAxisThatLooksAtTheOriginLooksAlongNegativeZ()
    {
        var rotation = ThnPose.LookAt(new Vector3(0, 0, 100), Vector3.Zero, Vector3.UnitY);

        Assert.Equal(Matrix4x4.Identity, rotation);
        AssertNear(new Vector3(0, 0, -1), Forward(rotation));
    }

    /// <summary>Any other view looks at the point, keeps the top of the view on the side of the up vector, and gives a
    /// rotation without a mirror.</summary>
    [Theory]
    [InlineData(100, 0, 0, 0, 0, 0)]
    [InlineData(3, 4, 12, -1, 2, 5)]
    [InlineData(-50, 30, -20, 10, -5, 40)]
    public void AViewLooksAtThePointWithTheTopUp(float x, float y, float z, float tx, float ty, float tz)
    {
        var from = new Vector3(x, y, z);
        var to = new Vector3(tx, ty, tz);

        var rotation = ThnPose.LookAt(from, to, Vector3.UnitY);

        AssertNear(Vector3.Normalize(to - from), Forward(rotation));
        Assert.True(Up(rotation).Y > 0);
        Assert.Equal(1, rotation.GetDeterminant(), 4);
    }

    /// <summary>An up vector that is parallel to the view or has no length, and a point at the position, give no
    /// rotation. The text tells why.</summary>
    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(0, -5, 0)]
    [InlineData(0, 0, 0)]
    public void AParallelUpVectorGivesNoRotation(float x, float y, float z)
    {
        const string problem = ThnPose.ParallelUpProblem;
        var from = new Vector3(0, 100, 0);
        var up = new Vector3(x, y, z);

        Assert.Equal(problem, ThnPose.LookAtProblem(from, Vector3.Zero, up));
        Assert.Equal(problem, Assert.Throws<ArgumentException>(() => ThnPose.LookAt(from, Vector3.Zero, up)).Message);
        Assert.Equal(ThnPose.SamePointProblem, ThnPose.LookAtProblem(from, from, Vector3.UnitY));
        Assert.Null(ThnPose.LookAtProblem(from, Vector3.Zero, Vector3.UnitZ));
    }

    /// <summary>Checks that two points are within 1 mm.</summary>
    internal static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-3f, $"Expected {expected}, got {actual}.");
}
