using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;

namespace OpenLancer.Studio.Commands;

/// <summary>
/// The door of the editor to the nebulae and the asteroid fields (content phase C7). The editor cannot read the rule data
/// of the volume files, so this class gives the Inspector and the Hierarchy what they show. These are the plain labels
/// of the file sections, the state of the file and the holes of a volume. It also gives the question before a change
/// of a shared file, and the volume plans that the agent tools run.
/// </summary>
/// <remarks>
/// <para>A nebula or an asteroid field is a <c>[Nebula]</c> or an <c>[Asteroids]</c> section of a system file. Its file
/// is an asset that sections share, as a Unity material is an asset that renderers share. Each member reads W, so it
/// follows an edit before the save.</para>
/// </remarks>
internal static class VolumeCommands
{
    /// <summary>The label of a hole line whose key the rule data does not know.</summary>
    internal const string OtherLineLabel = "Other line";

    /// <summary>The tooltip of a hole line whose key the rule data does not know.</summary>
    internal const string OtherLineTooltip = "OpenLancer does not read this key. The value shows the whole line.";

    /// <summary>The label of a file section whose type the rule data does not know.</summary>
    internal const string OtherSectionLabel = "Other section";

    /// <summary>The tooltip of a file section whose type the rule data does not know.</summary>
    internal const string OtherSectionTooltip =
        "OpenLancer does not read a section of this type. The Raw INI section shows its lines.";

    /// <summary>
    /// Plans a new nebula or asteroid field in a system from a template, with its zone and its file. See
    /// <see cref="VolumePlans.Create"/>. The name and the infocard of the request go into the text of the active mod. A
    /// volume file holds no text, so the plan copies no text of the template. The tool <c>scene_create_volume</c> calls
    /// it.
    /// </summary>
    internal static VolumePlan Create(EditSession session, string system, VolumeKind kind, SectionRef template,
        VolumeFileMode file, string? fileName, VolumeZone zone, string? mapLook) =>
        VolumePlans.Create(session, system, kind, template, file, fileName, zone, mapLook);

    /// <summary>Plans a new file of the active mod for one nebula or asteroid field, as "make unique" of a Unity
    /// material. See <see cref="VolumePlans.MakeUnique"/>. The tool <c>scene_make_volume_unique</c> calls it.</summary>
    internal static VolumePlan MakeUnique(EditSession session, SectionRef volume, string? fileName) =>
        VolumePlans.MakeUnique(session, volume, fileName);

    /// <summary>Plans copies of items of a system, as Duplicate of the Scene does. A copy of a nebula or an asteroid
    /// field shares the file of its original, or gets a copy of it. See <see cref="ScenePlans.Duplicate"/>. The tool
    /// <c>duplicate_items</c> calls it.</summary>
    internal static ScenePlan Duplicate(EditSession session, IReadOnlyList<SectionRef> targets, VolumeFileMode files) =>
        ScenePlans.Duplicate(session, targets, files);

    /// <summary>Plans the delete of a nebula file or an asteroid field file of the active mod that no item uses. See
    /// <see cref="VolumePlans.DeleteFile"/>. The tool <c>scene_delete_volume_file</c> calls it.</summary>
    internal static VolumePlan DeleteFile(EditSession session, string path) => VolumePlans.DeleteFile(session, path);

    /// <summary>Plans a hole in nebulae and asteroid fields of one system. The hole is a new zone or a zone of the
    /// system, and each file gets one hole line. See <see cref="VolumePlans.CutHole"/>. The tool <c>scene_cut_hole</c> calls it.</summary>
    internal static VolumePlan CutHole(EditSession session, IReadOnlyList<SectionRef> volumes, HoleZone zone,
        HoleValues values) =>
        VolumePlans.CutHole(session, volumes, zone, values);

    /// <summary>Plans new values of a hole of a nebula or an asteroid field. See <see cref="VolumePlans.SetHole"/>. The
    /// tool <c>scene_set_hole</c> calls it.</summary>
    internal static VolumePlan SetHole(EditSession session, SectionRef volume, SectionRef zone, HoleValues values,
        IReadOnlyCollection<HoleValue> clear) =>
        VolumePlans.SetHole(session, volume, zone, values, clear);

