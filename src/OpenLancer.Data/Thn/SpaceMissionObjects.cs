using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;

namespace OpenLancer.Data.Thn;

/// <summary>The kind of a mission object of a space cutscene (see <see cref="SpaceMissionObjects"/>).</summary>
public enum SpaceMissionObjectKind
{
    /// <summary>A <c>[MsnShip]</c> that no formation lists.</summary>
    Ship,

    /// <summary>A <c>[MsnShip]</c> that a <c>[MsnFormation]</c> lists.</summary>
    FormationMember,

    /// <summary>A <c>[MsnFormation]</c>.</summary>
    Formation,

    /// <summary>A <c>[MsnSolar]</c>.</summary>
    Solar,
}

/// <summary>A <c>[MsnShip]</c>, <c>[MsnSolar]</c> or <c>[MsnFormation]</c> of a mission, with the facts that a space
/// cutscene needs (see <see cref="SpaceMissionObjects"/>).</summary>
/// <param name="Nickname">The nickname, as the mission file spells it.</param>
/// <param name="Ref">The canonical <c>sec:</c> reference of the section (see <see cref="ItemRefs.Canonical"/>).</param>
/// <param name="Kind">The kind of the object.</param>
/// <param name="Archetype">The archetype of a solar, the ship archetype of the ship build of a ship, else null.</param>
/// <param name="Start">The start pose, or null when no rule finds it (see <see cref="SpaceScenes.StartOf"/>).</param>
/// <param name="StartRule">The rule that gave the start pose, or null.</param>
/// <param name="Moves">True for a ship or a formation that a mission line gives an order list.</param>
/// <param name="Voice">The voice of the object as a speaker of the mission, or null.</param>
public sealed record SpaceMissionObject(string Nickname, string Ref, SpaceMissionObjectKind Kind, string? Archetype,
    SpacePose? Start, SpaceStartRule? StartRule, bool Moves, string? Voice);

/// <summary>
/// The mission objects of a mission file of W in a system, with the trigger of a mission line. The tool
/// <c>get_space_context</c> and the stand-ins of a space cutscene read these facts (sections E.4 and E.8 of the space
/// cutscene design). The facts read W, so an unsaved mission line and an unsaved object count at once. The start rules are the
/// rules of <see cref="SpaceScenes"/>, and the voices are the speaker voices of the mission. A mission file that is
/// not a script of the edit view has no objects. Read the facts again after each change of W.
/// </summary>
public sealed class SpaceMissionObjects
{
    private static readonly MissionSectionKind[] ObjectKinds =
        [MissionSectionKind.Ship, MissionSectionKind.Formation, MissionSectionKind.Solar];

    private readonly EditSession session;
    private readonly string mission;
    private readonly string? system;
    private readonly string? trigger;
    private readonly MissionAnalysis? analysis;
    private HashSet<string>? ordered;

    /// <param name="session">The edit session that gives W.</param>
    /// <param name="mission">The install path of the mission file.</param>
    /// <param name="system">The system of the objects, or null for no objects.</param>
    /// <param name="trigger">The nickname of the trigger of the mission line, or null. It gives the start rules that read
    /// a trigger (see <see cref="SpaceScenes.StartOf"/>).</param>
    public SpaceMissionObjects(EditSession session, string mission, string? system, string? trigger)
    {
        this.session = session;
        this.mission = mission;
        this.system = system;
        this.trigger = trigger;
        analysis = session.Missions.AnalysisOf(mission);
    }

    /// <summary>The mission objects of a space use: the mission file, the system and the trigger of its line.</summary>
    public static SpaceMissionObjects Of(EditSession session, SpaceUse use) =>
        new(session, VfsPath.Normalize(use.Line.File) ?? use.Line.File, use.System,
            use.Trigger.Length > 0 ? use.Trigger : null);

    /// <summary>The <c>[MsnShip]</c>, <c>[MsnSolar]</c> and <c>[MsnFormation]</c> sections of the mission in the
    /// system, in file order. A ship of a formation without its own system has the system of the formation. Empty
    /// without a system.</summary>
    public IReadOnlyList<SpaceMissionObject> InSystem()
    {
        if (analysis is not { Index: var index } || system == null)
            return [];
        return analysis.Document.Sections
            .Where(s => ObjectKinds.Contains(s.Kind) && s.Nickname is { } nickname &&
                        ReferenceEquals(index.Item(s.Kind, nickname), s) && MissionIndex.Is(SystemOf(s), system))
            .Select(Fact)
            .ToList();
    }

