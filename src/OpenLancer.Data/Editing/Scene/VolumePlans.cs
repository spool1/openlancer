using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using UniverseSchema = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>
/// The plans of the nebulae and the asteroid fields (content phases C6 and C7). They make a new item from a template,
/// give an item its own file, and delete a file that no item uses. They also cut, change and remove holes, and set the
/// nav map look of a zone. They change the sections of a file, the asteroids and the mining loot. Each plan gives one
/// command. The command runs as one entry of the edit history, also when
/// it changes several files and the text of the mod. Duplicate in the Scene copies nebulae and fields with their zones
/// (see <see cref="ScenePlans.Duplicate"/>), and it uses the file copy of this class.
/// </summary>
/// <remarks>
/// <para>A nebula or an asteroid field is a <c>[Nebula]</c> or an <c>[Asteroids]</c> section of a system file. Its zone
/// is its Transform. Its file is an asset that sections share, as a Unity material is an asset that renderers share. A
/// file with two or more users is shared (see <see cref="FieldFiles.UsersOf"/>). A change of a shared file asks first
/// (see <see cref="AskWhenShared(EditSession, EditPlan, string, SectionRef?)"/>).</para>
/// <para>Retail facts: the game drops a nebula or a field without its zone. A hole of a file names a zone of the
/// system of the user of the file. The game reads at most 63 characters of the zone of a nebula or a field.</para>
/// <para>A hole is a run of <c>[Exclusion Zones]</c> in the file, and the run names a zone of the system. A hole is a
/// component of the item that names a zone, as a Unity collider names a mesh. So a remove of a hole keeps the zone, as
/// Remove Component keeps the GameObject. A hole of a nebula is a sphere, because the retail games log a data error
/// for another shape. The nav map draws a zone with a hole bit black, whatever its other look bits. A retail hole of a
/// nebula carries the bit 65536, and a retail hole of a field carries 131072. A hole of both carries both bits.</para>
/// <para>The retail games read the sections of a file in their order (see <see cref="VolumeSections"/>). So a new
/// section goes to its retail place in a whole file of the active mod. A patch adds a section at the end of the file,
/// so the plan moves each section that must come after it. Only the moving asteroids drop mining loot.</para>
/// <para>A new file goes to <c>SOLAR\NEBULA</c> or <c>SOLAR\ASTEROIDS</c> in the folder of the active mod (see
/// <see cref="ContentPaths.NewVolumeFile"/>). Its <c>[Nebula]</c> or <c>[Asteroids]</c> names it relative to the data
/// folder.</para>
/// </remarks>
public static partial class VolumePlans
{
    /// <summary>The detail code of a template or an item that is not a nebula or an asteroid field.</summary>
    public const string NotAVolume = "NotAVolume";

    /// <summary>The detail code of a template of the other kind, or of a nebula where a plan needs an asteroid
    /// field.</summary>
    public const string KindMismatch = "KindMismatch";

    /// <summary>The detail code of a zone that already holds an item of the kind.</summary>
    public const string ZoneHolds = "ZoneHolds";

    /// <summary>The detail code of a zone shape that the kind does not take.</summary>
    public const string ShapeNotAllowed = "ShapeNotAllowed";

    /// <summary>The detail code of a file name with a shared file.</summary>
    public const string NoFileName = "NoFileName";

    /// <summary>The detail code of a system without a file in the edit view, or with a read-only file.</summary>
    public const string SystemNoFile = "SystemNoFile";

    /// <summary>The detail code of a new zone without a position.</summary>
    public const string NeedsPosition = "NeedsPosition";

    /// <summary>The detail code of a template or an item without a file or a zone to copy.</summary>
    public const string TemplateIncomplete = "TemplateIncomplete";

    /// <summary>The detail code of a delete of a file that an item uses.</summary>
    public const string FileInUse = "FileInUse";

    /// <summary>The detail code of a delete of a file that is not a nebula or field file of the active mod.</summary>
    public const string NotOwnFile = "NotOwnFile";

    /// <summary>The keys of the zone of the template that a new zone does not copy. These are the place, the shape, the
    /// size, the texts and the comment, because the comment tells about the template zone. The keys of the encounters,
    /// the factions, the trade lanes and the paths do not go either. So the new zone gets the nav map look, the map
    /// color, the music, the space dust and the damage of the template.</summary>
    private static readonly HashSet<string> ZoneKeysNotCopied = new(StringComparer.OrdinalIgnoreCase)
    {
        "nickname", "pos", "rotate", "shape", "size", "ids_name", "ids_info", "comment", "encounter", "faction",
        "faction_weight", "density_restriction", "path_label", "usage", "lane_id", "tradelane_attack",
    };

    /// <summary>The key of a zone that holds its nav map look and its hole bits (see <see cref="MapLook"/>).</summary>
    internal const string FlagsKey = "property_flags";

