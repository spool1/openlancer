using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Scene;

namespace OpenLancer.Studio.Commands;

/// <summary>The counts of a base for a list of many bases (see <see cref="BaseCommands.Summary"/>).</summary>
/// <param name="Entry">The <c>[Base]</c> of <c>universe.ini</c>.</param>
/// <param name="System">The system of the <c>system</c> line, or null.</param>
/// <param name="Rooms">The nicknames of the rooms of the base file.</param>
/// <param name="Characters">The number of characters of the bar data of the base.</param>
/// <param name="Goods">The number of goods that the market of the base lists: the lines that the games keep.</param>
/// <param name="DockObjects">The number of objects whose <c>dock_with</c> line names the base.</param>
internal sealed record BaseSummary(SectionRef Entry, string Nickname, string? System, BaseKind Kind,
    IReadOnlyList<string> Rooms, int Characters, int Goods, int DockObjects);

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

    /// <summary>
    /// Plans a change of the characters of a base that the active mod adds: new characters, removed characters and the
    /// faction that owns the base. See <see cref="BasePlans.SetCharacters"/>. The texts of the game give the name of a
    /// faction and the name of the character whose look a new character copies. The tool <c>base_set_characters</c>
    /// calls it.
    /// </summary>
    /// <param name="texts">The texts of the items of the edit view.</param>
    public static BasePlan SetCharacters(EditSession session, CharacterSpec spec, ItemTexts texts) =>
        BasePlans.SetCharacters(session, spec with
        {
            Text = (section, key) => texts.TextOf(section, key) is { Length: > 0 } text ? text : null,
        });

    /// <summary>
    /// Plans a change of the rooms of a base that the active mod adds: new rooms of other bases, removed rooms and the
    /// start room. The doors follow the rooms. See <see cref="BasePlans.SetRooms"/>. The texts of the game give the
    /// names of the dealers of a new room. The tool <c>base_set_rooms</c> calls it.
    /// </summary>
    /// <param name="texts">The texts of the items of the edit view.</param>
    public static BasePlan SetRooms(EditSession session, RoomSpec spec, ItemTexts texts) =>
        BasePlans.SetRooms(session, spec with
        {
            Text = (section, key) => texts.TextOf(section, key) is { Length: > 0 } text ? text : null,
        });

    /// <summary>Why the editor cannot rename a base now, or null. The base can be a base that the active mod does not
    /// add, or a section that takes no edits. The rename field of a base row shows only when it is null.</summary>
    public static string? RenameUnavailable(EditSession session, SectionRef entry) => EditUnavailable(session, entry, "renames");

    /// <summary>Why the editor cannot delete a base now, or null. The Delete item of the menu of a base row is off with
    /// this reason.</summary>
    public static string? DeleteUnavailable(EditSession session, SectionRef entry) => EditUnavailable(session, entry, "deletes");

    /// <summary>
    /// The bases of a system, in the order of <c>universe.ini</c>: each base of <see cref="EditSession.BaseSections"/>
    /// whose <c>system</c> line names the system. A new base shows before the save.
    /// </summary>
    public static IReadOnlyList<SectionRef> OfSystem(EditSession session, string system) =>
        session.BaseSections()
            .Where(e => session.Get(e) is { } view && SceneSections.Is(SceneSections.Last(view, "system") ?? "", system))
            .ToList();

    /// <summary>The counts of a base without a view of the whole base, so a list of many bases stays fast.</summary>
    public static BaseSummary Summary(EditSession session, SectionRef entry)
    {
        var nickname = entry.Id.Key ?? "";
        var (characters, goods, docks) = BaseView.CountsOf(session, nickname);
        return new BaseSummary(entry, nickname,
            session.Get(entry) is { } view ? SceneSections.Last(view, "system") : null, BaseView.KindOf(session, nickname),
            session.Bases.RoomsOf(nickname).Select(r => r.Nickname).ToList(), characters, goods, docks);
    }

    /// <summary>
    /// The nickname of the base of a section, or null for another section. A <c>[Base]</c> of <c>universe.ini</c> gives
    /// its key. A section of a base file gives the first base of the file. A section of <c>mBases.ini</c> gives its base.
    /// </summary>
    public static string? BaseOf(EditSession session, SectionRef section) =>
        session.IsBaseSection(section) ? section.Id.Key
        : session.IsBaseFile(section.Path) ? session.Bases.BasesOfBaseFile(section.Path).FirstOrDefault()
        : session.IsMBasesFile(section.Path) ? BaseView.BaseOf(section)
        : null;

    private static string? EditUnavailable(EditSession session, SectionRef entry, string verb) =>
        entry.Id.Key is not { } nickname || session.Base(nickname) is not { } view
            ? $"No [Base] of universe.ini has the nickname {entry.Id.Key}."
            : BasePlans.EditRefusal(session, view, verb)?.Message;

    /// <summary>Why a text cannot be the new nickname of a base, or null. The rename field of a base row shows
    /// it while the user types.</summary>
    public static string? RenameProblem(EditSession session, SectionRef entry, string newNickname) =>
        entry.Id.Key is { } old && !string.Equals(old, newNickname.Trim(), System.StringComparison.Ordinal)
            ? BasePlans.RenameProblem(session, old, newNickname)?.Message
            : null;
}
