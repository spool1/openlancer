using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Editing.Universe;

namespace OpenLancer.Studio.Commands;

/// <summary>
/// One key of one section of the edit view, as a bound Inspector row shows it: its lines, the layer that sets them,
/// the later mods that change them, and why the row cannot change them. The edits of the row are the commands of
/// <see cref="FieldCommands"/>.
/// </summary>
internal sealed class FieldBinding
{
    /// <summary>The key of a <c>[system]</c> or a <c>[Base]</c> of universe.ini that names the file of the system or
    /// of the base.</summary>
    private const string SystemFileKey = "file";

    private const string SystemFileReason =
        "Changing the file of a system moves all its contents. This version cannot change the file of a system.";

    /// <summary>Why a row and a field edit cannot change the file of a base.</summary>
    public const string BaseFileReason =
        "Changing the file of a base moves all its rooms. This version cannot change the file of a base. A rename of a " +
        "base that the active mod adds moves its base file with it.";

    /// <summary>The key of an <c>[Object]</c> of a system file that links the two ends of a jump connection.</summary>
    private const string JumpKey = "goto";

    /// <summary>Why a row and a field edit cannot change the link of a jump connection.</summary>
    public const string JumpLinkReason =
        "This line links the two ends of a jump connection. To change the pair, delete one end, and its pair goes too. " +
        $"Then make a new pair with {SceneSections.PairTool}. The raw INI block can change the line.";

    /// <summary>The keys of an <c>[Object]</c> of a system file that link a trade lane ring to its neighbors.</summary>
    private static readonly string[] LaneKeys = ["prev_ring", "next_ring"];

    /// <summary>Why a row and a field edit cannot change a link of a trade lane.</summary>
    public const string LaneLinkReason =
        "This line links the ring to its neighbor in a trade lane. To change the lane, use Insert ring after, Repair " +
        "lane or Delete ring on the Trade lane ring component. An agent uses the tools trade_lane_insert_ring, " +
        "trade_lane_repair and delete_items. The raw INI block can change the line.";

    /// <summary>Why a row and a field edit cannot change a link line of a trade lane on an object that is not a
    /// ring.</summary>
    public const string NotRingLinkReason =
        "The game reads this line only on a trade lane ring, but this object is not a trade lane ring. Remove the line " +
        "in the raw INI block.";

    /// <summary>Why a row and a field edit cannot change the name of a voice, a comm line or a sound of the active mod,
    /// or the WAV file of such a sound (see <see cref="VoicePlans.IsNameKey"/>).</summary>
    public const string VoiceNameReason =
        "A rename changes this line together with the audio of the item. A change of the line alone disconnects the " +
        "item from its audio.";

    /// <summary>Why a section of a file without a known schema is read-only (decision D123).</summary>
    public const string NoSchemaReason = "The editor cannot edit this file yet. It reads it for the lists.";

    private FieldBinding(SectionRef section, string name, KeySchema? key, IReadOnlyList<EntryView> lines,
        ValueOrigin origin, string? originMod, IReadOnlyList<string> laterMods, string? readOnlyReason, bool canRevert,
        BasePartList? parts)
    {
        Section = section;
        Name = name;
        Key = key;
        Lines = lines;
        Origin = origin;
        OriginMod = originMod;
        LaterMods = laterMods;
        ReadOnlyReason = readOnlyReason;
        CanRevert = canRevert;
        Parts = parts;
        Text = FieldEdit.Format(lines);
    }

    public SectionRef Section { get; }

    /// <summary>The INI key, for example <c>hit_pts</c>.</summary>
    public string Name { get; }

    /// <summary>The key of a field that edits all lines of the key.</summary>
    public FieldKey FieldKey => new(Section, Name, FieldKey.AllLines);

    /// <summary>What the engine reads from the key, or null when the schema does not have the key.</summary>
    public KeySchema? Key { get; }

