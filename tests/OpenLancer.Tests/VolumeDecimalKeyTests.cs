using System;
using OpenLancer.Data.Editing;
using OpenLancer.Studio.Commands;
using Xunit;
using SchemaField = LibreLancer.Data.Schema.Universe.AsteroidField;
using SchemaNebula = LibreLancer.Data.Schema.Universe.Nebula;

namespace OpenLancer.Tests;

/// <summary>
/// The keys of the volume files that the engine reads as decimal values, as retail does (OL-0085 and OL-0087). The
/// schema catalog reads the type of a key from the engine, so the Inspector row and <c>set_fields</c> take a decimal
/// value for these keys. Before, the type was an integer, and the edit refused 0.2.
/// </summary>
public sealed class VolumeDecimalKeyTests
{
    public static TheoryData<Type, string, string> DecimalKeys => new()
    {
        { typeof(SchemaNebula), "Exterior", "bit_radius_random_variation" },
        { typeof(SchemaField), "DynamicAsteroids", "max_velocity" },
        { typeof(SchemaField), "DynamicAsteroids", "max_angular_velocity" },
    };

    [Theory]
    [MemberData(nameof(DecimalKeys))]
    public void TheSchemaTypeOfTheKeyIsAFloat(Type file, string section, string key)
    {
        Assert.Equal(typeof(float), Key(file, section, key).ClrType);
    }

    /// <summary>The Inspector field and <c>set_fields</c> check a value with <see cref="FieldEdit.Parse"/>.</summary>
    [Theory]
    [MemberData(nameof(DecimalKeys))]
    public void AnEditOfTheKeyTakesADecimalValue(Type file, string section, string key)
    {
        var parse = FieldEdit.Parse(Key(file, section, key), "0.2");

        Assert.Null(parse.Error);
        Assert.Equal(["0.2"], parse.Lines);
    }

    private static KeySchema Key(Type file, string section, string key) =>
        SchemaCatalog.Section(file, section)?.Key(key) ?? throw new InvalidOperationException($"{section} {key}");
}