    /// <summary>Plans the remove of a hole of a nebula or an asteroid field. The zone stays. See
    /// <see cref="VolumePlans.RemoveHole"/>. The tool <c>scene_set_hole</c> calls it.</summary>
    internal static VolumePlan RemoveHole(EditSession session, SectionRef volume, SectionRef zone) =>
        VolumePlans.RemoveHole(session, volume, zone);

    /// <summary>Plans the nav map look and color of a zone, of a nebula or of an asteroid field. See
    /// <see cref="VolumePlans.SetMapLook"/>. The tool <c>scene_set_map_look</c> calls it.</summary>
    internal static VolumePlan SetMapLook(EditSession session, SectionRef target, string? look, Vector3? color) =>
        VolumePlans.SetMapLook(session, target, look, color);

    /// <summary>Plans a change of one section of the file of a nebula or an asteroid field. See
    /// <see cref="VolumePlans.SetSection"/>. The tool <c>scene_set_volume_section</c> calls it.</summary>
    internal static VolumePlan SetSection(EditSession session, SectionRef volume, VolumeSectionEdit edit) =>
        VolumePlans.SetSection(session, volume, edit);

    /// <summary>Plans the cube asteroids and the moving asteroids of an asteroid field. See
    /// <see cref="VolumePlans.SetAsteroids"/>. The tool <c>scene_set_field_asteroids</c> calls it.</summary>
    internal static VolumePlan SetAsteroids(EditSession session, SectionRef field, IReadOnlyList<CubeRow>? cube,
        IReadOnlyList<MovingRow>? moving) =>
        VolumePlans.SetAsteroids(session, field, cube, moving);

    /// <summary>Plans the mining loot of an asteroid field. See <see cref="VolumePlans.SetLoot"/>. The tool
    /// <c>scene_set_field_loot</c> calls it.</summary>
    internal static VolumePlan SetLoot(EditSession session, SectionRef field, IReadOnlyList<LootRow> rows) =>
        VolumePlans.SetLoot(session, field, rows);

    /// <summary>
    /// The state of a nebula file or an asteroid field file. A file is shared by two or more items, an own file of the
    /// active mod, or a lower file that an edit patches. Null when the edit view has no section of the file.
    /// </summary>
    /// <param name="path">The install path of the file.</param>
    internal static VolumeFileState? FileState(EditSession session, string path)
    {
        if (session.Sections(path).Count == 0)
            return null;
        var users = session.FieldFiles.UsersOf(path);
        var kind = users.Count >= 2 ? VolumeFileKind.Shared
            : session.FieldFiles.IsOwnFile(path) ? VolumeFileKind.Own
            : VolumeFileKind.Patch;
        return new VolumeFileState(kind, users);
    }

