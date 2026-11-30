using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.GameData.World;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>Compares two built volumes value by value. The zones of the scene compare by reference, because the
/// builder must find the zone objects of the scene.</summary>
internal static class VolumeAssert
{
    public static void Same(object? expected, object? actual, string path = "item")
    {
        if (expected == null || actual == null)
        {
            Assert.True(expected == null && actual == null, $"{path}: {expected ?? "null"} and {actual ?? "null"}");
            return;
        }
        Assert.Equal(expected.GetType(), actual.GetType());
        switch (expected)
        {
            case Zone:
            case NicknameItem:
            case ResolvedTexturePanels:
                // The game data object keeps one object for each zone, item and shape file.
                Assert.True(ReferenceEquals(expected, actual), path);
                return;
            case string or ValueType:
                Assert.True(Equals(expected, actual), $"{path}: {expected} and {actual}");
                return;
            case AsteroidCubeRotation rotation:
                Assert.True(rotation.Equals(actual), path);
                return;
            case ResolvedModel model:
                var other = (ResolvedModel)actual;
                Assert.Equal((model.ModelFile, model.SourcePath), (other.ModelFile, other.SourcePath));
                Assert.Equal(model.LibraryFiles ?? [], other.LibraryFiles ?? []);
                return;
            case WeightedRandomCollection<string>:
                foreach (var field in Private(expected.GetType()))
                    Same(field.GetValue(expected), field.GetValue(actual), $"{path}.{field.Name}");
                return;
            case IList list:
                var actualList = (IList)actual;
                Assert.True(list.Count == actualList.Count, $"{path}: {list.Count} and {actualList.Count} entries");
                for (var i = 0; i < list.Count; i++)
                    Same(list[i], actualList[i], $"{path}[{i}]");
                return;
            default:
                foreach (var field in expected.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                    Same(field.GetValue(expected), field.GetValue(actual), $"{path}.{field.Name}");
                return;
        }
    }

    private static IEnumerable<FieldInfo> Private(Type type) =>
        type.GetFields(BindingFlags.NonPublic | BindingFlags.Instance);
}
