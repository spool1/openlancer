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
/// The zone of a new hole of nebulae and asteroid fields (see <see cref="VolumePlans.CutHole"/>): a zone of the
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
/// The plan of a command of the nebulae and the asteroid fields (see <see cref="VolumePlans"/>). The command makes a
/// new nebula or asteroid field, gives one its own file, or deletes a file that no item uses. It also cuts, changes
/// and removes holes, and sets the nav map look of a zone. The plan tells what the command adds, changes and warns
/// about, and it names the files.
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

    /// <summary>The install paths of the nebula files and the asteroid field files whose sections the command changes,
    /// for example the files that get a new hole.</summary>
    public IReadOnlyList<string> ChangedFiles { get; internal set; } = [];

    /// <summary>The install paths of the new whole files of the active mod.</summary>
    public IReadOnlyList<string> NewFiles { get; internal set; } = [];

    /// <summary>The install paths of the files that the command deletes.</summary>
    public IReadOnlyList<string> RemovedFiles { get; internal set; } = [];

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