    /// <summary>
    /// Plans a new nebula or asteroid field in a system from a template, as one entry of the edit history. The entry is
    /// "Create nebula &lt;zone&gt;" or "Create asteroid field &lt;zone&gt;".
    /// </summary>
    /// <remarks>
    /// <para>The entry adds, in this order:</para>
    /// <list type="number">
    /// <item>A new zone, unless the request names a zone of the system (see <see cref="VolumeZone"/>). Its first lines
    /// come from the zone builder of the Scene (see <see cref="ScenePlans.ZoneLines"/>). Then come the keys of the zone of
    /// the template except the keys that a new zone does not copy, for example the encounters. The nickname is the first
    /// free <c>Zone_&lt;system&gt;_nebula_&lt;n&gt;</c> or <c>Zone_&lt;system&gt;_field_&lt;n&gt;</c>.</item>
    /// <item>With <see cref="VolumeFileMode.Copy"/>, a new whole file of the active mod with the sections of the file of
    /// the template in their order (see <see cref="NewFilePath"/>). The <c>[Exclusion Zones]</c> section has no holes,
    /// because each hole names a zone at the place of the template. The <c>[LootableZone]</c> sections with a zone go
    /// for the same reason. With <see cref="VolumeFileMode.Share"/>, the new item names the file of the template.</item>
    /// <item>The <c>[Nebula]</c> or <c>[Asteroids]</c> section at the end of the system file, with <c>file</c> and
    /// <c>zone</c>. The order of these sections has no effect, so the patch of a retail system file holds only the new
    /// sections.</item>
    /// </list>
    /// <para>The name and the infocard of the zone go into the text of the active mod. A map look replaces the look bits
    /// of the zone and keeps its other bits (see <see cref="MapLook.With"/>). Without a look, a new zone has the look of
    /// the zone of the template, and a zone of the system keeps its look. A new zone is not a hole, so it does not get
    /// the hole bits of the zone of the template. Without other bits, it gets no <c>property_flags</c> line.</para>
    /// </remarks>
    /// <param name="system">The nickname of the system.</param>
    /// <param name="template">The <c>[Nebula]</c> or <c>[Asteroids]</c> section of any system to copy the look
    /// from.</param>
    /// <param name="fileName">The name of the new file without <c>.ini</c>, or null for the next free name. Only
    /// <see cref="VolumeFileMode.Copy"/> takes it.</param>
    /// <param name="mapLook">A name of <see cref="MapLook.Names"/>, or null.</param>
    public static VolumePlan Create(EditSession session, string system, VolumeKind kind, SectionRef template,
        VolumeFileMode fileMode, string? fileName, VolumeZone zone, string? mapLook = null)
    {
        var nebula = kind == VolumeKind.Nebula;
        var type = TypeOf(nebula);
        var plan = new VolumePlan($"Create {Word(nebula)}");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (session.ActiveMod is not { } active)
            return plan.Refuse("", "The profile has no active mod.");
        if (ScenePlans.SystemFileProblem(session, system.Trim(), out var path) is { } fileProblem)
            return plan.Refuse(fileProblem.Source, fileProblem.Message, detail: SystemNoFile);
        system = session.SystemNicknameOf(path) ?? system.Trim();
        if (fileMode == VolumeFileMode.Share && fileName != null)
            return plan.Refuse(path, "A file name works only when the new item gets a copy of the file of the template. A " +
                                     "shared file keeps its name. Give no file name, or copy the file.", detail: NoFileName);
        if (session.Get(template) is not { } templateView || !SceneSections.IsVolume(session, template))
            return plan.Refuse(path, $"The template {Name(template)} is not a nebula or an asteroid field. Give the " +
                                     "[Nebula] or the [Asteroids] section of a system as the template.", template, NotAVolume);
        var templateLabel = Label(template);
        if (VolumeChecks.KindOf(template.Id.Type) != nebula)
            return plan.Refuse(path, $"The template is {templateLabel}, but the new item is {Article(nebula)}. Give a " +
                                     "template of the same kind.", template, KindMismatch);
        if (SceneSections.Last(templateView, "file") is not { } templateFile || FileOf(session, templateView) is not var
            (sourcePath, sourceSections))
            return plan.Refuse(path, $"{Cap(templateLabel)} names no file that exists, so it has no look to copy. Give " +
                                     "another template.", template, TemplateIncomplete);

        var binary = session.IsBinaryFile(path);
        var problems = new List<string>();
        var texts = new SectionCopies(session, problems.Add);
        var commands = new List<EditCommand>();
        var adds = new List<SectionRef>();
        var changes = new List<SectionRef>();
        var warnings = new List<Diagnostic>();
        Refusal? refusal;
        SectionRef zoneRef;
        if (zone.Existing is { } existing)
        {
            if (ExistingZone(session, path, system, existing, nebula, zone, mapLook, out refusal) is not { } edits)
                return plan.Refuse(path, refusal!.Message, refusal.Target ?? existing, refusal.Detail);
            commands.AddRange(edits);
            zoneRef = existing;
            if (edits.Count > 0)
                changes.Add(existing);
        }
        else
        {
            if (NewZone(session, path, system, template, templateView, nebula, zone, mapLook, binary, texts, out refusal) is not
                var (zoneId, entries))
                return plan.Refuse(path, refusal!.Message, refusal.Target, refusal.Detail);
            commands.Add(EditCommand.AddSection(path, SceneSections.ZoneType, entries));
            zoneRef = new SectionRef(path, zoneId);
            adds.Add(zoneRef);
            warnings.AddRange(ScenePlans.DanglingWarnings(session, zoneId.Key!, path));
        }
        var zoneName = zoneRef.Id.Key!;
        var volume = new SectionRef(path, new SectionIdentity(type, zoneName));

        string file;
        var fileValue = templateFile;
        if (fileMode == VolumeFileMode.Share)
            file = sourcePath;
        else
        {
            if (NewFilePath(session, active.Id, type, system, sourcePath, fileName, null, out refusal) is not { } newPath)
                return plan.Refuse(path, refusal!.Message, detail: refusal.Detail);
            var leftHoles = new List<string>();
            var leftLoot = new List<string>();
            commands.Add(texts.CopyTo(newPath, FileCopy(sourceSections, _ => null, _ => null, leftHoles, leftLoot),
                newFile: true));
            if (leftHoles.Count > 0)
                warnings.Add(Diagnostic.Warning(newPath, $"The new {Word(nebula)} starts without holes. The template has " +
                                                         $"{Plural.Count(leftHoles.Count, "hole")}, and each hole names a " +
                                                         "zone at the place of the template. Use scene_cut_hole to cut " +
                                                         "holes in the new item.") with { Target = volume });
            if (leftLoot.Count > 0)
                warnings.Add(Diagnostic.Warning(newPath, "The new asteroid field keeps only the loot of the whole field. " +
                                                         "The template also has loot for " +
                                                         $"{Plural.Count(leftLoot.Count, "zone")} at the place of the " +
                                                         "template.") with { Target = volume });
            file = newPath;
            fileValue = ContentPaths.DataValue(newPath)!;
            plan.NewFiles = [newPath];
        }

        if (ScenePlans.Entries([("file", fileValue), ("zone", zoneName)], binary, out var lineError) is not { } volumeEntries)
            return plan.Refuse(path, lineError!);
        commands.Add(EditCommand.AddSection(path, type, volumeEntries));
        adds.Add(volume);
        if (problems.Count > 0)
            return plan.Refuse(path, problems[0]);
        commands.AddRange(texts.Commands);

        plan.Label = $"Create {Word(nebula)} {zoneName}";
        plan.Volume = volume;
        plan.Zone = zoneRef;
        plan.File = file;
        plan.Adds = adds;
        plan.Changes = changes;
        plan.Warnings = warnings;
        plan.SelectAfter = volume;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Plans a new whole file of the active mod for one nebula or asteroid field, as the Unity step "make the material
    /// unique". The file is a copy of the file of the item, and the <c>file</c> line of the item names the copy. The
    /// other users keep the old file. Without other users, the plan still makes the file: a mod can then stop patching a
    /// retail file. The entry is "Give &lt;item&gt; its own file".
    /// </summary>
    /// <remarks>The copy keeps each hole and each loot zone whose zone the system of the item has. Another system can use
    /// the file too. A hole or a loot zone that names a zone of that system goes, and a warning names the zones and the
    /// system. A hole of a zone that no system has stays, so the checks still show it. A file of the active mod that
    /// only this item uses gives no change.</remarks>
    /// <param name="volume">The <c>[Nebula]</c> or <c>[Asteroids]</c> section.</param>
    /// <param name="fileName">The name of the new file without <c>.ini</c>, or null for the next free name.</param>
    public static VolumePlan MakeUnique(EditSession session, SectionRef volume, string? fileName = null)
    {
        var plan = new VolumePlan("Give an item its own file");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (session.ActiveMod is not { } active)
            return plan.Refuse("", "The profile has no active mod.");
        if (session.Get(volume) is not { } view || !SceneSections.IsVolume(session, volume))
            return plan.Refuse(volume.Path, $"{Name(volume)} is not a nebula or an asteroid field. Give the [Nebula] or " +
                                            "the [Asteroids] section of a system.", volume, NotAVolume);
        var nebula = VolumeChecks.KindOf(volume.Id.Type) == true;
        var label = Label(volume);
        plan.Label = $"Give {label} its own file";
        if (view.ReadOnlyReason is { } reason)
            return plan.Refuse(volume.Path, $"{volume.Id}: {reason}", volume);
        if (FileOf(session, view) is not var (sourcePath, sourceSections))
            return plan.Refuse(volume.Path, $"{Cap(label)} names no file that exists, so it has no file to copy.", volume,
                TemplateIncomplete);
        if (session.FieldFiles.IsOwnFile(sourcePath) && session.FieldFiles.UsersOf(sourcePath).All(u => u.Equals(volume)))
            return plan.Refuse(volume.Path, $"The file {sourcePath} is already a separate file of the active mod.", volume,
                MarketPlans.NoChange);
        var system = session.SystemNicknameOf(volume.Path) ?? SceneSections.FileName(volume.Path);
        if (NewFilePath(session, active.Id, TypeOf(nebula), system, sourcePath, fileName, null, out var refusal) is not
            { } newPath)
            return plan.Refuse(volume.Path, refusal!.Message, volume, refusal.Detail);

        var zones = ZoneNames(session, volume.Path);
        var others = session.FieldFiles.OwnersOf(sourcePath)
            .Where(o => !VfsPath.Comparer.Equals(o, volume.Path))
            .Select(o => (Path: o, Zones: ZoneNames(session, o)))
            .ToList();
        string? Kept(string zone) => zones.Contains(zone) || !others.Any(o => o.Zones.Contains(zone)) ? zone : null;
        var leftHoles = new List<string>();
        var leftLoot = new List<string>();
        var problems = new List<string>();
        var texts = new SectionCopies(session, problems.Add);
        var copy = texts.CopyTo(newPath, FileCopy(sourceSections, Kept, Kept, leftHoles, leftLoot), newFile: true);
        if (problems.Count > 0)
            return plan.Refuse(volume.Path, problems[0], volume);

        plan.Warnings = OtherSystemWarnings(session, volume, others, leftHoles, leftLoot);
        plan.Volume = volume;
        plan.File = newPath;
        plan.NewFiles = [newPath];
        plan.Changes = [volume];
        plan.SelectAfter = volume;
        plan.Command = EditCommand.Group(plan.Label,
        [
            copy, EditCommand.SetLinesFromText(volume, "file", [ContentPaths.DataValue(newPath)!]), .. texts.Commands,
        ], session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Plans the delete of a nebula file or an asteroid field file of the active mod that no item uses. The delete is
    /// one entry of the edit history. Unity keeps a material asset when its last user goes, so a file stays until this
    /// delete. One Undo gives the file back, and the save removes it.
    /// </summary>
    /// <remarks>The plan refuses a file that a <c>[Nebula]</c> or an <c>[Asteroids]</c> section names. It also refuses
    /// a shape file of the texture panels. The file must be in a folder of the nebula and field files of the active mod
    /// (see <see cref="ContentPaths.VolumeFolders"/>).</remarks>
    /// <param name="path">The install path of the file.</param>
    public static VolumePlan DeleteFile(EditSession session, string path)
    {
        var normal = VfsPath.Normalize(path) ?? path;
        var plan = new VolumePlan($"Delete file {SceneSections.FileName(normal)}");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (session.ActiveMod is not { } active || !ContentPaths.InVolumeFolder(normal, active.Id) ||
            session.WorkingSections(normal) is not { } sections || VolumeSections.IsShapeFile(sections))
            return plan.Refuse(normal, $"The file {normal} is not a nebula file or an asteroid field file of the active " +
                                       "mod. The editor deletes only the nebula and field files that the active mod makes.",
                detail: NotOwnFile);
        var users = session.FieldFiles.UsersOf(normal);
        if (users.Count > 0)
            return plan.Refuse(normal, $"The file {normal} is the file of {SceneSections.Join(users.Select(Label))}. Delete " +
                                       "these items first, or give them another file.", users[0], FileInUse);
        plan.File = normal;
        plan.RemovedFiles = [normal];
        plan.Command = EditCommand.Group(plan.Label, [EditCommand.DeleteFile(normal)], session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Makes a plan that changes a nebula file or an asteroid field file ask first, when two or more items use the
    /// file. This is owner decision O31. Unity warns in the same way when a change of an asset changes other objects.
    /// The question names the file and the other users, and the tool <c>scene_make_volume_unique</c> that gives the
    /// item a file of its own. An agent then needs <c>confirm: true</c>. A file with one user or none does not ask.
    /// </summary>
    /// <param name="path">The install path of the file that the plan changes.</param>
    /// <param name="through">The item through which the plan changes the file, or null for a change of a section of the
    /// file. The question does not name it.</param>
    internal static void AskWhenShared(EditSession session, EditPlan plan, string path, SectionRef? through = null) =>
        AskWhenShared(session, plan, [path], through == null ? [] : [through]);

    /// <summary>
    /// Makes a plan that changes several nebula files or asteroid field files ask first. It asks when two or more items
    /// use one of the files (see <see cref="AskWhenShared(EditSession, EditPlan, string, SectionRef?)"/>). The question
    /// has one sentence for each such file.
    /// </summary>
    /// <param name="paths">The install paths of the files that the plan changes.</param>
    /// <param name="through">The items through which the plan changes the files. The question does not name them. A
    /// file whose users are all among them does not ask.</param>
    internal static void AskWhenShared(EditSession session, EditPlan plan, IReadOnlyList<string> paths,
        IReadOnlyCollection<SectionRef> through)
    {
        var texts = paths.Select(p => SharedText(session, p, through, u => ItemRefs.Canonical(session, u)))
            .OfType<string>().ToList();
        if (texts.Count == 0)
            return;
        plan.NeedsConfirmation = true;
        plan.Question = $"{string.Join(" ", texts)} Show this to the user and ask first. Or call " +
                        "scene_make_volume_unique first.";
    }

    /// <summary>
    /// The text of the question before a change of a nebula file or an asteroid field file that two or more items use.
    /// Null for a file with one user or none. The text names the file and the other users, and says that the change
    /// changes them too. The agent confirmation and the question of the Inspector use it (see
    /// <see cref="AskWhenShared(EditSession, EditPlan, string, SectionRef?)"/>).
    /// </summary>
    /// <param name="through">The item through which the change goes, or null. The text does not name it.</param>
    /// <param name="name">Gives the name of a user in the text, for example its reference for an agent.</param>
    internal static string? SharedText(EditSession session, string path, SectionRef? through,
        Func<SectionRef, string> name) =>
        SharedText(session, path, through == null ? [] : [through], name);

    /// <summary>The text of the question before a change of a shared file through several items (see
    /// <see cref="SharedText(EditSession, string, SectionRef?, Func{SectionRef, string})"/>). Null also when each user
    /// of the file is one of the items.</summary>
    private static string? SharedText(EditSession session, string path, IReadOnlyCollection<SectionRef> through,
        Func<SectionRef, string> name)
    {
        var users = session.FieldFiles.UsersOf(path);
        if (users.Count < 2)
            return null;
        var others = users.Where(u => !through.Contains(u)).Select(name).ToList();
        return others.Count == 0
            ? null
            : $"The file {VfsPath.Normalize(path) ?? path} is also the file of {SceneSections.Join(others)}. This change " +
              "changes them too.";
    }

    /// <summary>Why a part of a request refuses a plan: the text, the detail code and the section that the text
    /// names.</summary>
    internal sealed record Refusal(string Message, string? Detail = null, SectionRef? Target = null);

    /// <summary>
    /// The commands that a new item makes in a zone of its system: the map look and the texts of the request. Null with
    /// the refusal when the zone cannot hold the item. Then the system has no such zone, or the zone holds an item of
    /// the kind. Or the shape of the zone does not fit the kind.
    /// </summary>
    private static List<EditCommand>? ExistingZone(EditSession session, string path, string system, SectionRef existing,
        bool nebula, VolumeZone zone, string? mapLook, out Refusal? refusal)
    {
        refusal = null;
        if (!VfsPath.Comparer.Equals(existing.Path, path) || !SceneSections.Is(existing.Id.Type, SceneSections.ZoneType) ||
            session.Get(existing) is not { } view || existing.Id.Key is not { } name)
        {
            refusal = new Refusal($"The system {system} has no zone {Name(existing)}. Give a zone of the system, or give " +
                                  "the position of a new zone.", MissionErrors.ItemNotFound);
            return null;
        }
        if (session.Sections(path).FirstOrDefault(s => SceneSections.Is(s.Id.Type, TypeOf(nebula)) &&
                                                      SceneSections.Is(s.Id.Key ?? "", name)) is { } holder)
        {
            refusal = new Refusal($"The zone {name} already holds {Article(nebula)}. A zone holds one nebula and one " +
                                  "asteroid field at most. Give another zone.", ZoneHolds, holder);
            return null;
        }
        var shape = ZoneShapes.Read(session, existing)?.Shape ?? UniverseSchema.ZoneShape.SPHERE;
        if (ShapeProblem(nebula, shape) is { } shapeProblem)
        {
            refusal = new Refusal($"The zone {name} is {SceneSections.WithArticle(ShapeWord(shape))}. {shapeProblem}",
                ShapeNotAllowed);
            return null;
        }
        if ((zone.Name != null || zone.Info != null || mapLook != null) && view.ReadOnlyReason is { } reason)
        {
            refusal = new Refusal($"{name}: {reason}");
            return null;
        }
        var commands = new List<EditCommand>();
        if (mapLook != null)
        {
            var flags = Flags(view.Lines(FlagsKey).LastOrDefault()?.Values);
            if (LookFlags(flags, mapLook, out refusal) is not { } changed)
                return null;
            if (changed != flags)
                commands.Add(EditCommand.SetLinesFromText(existing, FlagsKey, [changed.ToString(CultureInfo.InvariantCulture)]));
        }
        try
        {
            if (TextOf(zone.Name, "name", out refusal) is { } text)
                commands.AddRange(ItemEdits.TextCommands(session, existing, "ids_name", text));
            if (refusal == null && TextOf(zone.Info, "infocard", out refusal) is { } info)
                commands.AddRange(ItemEdits.TextCommands(session, existing, "ids_info", ItemEdits.ToInfocard(info)));
        }
        catch (ArgumentException e)
        {
            refusal = new Refusal(ErrorText.Of(e));
        }
        return refusal == null ? commands : null;
    }

    /// <summary>
    /// The identity and the lines of a new zone for a new item, from the zone of the template and the request. Null with
    /// the refusal when the request gives no position, or when the template has no zone. A wrong shape for the kind, a
    /// wrong size for the shape and a nickname that is not valid also give a refusal.
    /// </summary>
    private static (SectionIdentity Id, List<EntryView> Entries)? NewZone(EditSession session, string path, string system,
        SectionRef template, SectionView templateView, bool nebula, VolumeZone zone, string? mapLook, bool binary,
        SectionCopies texts, out Refusal? refusal)
    {
        refusal = null;
        if (zone.Position is not { } position)
        {
            refusal = new Refusal("Give the position of the new zone, or give a zone of the system.", NeedsPosition);
            return null;
        }
        if (ScenePlans.ZoneOf(session, template) is not { } templateZone || session.Get(templateZone) is not { } zoneView ||
            ZoneShapes.Read(session, templateZone) is not { } read)
        {
            refusal = new Refusal($"{Cap(Label(template))} has no zone in its system file, so it has no zone to copy. Give " +
                                  "another template, or give a zone of the system.", TemplateIncomplete, template);
            return null;
        }
        var templateShape = read.Shape ?? UniverseSchema.ZoneShape.SPHERE;
        var shape = zone.Shape ?? templateShape;
        if (ShapeProblem(nebula, shape) is { } shapeProblem)
        {
            refusal = new Refusal(shapeProblem, ShapeNotAllowed);
            return null;
        }
        var size = zone.Size;
        if (size != null && SizeProblem(shape, size) is { } sizeProblem)
        {
            refusal = new Refusal(sizeProblem, MissionErrors.FieldValue);
            return null;
        }
        size ??= shape == templateShape && Numbers(zoneView.Lines("size").LastOrDefault()?.Values) is { Count: > 0 } same
            ? same
            : ZoneShapes.SizeFor(shape, ZoneShapes.Extent(read));
        if (NewZoneName(session, system, nebula, zone.Nickname, binary, out refusal) is not { } nickname)
            return null;

        var id = new SectionIdentity(SceneSections.ZoneType, nickname);
        var lines = ScenePlans.ZoneLines(nickname, position, shape, size, zone.Rotation);
        if (TextOf(zone.Name, "name", out refusal) is { } name &&
            texts.New(StringKind.String, name, id, "ids_name") is { } nameValue)
            lines.Insert(1, ("ids_name", nameValue.ToString()!));
        if (refusal == null && TextOf(zone.Info, "infocard", out refusal) is { } info &&
            texts.New(StringKind.Infocard, ItemEdits.ToInfocard(info), id, "ids_info") is { } infoValue)
            lines.Add(("ids_info", infoValue.ToString()!));
        if (refusal != null)
            return null;
        if (ScenePlans.Entries(lines, binary, out var error) is not { } entries)
        {
            refusal = new Refusal(error!);
            return null;
        }

        var hasFlags = false;
        foreach (var line in zoneView.Entries.Where(e => !ZoneKeysNotCopied.Contains(e.Name)))
        {
            var values = line.Values;
            if (SceneSections.Is(line.Name, FlagsKey))
            {
                hasFlags = true;
                // The new zone is not a hole, so it does not keep the hole bits. The nav map draws a hole black.
                var flags = Flags(values);
                var changed = flags & ~MapLook.HoleBits;
                if (mapLook != null)
                {
                    if (LookFlags(changed, mapLook, out refusal) is not { } looked)
                        return null;
                    changed = looked;
                }
                if (changed != flags)
                {
                    if (changed == 0)
                        continue;
                    values = FlagsLine(changed, binary).Values;
                }
            }
            entries.Add(new EntryView(line.Name, values.Select(v => SectionCopies.Stored(v, binary)).ToList()));
        }
        if (!hasFlags && mapLook != null)
        {
            if (LookFlags(0, mapLook, out refusal) is not { } flags)
                return null;
            if (flags != 0)
                entries.Add(FlagsLine(flags, binary));
        }
        return (id, entries);
    }

    /// <summary>The nickname of a new zone: the nickname of the request, or the first free
    /// <c>Zone_&lt;system&gt;_nebula_&lt;n&gt;</c> or <c>Zone_&lt;system&gt;_field_&lt;n&gt;</c>. Null with the refusal
    /// when the nickname is not valid, is taken, or is longer than the game reads.</summary>
    private static string? NewZoneName(EditSession session, string system, bool nebula, string? given, bool binary,
        out Refusal? refusal)
    {
        if (ZoneNickname(session, $"Zone_{system}_{(nebula ? "nebula" : "field")}", given, binary, out refusal) is not
            { } name)
            return null;
        if (name.Length > VolumeChecks.ZoneNameLength)
        {
            refusal = new Refusal($"The zone nickname {name} has {name.Length} characters. The game reads at most " +
                                  $"{VolumeChecks.ZoneNameLength} characters of the zone of a nebula or an asteroid field, " +
                                  "so it does not find a longer zone. Give a shorter nickname.", MissionErrors.NameInvalid);
            return null;
        }
        return name;
    }

    /// <summary>The nickname of a new zone: the nickname of the request, or the first free
    /// <c>&lt;stem&gt;_&lt;n&gt;</c>. Null with the refusal when the nickname is not valid or is taken.</summary>
    private static string? ZoneNickname(EditSession session, string stem, string? given, bool binary, out Refusal? refusal)
    {
        refusal = null;
        if (given?.Trim() is not { Length: > 0 } name)
            return session.Nicknames.FirstFree(stem, 1);
        if (PatchFormatter.KeyError(name, binary) is { } keyError)
        {
            refusal = new Refusal(keyError, MissionErrors.NameInvalid);
            return null;
        }
        if (session.Nicknames.Taken(name) is { } taken)
        {
            refusal = new Refusal(ScenePlans.TakenMessage(session, name, taken), MissionErrors.NameTaken, taken.Section);
            return null;
        }
        return name;
    }

    /// <summary>The trimmed text of a name or an infocard of a request, or null without a text. An empty text gives
    /// the refusal.</summary>
    private static string? TextOf(string? text, string what, out Refusal? refusal)
    {
        refusal = null;
        if (text == null)
            return null;
        if (text.Trim().Length > 0)
            return text.Trim();
        refusal = new Refusal($"The {what} of the zone cannot be an empty text. Give a text, or give no {what}.",
            MissionErrors.FieldValue);
        return null;
    }

    /// <summary>The bits of a zone with a map look, or null with the refusal for a look that the nav map does not
    /// have.</summary>
    private static int? LookFlags(int flags, string look, out Refusal? refusal)
    {
        refusal = null;
        try
        {
            return MapLook.With(flags, look.Trim());
        }
        catch (ArgumentException e)
        {
            refusal = new Refusal(ErrorText.Of(e), MissionErrors.FieldValue);
            return null;
        }
    }

    /// <summary>A <c>property_flags</c> line with the values that a patch line with the bits gives.</summary>
    private static EntryView FlagsLine(int flags, bool binary) =>
        ScenePlans.Entries([(FlagsKey, flags.ToString(CultureInfo.InvariantCulture))], binary, out _)![0];

    /// <summary>The bits of the first value of a <c>property_flags</c> line, or 0.</summary>
    private static int Flags(IReadOnlyList<ValueBase>? values) =>
        values is { Count: > 0 } && values[0].TryToInt32(out var flags) ? flags : 0;

    /// <summary>The numbers of a line, or null when a value is not a number.</summary>
    private static IReadOnlyList<float>? Numbers(IReadOnlyList<ValueBase>? values)
    {
        if (values == null)
            return null;
        var result = new List<float>(values.Count);
        foreach (var value in values)
        {
            if (!value.TryToSingle(out var number))
                return null;
            result.Add(number);
        }
        return result;
    }

    /// <summary>Why a kind does not take a zone shape, or null. The retail nebulae are spheres and ellipsoids. A field
    /// also takes a box and a cylinder (owner decision O31).</summary>
    private static string? ShapeProblem(bool nebula, UniverseSchema.ZoneShape shape) =>
        nebula
            ? shape is UniverseSchema.ZoneShape.SPHERE or UniverseSchema.ZoneShape.ELLIPSOID
                ? null
                : "A nebula takes a sphere or an ellipsoid zone. No retail nebula has another shape, and OpenLancer Play " +
                  "draws no cloud for it. Give a sphere or an ellipsoid."
            : shape == UniverseSchema.ZoneShape.RING
                ? "An asteroid field takes a sphere, an ellipsoid, a box or a cylinder zone. No retail field has a ring " +
                  "zone. Give another shape."
                : null;

    /// <summary>Why the values of a size line do not fit a shape, or null. A sphere takes the radius. An ellipsoid
    /// takes the three half-widths, and a box the three full widths. A cylinder takes the radius and the
    /// height.</summary>
    private static string? SizeProblem(UniverseSchema.ZoneShape shape, IReadOnlyList<float> size)
    {
        var (count, meaning) = shape switch
        {
            UniverseSchema.ZoneShape.SPHERE => (1, "the radius"),
            UniverseSchema.ZoneShape.CYLINDER => (2, "the radius and the height"),
            UniverseSchema.ZoneShape.BOX => (3, "the three full widths"),
            UniverseSchema.ZoneShape.RING => (3, "the outer radius, the inner radius and the height"),
            _ => (3, "the three half-widths"),
        };
        if (size.Count != count)
            return $"{Cap(SceneSections.WithArticle(ShapeWord(shape)))} zone takes {Plural.Count(count, "size value")}: " +
                   $"{meaning}. The request gives " +
                   $"{size.Count}. Give {meaning} in meters.";
        return size.All(v => float.IsFinite(v) && v > 0)
            ? null
            : "Each size value must be a number of meters above 0. Give other size values.";
    }

    /// <summary>The word of a zone shape, for example "ellipsoid".</summary>
    private static string ShapeWord(UniverseSchema.ZoneShape shape) => shape.ToString().ToLowerInvariant();

    /// <summary>The file of an item in W: its install path in the letter case that the session stores, and its
    /// sections. Null when the item names no file that exists.</summary>
    private static (string Path, IReadOnlyList<Section> Sections)? FileOf(EditSession session, SectionView view) =>
        SceneSections.Last(view, "file") is { } value && session.DataPath(value) is { } path &&
        session.WorkingSections(path) is { } sections
            ? (session.StoredPath(path), sections)
            : null;

    /// <summary>The nicknames of the zones of a system file, without letter case.</summary>
    private static HashSet<string> ZoneNames(EditSession session, string path) =>
        session.Sections(path).Where(s => SceneSections.Is(s.Id.Type, SceneSections.ZoneType) && s.Id.Key != null)
            .Select(s => s.Id.Key!).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The warnings of a copy of a file that leaves out holes and loot zones of other systems. Each other system that
    /// uses the file and has some of the zones gets one warning for its holes and one for its loot zones.
    /// </summary>
    private static List<Diagnostic> OtherSystemWarnings(EditSession session, SectionRef volume,
        IReadOnlyList<(string Path, HashSet<string> Zones)> others, IReadOnlyList<string> leftHoles,
        IReadOnlyList<string> leftLoot)
    {
        var warnings = new List<Diagnostic>();
        foreach (var (owner, zones) in others)
        {
            var system = session.SystemNicknameOf(owner) ?? SceneSections.FileName(owner);
            if (leftHoles.Where(zones.Contains).ToList() is { Count: > 0 } holes)
                warnings.Add(Diagnostic.Warning(volume.Path, $"The copy leaves out the holes {SceneSections.Join(holes)} " +
                                                             $"of the system {system}, because this system does not have " +
                                                             "these zones.") with { Target = volume });
            if (leftLoot.Where(zones.Contains).ToList() is { Count: > 0 } loot)
                warnings.Add(Diagnostic.Warning(volume.Path, "The copy leaves out the loot of the zones " +
                                                             $"{SceneSections.Join(loot)} of the system {system}, because " +
                                                             "this system does not have these zones.") with { Target = volume });
            leftHoles = leftHoles.Where(z => !zones.Contains(z)).ToList();
            leftLoot = leftLoot.Where(z => !zones.Contains(z)).ToList();
        }
        return warnings;
    }

    /// <summary>The section type of a kind in a system file.</summary>
    internal static string TypeOf(bool nebula) => nebula ? "Nebula" : "Asteroids";

    /// <summary>The word of a kind, for example "asteroid field".</summary>
    private static string Word(bool nebula) => nebula ? "nebula" : "asteroid field";

    /// <summary>The word of a kind with its article, for example "an asteroid field".</summary>
    private static string Article(bool nebula) => SceneSections.WithArticle(Word(nebula));

    /// <summary>The label of an item for a message, for example "the nebula of Zone_Bw05_Crow_nebula".</summary>
    internal static string Label(SectionRef volume) =>
        SceneSections.Label(VolumeChecks.KindOf(volume.Id.Type) == true ? SceneKind.Nebula : SceneKind.Asteroids, volume);

    /// <summary>The name of a section for a message: its key, or its type.</summary>
    private static string Name(SectionRef section) => section.Id.Key ?? $"[{section.Id.Type}]";

    /// <summary>A text with an upper-case first letter.</summary>
    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
