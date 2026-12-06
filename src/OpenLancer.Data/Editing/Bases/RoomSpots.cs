using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Editing.Bases;

/// <summary>
/// The spots of a room: the places where a base scene can put a character. A spot is the name of a MARKER or a CAMERA
/// entity of the set script of the room file (<c>[Room_Info] set_script</c>), and the first part of the name before a
/// <c>/</c> is <c>zs</c> or <c>zg</c> without letter case, for example <c>Zg/NPC/mFloor2/01/A/Stand</c>. The retail
/// games make a character place only from such an entity. They keep a <c>[Reserve]</c> spot of a base scene only when
/// the room has it. The OpenLancer engine finds a spot as an object of the room scene, without letter case.
/// </summary>
/// <remarks>The helper reads W of the room file and of the set script, so an unsaved edit counts. The session opens the
/// set script at the first use and keeps it.</remarks>
internal static class RoomSpots
{
    /// <summary>The <c>set_script</c> value of the <c>[Room_Info]</c> of a room file in W, or null.</summary>
    internal static string? SetScriptValue(EditSession session, string roomFile) =>
        session.WorkingSections(roomFile)?.FirstOrDefault(s => SceneSections.Is(s.Name, "Room_Info")) is { } info
            ? BaseTemplate.Last(info, "set_script")
            : null;

    /// <summary>The install path of the set script of a room file in W, or null when the room file names no set
    /// script.</summary>
    internal static string? SetScriptOf(EditSession session, string roomFile) =>
        SetScriptValue(session, roomFile) is { } value ? ThnReferences.PathOf(value) : null;

    /// <summary>
    /// The spots of a set script: the names of its spot entities in W (see <see cref="RoomSpots"/>), in file order, each
    /// one time without letter case. Null when the path is null, or when the session cannot read the script.
    /// </summary>
    internal static IReadOnlyList<string>? Of(EditSession session, string? setScript) =>
        Places(session, setScript)?.Select(s => s.Name).ToList();

    /// <summary>
    /// The spots of a set script with their places, in the order of <see cref="Of"/>. The place of a spot is the start
    /// pose of the first entity with its name. Null when the path is null, or when the session cannot read the script.
    /// </summary>
    internal static IReadOnlyList<RoomSpot>? Places(EditSession session, string? setScript) =>
        setScript != null && session.Cutscene(setScript) is { } script
            ? script.Entities
                .Where(e => ThnSchema.TypeOf(ThnElementKind.Entity, e.Table, session.ThnSymbols) is "MARKER" or "CAMERA")
                .Select(e => (Name: ThnScriptModel.NameOf(e.Table), e.Table))
                .Where(e => e.Name != null && IsSpotName(e.Name))
                .DistinctBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .Select(e => Spot(e.Name!, ThnPose.StartPose(e.Table)))
                .ToList()
            : null;

    private static RoomSpot Spot(string name, ThnPoseValue pose) => new(name, pose.Position, pose.Rotation);

    /// <summary>True when the first part of a name before a <c>/</c> is <c>zs</c> or <c>zg</c>, without letter case.
    /// The retail games skip an empty part.</summary>
    private static bool IsSpotName(string name) =>
        name.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { } prefix &&
        (prefix.Equals("zs", StringComparison.OrdinalIgnoreCase) || prefix.Equals("zg", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// A spot of a room with its place in the room. A cutscene of a base scene moves each character with its
/// <c>DEFORMABLE</c> entity, in the retail games and in OpenLancer Play. So the entity of a character must stand at the
/// place of its spot, and a camera of the cutscene must look at it.
/// </summary>
/// <param name="Name">The name of the spot entity of the set script.</param>
/// <param name="Position">The position of the spot in the room, in meters.</param>
/// <param name="Rotation">The rotation of the spot. A character at the spot faces its front, -Z of this rotation, as the
/// close-up cameras of the retail set scripts show.</param>
internal sealed record RoomSpot(string Name, Vector3 Position, Quaternion Rotation)
{
    /// <summary>The distance of <see cref="CameraPosition"/> in front of the spot, in meters. With the field of view
    /// of a new camera, the view shows the character from the head to the waist.</summary>
    internal const float CameraDistance = 2.5f;

    /// <summary>The height of <see cref="CameraPosition"/> above the spot, in meters: about the chest of a character.
    /// </summary>
    internal const float CameraHeight = 1.5f;

    /// <summary>The position of a camera that looks at a character at the spot: in front of the character, with
    /// <see cref="CameraRotation"/>.</summary>
    internal Vector3 CameraPosition =>
        Position + Vector3.Transform(new Vector3(0, 0, -CameraDistance), Rotation) + new Vector3(0, CameraHeight, 0);

    /// <summary>The rotation of the camera at <see cref="CameraPosition"/>: the rotation of the spot after a half turn
    /// about Y. A camera looks along its -Z, so it looks back at the character.</summary>
    internal Quaternion CameraRotation => Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI),
        Rotation);
}
