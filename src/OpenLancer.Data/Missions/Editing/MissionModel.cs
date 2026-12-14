using System.Collections.Generic;
using OpenLancer.Data.Editing;

namespace OpenLancer.Data.Missions.Editing;

/// <summary>
/// The current model of one mission script (section 4.4 of the M6b design): W, the index, the problems with their
/// origins, the prefab instances, the acts, the graph file and the version. The model never changes. A new state of W
/// gives a new model.
/// </summary>
/// <param name="Script">The install path of the script, in normal form.</param>
/// <param name="Version">The script version (section 4.2 of the M6b design).</param>
/// <param name="Analysis">The analysis of W of the script.</param>
public sealed record MissionModel(string Script, long Version, MissionAnalysis Analysis)
{
    /// <summary>The document of W.</summary>
    public MissionDocument Document => Analysis.Document;

    /// <summary>The index of W.</summary>
    public MissionIndex Index => Analysis.Index;

    /// <summary>The problems of W with their origins and severities.</summary>
    public IReadOnlyList<Diagnostic> Problems => Analysis.Problems;

    /// <summary>The behavior prefab instances that the matcher finds.</summary>
    public MissionPrefabResult? Prefabs => Analysis.Prefabs;

    /// <summary>The acts of the script: the acts of the graph file after the first act edit, else the proposed acts
    /// (decision D679).</summary>
    public MissionActs? Acts => Graph.Acts.Count > 0 ? MissionActs.FromFile(Index, Graph.Acts) : Analysis.Acts;

    /// <summary>The text of the graph file of the script in the active mod (section 6.8 of the M6b design), or null
    /// when the mod has none.</summary>
    public string? GraphFile { get; init; }

    /// <summary>The records of the graph file: the node places, the acts and the other records.</summary>
    public OpenLancer.Data.Missions.GraphFile Graph { get; init; } = OpenLancer.Data.Missions.GraphFile.Empty;

    /// <summary>Why the editor cannot change the script, or null.</summary>
    public string? ReadOnlyReason { get; init; }
}

/// <summary>
/// Gives the mission editor the names of the game data that the checks need: the world, the base view, the ledger of
/// the saved files, the coverage and the check options (section 4.4 of the M6b design). The editor gives the world of
/// the last snapshot. A test gives a fixed world.
/// </summary>
public interface IMissionWorldSource
{
    /// <summary>The inputs of an analysis now, without an overlay. The source gives the same instance until the names
    /// change, so the model cache can keep its models.</summary>
    MissionInputs Inputs();
}

/// <summary>
/// The world source of an edit session: the snapshot of the session (see <see cref="EditSession.MissionInputs"/>). A
/// new snapshot comes when the edit view changes, for example after a save, and when W of a file outside the mission
/// scripts changes, for example a new ship build, a renamed object or a link of a mission list (section 7 of the M6b
/// design). It also comes when W adds or deletes a script, because a link names its script. It also comes when
/// the facts of a cutscene that a mission line plays in space change, for example after an edit of the script (see
/// <see cref="EditSession.MissionCutsceneFacts"/>).
/// </summary>
internal sealed class SessionMissionWorld(EditSession session) : IMissionWorldSource
{
    private (object View, long World, object Cutscenes, IEngineCoverage Coverage, MissionInputs Inputs)? last;

    /// <summary>The OpenLancer marks of the checks. The editor gives the marks of the engine.</summary>
    public IEngineCoverage Coverage { get; set; } = FullCoverage.Instance;

    public MissionInputs Inputs()
    {
        // The facts come last, so a new snapshot reads the names of the game data while the scan of the cutscene lines
        // runs (see EditSession.StartEditViewScan).
        if (last is var (view, world, cutscenes, coverage, inputs) && ReferenceEquals(view, session.EditView) &&
            world == session.WorldRevision && ReferenceEquals(coverage, Coverage) &&
            ReferenceEquals(cutscenes, session.MissionCutsceneFacts))
            return inputs;
        var made = session.MissionWorldInputs(Coverage);
        // The same instance as in the snapshot: the session keeps the facts for its cache revision.
        last = (session.EditView, session.WorldRevision, session.MissionCutsceneFacts, Coverage, made);
        return made;
    }
}