    /// <summary>The lines of the key in the edit view, in file order.</summary>
    public IReadOnlyList<EntryView> Lines { get; }

    /// <summary>The text of the field (see <see cref="FieldEdit.Format"/>).</summary>
    public string Text { get; }

    public ValueOrigin Origin { get; }

    /// <summary>The mod that sets the lines, or null for the base data.</summary>
    public string? OriginMod { get; }

    /// <summary>The mods that load after the active mod and change the key. The game uses their value.</summary>
    public IReadOnlyList<string> LaterMods { get; }

    /// <summary>Why the row cannot change the key, or null.</summary>
    public string? ReadOnlyReason { get; }

    /// <summary>True when the active mod changes the key and the lower layer has the section, so a revert puts back
    /// the lower lines.</summary>
    public bool CanRevert { get; }

    /// <summary>
    /// The entries of a key that names a part of a base, from the base view (see <see cref="BaseView.PartList"/>): the
    /// rooms of the base for <c>[GF_NPC] room</c>, or its characters for value 0 of <c>[MRoom] fixture</c>, with the
    /// number of lines of the base that name each entry. Null for another key. A list rule cannot give these entries,
    /// because the base of the section names them. So the picker of such a key reads them here.
    /// </summary>
    public BasePartList? Parts { get; }

    /// <summary>One line that says which layer sets the key.</summary>
    public string OriginText => Origin switch
    {
        ValueOrigin.ActiveMod => $"The active mod '{OriginMod}' sets this value.",
        ValueOrigin.LowerMod => $"Mod '{OriginMod}' sets this value. It loads before the active mod.",
        _ => Lines.Count == 0 ? "No layer sets this value. The engine uses its default." : "The base data sets this value.",
    };

    /// <summary>The binding of a key of a section of the edit view.</summary>
    /// <param name="view">The section, as <see cref="EditSession.Get"/> gives it.</param>
    public static FieldBinding Create(EditSession session, SectionRef section, SectionView view, string name)
    {
        var key = session.Schema(section, name);
        var (origin, mod) = session.Origin(section, name);
        var reason = SectionLock(session, section, view) ?? KeyLock(session, section, view, key, name) ??
                     LinkLock(session, section, name);
        return new FieldBinding(section, key?.Name ?? name, key, view.Lines(name), origin, mod,
            session.LaterModsThatChange(section, name), reason,
            reason == null && origin == ValueOrigin.ActiveMod && !view.IsNew, BaseView.PartList(session, section, name));
    }

    /// <summary>
    /// Why the Inspector cannot change a section, or null: the section is read-only in the edit view, or the editor does
    /// not know the schema of its file. The editor reads such a file only for the lists, for example the
    /// <c>[Solar]</c> that the follow button of an archetype selects (decision D123).
    /// </summary>
    public static string? SectionLock(EditSession session, SectionRef section, SectionView view) =>
        LowerLineLock(session, section, view) ?? view.ReadOnlyReason ??
        (session.KnowsSchema(section.Path) ? null : NoSchemaReason);

    /// <summary>
    /// The reason of a comm line of a voice of the base game or of a lower mod that a patch cannot find, or null (see
    /// <see cref="VoicePlans.LowerLineReason"/>). It replaces the reason of the patch layer, which names the missing
    /// nickname of the line and does not tell the user why.
    /// </summary>
    private static string? LowerLineLock(EditSession session, SectionRef section, SectionView view) =>
        view.PatchLock == null ? null : VoicePlans.LowerLineReason(session, section);

    /// <summary>
    /// The reason of <see cref="SectionLock"/> as a sentence for the Inspector, or null. A lock of the patch layer is a
    /// clause (see <see cref="SectionView.PatchLock"/>), so the sentence starts with <see cref="PatchLockStart"/>. The
    /// chip of the Inspector, the raw INI block and the note of a page show this text.
    /// </summary>
    public static string? SectionLockText(EditSession session, SectionRef section, SectionView view) =>
        LowerLineLock(session, section, view) ??
        (view.PatchLock is { } clause ? PatchLockStart + clause : SectionLock(session, section, view));