    /// <summary>
    /// The sections of a nebula file or an asteroid field file in W, in file order. Each section and each key has its
    /// plain label and its tooltip (AGENTS.md UI rules 1, 9 and 10). The holes of <c>[Exclusion Zones]</c> are
    /// not in the list, because <see cref="Holes"/> gives them.
    /// </summary>
    /// <remarks>Each section gets each key of the rule data of its type, also a key without a line, so a row can add the
    /// key. A key that no game reads goes to <see cref="VolumeFileSection.NotRead"/>. A section that has a type twice or
    /// more gets its key or its number in its label, for example "Mining loot: Zone_hole".</remarks>
    /// <param name="path">The install path of the file.</param>
    /// <param name="nebula">True for a nebula file, false for an asteroid field file.</param>
    internal static IReadOnlyList<VolumeFileSection> FileSections(EditSession session, string path, bool nebula)
    {
        var sections = session.Sections(path).Where(s => !SceneSections.Is(s.Id.Type, ExclusionHoles.SectionType)).ToList();
        var counts = sections.GroupBy(s => s.Id.Type, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var fileName = SceneSections.FileName(path);
        // The rows of a file of the base game or of a lower mod write a patch of it in the active mod.
        var own = session.FieldFiles.IsOwnFile(path);
        var result = new List<VolumeFileSection>();
        foreach (var section in sections)
        {
            if (session.Get(section) is not { } view)
                continue;
            var type = section.Id.Type;
            var number = numbers[type] = numbers.GetValueOrDefault(type) + 1;
            var info = VolumeSections.Find(nebula, type);
            var label = info?.Label ?? OtherSectionLabel;
            if (section.Id.Key is { } key)
                label = $"{label}: {key}";
            else if (counts[type] > 1)
                label = $"{label} {number}";
            var rows = new List<VolumeKeyRow>();
            var notRead = new List<VolumeKeyRow>();
            foreach (var volumeKey in info?.Keys ?? [])
            {
                var row = new VolumeKeyRow(volumeKey.Name, volumeKey.Label, volumeKey.Tooltip);
                (volumeKey.PlayReads || session.Schema(section, volumeKey.Name)?.RetailReads != false ? rows : notRead)
                    .Add(row);
            }
            var tooltip = info?.Tooltip ?? OtherSectionTooltip;
            var help = new HelpText(label, tooltip, own
                ? $"The rows write the lines of the [{type}] section of the file {fileName}."
                : $"The rows write a patch of the [{type}] section of the file {fileName} in the active mod.");
            result.Add(new VolumeFileSection(section, label, tooltip, help, rows, notRead,
                view.Entries.Count(e => info?.Key(e.Name) == null)));
        }
        return result;
    }

    /// <summary>
    /// The holes of a nebula file or an asteroid field file in W, in file order. Each hole is a run of the
    /// <c>[Exclusion Zones]</c> section (see <see cref="ExclusionHoles"/>). A hole gives the zone of its first line. It
    /// also gives the plain label, the tooltip and the value of each line after it.
    /// </summary>
    /// <param name="path">The install path of the file.</param>
    /// <param name="nebula">True for a nebula file, false for an asteroid field file.</param>
    internal static IReadOnlyList<VolumeHoleView> Holes(EditSession session, string path, bool nebula) =>
        session.Sections(path).Where(s => SceneSections.Is(s.Id.Type, ExclusionHoles.SectionType))
            .SelectMany(s => HolesOf(session, s, nebula)).ToList();

    /// <summary>The holes of one <c>[Exclusion Zones]</c> section in W, in file order (see
    /// <see cref="Holes"/>).</summary>
    /// <param name="nebula">True for a nebula file, false for an asteroid field file.</param>
    private static IReadOnlyList<VolumeHoleView> HolesOf(EditSession session, SectionRef section, bool nebula)
    {
        if (session.WorkingSection(section) is not { } working)
            return [];
        var info = VolumeSections.Find(nebula, ExclusionHoles.SectionType);
        var lines = SectionRuns.Lines(working);
        return ExclusionHoles.All(lines).Select(hole =>
        {
            var values = lines.Skip(hole.First + 1).Take(hole.Count - 1).Select(line =>
            {
                var text = FieldEdit.FormatLine(line.ToList());
                return info?.Key(line.Name) is { } key
                    ? new VolumeValueRow(key.Label, key.Tooltip, text)
                    : new VolumeValueRow(OtherLineLabel, OtherLineTooltip, $"{line.Name} = {text}");
            }).ToList();
            return new VolumeHoleView(hole.Zone, values);
        }).ToList();
    }

    /// <summary>
    /// The kind of a file: true for a nebula file, false for an asteroid field file, and null for another file. A file
    /// that a <c>[Nebula]</c> names is a nebula file, also when an <c>[Asteroids]</c> names it too. The rule data of the
    /// file has the same order (see <see cref="FieldFiles.SchemaOf"/>).
    /// </summary>
    /// <param name="path">The install path of the file.</param>
    internal static bool? KindOfFile(EditSession session, string path)
    {
        var users = session.FieldFiles.UsersOf(path);
        return users.Count == 0 ? null : users.Any(u => VolumeChecks.KindOf(u.Id.Type) == true);
    }

    /// <summary>
    /// One section of a nebula file or an asteroid field file in W, as the Inspector shows a section that the user
    /// selects alone. Examples are a click on a problem in the Console and the follow mode of an agent edit. The section
    /// has the same plain labels as on the page of its nebula or field. An <c>[Exclusion Zones]</c> section gives its
    /// holes. Null for a section of another file, or a section that the edit view does not have.
    /// </summary>
    internal static VolumeSectionView? SectionOf(EditSession session, SectionRef section)
    {
        if (KindOfFile(session, section.Path) is not { } nebula || session.Get(section) == null)
            return null;
        return SceneSections.Is(section.Id.Type, ExclusionHoles.SectionType)
            ? new VolumeSectionView([], HolesOf(session, section, nebula))
            : new VolumeSectionView(
                FileSections(session, section.Path, nebula).Where(s => s.Section.Equals(section)).ToList(), []);
    }

    /// <summary>
    /// The text of the question before a change of a file that other items use (owner decision O31). Null when the
    /// file has one user or none. The text names the file and the other users in plain words. The agent confirmation of
    /// the same change has the same text (see
    /// <see cref="VolumePlans.AskWhenShared(EditSession, Data.Editing.Commands.EditPlan, string, SectionRef?)"/>).
    /// </summary>
    /// <param name="path">The install path of the file.</param>
    /// <param name="through">The selected item of the editor, or null. The text does not name it.</param>
    internal static string? SharedQuestion(EditSession session, string path, SectionRef? through) =>
        VolumePlans.SharedText(session, path, through, VolumePlans.Label);

    /// <summary>The name of a user of a volume file in a text, for example "the nebula of Zone_Bw05_Crow_nebula".</summary>
    internal static string UserName(SectionRef volume) => VolumePlans.Label(volume);

    /// <summary>
    /// What the Hierarchy row and the <c>list_items</c> row of a volume show a change of, next to its own section
    /// (section F of the fields design). These are its file and the zones of its system that the holes of its file name.
    /// So the row shows a change when only its file or one of its hole zones changes. The zone of the volume is not in
    /// the list, because it has its own row. Null for a section that is not a nebula or an asteroid field of a system
    /// file, or that names no file.
    /// </summary>
    internal static VolumeMarkSources? MarkSourcesOf(EditSession session, SectionRef volume)
    {
        if (VolumeChecks.KindOf(volume.Id.Type) == null || !session.IsSystemFile(volume.Path) ||
            session.Get(volume) is not { } view || SceneSections.Last(view, "file") is not { } value ||
            session.DataPath(value) is not { } path || VfsPath.Normalize(path) is not { } normal)
            return null;
        // The path of the document has the letter case of the files.
        var file = session.OpenDocument(normal)?.Path ?? normal;
        var holes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in session.Sections(file)
                     .Where(s => SceneSections.Is(s.Id.Type, ExclusionHoles.SectionType)))
        {
            if (session.WorkingSection(section) is { } working)
                holes.UnionWith(ExclusionHoles.All(SectionRuns.Lines(working)).Select(h => h.Zone));
        }
        var zones = holes.Count == 0
            ? []
            : session.Sections(volume.Path)
                .Where(s => SceneSections.Is(s.Id.Type, SceneSections.ZoneType) && s.Id.Key is { } zone &&
                            holes.Contains(zone))
                .ToList();
        return new VolumeMarkSources(file, zones);
    }

