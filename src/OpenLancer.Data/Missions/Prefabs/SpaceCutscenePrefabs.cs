namespace OpenLancer.Data.Missions.Prefabs;

/// <summary>
/// The built-in prefabs that play a space cutscene: "Play space cutscene" and "Play space cutscene with lines". Their
/// core trigger has the <c>Act_CallThorn</c> line, and their member with the role <c>revert</c> gives the camera back.
/// </summary>
public static class SpaceCutscenePrefabs
{
    /// <summary>The id of "Play space cutscene": the cutscene and the trigger that gives the camera back.</summary>
    public const string Plain = "spaceCutscene";

    /// <summary>The id of "Play space cutscene with lines": also a conversation of comm lines during the
    /// cutscene.</summary>
    public const string WithLines = "spaceCutsceneDialog";

    /// <summary>True when a prefab id is the id of a built-in prefab that plays a space cutscene.</summary>
    public static bool Is(string? id) => id is Plain or WithLines;
}
