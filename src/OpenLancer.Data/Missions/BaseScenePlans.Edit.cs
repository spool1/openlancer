using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Missions;

public static partial class BaseScenePlans
{
    /// <summary>What a mission line that names a base scene file that goes does in the game, by the key of the
    /// line.</summary>
    private static string GoneConsequence(string key)
    {
        if (MissionIndex.Is(key, "Cnd_RTCDone"))
            return "The trigger never starts, because the base scene of this line never plays.";
        return MissionIndex.Is(key, "Act_RemoveRTC")
            ? "This line has no effect in the game, because the base scene file is gone."
            : "The game loads no base scene for this line, because the file is gone.";
    }

    /// <summary>
    /// Plans a new name of a base scene of the active mod, as one entry of the edit history: "Rename base scene
    /// &lt;old&gt; to &lt;new&gt;".
    /// </summary>
    /// <remarks>The entry moves the file to the new name in the same folder, with each section. Each mission line that
    /// names the file in any spelling of its path gets the new path: <c>Act_AddRTC</c>, <c>Act_RemoveRTC</c> and
    /// <c>Cnd_RTCDone</c>. A line that the editor cannot change keeps the old path, and a warning tells it. A warning
    /// also tells when the lines had more than one spelling, because the game can then match other lines. The rename
    /// needs a confirmation when it changes a mission line or has a warning. The <c>[NPC]</c> sections of the scene keep
    /// their nicknames.</remarks>
    /// <param name="path">The install path of the base scene file.</param>
    /// <param name="newName">The new file name without <c>.ini</c>.</param>
    public static BaseScenePlan Rename(EditSession session, string path, string newName)
    {
        var name = newName.Trim();
        var plan = new BaseScenePlan($"Rename base scene to {name}");
        if (ActiveModOf(session, plan) is not { } active || OwnScene(session, plan, active, path, "rename") is not { } file)
            return plan;
        var old = System.IO.Path.GetFileNameWithoutExtension(file);
        plan.Label = $"Rename base scene {old} to {name}";
        if (old.Equals(name, StringComparison.OrdinalIgnoreCase))
            return plan.Refuse(file, $"The new name {name} must differ from {old} in more than letter case. The game finds " +
                                     "the file without letter case.", MissionErrors.NameInvalid, "new_name");
        if (NameProblem(name) is { } nameProblem)
            return plan.Refuse(file, nameProblem, MissionErrors.NameInvalid, "new_name");
        var target = $@"{file[..file.LastIndexOf('\\')]}\{name}.ini";
        var value = ContentPaths.DataValue(target)!;
        if (TooLongPath(plan, file, value, AddPathLength, "new_name") || PathTaken(session, plan, target, "new_name"))
            return plan;

        var sections = session.OpenDocument(file)!.Working
            .Select(s => new SectionEntries(s.Name, s.Select(e => new EntryView(e.Name, e.ToArray())).ToList()))
            .ToList();
        var commands = new List<EditCommand> { EditCommand.NewFile(target, sections), EditCommand.DeleteFile(file) };
        var warnings = new List<Diagnostic>();
        var missionSections = new List<SectionRef>();
        var references = session.Missions.References;
        if (SpellingWarning(references, file, old, value) is { } spellingWarning)
            warnings.Add(spellingWarning);
        foreach (var spelling in references.Names(MissionReferences.BaseSceneKinds, NamesFile(file)))
        {
            if (references.Rename(MissionReferences.BaseSceneKinds, spelling, value, warnings, missionSections) is
                { } mission)
                commands.Add(mission);
        }

        var encounter = new SectionRef(target, new SectionIdentity(EncounterType, null));
        plan.File = target;
        plan.Value = value;
        plan.Encounter = encounter;
        plan.RemovedFiles = [file];
        plan.Changes = [encounter, .. missionSections.Distinct()];
        plan.Warnings = warnings;
        plan.NeedsConfirmation = missionSections.Count > 0 || warnings.Count > 0;
        plan.SelectAfter = encounter;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Plans the delete of base scenes of the active mod, as one entry of the edit history: "Delete base scene
    /// &lt;name&gt;", with "and n more" for more scenes. Each scene goes with its parts, as a GameObject goes with its
    /// children in Unity.
    /// </summary>
    /// <remarks>
    /// <para>A base scene goes with its file and with each <c>[NPC]</c> of <c>specific_npc.ini</c> that one of its
    /// characters names, when the active mod adds that <c>[NPC]</c> and no other base scene names it.</para>
    /// <para>A mission line that names a file that goes keeps the path and shows "Missing", as a reference to a deleted
    /// object does in Unity. The save stops at these lines. A delete with "Missing" lines needs a confirmation.</para>
    /// </remarks>
    /// <param name="paths">The install paths of the base scene files.</param>
    public static BaseScenePlan Delete(EditSession session, IReadOnlyList<string> paths)
    {
        var plan = new BaseScenePlan("Delete");
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (paths.Count == 0)
            return plan.Refuse("", "Name at least one base scene to delete.");
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (OwnScene(session, plan, active, path, "delete") is not { } file)
                return plan;
            if (!files.Contains(file, VfsPath.Comparer))
                files.Add(file);
        }
        var names = files.Select(System.IO.Path.GetFileNameWithoutExtension).ToList();
        plan.Label = $"Delete base scene {names[0]}" + (names.Count > 1 ? $" and {names.Count - 1} more" : "");

        var deletes = files.Select(f => new PlannedDelete(new SectionRef(f, new SectionIdentity(EncounterType, null)), 0,
            DeleteReason.Target, null)).ToList();
        var commands = files.Select(EditCommand.DeleteFile).ToList();
        foreach (var (npc, cause) in GoneNpcs(session, files))
        {
            deletes.Add(new PlannedDelete(npc, 0, DeleteReason.Cascade, cause));
            commands.Add(EditCommand.DeleteSection(npc));
        }
        var references = session.Missions.References;
        var missing = files.SelectMany(f => references.Missing(MissionReferences.BaseSceneKinds,
                references.Names(MissionReferences.BaseSceneKinds, NamesFile(f))))
            .Select(m => m with { Consequence = GoneConsequence(m.Key) })
            .Distinct().ToList();

        plan.Deletes = deletes;
        plan.MissionMissing = missing;
        plan.RemovedFiles = files;
        plan.NeedsConfirmation = missing.Count > 0;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Why the active mod cannot rename or delete a base scene file, or null when it can. It is the refusal that
    /// <see cref="Rename"/> and <see cref="Delete"/> give before they read the new name. The base scene page shows it
    /// at its locked rows.
    /// </summary>
    /// <param name="path">The install path of the base scene file.</param>
    internal static string? LockReason(EditSession session, string path)
    {
        var plan = new BaseScenePlan("Change");
        if (ActiveModOf(session, plan) is { } active)
            OwnScene(session, plan, active, path, "rename or delete");
        return plan.Refusals.FirstOrDefault()?.Message;
    }

    /// <summary>
    /// The install path of a base scene file that the active mod adds in its base scene folder, in the letter case that
    /// the session stores, or null after a refusal of the plan. The file must be a whole file of W that the lower layer
    /// does not have, and the editor must be able to change it.
    /// </summary>
    /// <param name="verb">The action in a message, for example <c>rename</c> or <c>delete</c>.</param>
    private static string? OwnScene(EditSession session, BaseScenePlan plan, Mod active, string path, string verb)
    {
        var shown = path.Trim();
        if (InstallPaths.TryParse(shown) is not { } normal || !session.Bases.IsBaseSceneFile(normal) ||
            session.OpenDocument(normal) is not { State.Exists: true } document)
        {
            plan.Refuse(shown, $"The edit view has no base scene file {shown}.", MissionErrors.ItemNotFound);
            return null;
        }
        // A refusal names the [CharacterEncounter], so a caller can tell which scene of a request refused.
        var encounter = new SectionRef(document.Path, document.IdentityAt(0));
        if (!document.IsWholeFile || !ContentPaths.IsBaseSceneFolderFile(document.Path, active.Id) ||
            session.LowerLayerHas(document.Path))
        {
            plan.Refuse(document.Path, $"The editor can {verb} only a base scene that the active mod adds in " +
                                       $"{ContentPaths.BaseSceneFolder(active.Id)}. {document.Path} is not such a file.",
                NotOwnFile, target: encounter);
            return null;
        }
        if (document.ReadOnlyReason is { } locked)
        {
            plan.Refuse(document.Path, $"{SceneSections.FileName(document.Path)}: {locked}", target: encounter);
            return null;
        }
        return document.Path;
    }

    /// <summary>
    /// The warning of a rename that gives one path to the mission lines that name a base scene file in more than one
    /// spelling, or null. Only an <c>Act_RemoveRTC</c> or a <c>Cnd_RTCDone</c> line compares the path with the path of
    /// an <c>Act_AddRTC</c> line. The game does not read <c>/</c> as <c>\</c> in that compare, and
    /// <c>Act_RemoveRTC</c> also compares the letter case.
    /// </summary>
    private static Diagnostic? SpellingWarning(MissionReferences references, string file, string old, string value)
    {
        var spellings = references.Names(MissionReferences.BaseSceneKinds, NamesFile(file), StringComparer.Ordinal);
        if (spellings.Count < 2 ||
            references.Uses(MissionReferences.BaseSceneKinds, spellings).All(u => MissionIndex.Is(u.Key, "Act_AddRTC")))
            return null;
        return Diagnostic.Warning(file,
            $"The mission lines name {old} with {Count(spellings.Count, "spelling")} of its path: " +
            $"{string.Join(", ", spellings)}. The rename gives each line the path {value}. The game does not read '/' as " +
            "'\\' when it compares the path of a line. Act_RemoveRTC also compares the letter case. So after the rename, " +
            "a line can match a base scene that it did not match before.");
    }

    /// <summary>The test of a mission value that names a file in any spelling of its path: the path relative to the
    /// data folder, in any letter case and with either slash.</summary>
    internal static Func<string, bool> NamesFile(string file) =>
        text => ThnReferences.PathOf(text) is { } named && VfsPath.Comparer.Equals(named, file);

    /// <summary>
    /// The <c>[NPC]</c> sections of <c>specific_npc.ini</c> that go with base scene files, each one time, with the line
    /// that names it. An <c>[NPC]</c> goes when a <c>[Char]</c> of a file names it in its <c>npc</c> line, the active
    /// mod adds it, and no base scene that stays names it in an <c>npc</c> or an <c>actor</c> line. The game also finds
    /// a character by the name of its actor.
    /// </summary>
    private static IEnumerable<(SectionRef Npc, string Cause)> GoneNpcs(EditSession session, IReadOnlyList<string> files)
    {
        if (session.Bases.SpecificNpcPath is not { } npcFile ||
            session.OpenDocument(npcFile) is not { State.Exists: true, ReadOnlyReason: null } document)
            yield break;
        var kept = (session.Lists.List("base_scene")?.Entries ?? [])
            .Select(e => e.Detail).OfType<string>()
            .Where(p => !files.Contains(p, VfsPath.Comparer))
            .SelectMany(p => CharLines(session, p, "npc", "actor"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var npc in files.SelectMany(f => CharLines(session, f, "npc")))
        {
            if (kept.Contains(npc) || !done.Add(npc))
                continue;
            for (var i = 0; i < document.Working.Count; i++)
            {
                var section = document.Working[i];
                var identity = document.IdentityAt(i);
                if (SceneSections.Is(section.Name, NpcType) &&
                    string.Equals(BaseTemplate.Last(section, "nickname"), npc, StringComparison.OrdinalIgnoreCase) &&
                    !document.InBase(identity) && document.ReadOnlyReasonAt(i) == null)
                    yield return (new SectionRef(document.Path, identity), $"npc = {npc}");
            }
        }
    }

    /// <summary>The values of some lines of the <c>[Char]</c> sections of a base scene file in W, in file
    /// order.</summary>
    private static IEnumerable<string> CharLines(EditSession session, string file, params string[] keys) =>
        (session.WorkingSections(file) ?? [])
        .Where(s => SceneSections.Is(s.Name, CharType))
        .SelectMany(s => keys.Select(k => BaseTemplate.Last(s, k)))
        .OfType<string>();
}