    /// <summary>The mission object of a nickname in any system, or null when the mission has no ship, formation or
    /// solar of that nickname.</summary>
    public SpaceMissionObject? Find(string name) => analysis == null
        ? null
        : ObjectKinds.Select(k => analysis.Index.Item(k, name)).FirstOrDefault(s => s != null) is { } item
            ? Fact(item)
            : null;

    /// <summary>The start pose of an object of the mission, a system object or <c>Player</c>. The rules of
    /// <see cref="SpaceScenes.StartOf"/> find it with the system and the trigger of the facts. Null when no rule finds
    /// it.</summary>
    public SpaceStart? StartOf(string name) => session.SpaceScenes.StartOf(mission, name, system, trigger);

    /// <summary>The voice of a speaker of the mission, as the game finds it (see <see cref="Audio.VoiceIndex.SpeakerVoice"/>),
    /// or null. The speaker can be a mission object, a system object or <c>Player</c>.</summary>
    public string? Voice(string name) =>
        analysis != null ? session.Voices.SpeakerVoice(analysis.Document, name) : null;

    private SpaceMissionObject Fact(MissionSection item)
    {
        var nickname = item.Nickname!;
        var start = StartOf(nickname);
        return new SpaceMissionObject(nickname, ItemRefs.Canonical(session, item.Ref), KindOf(item), Archetype(item),
            start?.Pose, start?.Rule, Moves(item), Voice(nickname));
    }

    private SpaceMissionObjectKind KindOf(MissionSection item) => item.Kind switch
    {
        MissionSectionKind.Ship => analysis!.Index.TakenShips.ContainsKey(item.Nickname!.Trim())
            ? SpaceMissionObjectKind.FormationMember
            : SpaceMissionObjectKind.Ship,
        MissionSectionKind.Formation => SpaceMissionObjectKind.Formation,
        _ => SpaceMissionObjectKind.Solar,
    };

    /// <summary>The system of a mission object (see <see cref="MissionIndex.SystemOf"/>). A ship of a formation without
    /// its own system has the system of the formation.</summary>
    private string? SystemOf(MissionSection item)
    {
        var index = analysis!.Index;
        return index.SystemOf(item) ??
               (item.Kind == MissionSectionKind.Ship &&
                index.TakenShips.TryGetValue(item.Nickname!.Trim(), out var formation)
                   ? index.SystemOf(formation)
                   : null);
    }

    /// <summary>True for a ship that a mission line gives an order list (<c>Act_GiveObjList</c>). The line names the
    /// ship by its nickname or by one of its labels. Also true for a formation with such a ship or with such a line of
    /// its own.</summary>
    private bool Moves(MissionSection item)
    {
        var index = analysis!.Index;
        ordered ??= index.Triggers.Where(t => !t.IsDuplicate).SelectMany(t => t.ActionsOf("Act_GiveObjList"))
            .Select(l => l.Value(0)?.Trim()).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Ordered(MissionSection s) => ordered.Contains(s.Nickname?.Trim() ?? "") ||
                                          ordered.Any(n => index.Labels.TryGetValue(n, out var members) &&
                                                           members.Contains(s));
        return item.Kind switch
        {
            MissionSectionKind.Ship => Ordered(item),
            MissionSectionKind.Formation => Ordered(item) || item.Section
                .Where(e => MissionIndex.Is(e.Name, "ship") && e.Count > 0)
                .Any(e => index.Item(MissionSectionKind.Ship, MissionIndex.Text(e[0])) is { } ship && Ordered(ship)),
            _ => false,
        };
    }

    /// <summary>The archetype of a solar, or the ship archetype of the ship build that the <c>[NPC]</c> of a ship names.
    /// Null for a formation, and when W has no such build.</summary>
    private string? Archetype(MissionSection item)
    {
        var index = analysis!.Index;
        if (item.Kind == MissionSectionKind.Solar)
            return Value(item, "archetype");
        if (item.Kind != MissionSectionKind.Ship || MissionCompleteness.NpcOf(index, item) is not { } npc ||
            Value(npc, "npc_ship_arch") is not { } build ||
            session.Lists.List("npc_ship_arch")?.Find(build)?.Section is not { } section ||
            session.Get(section) is not { } view)
            return null;
        return SceneSections.Last(view, "ship_archetype");
    }

    private static string? Value(MissionSection section, string key) =>
        section.Section.FirstOrDefault(e => MissionIndex.Is(e.Name, key) && e.Count > 0) is { } entry
            ? MissionIndex.Text(entry[0])
            : null;
}
