using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;

namespace OpenLancer.Studio.Commands;

/// <summary>
/// The commands of the bases (section C.5 of the bases design). The agent tools and the editor call them. Each one gives
/// the plan that its caller runs.
/// </summary>
/// <remarks>Each command wraps a plan of <see cref="BasePlans"/> and does not copy its rules. A command never throws for
/// a rule of the plan. It gives a plan that refuses, with the reason. A plan reads the edit view when it is made, so make
/// it and run it at once.</remarks>
internal static class BaseCommands
{
    /// <summary>
    /// Plans a new base from a template base. See <see cref="BasePlans.Create"/>. The texts of the game give the name
    /// texts of the copied characters, for example the name of a bartender of the template.
    /// </summary>
    /// <param name="texts">The texts of the items of the edit view.</param>
    public static BasePlan Create(EditSession session, BaseSpec spec, ItemTexts texts) =>
        BasePlans.Create(session, spec with
        {
            Text = (section, key) => texts.TextOf(section, key) is { Length: > 0 } text ? text : null,
        });

    /// <summary>
    /// Plans the delete of bases that the active mod adds, with their files, their bar data, their market and their
    /// news. See <see cref="BasePlans.Delete"/>. The plan always asks first. The editor and the tool
    /// <c>delete_items</c> call it.
    /// </summary>
    /// <param name="entries">The <c>[Base]</c> sections of <c>universe.ini</c>.</param>
    public static BasePlan Delete(EditSession session, IReadOnlyList<SectionRef> entries) =>
        BasePlans.Delete(session, entries.Select(e => e.Id.Key ?? "").ToList());

    /// <summary>
    /// Plans a new nickname for a base that the active mod adds, with each line that names it. Its files move to the
    /// places of the new nickname. See <see cref="BasePlans.Rename"/>. The editor and the tool <c>rename_item</c> call
    /// it.
    /// </summary>
    /// <param name="entry">The <c>[Base]</c> section of <c>universe.ini</c>.</param>
    public static BasePlan Rename(EditSession session, SectionRef entry, string newNickname) =>
        BasePlans.Rename(session, entry.Id.Key ?? "", newNickname);

    /// <summary>
    /// Plans the delete of characters of bases that the active mod adds, with their fixture lines and their crowd
    /// lines. See <see cref="BasePlans.DeleteCharacters"/>. The tool <c>delete_items</c> calls it for a
    /// <c>[GF_NPC]</c> of <c>mBases.ini</c>.
    /// </summary>
    public static BasePlan DeleteCharacters(EditSession session, IReadOnlyList<SectionRef> characters) =>
        BasePlans.DeleteCharacters(session, characters);

    /// <summary>Why the editor cannot rename a base now, or null. The base can be a base that the active mod does not
    /// add, or a section that takes no edits. The rename field of a base row shows only when it is null.</summary>
    public static string? RenameUnavailable(EditSession session, SectionRef entry) =>
        entry.Id.Key is not { } nickname || session.Base(nickname) is not { } view
            ? $"No [Base] of universe.ini has the nickname {entry.Id.Key}."
            : BasePlans.EditRefusal(session, view, "renames")?.Message;

    /// <summary>Why a text cannot be the new nickname of a base, or null. The rename field of a base row shows
    /// it while the user types.</summary>
    public static string? RenameProblem(EditSession session, SectionRef entry, string newNickname) =>
        entry.Id.Key is { } old && !string.Equals(old, newNickname.Trim(), System.StringComparison.Ordinal)
            ? BasePlans.RenameProblem(session, old, newNickname)?.Message
            : null;
}
