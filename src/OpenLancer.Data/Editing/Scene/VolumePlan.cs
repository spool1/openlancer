using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using OpenLancer.Data.Editing.Commands;
using UniverseSchema = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>The kind of a nebula or an asteroid field: the section type of its system file.</summary>
public enum VolumeKind
{
    /// <summary>A <c>[Nebula]</c> section.</summary>
    Nebula,

    /// <summary>An <c>[Asteroids]</c> section.</summary>
    AsteroidField,
}

/// <summary>How a new or copied nebula or asteroid field gets its file.</summary>
public enum VolumeFileMode
{
    /// <summary>The item uses the file of its template or of its original, as Unity renderers share a material. A
    /// later change of the file changes each item that uses it.</summary>
    Share,

    /// <summary>The item gets a new whole file of the active mod with the sections of the file of its template or of
    /// its original.</summary>
    Copy,
}

/// <summary>
/// The zone of a new nebula or asteroid field (see <see cref="VolumePlans.Create"/>): a zone of the system, or a new
/// zone. A new zone gets the shape, the size and the other keys of the zone of the template, unless the request gives
/// them.
/// </summary>
/// <param name="Existing">A zone of the system to hold the item, or null for a new zone. With a zone of the system,
/// only <paramref name="Name"/> and <paramref name="Info"/> apply of the other members.</param>
/// <param name="Position">The center of a new zone in meters. A new zone needs it.</param>
/// <param name="Shape">The shape of a new zone, or null for the shape of the zone of the template.</param>
/// <param name="Size">The values of the size line of a new zone in their order, or null. Without them, the zone gets
/// the size of the zone of the template. A zone of another shape gets the size that holds the extent of the zone of the
/// template.</param>
/// <param name="Rotation">The rotation of a new zone in degrees about X, Y and Z, or null for no rotation.</param>
/// <param name="Nickname">The nickname of a new zone, or null for the next free nickname.</param>
/// <param name="Name">The name of the zone, or null to keep the name.</param>
/// <param name="Info">The infocard of the zone as plain text, or null to keep the infocard.</param>
public sealed record VolumeZone(
    SectionRef? Existing = null,
    Vector3? Position = null,
    UniverseSchema.ZoneShape? Shape = null,
    IReadOnlyList<float>? Size = null,
    Vector3? Rotation = null,
    string? Nickname = null,
    string? Name = null,
    string? Info = null);

/// <summary>
/// The zone of a new hole of nebulae and asteroid fields (see <see cref="VolumePlans.CutHole"/>). It is a zone of the
/// system, a new zone around an object, or a new zone at a position. Give one of the three places.
/// </summary>
/// <param name="Existing">A zone of the system to use as the hole, or null for a new zone. With a zone of the system,
/// give no other member.</param>
/// <param name="Around">An object of the system. The new zone has its center at the object. Without a size, the zone
/// is a sphere with the radius of the rule data (3000 m).</param>
/// <param name="Position">The center of the new zone in meters. A new zone without <paramref name="Around"/> needs it
/// and a size.</param>
/// <param name="Shape">The shape of the new zone, or null for a sphere. A hole of a nebula must be a sphere.</param>
/// <param name="Size">The values of the size line of the new zone in their order, or null.</param>
/// <param name="Rotation">The rotation of the new zone in degrees about X, Y and Z, or null for no rotation.</param>
/// <param name="Nickname">The nickname of the new zone, or null for the next free nickname.</param>
public sealed record HoleZone(
    SectionRef? Existing = null,
    SectionRef? Around = null,
    Vector3? Position = null,
    UniverseSchema.ZoneShape? Shape = null,
    IReadOnlyList<float>? Size = null,
    Vector3? Rotation = null,
    string? Nickname = null);

/// <summary>A value of a hole of a nebula or an asteroid field: one line of the hole in <c>[Exclusion Zones]</c>.
/// The first five values are for a nebula, the other four for an asteroid field.</summary>
public enum HoleValue
{
    /// <summary>The fog distance in meters in the hole (<c>fog_far</c>).</summary>
    FogFar,

    /// <summary>The model of the wall at the edge of the hole (<c>zone_shell</c>).</summary>
    Wall,

    /// <summary>The size of the wall, as a share of the size of the hole (<c>shell_scalar</c>).</summary>
    WallScale,

    /// <summary>The highest opacity of the wall, from 0 to 1 (<c>max_alpha</c>).</summary>
    WallOpacity,

    /// <summary>The color of the wall, from 0 to 255 for red, green and blue (<c>exclusion_tint</c>).</summary>
    WallTint,

    /// <summary>True for no far asteroids in the hole (<c>exclude_billboards</c>).</summary>
    RemoveBillboards,

    /// <summary>True for no moving asteroids in the hole (<c>exclude_dynamic_asteroids</c>).</summary>
    RemoveDynamicAsteroids,