    /// <summary>
    /// True when the active mod changes the file of a volume or one of its hole zones. A change of the file is a
    /// changed, new, renamed or deleted section of it, or a whole file of the active mod. So the delete of a section of
    /// a lower file counts too. The Hierarchy then gives the row of the volume the blue bar.
    /// </summary>
    internal static bool ChangesFileOrHoles(EditSession session, VolumeMarkSources sources) =>
        session.OpenDocument(sources.File) is { } document && document.ChangesBase(document.State) ||
        sources.HoleZones.Any(zone => session.Get(zone)?.IsChanged == true);

    /// <summary>
    /// True when an entry of an agent changed the file of a volume or one of its hole zones after the last save (see
    /// <see cref="EditSession.AgentFiles"/> and <see cref="EditSession.AgentSections"/>). The delete of a section of the
    /// file counts too. The Hierarchy then gives the row of the volume the robot glyph, and <c>list_items</c> gives
    /// <c>agent_changed</c>.
    /// </summary>
    internal static bool AgentChangedFileOrHoles(EditSession session, VolumeMarkSources sources) =>
        session.AgentFiles.Contains(sources.File) || sources.HoleZones.Any(session.AgentSections.Contains);
}

/// <summary>One section of a volume file that the user selects alone (see
/// <see cref="VolumeCommands.SectionOf"/>).</summary>
/// <param name="Sections">The section with its plain labels, or empty for an <c>[Exclusion Zones]</c> section.</param>
/// <param name="Holes">The holes of an <c>[Exclusion Zones]</c> section, or empty for another section.</param>
internal sealed record VolumeSectionView(IReadOnlyList<VolumeFileSection> Sections, IReadOnlyList<VolumeHoleView> Holes);

