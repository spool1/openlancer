using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ImGuiNET;
using LibreLancer.Data.GameData.World;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.IO;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Scene;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Inspector page of a nebula or an asteroid field (section 10.1 of the M22 design, section F of the fields
/// design). As in a Unity GameObject, the item is its <c>[Nebula]</c> or <c>[Asteroids]</c> section, and its zone is its
/// Transform. Its file is an asset that items share, as a Unity material. The page has these sections:
/// <list type="bullet">
/// <item>The item section: the zone and the file with its list picker. The zone is a key entry, so its row is read-only,
/// with a button that selects the zone. A row tells the state of the file: an own file of the active mod, a lower file
/// that an edit patches, or shared.</item>
/// <item>Area: the transform, the shape and the size of the zone, bound to the section of the zone.</item>
/// <item>Holes: the holes of the file in W, with the values of each hole. The rows are read-only (owner decision K9),
/// because the lines of a hole belong together. The agent tools change the holes. A file without holes shows a note
/// that names the agent tool that cuts a hole.</item>
/// <item>One section for each section of the file with a row (UI rules 1, 9 and 10). It has an info icon, and each row
/// has a plain label and a tooltip. The rows take edits. A multi-line key keeps its text field with one line for each
/// line of the key. A section whose keys no game reads shows only in the next section (UI rule 4).</item>
/// <item>"Not read by the games": a closed section with the keys that no game reads (UI rule 4).</item>
/// </list>
/// The panel adds the loaded values and the raw INI blocks of the item section, the zone section and the sections of
/// the file. The first edit of a file that other items use asks first, once in each selection (see
/// <see cref="SharedFileQuestion"/>). A section of the file that the user selects alone shows the same rows (see
/// <see cref="DrawSection"/>).
/// </summary>
internal sealed class FieldPage(EditorWindow window, PropertyGrid grid)
{
    private const string FileNote = "When you pick another file, the Scene shows it at once.";

    /// <summary>The info icon of the Holes section.</summary>
    internal static readonly HelpText HolesHelp = new("Holes",
        "The holes of the nebula or the field. Each hole is a zone of the system with lines of its own in the file.",
        "The rows are read-only, because the lines of a hole belong together. The agent tools scene_cut_hole and " +
        "scene_set_hole change the holes.");

    /// <summary>The note of the Holes section of a file without holes. The editor has no hand tool that cuts a
    /// hole.</summary>
    internal const string NoHolesNote =
        "No holes. The agent tool scene_cut_hole cuts a hole. Start the agent server with Agent > Start agent server.";

    /// <summary>The info icon of the section of the keys that no game reads.</summary>
    internal static readonly HelpText NotReadHelp = new("Not read by the games",
        "Keys that the retail games and OpenLancer Play do not read. A value of such a key has no effect in a game.",
        "The rows write the lines of these keys in the sections of the file.");

    /// <summary>The tooltip of the row of the state of the file.</summary>
    internal const string FileStateTip =
        "Who owns the file. The active mod writes an own file as a whole. An edit of a file of the base game or of a " +
        "lower mod goes into a patch. An edit of a shared file changes each item that uses it.";

    private readonly SectionExtras extras = new(window, grid);
    private readonly UsedBySection usedBy = new(window, grid);

    // The view of the file of the item, for one version of the edit view.
    private (EditorSession? Session, int Version, string? Path, bool Nebula) fileVersion;
    private FileView fileView = FileView.None;

    /// <summary>Forgets the view of the last file. Call it when the profile closes.</summary>
    public void Reset()
    {
        fileVersion = default;
        fileView = FileView.None;
    }

    /// <param name="item">The <see cref="Nebula"/> or the <see cref="AsteroidField"/>.</param>
    /// <param name="section">The <c>[Nebula]</c> or <c>[Asteroids]</c> section of the item in W, or null.</param>
    public void Draw(object item, SectionRef? section)
    {
        var zone = SceneItems.ZoneOf(item);
        var zoneSection = zone == null ? null : window.SectionOf(zone);
        var kind = window.Scene.KindOf(item) ?? ObjectKinds.Unknown;
        var file = FileOf(item, section);
        Item(item, kind, zone, section, file);
        if (zone != null)
        {
            Area(item, zone, zoneSection);
        }

        Holes(file, emptyNote: file.State != null);
        Sections(file);
        NotRead(file);
        if (section != null)
        {
            // The lines that name the zone of the item (decision D246 of the M3 design).
            usedBy.Draw(section, item.GetType().Name);
            extras.Draw([section], item.GetType().Name, moreKeys: true);
        }
    }

    /// <summary>
    /// True for a section that <see cref="DrawSection"/> shows: a section of a nebula file or an asteroid field file in
    /// W.
    /// </summary>
    internal static bool ShowsSection(EditSession edits, SectionRef section) => SectionViewOf(edits, section) != null;

    /// <summary>
    /// The model of one section of a nebula file or an asteroid field file that the user selects alone, or null for a
    /// section of another file (see <see cref="VolumeCommands.SectionOf"/>). It has the state of the file, and the
    /// section with its plain labels, or the holes of an <c>[Exclusion Zones]</c> section.
    /// </summary>
    internal static FileView? SectionViewOf(EditSession edits, SectionRef section) =>
        VolumeCommands.SectionOf(edits, section) is { } view
            ? new FileView(null, VolumeCommands.FileState(edits, section.Path), view.Sections, view.Holes)
            : null;

    /// <summary>
    /// The page of one section of a nebula file or an asteroid field file that the user selects alone. Examples are a
    /// click on a problem in the Console and the follow mode of an agent edit. The page has the same rows with plain
    /// labels as the page of the nebula or the field (AGENTS.md UI rules 1, 9 and 10). An <c>[Exclusion Zones]</c>
    /// section shows its holes. The panel adds the raw INI block.
    /// </summary>
    public void DrawSection(SectionRef section)
    {
        if (window.Session is not { } session)
        {
            return;
        }

        if (SectionViewOf(session.Edits, section) is not { } view)
        {
            PanelStates.Message(SchemaPage.NoSection);
            return;
        }

        Holes(view, emptyNote: false);
        Sections(view);
        NotRead(view);
    }

    /// <summary>The sections of the file of the item in W, for the raw INI blocks of the panel.</summary>
    /// <param name="section">The <c>[Nebula]</c> or <c>[Asteroids]</c> section of the item in W, or null.</param>
    public IReadOnlyList<SectionRef> FileSectionsOf(object item, SectionRef? section) =>
        window.Session is { } session ? FileSections(session.Edits, FileValue(session.Edits, section, item)) : [];

    /// <summary>
    /// The file that the item reads, or null when it has none. It is the last <c>file</c> line of its section in W, so
    /// the page follows a pick before the save. Without such a line, it is the file that the system loaded with.
    /// </summary>
    internal static string? FileValue(EditSession? edits, SectionRef? section, object item)
    {
        if (section != null && edits?.Get(section) is { } view && view.Lines("file") is { Count: > 0 } lines &&
            lines[^1].Values is [var value, ..] && value.ToString()!.Trim() is { Length: > 0 } text)
        {
            return text;
        }

        return SceneItems.FileOf(item) is { Length: > 0 } loaded ? loaded : null;
    }

    /// <summary>The sections of W of the file that a <c>file</c> value names, in file order. The value is a path below
    /// the data folder, as the engine reads it (Schema/Universe/Nebula.cs:38-45). Empty when the edit view has no such
    /// file.</summary>
    internal static IReadOnlyList<SectionRef> FileSections(EditSession edits, string? file) =>
        file != null && ThnReferences.PathOf(file) is { } path ? edits.Sections(path) : [];

    /// <summary>
    /// The text of the row of the state of the file (section F of the fields design). It is "Own file of the active
    /// mod", <see cref="LowerFileText"/> or "Shared by {n} items". Null without a state, for example for a file that does
    /// not exist.
    /// </summary>
    internal static string? FileStateText(VolumeFileState? state) => state == null
        ? null
        : state.Kind switch
        {
            VolumeFileKind.Own => "Own file of the active mod",
            VolumeFileKind.Patch => LowerFileText,
            _ => $"Shared by {state.Users.Count} items",
        };

    /// <summary>The state of a file of the base game or of a lower mod with one user. The text is true before the first
    /// edit too, when the active mod has no patch of the file yet.</summary>
    internal const string LowerFileText = "File of the base game or of a lower mod. An edit goes into a patch.";

    /// <summary>
    /// The model of the file of an item: the state of the file, its sections and its holes in W (see
    /// <see cref="VolumeCommands"/>). <see cref="FileView.None"/> without a file.
    /// </summary>
    /// <param name="file">The <c>file</c> value of the item (see <see cref="FileValue"/>), or null.</param>
    /// <param name="nebula">True for a nebula, false for an asteroid field.</param>
    internal static FileView ViewOf(EditSession edits, string? file, bool nebula)
    {
        if (file == null || ThnReferences.PathOf(file) is not { } path)
        {
            return FileView.None;
        }

        return new FileView(file, VolumeCommands.FileState(edits, path), VolumeCommands.FileSections(edits, path, nebula),
            VolumeCommands.Holes(edits, path, nebula));
    }

    /// <summary>
    /// The notes of the Area section. A shared zone changes the other item too. OpenLancer Play draws no cloud outside a
    /// box, cylinder or ring nebula, and the result in the retail games is not known. A field draws its asteroids only
    /// near the camera.
    /// </summary>
    /// <param name="name">The display name of an item.</param>
    internal static IReadOnlyList<string> AreaNotes(object item, SystemIndex? index, Func<object, string> name)
    {
        var notes = new List<string>();
        if (SceneItems.ZoneOf(item) is not { } zone)
        {
            return notes;
        }

        foreach (var use in index?.UsesOf(zone) ?? [])
        {
            if (!ReferenceEquals(use.Item, item) && use.Kind is ZoneUseKind.AsteroidField or ZoneUseKind.Nebula)
            {
                var other = use.Kind == ZoneUseKind.AsteroidField ? "asteroid field" : "nebula";
                notes.Add($"The {other} {name(use.Item)} uses this zone too. A change of the area changes both.");
            }
        }

        switch (item)
        {
            case Nebula when zone.Shape is not (ShapeKind.Sphere or ShapeKind.Ellipsoid):
                notes.Add("OpenLancer Play draws no cloud outside a box, cylinder or ring nebula. The result in the retail " +
                          "games is not known.");
                break;
            case AsteroidField field:
                notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"Asteroids draw only within {field.FillDist:0.###} m of the camera."));
                break;
        }

        return notes;
    }

    /// <summary>The view of the file of the item, made once for each version of the edit view.</summary>
    private FileView FileOf(object item, SectionRef? section)
    {
        if (window.Session is not { } session)
        {
            return FileView.None;
        }

        var file = FileValue(session.Edits, section, item);
        var version = (session, session.Version, file, item is Nebula);
        if (fileVersion != version)
        {
            fileView = ViewOf(session.Edits, file, item is Nebula);
            fileVersion = version;
        }

        return fileView;
    }

    /// <summary>The section of the item: the zone, the file and the state of the file.</summary>
    private void Item(object item, ObjectKind kind, Zone? zone, SectionRef? section, FileView file)
    {
        if (!grid.BeginSection("Field.Item", kind.Icon, kind.Label))
        {
            return;
        }

        using (grid.Bind(section))
        {
            grid.Reference("Zone", zone == null ? ObjectKinds.Of(ZoneRole.Other) : window.Scene.KindOf(zone)!,
                zone?.Nickname, zone == null ? null : Name(zone), zone, "zone");
            grid.SetNextNote(FileNote);
            grid.Text("File", SceneItems.FileOf(item), "file");
        }

        if (file.Value != null && FileStateText(file.State) is { } state)
        {
            grid.Help(file.State!.Kind == VolumeFileKind.Shared
                ? $"{FileStateTip}\n\nItems that use it: {string.Join(", ", file.State.Users.Select(VolumeCommands.UserName))}."
                : FileStateTip);
            grid.Text("File state", state);
        }

        grid.EndSection();
    }

    /// <summary>The zone of the item as its area: the rows of the zone page, bound to the section of the zone.</summary>
    private void Area(object item, Zone zone, SectionRef? zoneSection)
    {
        if (!grid.BeginSection("Field.Area", EditorIcons.VectorSquare, "Area"))
        {
            return;
        }

        using (grid.Bind(zoneSection))
        {
            ZonePage.TransformRows(grid, zone);
            ZonePage.ShapeRows(grid, zone);
        }

        foreach (var note in AreaNotes(item, window.Scene.Index, Name))
        {
            grid.Row("Note", () => ImGui.TextWrapped(note));
        }

        if (grid.Link("Zone", zone.Nickname, "Select the zone"))
        {
            window.Selection = zone;
        }

        grid.EndSection();
    }

    /// <summary>The holes of the file in W, each with its zone and the values of its lines. The rows are
    /// read-only.</summary>
    /// <param name="emptyNote">True to show the section with <see cref="NoHolesNote"/> when the file has no
    /// holes.</param>
    private void Holes(FileView file, bool emptyNote)
    {
        if (file.Holes.Count == 0 && !emptyNote ||
            !grid.BeginSection("Field.Holes", EditorIcons.Ban, "Holes", false, HolesHelp))
        {
            return;
        }

        if (file.Holes.Count == 0)
        {
            grid.NoteRow(NoHolesNote);
            grid.EndSection();
            return;
        }

        var system = window.Scene.Index?.System;
        var zones = system?.Zones ?? [];
        // A hole names a zone of a system that uses the file. So only such a system can miss the zone of a hole.
        var usesFile = UsesFile(file, system == null ? null : window.Session?.Edits.SystemPath(system.Nickname));
        var number = 0;
        foreach (var hole in file.Holes)
        {
            grid.SubHeading($"Hole {++number}");
            var kind = ObjectKinds.Of(ZoneRole.Exclusion);
            if (zones.FirstOrDefault(z => string.Equals(z.Nickname, hole.Zone, StringComparison.OrdinalIgnoreCase)) is
                { } zone)
            {
                grid.Reference("Zone", window.Scene.KindOf(zone) ?? kind, zone.Nickname, Name(zone), zone);
            }
            else
            {
                grid.ReferenceTo("Zone", kind, hole.Zone, null, null, missing: usesFile);
            }

            foreach (var value in hole.Values)
            {
                grid.Help(value.Tooltip);
                grid.Text(value.Label, value.Value);
            }
        }

        grid.EndSection();
    }

    /// <summary>
    /// True when a system file has a user of the file of a view. The holes of the file name zones of the systems that
    /// use it. So a hole zone that such a system does not have is missing, and another system cannot tell.
    /// </summary>
    /// <param name="systemPath">The install path of the system file, or null.</param>
    internal static bool UsesFile(FileView file, string? systemPath) =>
        systemPath != null && file.State?.Users.Any(u => VfsPath.Comparer.Equals(u.Path, systemPath)) == true;

    /// <summary>
    /// The sections of the file that have a section of the page: each section with a key that a game reads or with a
    /// line of another key. The keys of a section whose keys no game reads show only in the closed section "Not read by
    /// the games" (UI rule 4). An example is <c>[properties]</c>, whose only key is <c>flag</c>.
    /// </summary>
    internal static IEnumerable<VolumeFileSection> MainSections(IReadOnlyList<VolumeFileSection> sections) =>
        sections.Where(s => s.Keys.Count > 0 || s.OtherLines > 0);

    /// <summary>A section for each section of the file with a row, with a bound row for each key that a game
    /// reads.</summary>
    private void Sections(FileView file)
    {
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in MainSections(file.Sections))
        {
            var type = section.Section.Id.Type;
            var number = numbers[type] = numbers.GetValueOrDefault(type) + 1;
            var key = $"Field.File.{type}{(number > 1 ? $".{number}" : "")}";
            if (!grid.BeginSection(key, EditorIcons.FolderOpen, section.Label, true, section.Help))
            {
                continue;
            }

            using (grid.Bind(section.Section))
            {
                Rows(section.Keys);
            }

            if (section.OtherLines > 0)
            {
                grid.NoteRow(OtherLinesNote(section.OtherLines));
            }

            grid.EndSection();
        }
    }

    /// <summary>The closed section of the keys that no game reads, with a subheading for each section of the
    /// file.</summary>
    private void NotRead(FileView file)
    {
        var sections = file.Sections.Where(s => s.NotRead.Count > 0).ToList();
        if (sections.Count == 0 || !grid.BeginSection("Field.NotRead", EditorIcons.EyeSlash, NotReadHelp.Title, false,
                NotReadHelp))
        {
            return;
        }

        foreach (var section in sections)
        {
            grid.SubHeading(section.Label);
            using (grid.Bind(section.Section))
            {
                Rows(section.NotRead);
            }
        }

        grid.EndSection();
    }

    /// <summary>A bound row with the plain label and the tooltip of each key.</summary>
    private void Rows(IReadOnlyList<VolumeKeyRow> keys)
    {
        foreach (var key in keys)
        {
            grid.Help(key.Tooltip);
            grid.Text(key.Label, null, key.Key);
        }
    }

    /// <summary>The note of a section of the file with lines whose key the editor does not know.</summary>
    internal static string OtherLinesNote(int count) =>
        count == 1
            ? "1 line has a key that OpenLancer does not read. The Raw INI section shows it."
            : $"{count} lines have keys that OpenLancer does not read. The Raw INI section shows them.";

    /// <summary>The name of an item of the open system: its name, or else its file name or nickname.</summary>
    private string Name(object item) =>
        window.Session?.ItemName(item) is { Length: > 0 } name ? name : SceneItems.FallbackName(item) ?? "";

    /// <summary>The model of the file of an item (see <see cref="ViewOf"/>).</summary>
    /// <param name="Value">The <c>file</c> value of the item, or null without a file.</param>
    /// <param name="State">The state of the file, or null when the edit view has no section of it.</param>
    /// <param name="Sections">The sections of the file without the holes.</param>
    /// <param name="Holes">The holes of the file.</param>
    internal sealed record FileView(string? Value, VolumeFileState? State, IReadOnlyList<VolumeFileSection> Sections,
        IReadOnlyList<VolumeHoleView> Holes)
    {
        /// <summary>The view of an item without a file.</summary>
        public static readonly FileView None = new(null, null, [], []);
    }
}