    /// <summary>The start of the sentence of a lock of the patch layer (see <see cref="SectionLockText"/>).</summary>
    public const string PatchLockStart = "The active mod cannot change this section, because ";

    /// <summary>
    /// Why a row cannot change one key of a section that takes edits, or null. A row cannot change the key entry that a
    /// patch finds the section by, or a key of a group of lines that belong together. It also cannot change the file
    /// of a system or a base, the name of a voice, a comm line or a sound of the active mod, or the WAV file of such a
    /// sound.
    /// </summary>
    internal static string? KeyLock(EditSession session, SectionRef section, SectionView view, KeySchema? key, string name)
    {
        if (key?.IsKeyEntry == true)
            return $"'{name}' is the key that finds the section. The editor cannot change it.";
        // For example, a change of the encounter lines of a zone gives its faction lines to another encounter.
        if (view.IsLinked(name))
            return "This key belongs to a group of lines that belong together. The Inspector cannot edit the group.";
        if (VoicePlans.IsNameKey(session, section, name))
            return VoiceNameReason;
        return name.Equals(SystemFileKey, StringComparison.OrdinalIgnoreCase) ? FileReason(session, section) : null;
    }

    /// <summary>Why the file of a section cannot change, or null. The file of a <c>[system]</c> holds its contents,
    /// and the file of a <c>[Base]</c> holds its rooms.</summary>
    private static string? FileReason(EditSession session, SectionRef section) =>
        session.IsSystemSection(section) ? SystemFileReason
        : session.IsBaseSection(section) ? BaseFileReason
        : null;

    /// <summary>
    /// Why a row and a field edit cannot change a key that links two items, or null. These keys are the <c>goto</c>,
    /// <c>prev_ring</c> and <c>next_ring</c> lines of an <c>[Object]</c> of a system file. A change of one end breaks the jump connection,
    /// so the connection tools change the pair. A change of one ring breaks the links of the trade lane, so the lane
    /// tools and the ring buttons change the lane. The raw INI block does not use this lock, because the raw INI stays
    /// open to each key (editor UI rule 11). The checks of the jump connections and of the trade lanes then tell what a
    /// raw edit breaks. The game reads the lane links only on a trade lane ring. So on another object, the lock of a lane
    /// link names the raw INI block, where the line can go.
    /// </summary>
    internal static string? LinkLock(EditSession session, SectionRef section, string name)
    {
        if (!section.Id.Type.Equals("Object", StringComparison.OrdinalIgnoreCase) || !session.IsSystemFile(section.Path))
            return null;
        if (name.Equals(JumpKey, StringComparison.OrdinalIgnoreCase))
            return JumpLinkReason;
        if (!LaneKeys.Contains(name, StringComparer.OrdinalIgnoreCase))
            return null;
        return LanePlans.IsRingObject(session, section) ? LaneLinkReason : NotRingLinkReason;
    }

    /// <summary>
    /// Why a revert of a whole section cannot run, or null. A revert puts back all the lines of the lower layer, also
    /// the lines of the keys that no row can change. Of those keys, only the file of a system or a base moves contents.
    /// So a revert cannot run when the active mod sets the file of a system or a base. A revert of the key entry keeps
    /// the section, and a revert of a group of lines that belong together puts back the whole group.
    /// </summary>
    public static string? RevertLock(EditSession session, SectionRef section) =>
        session.Get(section) != null && session.Origin(section, SystemFileKey).Origin == ValueOrigin.ActiveMod
            ? FileReason(session, section)
            : null;

    /// <summary>True when the value texts are the lines that the key has now.</summary>
    public bool Holds(IReadOnlyList<string> lines) =>
        lines.SequenceEqual(Lines.Select(l => FieldEdit.FormatLine(l.Values)), StringComparer.Ordinal);
}
