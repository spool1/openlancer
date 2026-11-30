using System.Collections.Generic;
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
/// The plan of a command of the nebulae and the asteroid fields (see <see cref="VolumePlans"/>). The command makes a
/// new nebula or asteroid field, gives one its own file, or deletes a file that no item uses. The plan tells what the
/// command adds, changes and warns about, and it names the files.
/// </summary>
/// <remarks>A plan reads W when it is made. Its command runs only while W and the text are as the plan read them, so
/// make the plan and run it at once.</remarks>
public sealed class VolumePlan : EditPlan
{
    internal VolumePlan(string label) : base(label)
    {
    }

    /// <summary>The <c>[Nebula]</c> or <c>[Asteroids]</c> section that the plan adds or changes, or null.</summary>
    public SectionRef? Volume { get; internal set; }

    /// <summary>The zone of the item: a new zone, or the zone of the system that holds the new item. Null when the plan
    /// makes no item.</summary>
    public SectionRef? Zone { get; internal set; }

    /// <summary>The install path of the file of the item after the command, or of the file that a delete removes. Null
    /// when the plan refuses.</summary>
    public string? File { get; internal set; }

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