    /// <summary>The share of empty cubes in the hole, from 0 to 1 (<c>empty_cube_frequency</c>).</summary>
    EmptyCubes,

    /// <summary>The number of far asteroids in the hole (<c>billboard_count</c>).</summary>
    BillboardCount,
}

/// <summary>
/// The values of a hole of a nebula or an asteroid field (see <see cref="HoleValue"/>). A null member keeps the line
/// of a hole, and gives no line to a new hole. Then the game uses its default.
/// </summary>
public sealed record HoleValues(
    float? FogFar = null,
    string? Wall = null,
    float? WallScale = null,
    float? WallOpacity = null,
    Vector3? WallTint = null,
    bool? RemoveBillboards = null,
    bool? RemoveDynamicAsteroids = null,
    float? EmptyCubes = null,
    int? BillboardCount = null)
{
    /// <summary>The values without a value.</summary>
    public static readonly HoleValues None = new();

    /// <summary>The value text of each member with a value, in the order of <see cref="HoleValue"/>.</summary>
    internal IEnumerable<(HoleValue Value, string Text)> Given()
    {
        static string Number(float value) => ScenePlans.NumbersText([value]);
        static string Flag(bool value) => value ? "1" : "0";
        if (FogFar is { } fogFar)
            yield return (HoleValue.FogFar, Number(fogFar));
        if (Wall is { } wall)
            yield return (HoleValue.Wall, wall.Trim());
        if (WallScale is { } scale)
            yield return (HoleValue.WallScale, Number(scale));
        if (WallOpacity is { } opacity)
            yield return (HoleValue.WallOpacity, Number(opacity));
        if (WallTint is { } tint)
            yield return (HoleValue.WallTint, ScenePlans.NumbersText([tint.X, tint.Y, tint.Z]));
        if (RemoveBillboards is { } billboards)
            yield return (HoleValue.RemoveBillboards, Flag(billboards));
        if (RemoveDynamicAsteroids is { } moving)
            yield return (HoleValue.RemoveDynamicAsteroids, Flag(moving));
        if (EmptyCubes is { } empty)
            yield return (HoleValue.EmptyCubes, Number(empty));
        if (BillboardCount is { } count)
            yield return (HoleValue.BillboardCount, count.ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// A change of one section of the file of a nebula or an asteroid field (see <see cref="VolumePlans.SetSection"/>). The
/// change sets keys of the section, adds the section when the file does not have it, or removes the section.
/// </summary>
/// <param name="Section">The id of the section, for example <c>fog</c>. The ids of each kind are in
/// <see cref="VolumePlans.SectionIds"/>.</param>
public sealed record VolumeSectionEdit(string Section)
{
    /// <summary>The section when the file has two sections of the type, from 0. Only a whole file of the active mod can
    /// have two sections of one type that a change can find.</summary>
    public int Index { get; init; }

    /// <summary>True to remove the section. A remove takes no values, shapes or files.</summary>
    public bool Remove { get; init; }

    /// <summary>The new values by key, as the text of one line with the values separated by ", ", for example
    /// <c>200, 40, 10</c>. A null text removes the key.</summary>
    public IReadOnlyList<KeyValuePair<string, string?>> Values { get; init; } = [];

    /// <summary>The shapes of the outer cloud or of the inner clouds, in order, or null to keep them. An empty list
    /// removes the shapes. The change writes one shape line for each row, and one weights line.</summary>
    public IReadOnlyList<ShapeRow>? Shapes { get; init; }

    /// <summary>The shape files of the texture panels, in order, or null to keep them. An empty list removes the
    /// files.</summary>
    public IReadOnlyList<string>? Files { get; init; }

    /// <summary>True when a new fog color also sets the nav map color of the zone of the item. The default is
    /// true.</summary>
    public bool MapColor { get; init; } = true;
}

/// <summary>A shape of the outer cloud or of the inner clouds of a nebula, with its weight.</summary>
/// <param name="Shape">A shape of the shape files of the file.</param>
/// <param name="Weight">How often the shape shows, from 0. A larger weight shows the shape more often. The retail
/// files give each shape the weight 1.</param>
public sealed record ShapeRow(string Shape, int Weight = 1);

/// <summary>What a cube asteroid does when the player hits it: the last value of its line in <c>[Cube]</c>.</summary>
public enum CubeAsteroidKind
{
    /// <summary>A plain asteroid. The line has no last value.</summary>
    Rock,

    /// <summary>A mine. Each retail line of a mine archetype has this kind.</summary>
    Mine,

    /// <summary>An asteroid that destroys the ship of the player.</summary>
    InstantKill,
}

/// <summary>An asteroid in each cube of an asteroid field: one <c>asteroid</c> line of <c>[Cube]</c>.</summary>
/// <param name="Asteroid">An asteroid or a mine archetype.</param>
/// <param name="Position">The position in the cube. Each value is a share of half the cube size, from -1 to 1. The
/// games clamp a larger value.</param>
/// <param name="Rotation">The rotation in degrees about X, Y and Z.</param>
public sealed record CubeRow(string Asteroid, Vector3 Position, Vector3 Rotation,
    CubeAsteroidKind Kind = CubeAsteroidKind.Rock);

/// <summary>The small moving asteroids near the player: one <c>[DynamicAsteroids]</c> section. Only these asteroids
/// drop mining loot.</summary>
/// <param name="Asteroid">A moving asteroid archetype.</param>
/// <param name="Count">The number of moving asteroids near the player.</param>
public sealed record MovingRow(string Asteroid, int Count)
{
    /// <summary>The distance in meters from the player in which they appear, or null for no line.</summary>
    public int? PlacementRadius { get; init; }

    /// <summary>The distance in meters from the player at which they start, or null for no line. Only OpenLancer Play
    /// reads it.</summary>
    public int? PlacementOffset { get; init; }

    /// <summary>The highest speed in meters a second, or null for no line.</summary>
    public float? MaxVelocity { get; init; }

    /// <summary>The highest spin, or null for no line.</summary>
    public float? MaxAngularVelocity { get; init; }

    /// <summary>Three multipliers for the red, green and blue of the asteroids, or null for no line.</summary>
    public Vector3? ColorShift { get; init; }
}

/// <summary>
/// The mining loot of an asteroid field or of a zone of it: one <c>[LootableZone]</c> section. A hit of a shot of the
/// player on a moving asteroid drops the loot with the chance 1 in <paramref name="Difficulty"/>.
/// </summary>
/// <param name="Zone">A zone of the system of the field, or null for the loot of the whole field.</param>
/// <param name="Commodity">The commodity that a hit drops.</param>
/// <param name="Container">The loot crate that holds the commodity.</param>
/// <param name="Count">The least and the most units of one drop, from 1, or null for one unit.</param>
/// <param name="Difficulty">The chance of a drop for each hit is 1 in this value, from 1 to 100, or null for 1.</param>
public sealed record LootRow(SectionRef? Zone, string Commodity, string Container, (int Least, int Most)? Count = null,
    int? Difficulty = null);

/// <summary>
/// The plan of a command of the nebulae and the asteroid fields (see <see cref="VolumePlans"/>). The command makes a
/// new nebula or asteroid field, gives one its own file, or deletes a file that no item uses. It also cuts, changes
/// and removes holes, and sets the nav map look of a zone. It changes the sections, the asteroids and the mining loot
/// of a file. The plan gives what the command adds, changes and warns about, and it names the files.
/// </summary>
/// <remarks>A plan reads W when it is made. Its command runs only while W and the text are as the plan read them, so
/// make the plan and run it at once.</remarks>
public sealed class VolumePlan : EditPlan
{
    internal VolumePlan(string label) : base(label)
    {
    }

    /// <summary>The <c>[Nebula]</c> or <c>[Asteroids]</c> section that the plan adds or changes, or null when the plan
    /// changes no single item.</summary>
    public SectionRef? Volume { get; internal set; }

    /// <summary>The zone of the item: a new zone, or the zone of the system that holds the new item. For a hole, the
    /// zone of the hole. For a new nav map look, the zone that gets it. Null when the plan makes no item.</summary>
    public SectionRef? Zone { get; internal set; }

    /// <summary>The install path of the file of the item after the command, or of the file that a delete removes. Null
    /// when the plan refuses, or when it changes no single item.</summary>
    public string? File { get; internal set; }

    /// <summary>The install paths of the nebula files and the asteroid field files whose sections the command changes.
    /// An example is a file that gets a new hole.</summary>
    public IReadOnlyList<string> ChangedFiles { get; internal set; } = [];

    /// <summary>The install paths of the new whole files of the active mod.</summary>
    public IReadOnlyList<string> NewFiles { get; internal set; } = [];

    /// <summary>The install paths of the files that the command deletes.</summary>
    public IReadOnlyList<string> RemovedFiles { get; internal set; } = [];

    /// <summary>The keys that the command writes with a value of the rule data (see <see cref="VolumeKey.NewValue"/>).
    /// OpenLancer Play needs them, and the request does not give them.</summary>
    public IReadOnlyList<string> DefaultsWritten { get; internal set; } = [];

    /// <summary>Gives the plan a refusal, so it cannot run.</summary>
    /// <param name="detail">The detail code of the error of the refusal, or null for
    /// <see cref="EditPlan.PlanRefused"/>.</param>
    internal VolumePlan Refuse(string path, string message, SectionRef? target = null, string? detail = null)
    {
        Command = null;
        Refusals = [Diagnostic.Error(path, message) with { Target = target, Rule = detail }];
        return this;
    }
}
