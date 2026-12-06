using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// The generic edit tools on the base scenes of the active mod (sections C.11 and E.4 of the dialogue design). A
/// <c>list:base_scene/</c> reference, or the <c>sec:</c> reference of the <c>[CharacterEncounter]</c> of a base scene
/// file, names a base scene. <c>rename_item</c> and <c>delete_items</c> call the rename and the delete of
/// <see cref="BaseScenePlans"/>. <c>duplicate_items</c> refuses a base scene, because <c>base_scene_create</c> makes a
/// new one. <c>set_fields</c> changes the fields of the <c>[CharacterEncounter]</c>, as for another section.
/// </summary>
/// <remarks>A base scene of the base game or of a lower mod keeps its name and stays. The plans give the refusal. A
/// rename that changes mission lines, and a delete that leaves "Missing" mission lines, need <c>confirm: true</c> (see
/// <see cref="EditTools.ConfirmationOf"/>).</remarks>
internal static partial class ItemEditTools
{
    /// <summary>The detail code of a copy of a base scene.</summary>
    public const string BaseSceneCopy = "BaseSceneCopy";

    /// <summary>The error kind of each refusal of a rename or a delete of <see cref="BaseScenePlans"/>, by its detail
    /// code. A refusal without a code keeps the kind refused.</summary>
    private static readonly Dictionary<string, EditErrorKind> BaseSceneRefusals = new()
    {
        [MissionErrors.NameInvalid] = EditErrorKind.InvalidValue,
        [MissionErrors.PathInUse] = EditErrorKind.NameTaken,
        [BaseScenePlans.PathTooLong] = EditErrorKind.InvalidValue,
        [BaseScenePlans.NotOwnFile] = EditErrorKind.Refused,
    };

    /// <summary>True for the <c>[CharacterEncounter]</c> of a base scene file: the section that a base scene
    /// reference names.</summary>
    private static bool IsBaseScene(EditSession session, SectionRef section) =>
        section.Equals(ItemRefs.BaseSceneEncounter(session, section.Path));

    /// <summary>Gives a base scene of the active mod a new file name (see <see cref="BaseScenePlans.Rename"/>). The
    /// result gives the old and the new <c>list:base_scene/</c> reference.</summary>
    private static void RenameBaseScene(EditScope scope, SectionRef encounter, string name)
    {
        var session = scope.Session;
        var from = BaseSceneTools.RefOf(session, encounter.Path);
        var plan = BaseScenePlans.Rename(session, encounter.Path, name);
        UniverseTools.Run(scope, plan,
            error => (BaseSceneRefusals.GetValueOrDefault(error.Detail ?? "", error.Kind), plan.RefusedPart ?? "ref"),
            [encounter]);
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Renames = [new ResultRename(from, BaseSceneTools.RefOf(session, plan.File!))],
        });
    }

    /// <summary>Deletes base scenes of the active mod in one plan (see <see cref="BaseScenePlans.Delete"/>). The result
    /// gives the <c>list:base_scene/</c> reference of each scene in its deletes. A refusal names the reference of its
    /// scene in the argument <c>refs</c>.</summary>
    /// <param name="targets">The <c>[CharacterEncounter]</c> sections of the scenes, in the order of the
    /// references.</param>
    private static void DeleteBaseScenes(ToolCall call, EditScope scope, IReadOnlyList<SectionRef> targets)
    {
        var session = scope.Session;
        var refs = targets.Select(t => BaseSceneTools.RefOf(session, t.Path)).ToList();
        var plan = BaseScenePlans.Delete(session, targets.Select(t => t.Path).ToList());
        UniverseTools.Run(scope, plan,
            error => (BaseSceneRefusals.GetValueOrDefault(error.Detail ?? "", error.Kind), RefsField(call, error.Target)),
            targets);
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Deletes = refs.Select(r => new ResultDelete(r, DeleteReason.Target, null)).ToList(),
        });
    }

    /// <summary>The refusal of a copy of a base scene: a copy would play in the same room with the same characters.
    /// <c>base_scene_create</c> makes a new scene.</summary>
    private static EditException BaseSceneCopyRefusal(EditSession session, SectionRef encounter)
    {
        var reference = BaseSceneTools.RefOf(session, encounter.Path);
        return new EditException(new EditError(EditErrorKind.Refused, BaseSceneCopy,
            AgentTexts.Error("base_scene_copy", ("ref", reference))) { Field = "refs", Target = reference });
    }
}
