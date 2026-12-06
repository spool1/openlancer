using System;
using System.Collections.Generic;
using System.Linq;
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
        setScript != null && session.Cutscene(setScript) is { } script
            ? script.Entities
                .Where(e => ThnSchema.TypeOf(ThnElementKind.Entity, e.Table, session.ThnSymbols) is "MARKER" or "CAMERA")
                .Select(e => ThnScriptModel.NameOf(e.Table)).OfType<string>()
                .Where(IsSpotName)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : null;

    /// <summary>True when the first part of a name before a <c>/</c> is <c>zs</c> or <c>zg</c>, without letter case.
    /// The retail games skip an empty part.</summary>
    private static bool IsSpotName(string name) =>
        name.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { } prefix &&
        (prefix.Equals("zs", StringComparison.OrdinalIgnoreCase) || prefix.Equals("zg", StringComparison.OrdinalIgnoreCase));
}