/// <summary>What the row of a volume shows a change of, next to its own section (see
/// <see cref="VolumeCommands.MarkSourcesOf"/>).</summary>
/// <param name="File">The install path of the file of the volume, in normal form and in the letter case of the
/// files.</param>
/// <param name="HoleZones">The zones of the system of the volume that the holes of its file name, in the order of the
/// system file.</param>
internal sealed record VolumeMarkSources(string File, IReadOnlyList<SectionRef> HoleZones);

/// <summary>The state of a nebula file or an asteroid field file (see <see cref="VolumeCommands.FileState"/>).</summary>
internal enum VolumeFileKind
{
    /// <summary>A whole file of the active mod with one user or none.</summary>
    Own,

    /// <summary>A file of the base game or of a lower mod with one user or none. An edit goes into a patch of it.</summary>
    Patch,

    /// <summary>A file that two or more items use. An edit changes each of them.</summary>
    Shared,
}

/// <summary>The state of a nebula file or an asteroid field file.</summary>
/// <param name="Users">The <c>[Nebula]</c> and <c>[Asteroids]</c> sections that name the file.</param>
internal sealed record VolumeFileState(VolumeFileKind Kind, IReadOnlyList<SectionRef> Users);

/// <summary>One key of a section of a volume file, as a row of the Inspector shows it.</summary>
/// <param name="Key">The INI key.</param>
/// <param name="Label">The plain name of the key.</param>
/// <param name="Tooltip">What the key does.</param>
internal sealed record VolumeKeyRow(string Key, string Label, string Tooltip);

/// <summary>One section of a volume file, as the Inspector shows it.</summary>
/// <param name="Label">The plain name of the section.</param>
/// <param name="Tooltip">What the section does.</param>
/// <param name="Help">The text of the info icon of the section: what it is and what it writes.</param>
/// <param name="Keys">The keys of the rule data of the section type that a game reads, in the order of the rule
/// data.</param>
/// <param name="NotRead">The keys of the section type that no game reads.</param>
/// <param name="OtherLines">The number of lines whose key the rule data does not know. Only the raw INI block shows
/// them.</param>
internal sealed record VolumeFileSection(SectionRef Section, string Label, string Tooltip, HelpText Help,
    IReadOnlyList<VolumeKeyRow> Keys, IReadOnlyList<VolumeKeyRow> NotRead, int OtherLines);

/// <summary>One line of a hole, as the Inspector shows it.</summary>
/// <param name="Label">The plain name of the key of the line.</param>
/// <param name="Tooltip">What the key does.</param>
/// <param name="Value">The values of the line.</param>
internal sealed record VolumeValueRow(string Label, string Tooltip, string Value);

/// <summary>One hole of a volume file.</summary>
/// <param name="Zone">The zone of the hole, from its first line.</param>
/// <param name="Values">The lines of the hole after its first line, in file order.</param>
internal sealed record VolumeHoleView(string Zone, IReadOnlyList<VolumeValueRow> Values);
