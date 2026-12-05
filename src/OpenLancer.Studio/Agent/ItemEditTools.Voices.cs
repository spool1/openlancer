using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// The generic edit tools on the voices, the comm lines and the sounds of the active mod (section E.4 of the dialogue
/// design). A <c>voice:</c>, <c>comm:</c> or <c>list:sound/</c> reference, or the <c>sec:</c> reference of the same
/// section, names such an item (see <see cref="VoicePlans.ItemAt"/>). <c>rename_item</c> and <c>delete_items</c> call
/// the rename and the delete of the voice plans through <see cref="VoiceCommands"/>, which the editor pages call too.
/// <c>duplicate_items</c> refuses these items, because a copy needs new audio.
/// </summary>
/// <remarks>A voice, a comm line or a sound of the base game or of a lower mod keeps its name and stays. The plans give
/// the refusal. A rename that changes other files, and a delete that leaves "Missing" lines or an <c>[Object]</c> with a
/// voice that goes, need <c>confirm: true</c> (see <see cref="EditTools.ConfirmationOf"/>).</remarks>
internal static partial class ItemEditTools
{
    /// <summary>The detail code of a copy of a voice, a comm line or a sound.</summary>
    public const string VoiceCopy = "VoiceCopy";

    /// <summary>The error kind and the argument of each refusal of a rename of the voice plans that names the new name,
    /// by its detail code. Another refusal names the item: the argument <c>ref</c>.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> VoiceRenameRefusals = new()
    {
        [MissionErrors.NameInvalid] = (EditErrorKind.InvalidValue, "new_name"),
        [VoicePlans.VoiceTaken] = (EditErrorKind.NameTaken, "new_name"),
        [VoicePlans.BankTaken] = (EditErrorKind.NameTaken, "new_name"),
        [VoicePlans.LineTaken] = (EditErrorKind.NameTaken, "new_name"),
        [VoicePlans.HashTaken] = (EditErrorKind.NameTaken, "new_name"),
        [VoicePlans.SoundTaken] = (EditErrorKind.NameTaken, "new_name"),
    };

    /// <summary>Gives a voice, a comm line or a sound of the active mod a new name (see
    /// <see cref="VoicePlans.Rename"/>). The result gives the old and the new reference of the item.</summary>
    private static void RenameVoiceItem(EditScope scope, SectionRef section, VoiceItem item, string name)
    {
        var plan = VoiceCommands.Rename(scope.Session, item, name);
        UniverseTools.Run(scope, plan,
            error => VoiceRenameRefusals.TryGetValue(error.Detail ?? "", out var cause) ? cause : (error.Kind, "ref"),
            [section]);
        var renamed = item with { Name = name.Trim() };
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Renames = [new ResultRename(VoiceItemRef(item), VoiceItemRef(renamed))],
        });
    }

    /// <summary>Deletes voices, comm lines and sounds of the active mod in one plan (see
    /// <see cref="VoicePlans.Delete"/>). A refusal names the reference of its item in the argument
    /// <c>refs</c>.</summary>
    /// <param name="targets">The sections of the items, in the order of the references.</param>
    private static void DeleteVoiceItems(ToolCall call, EditScope scope, IReadOnlyList<SectionRef> targets)
    {
        var session = scope.Session;
        var plan = VoiceCommands.Delete(session, targets.Select(s => VoicePlans.ItemAt(session, s)!).ToList());
        UniverseTools.Run(scope, plan, error => (error.Kind, RefsField(call, error.Target)), targets);
    }

    /// <summary>The place in the argument <c>refs</c> of the first reference of a section with the canonical reference,
    /// for example <c>refs[2]</c>. Null when no reference names it, or when the plans before the delete removed its
    /// section.</summary>
    private static string? RefsField(ToolCall call, string? target)
    {
        if (target == null)
            return null;
        var session = call.Session;
        var refs = call.Args.Texts("refs")!;
        for (var i = 0; i < refs.Count; i++)
        {
            var reference = ItemRefs.Parse(refs[i]);
            if (EditTools.IsMission(reference) || EditTools.IsCutscene(reference.Kind))
                continue;
            try
            {
                if (ItemRefs.Canonical(session, ItemRefs.ResolveSection(session, reference)) == target)
                    return $"refs[{i}]";
            }
            catch (EditException)
            {
                // An earlier plan of the call removed the section, so the reference does not name the refused item.
            }
        }
        return null;
    }

    /// <summary>The refusal of a copy of a voice, a comm line or a sound: a copy needs new audio.</summary>
    private static EditException VoiceCopyRefusal(EditSession session, SectionRef section)
    {
        var reference = ItemRefs.Canonical(session, section);
        return new EditException(new EditError(EditErrorKind.Refused, VoiceCopy, AgentTexts.Error("voice_copy"))
        {
            Field = "refs", Target = reference,
        });
    }

    /// <summary>The <c>voice:</c>, <c>comm:</c> or <c>list:sound/</c> reference of an item of the voice plans.</summary>
    private static string VoiceItemRef(VoiceItem item) => item.Kind switch
    {
        VoiceItemKind.Voice => ItemRefs.OfVoice(item.Name),
        VoiceItemKind.Line => ItemRefs.OfCommLine(item.Voice!, item.Name),
        _ => ItemRefs.OfSound(item.Name),
    };
}
