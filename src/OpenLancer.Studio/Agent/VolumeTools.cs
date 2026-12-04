using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;
using UniverseSchema = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Studio.Agent;

/// <summary>The result of <c>scene_create_volume</c>, <c>scene_make_volume_unique</c> and
/// <c>scene_delete_volume_file</c>: the result of the edit, with the item, its zone and its file. A step of
/// <c>edit_batch</c> gives the result of the edit only.</summary>
internal sealed record VolumeEditResult : EditResult
{
    public VolumeEditResult(EditResult result) : base(result)
    {
    }

    /// <summary>The <c>nebula:</c> or <c>field:</c> reference of the item, or null for the delete of a file.</summary>
    public string? Volume { get; init; }

    /// <summary>The <c>zone:</c> reference of the zone of the item, or null.</summary>
    public string? Zone { get; init; }

    /// <summary>The install path of the file of the item, or of the file that the call deletes.</summary>
    public string? File { get; init; }

    /// <summary>True when the call made the file as a new file of the active mod.</summary>
    public bool NewFile { get; init; }
}

/// <summary>Where the center of a hole is in the zone of its nebula or asteroid field, with the retail rule of the depth
/// (see <see cref="ZoneShapes"/>).</summary>
internal enum HoleInside
{
    /// <summary>The center is inside the zone and inside the start of its fade band.</summary>
    Inside,

    /// <summary>The center is in the fade band at the edge of the zone. Retail logs a data error for such a hole of a
    /// nebula.</summary>
    FadeBand,

    /// <summary>The center is outside the zone. Retail skips such a hole of a nebula.</summary>
    Outside,
}

/// <summary>The zone of a nebula or an asteroid field (tool <c>get_item</c>).</summary>
/// <param name="Ref">The <c>zone:</c> reference.</param>
/// <param name="Shape">The shape: sphere, ellipsoid, box, cylinder or ring.</param>
/// <param name="Size">The values of the size line, or null.</param>
/// <param name="Extent">The width, the height and the depth in meters along the axes of the zone, or null when the zone
/// has a problem.</param>
/// <param name="Position">The center in meters, or null.</param>
/// <param name="Rotation">The rotation in degrees about X, Y and Z, or null.</param>
/// <param name="EdgeFraction">The share of the fade band at the edge, or null.</param>
/// <param name="MapLook">The look on the nav map by its name (see <see cref="MapLook"/>).</param>
/// <param name="MapColor">The nav map color of the nebula look, or null.</param>
internal sealed record VolumeZoneView(string Ref, string Shape, float[]? Size, float[]? Extent, float[]? Position,
    float[]? Rotation, float? EdgeFraction, string MapLook, float[]? MapColor);

/// <summary>Another nebula or asteroid field that uses the same file (tool <c>get_item</c>).</summary>
/// <param name="Ref">The <c>nebula:</c> or <c>field:</c> reference.</param>
/// <param name="System">The nickname of its system.</param>
internal sealed record VolumeUserRow(string Ref, string System);

/// <summary>One key of a section of a volume file (tool <c>get_item</c>).</summary>
/// <param name="Label">The plain name of the key, or null for a key that the rule data does not know.</param>
/// <param name="Lines">The values of each line of the key, in file order.</param>
/// <param name="RetailReads">False for a key that the retail games do not read.</param>
/// <param name="PlayReads">False for a key that has no effect in OpenLancer Play.</param>
internal sealed record VolumeKeyView(string Key, string? Label, IReadOnlyList<JsonArray> Lines, ItemOrigin Origin,
    bool RetailReads, bool PlayReads, IReadOnlyList<Problem> Problems);

/// <summary>One section of a volume file without the holes (tool <c>get_item</c>).</summary>
/// <param name="Ref">The <c>sec:</c> reference, for <c>set_fields</c>.</param>
/// <param name="Id">The id of the section, as <c>scene_set_volume_section</c> takes it, or null for a section that the
/// rule data does not know.</param>
/// <param name="Index">The place of the section among the sections of its type, from 0, or null when the file has one
/// section of the type.</param>
internal sealed record VolumeSectionRow(string Ref, string? Id, string Type, int? Index, string Label,
    IReadOnlyList<VolumeKeyView> Keys, IReadOnlyList<Problem> Problems);

/// <summary>One line of a hole after its first line (tool <c>get_item</c>).</summary>
/// <param name="Name">The name of the value in <c>scene_cut_hole</c>, for example <c>wall</c>, or null for a key that
/// the tools do not set.</param>
internal sealed record HoleValueRow(string? Name, string Key, JsonArray Values);

/// <summary>One hole of a nebula or an asteroid field (tool <c>get_item</c>).</summary>
/// <param name="Zone">The nickname of the zone of the hole, as the hole line names it.</param>
/// <param name="Ref">The <c>zone:</c> reference, or null when the system has no such zone.</param>
/// <param name="Inside">Where the center of the hole is in the zone of the item, or null.</param>
/// <param name="Roles">The other roles of the zone: trade_lane, encounters, damage, nebula or asteroid_field.</param>
internal sealed record VolumeHoleRow(string Zone, string? Ref, string? Shape, float[]? Size, float[]? Extent,
    HoleInside? Inside, IReadOnlyList<string> Roles, IReadOnlyList<HoleValueRow> Values);

/// <summary>An asteroid of each cube of a field (tool <c>get_item</c>).</summary>
/// <param name="Position">The position in the cube, each value a share of half the cube size.</param>
/// <param name="Rotation">The rotation in degrees.</param>
internal sealed record CubeAsteroidRow(string Asteroid, float[] Position, float[] Rotation, CubeAsteroidKind Kind);

/// <summary>The moving asteroids of one <c>[DynamicAsteroids]</c> section (tool <c>get_item</c>).</summary>
internal sealed record MovingAsteroidRow(string Asteroid, float? Count, float? PlacementRadius, float? PlacementOffset,
    float? MaxVelocity, float? MaxAngularVelocity, float[]? ColorShift);

/// <summary>The asteroids of a field (tool <c>get_item</c>).</summary>
/// <param name="Cube">The asteroids in each cube, in file order.</param>
/// <param name="Dynamic">The moving asteroids, one row for each section.</param>
internal sealed record VolumeAsteroidsView(IReadOnlyList<CubeAsteroidRow> Cube, IReadOnlyList<MovingAsteroidRow> Dynamic);

/// <summary>The mining loot of one <c>[LootableZone]</c> section (tool <c>get_item</c>).</summary>
/// <param name="Zone">The zone of the loot, or null for the loot of the whole field.</param>
/// <param name="Count">The least and the most units of one drop, or null.</param>
internal sealed record LootRowView(string? Zone, string? Commodity, string? Container, float[]? Count, float? Difficulty);

/// <summary>The mining loot of a field (tool <c>get_item</c>).</summary>
/// <param name="DropsLoot">False when the field has no moving asteroids. Only they drop loot.</param>
internal sealed record VolumeLootView(IReadOnlyList<LootRowView> Rows, bool DropsLoot);

/// <summary>A shape of the shape files of a volume file, with its texture (tool <c>get_item</c>).</summary>
/// <param name="Texture">The texture lines of the shape in its shape file, as the shape picker shows them, for example
/// <c>texture_name = puffs</c>.</param>
internal sealed record VolumeShapeRow(string Shape, string Texture);

/// <summary>What OpenLancer Play draws of a volume (tool <c>get_item</c>).</summary>
/// <param name="CubePlaces">The most cube places of a field near the player, or null when the host cannot count
/// them.</param>
/// <param name="Billboards">The far asteroids of a field around the player, or null for a nebula.</param>
/// <param name="OuterPuffs">The most outer puffs of a nebula, or null for a field.</param>
internal sealed record VolumeRenderView(int? CubePlaces, int? Billboards, int? OuterPuffs);

/// <summary>The INI text of the item and of its file (tool <c>get_item</c> with <c>include_raw</c>).</summary>
/// <param name="File">The text of the file, or null when the item names no file that exists.</param>
internal sealed record VolumeRawView(string Section, string? File);

/// <summary>
/// A nebula or an asteroid field with its zone, its file and the sections, the holes, the asteroids and the loot of the
/// file. It also gives what OpenLancer Play draws (tool <c>get_item</c>, section E.1 of the fields design).
/// </summary>
/// <param name="Ref">The <c>nebula:</c> or <c>field:</c> reference.</param>
/// <param name="Name">The name of the zone, or an empty text.</param>
internal sealed record VolumeView(string Ref, VolumeKind Kind, string Name)
{
    /// <summary>The infocard of the zone as plain text, or an empty text.</summary>
    public string Info { get; init; } = "";

    public required ItemOrigin Origin { get; init; }

    /// <summary>Why the editor cannot change the section, or null.</summary>
    public string? ReadOnlyReason { get; init; }

    /// <summary>The keys of the <c>[Nebula]</c> or <c>[Asteroids]</c> section, for example its zone line and its file
    /// line, with their origins and their problems.</summary>
    public IReadOnlyList<FieldRow> Fields { get; init; } = [];

    /// <summary>The zone of the item, or null when the system has no such zone.</summary>
    public VolumeZoneView? Zone { get; init; }

    /// <summary>The install path of the file, or null when the item names no file that exists.</summary>
    public string? File { get; init; }

    /// <summary>The layer that gives the file, or null without a file.</summary>
    public ValueOrigin? FileOrigin { get; init; }

    /// <summary>The other items that use the file.</summary>
    public IReadOnlyList<VolumeUserRow> SharedBy { get; init; } = [];

    public IReadOnlyList<VolumeSectionRow> Sections { get; init; } = [];

    public IReadOnlyList<VolumeHoleRow> Holes { get; init; } = [];

    /// <summary>The asteroids of a field, or null for a nebula.</summary>
    public VolumeAsteroidsView? Asteroids { get; init; }

    /// <summary>The mining loot of a field, or null for a nebula.</summary>
    public VolumeLootView? Loot { get; init; }

    public IReadOnlyList<VolumeShapeRow> Shapes { get; init; } = [];

    public required VolumeRenderView Render { get; init; }

    /// <summary>The INI text, on request.</summary>
    public VolumeRawView? Raw { get; init; }

    /// <summary>The problems of the section of the item that name no key, and the problems of the holes of its file.
    /// The rows of <see cref="Fields"/> give the problems of the keys of the section. The rows of <see cref="Sections"/>
    /// give the problems of the other sections of the file.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>A nebula or an asteroid field of a system (tool <c>get_system</c>).</summary>
/// <param name="Ref">The <c>nebula:</c> or <c>field:</c> reference.</param>
/// <param name="Zone">The <c>zone:</c> reference, or null when the system has no such zone.</param>
/// <param name="File">The install path of the file, or null when the item names no file that exists.</param>
/// <param name="Shared">True when another item uses the file too.</param>
/// <param name="OwnFile">True when the file is a whole file of the active mod.</param>
internal sealed record VolumeRow(string Ref, VolumeKind Kind, string? Zone, string? File, bool Shared, bool OwnFile);

/// <summary>A template nebula or asteroid field of the resource <c>openlancer://catalog/volume-templates</c>.</summary>
/// <param name="Size">The values of the size line of the zone for the extent (see <see cref="ZoneShapes.SizeFor"/>).</param>
/// <param name="Exists">True when the edit view has the item, false when it does not, and null without a
/// profile.</param>
internal sealed record VolumeTemplateRow(string Id, string Label, VolumeKind Kind, string Ref, string Look, string Shape,
    float[] Extent, IReadOnlyList<float> Size, bool? Exists);

/// <summary>The resource <c>openlancer://catalog/volume-templates</c>.</summary>
internal sealed record VolumeTemplatesView(IReadOnlyList<VolumeTemplateRow> Templates);

/// <summary>
/// The tools of the nebulae and the asteroid fields (content phase C7, section E of the fields design). They give the
/// volume view of <c>get_item</c> and the volume rows of <c>get_system</c>. The edit tools are
/// <c>scene_create_volume</c>, <c>scene_make_volume_unique</c> and <c>scene_delete_volume_file</c>. The tools of the
/// holes and the nav map look are in <c>VolumeTools.Holes.cs</c>. The tools of the sections, the asteroids and the
/// mining loot are in <c>VolumeTools.Sections.cs</c>. Each edit tool calls the plan through
/// <see cref="VolumeCommands"/> in the shared edit call of <see cref="EditTools"/>, so it is one Undo step.
/// </summary>
/// <remarks>A nebula or an asteroid field is a <c>[Nebula]</c> or an <c>[Asteroids]</c> section of a system file. Its
/// zone holds its place, its shape and its size, as a Transform. Its file is an asset that sections share, as a Unity
/// material is an asset that renderers share.</remarks>
internal static partial class VolumeTools
{
    /// <summary>The words of <c>kind</c> of <c>scene_create_volume</c>, in the order of <see cref="VolumeKind"/>.</summary>
    public static readonly IReadOnlyList<string> Kinds = AgentTools.Names<VolumeKind>();

    /// <summary>The words of <c>file</c> of <c>scene_create_volume</c>.</summary>
    public static readonly IReadOnlyList<string> FileModes = ["copy", "share"];

    /// <summary>The words of <c>volume_files</c> of <c>duplicate_items</c>.</summary>
    public static readonly IReadOnlyList<string> CopyModes = ["share", "copy"];

    /// <summary>The words of <c>shape</c> of <c>scene_create_volume</c>. No retail item has a ring zone.</summary>
    public static readonly IReadOnlyList<string> Shapes = ["sphere", "ellipsoid", "box", "cylinder"];

    /// <summary>The words of <c>map_look</c> of <c>scene_create_volume</c>.</summary>
    public static IReadOnlyList<string> Looks => MapLook.Names;

    /// <summary>The detail code of an argument of a new zone with an existing zone.</summary>
    public const string NewZoneOnly = "NewZoneOnly";

    /// <summary>The arguments of <c>scene_create_volume</c> that only a new zone takes.</summary>
    private static readonly string[] NewZoneArguments = ["position", "shape", "size", "rotation", "nickname", "fields"];

    /// <summary>The keys of the new zone that <c>scene_create_volume</c> writes itself, each with the argument that gives
    /// it. The argument <c>fields</c> cannot give them.</summary>
    private static readonly Dictionary<string, string> ZoneKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nickname"] = "nickname",
        ["pos"] = "position",
        ["rotate"] = "rotation",
        ["shape"] = "shape",
        ["size"] = "size",
        ["ids_name"] = "name",
        ["ids_info"] = "info",
        [VolumePlans.FlagsKey] = "map_look",
    };

    /// <summary>The error kind and the argument of each refusal of <see cref="VolumePlans.Create"/>, by the detail code
    /// of the refusal. A null argument is the argument that the tool finds from the refusal.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> CreateRefusals = new()
    {
        [VolumePlans.NotAVolume] = (EditErrorKind.InvalidValue, "template"),
        [VolumePlans.KindMismatch] = (EditErrorKind.InvalidValue, "template"),
        [VolumePlans.TemplateIncomplete] = (EditErrorKind.InvalidValue, "template"),
        [VolumePlans.ZoneHolds] = (EditErrorKind.InvalidValue, "zone"),
        [VolumePlans.ShapeNotAllowed] = (EditErrorKind.InvalidValue, null),
        [VolumePlans.NoFileName] = (EditErrorKind.InvalidArgument, "file_name"),
        [VolumePlans.SystemNoFile] = (EditErrorKind.Refused, "system"),
        [VolumePlans.NeedsPosition] = (EditErrorKind.InvalidArgument, "position"),
        [MissionErrors.NameInvalid] = (EditErrorKind.InvalidValue, "nickname"),
        [MissionErrors.NameTaken] = (EditErrorKind.NameTaken, null),
        [MissionErrors.FieldValue] = (EditErrorKind.InvalidValue, "size"),
        [MissionErrors.ItemNotFound] = (EditErrorKind.NotFound, "zone"),
    };

    /// <summary>
    /// Makes a nebula or an asteroid field in a system from a template, with its zone and its file (see
    /// <see cref="VolumePlans.Create"/>). The new item gets a copy of the file of the template, or shares it. The zone
    /// is a new zone at a position, or a zone of the system. The result gives the item, its zone and its file.
    /// </summary>
    public static ToolStep Create(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var (system, _) = SceneEditTools.System(call);
            var kind = Enum.Parse<VolumeKind>(args.Text("kind")!.Replace("_", ""), ignoreCase: true);
            var template = EditTools.Section(call, args.Text("template")!, "template");
            SectionRef? existing = null;
            if (args.Text("zone") is { } zoneText)
            {
                if (NewZoneArguments.FirstOrDefault(args.Has) is { } member)
                {
                    throw new EditException(new EditError(EditErrorKind.InvalidArgument, NewZoneOnly,
                        AgentTexts.Error("volume_new_zone_only", ("argument", member))) { Field = member });
                }
                existing = EditTools.Section(call, zoneText, "zone");
            }
            var fields = args.Node("fields") as JsonObject;
            foreach (var key in fields?.Select(f => f.Key) ?? [])
            {
                if (ZoneKeys.TryGetValue(key, out var argument))
                {
                    throw ToolInput.Bad($"fields.{key}",
                        AgentTexts.Error("volume_zone_key", ("key", key), ("argument", argument)));
                }
            }
            var name = Text(args, "name");
            var info = Text(args, "info");
            var zone = new VolumeZone(existing, args.Point("position"),
                args.Text("shape") is { } shape ? Enum.Parse<UniverseSchema.ZoneShape>(shape, ignoreCase: true) : null,
                args.Numbers("size"), args.Point("rotation"), args.Text("nickname"), name, info);
            var mode = args.Text("file") == "share" ? VolumeFileMode.Share : VolumeFileMode.Copy;
            var plan = VolumeCommands.Create(session, system, kind, template, mode, args.Text("file_name"), zone,
                args.Text("map_look"));
            UniverseTools.Run(scope, plan, error => Cause(CreateRefusals, error, existing != null ? "zone" : "shape"),
                [template]);
            if (fields != null)
                SceneEditTools.Fields(scope, plan.Zone!, fields);
            // The references take the form that they have while the new items exist, also in a preview.
            var volume = ItemRefs.Canonical(session, plan.Volume!);
            var zoneRef = ItemRefs.Canonical(session, plan.Zone!);
            finish = result => new VolumeEditResult(result)
            {
                Volume = volume, Zone = zoneRef, File = plan.File, NewFile = plan.NewFiles.Count > 0,
            };
        }, result => finish(result));
    }

    /// <summary>
    /// Gives a nebula or an asteroid field its own file in the active mod, as "make unique" of a Unity material (see
    /// <see cref="VolumePlans.MakeUnique"/>). The other users keep the old file. A file of the active mod that only the
    /// item uses gives <c>no_change</c> with a note.
    /// </summary>
    public static ToolStep MakeUnique(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var section = EditTools.Section(call, call.Args.Text("ref")!, "ref");
            var plan = VolumeCommands.MakeUnique(session, section, call.Args.Text("file_name"));
            var reference = ItemRefs.Canonical(session, section);
            if (plan.Refusals is [{ Rule: MarketPlans.NoChange } own, ..])
            {
                scope.Report(new EditResult(EditStatus.Applied) { Notes = [own.Message] });
                finish = result => new VolumeEditResult(result) { Volume = reference, File = FileOf(session, section) };
                return;
            }
            UniverseTools.Run(scope, plan, error => Cause(UniqueRefusals, error, "ref"), [section]);
            finish = result => new VolumeEditResult(result) { Volume = reference, File = plan.File, NewFile = true };
        }, result => finish(result));
    }

    /// <summary>The error kind and the argument of each refusal of <see cref="VolumePlans.MakeUnique"/>.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> UniqueRefusals = new()
    {
        [VolumePlans.NotAVolume] = (EditErrorKind.InvalidValue, "ref"),
        [VolumePlans.TemplateIncomplete] = (EditErrorKind.InvalidValue, "ref"),
        [MissionErrors.NameInvalid] = (EditErrorKind.InvalidValue, "file_name"),
        [MissionErrors.NameTaken] = (EditErrorKind.NameTaken, "file_name"),
    };

    /// <summary>
    /// Deletes a nebula file or an asteroid field file of the active mod that no item uses (see
    /// <see cref="VolumePlans.DeleteFile"/>). One Undo gives the file back, and the save removes it.
    /// </summary>
    public static ToolStep DeleteFile(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var path = EditTools.At("file", () => InstallPaths.Parse(call.Args.Text("file")));
            var plan = VolumeCommands.DeleteFile(scope.Session, path);
            UniverseTools.Run(scope, plan, error => Cause(DeleteRefusals, error, "file"));
            finish = result => new VolumeEditResult(result) { File = plan.File };
        }, result => finish(result));
    }

    /// <summary>The error kind and the argument of each refusal of <see cref="VolumePlans.DeleteFile"/>.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> DeleteRefusals = new()
    {
        [VolumePlans.FileInUse] = (EditErrorKind.Refused, "file"),
        [VolumePlans.NotOwnFile] = (EditErrorKind.InvalidValue, "file"),
    };

    /// <summary>The error kind and the argument of a refusal by its detail code, or null to keep the error. A table row
    /// without an argument takes <paramref name="field"/>. A name that another item has names the nickname, and a file
    /// that the active mod has names the file name.</summary>
    private static (EditErrorKind Kind, string? Field)? Cause(
        IReadOnlyDictionary<string, (EditErrorKind Kind, string? Field)> table, EditError error, string field)
    {
        if (!table.TryGetValue(error.Detail ?? "", out var cause))
            return null;
        if (cause.Field != null)
            return cause;
        return error.Detail == MissionErrors.NameTaken
            ? (cause.Kind, error.Target == null ? "file_name" : "nickname")
            : (cause.Kind, field);
    }

    /// <summary>A text argument of a name or an infocard, or null without it. The plan trims the text.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidValue"/> for a text of spaces only.</exception>
    private static string? Text(ToolArgs args, string name)
    {
        if (args.Text(name) is not { } text)
            return null;
        if (text.Trim().Length > 0)
            return text;
        throw new EditException(new EditError(EditErrorKind.InvalidValue, MissionErrors.FieldValue,
            AgentTexts.Error("volume_text_empty", ("argument", name))) { Field = name });
    }

    /// <summary>
    /// The volume view of a nebula or an asteroid field for <c>get_item</c>. It gives the zone, the file and its other
    /// users, and the sections of the file with plain labels. It also gives the holes, the asteroids and the loot of a
    /// field, the shapes, and what OpenLancer Play draws. With <paramref name="raw"/>, also the INI text of the section
    /// and of its file.
    /// </summary>
    /// <param name="volume">A <c>[Nebula]</c> or <c>[Asteroids]</c> section of a system file.</param>
    internal static VolumeView View(ToolCall call, SectionRef volume, bool raw)
    {
        var session = call.Session;
        var view = session.Get(volume)!;
        var nebula = VolumeChecks.KindOf(volume.Id.Type) == true;
        var zone = ScenePlans.ZoneOf(session, volume);
        var parsedZone = zone == null ? null : ZoneShapes.Read(session, zone);
        var file = FileOf(session, volume);
        var sections = file == null ? [] : session.Sections(file);
        var diagnostics = AgentRows.DiagnosticsOf(session, volume);
        var working = file == null ? null : session.WorkingSections(file);
        return new VolumeView(ItemRefs.Canonical(session, volume), nebula ? VolumeKind.Nebula : VolumeKind.AsteroidField,
            zone == null ? "" : call.Texts.TextOf(zone, "ids_name"))
        {
            Info = zone == null ? "" : call.Texts.TextOf(zone, "ids_info"),
            Origin = AgentRows.OriginOf(session, volume, view, "zone"),
            ReadOnlyReason = view.ReadOnlyReason,
            Fields = ItemQueries.Fields(session, volume, view, diagnostics.Where(d => volume.Equals(d.Target)).ToList()),
            Zone = zone == null ? null : ZoneView(session, zone),
            File = file,
            FileOrigin = file == null ? null : session.FileOrigin(file).Origin,
            SharedBy = file == null ? [] : SharedBy(session, [file], [volume]),
            Sections = SectionRows(session, sections, nebula),
            Holes = Holes(session, volume, sections, parsedZone),
            Asteroids = nebula || working == null ? null : Asteroids(working),
            Loot = nebula || working == null ? null : Loot(session, working),
            Shapes = file == null
                ? []
                : session.Lists.PanelsList("texture_shape", file)?.Entries.Select(e => new VolumeShapeRow(e.Value, e.Detail))
                    .ToList() ?? [],
            Render = Render(session, volume, nebula, working, parsedZone),
            Raw = raw ? new VolumeRawView(RawSectionEdit.Format(view), file == null ? null : FileText(session, file)) : null,
            // The rows of the fields and of the sections give the problems of their keys. The holes have no rows of
            // their own.
            Problems = diagnostics.Where(d => volume.Equals(d.Target) ? d.Key == null
                    : d.Target is { } target && SceneSections.Is(target.Id.Type, ExclusionHoles.SectionType))
                .Select(d => AgentRows.ProblemOf(session, d)).ToList(),
        };
    }

    /// <summary>The nebulae and the asteroid fields that use files, without the items of a request. Each one comes once,
    /// in the order of the files. A change of the files changes them too.</summary>
    /// <param name="files">The install paths of the files.</param>
    /// <param name="request">The items of the request, which the rows leave out.</param>
    internal static IReadOnlyList<VolumeUserRow> SharedBy(EditSession session, IReadOnlyList<string> files,
        IReadOnlyCollection<SectionRef> request) =>
        files.SelectMany(f => session.FieldFiles.UsersOf(f)).Where(u => !request.Contains(u)).Distinct()
            .Select(u => new VolumeUserRow(ItemRefs.Canonical(session, u),
                session.SystemNicknameOf(u.Path) ?? SceneSections.FileName(u.Path)))
            .ToList();

    /// <summary>The volume rows of a system for <c>get_system</c>: each nebula and asteroid field in file order.</summary>
    /// <param name="path">The install path of the system file.</param>
    internal static IReadOnlyList<VolumeRow> Rows(EditSession session, string path) =>
        SceneQueries.Items(session, path).Where(i => SceneSections.IsVolume(i.Kind)).Select(i =>
        {
            var file = FileOf(session, i.Section);
            return new VolumeRow(ItemRefs.Canonical(session, i.Section),
                i.Kind == SceneKind.Nebula ? VolumeKind.Nebula : VolumeKind.AsteroidField,
                ScenePlans.ZoneOf(session, i.Section) is { } zone ? ItemRefs.Canonical(session, zone) : null, file,
                file != null && session.FieldFiles.UsersOf(file).Count > 1,
                file != null && session.FieldFiles.IsOwnFile(file));
        }).ToList();

    /// <summary>
    /// The zone of a nebula or an asteroid field, or the section itself for another section, as
    /// <see cref="ScenePlans.RenameTarget"/> finds it for <c>rename_item</c>. The zone is the Transform of the item, and
    /// it holds its name and its infocard (section C.1 of the fields design). So <c>scene_transform</c> and
    /// <c>set_text</c> change the zone.
    /// </summary>
    /// <param name="field">The argument of the reference, for the error.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidValue"/> with the detail
    /// <see cref="VolumeNoZone"/> when the system has no zone of the item. The error names the item by its
    /// <c>sec:</c> reference, because a <c>nebula:</c> or <c>field:</c> reference finds the item through its
    /// zone.</exception>
    internal static SectionRef ZoneOrSelf(EditSession session, SectionRef section, string field)
    {
        var item = ScenePlans.RenameTarget(session, section);
        if (!item.Equals(section) || !SceneSections.IsVolume(session, section))
            return item;
        var reference = ItemRefs.Canonical(session, section);
        throw new EditException(new EditError(EditErrorKind.InvalidValue, VolumeNoZone,
            AgentTexts.Error("volume_no_zone", ("ref", reference), ("zone", section.Id.Key ?? ""))) { Field = field, Target = reference });
    }

    /// <summary>The detail code of a nebula or an asteroid field whose system has no zone of the item.</summary>
    public const string VolumeNoZone = "VolumeNoZone";

    /// <summary>
    /// The notes of a delete of nebulae and asteroid fields (section C.4 of the fields design), as a function that runs
    /// after the delete. The plan reads the items before the delete, and the function reads W after it. A zone that
    /// stays keeps its nav map look, so a note names the look and <c>scene_set_map_look</c>. A file of the active mod
    /// that no item uses after the delete stays, as Unity keeps a material asset when its last user goes. A note names
    /// the file and <c>scene_delete_volume_file</c>.
    /// </summary>
    /// <param name="plan">The plan of the delete, before it runs.</param>
    internal static Func<IReadOnlyList<string>> DeleteNotes(EditSession session, EditPlan plan)
    {
        if (!plan.CanRun)
            return () => [];
        var deleted = plan.Deletes.Select(d => d.Section)
            .Where(s => SceneSections.IsVolume(session, s))
            .Select(s => (Ref: ItemRefs.Canonical(session, s), Zone: ScenePlans.ZoneOf(session, s), File: FileOf(session, s)))
            .ToList();
        if (deleted.Count == 0)
            return () => [];
        return () =>
        {
            var notes = new List<string>();
            foreach (var zone in deleted.Select(d => d.Zone).OfType<SectionRef>().Distinct())
            {
                if (session.Get(zone) is not { } view || ScenePlans.HoldsVolume(session, zone))
                    continue;
                var flags = Flags(view);
                if (MapLook.HasLook(flags) || MapLook.IsHole(flags))
                    notes.Add(AgentTexts.Error("delete_volume_look", ("zone", ItemRefs.Canonical(session, zone)),
                        ("look", MapLook.Of(flags))));
            }
            foreach (var file in deleted.Select(d => d.File).OfType<string>().Distinct(VfsPath.Comparer))
            {
                if (session.FieldFiles.IsOwnFile(file) && session.FieldFiles.UsersOf(file).Count == 0 &&
                    session.OpenDocument(file) is { State.Exists: true })
                    notes.Add(AgentTexts.Error("delete_volume_file", ("file", file)));
            }
            return notes;
        };
    }

    /// <summary>
    /// True when the zone of an item of <c>list_items</c> holds a point, as OpenLancer Play finds it (see
    /// <see cref="ZoneShapes.Contains"/>). The item is a zone, a nebula or an asteroid field. False for another item,
    /// and for a zone that the engine cannot read.
    /// </summary>
    internal static bool Holds(EditSession session, SectionRef section, SceneKind kind, Vector3 point)
    {
        var zone = kind switch
        {
            SceneKind.Zone => section,
            SceneKind.Nebula or SceneKind.Asteroids => ScenePlans.ZoneOf(session, section),
            _ => null,
        };
        return zone != null && ZoneShapes.Read(session, zone) is { } parsed && ZoneShapes.Contains(parsed, point);
    }

    /// <summary>
    /// The hole zones of the nebulae and the asteroid fields of a system file. The key is each zone nickname that a
    /// hole of a file names. The value is the <c>nebula:</c> and <c>field:</c> references of the items of the system with
    /// that file, in file order. The nicknames compare without letter case.
    /// </summary>
    internal static IReadOnlyDictionary<string, List<string>> HolesOfSystem(EditSession session, string path)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, _) in SceneQueries.Items(session, path).Where(i => SceneSections.IsVolume(i.Kind)))
        {
            if (FileOf(session, section) is not { } file || session.WorkingSections(file) is not { } sections)
                continue;
            var reference = ItemRefs.Canonical(session, section);
            foreach (var zone in sections.Where(s => SceneSections.Is(s.Name, ExclusionHoles.SectionType))
                         .SelectMany(s => ExclusionHoles.All(SectionRuns.Lines(s))).Select(h => h.Zone)
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!result.TryGetValue(zone, out var owners))
                    result[zone] = owners = [];
                owners.Add(reference);
            }
        }
        return result;
    }

    /// <summary>
    /// The template nebulae and asteroid fields of the rule data for the resource
    /// <c>openlancer://catalog/volume-templates</c>. Each row gives the size line of its extent, and if the edit view has
    /// the item. Without a profile, the rows come from the retail rule data.
    /// </summary>
    internal static VolumeTemplatesView Templates(AgentHost host)
    {
        var session = host.Session;
        var rules = session?.Lists.RuleData ?? ListRules.Retail;
        return new VolumeTemplatesView(rules.VolumeTemplates.Select(t => new VolumeTemplateRow(t.Id, t.Label, t.Kind,
            t.Ref, t.Look, t.Shape.ToString().ToLowerInvariant(), Vector(t.Extent), ZoneShapes.SizeFor(t.Shape, t.Extent),
            session == null ? null : Resolves(session, t.Ref))).ToList());
    }

    /// <summary>True when a reference names a section of the edit view.</summary>
    private static bool Resolves(EditSession session, string reference)
    {
        try
        {
            ItemRefs.ResolveSection(session, ItemRefs.Parse(reference));
            return true;
        }
        catch (EditException)
        {
            return false;
        }
    }

    /// <summary>The install path of the file of a nebula or an asteroid field in the letter case of the session. Null
    /// when the item names no file that W has.</summary>
    internal static string? FileOf(EditSession session, SectionRef volume) =>
        session.Get(volume) is { } view && SceneSections.Last(view, "file") is { } value &&
        session.DataPath(value) is { } path && VfsPath.Normalize(path) is { } normal &&
        session.OpenDocument(normal) is { State.Exists: true } document
            ? document.Path
            : null;

    /// <summary>The zone view of a zone of a system.</summary>
    private static VolumeZoneView ZoneView(EditSession session, SectionRef zone)
    {
        var view = session.Get(zone)!;
        var parsed = ZoneShapes.Read(session, zone);
        return new VolumeZoneView(ItemRefs.Canonical(session, zone),
            (parsed?.Shape ?? UniverseSchema.ZoneShape.SPHERE).ToString().ToLowerInvariant(),
            AgentRows.Numbers(view, "size"), parsed == null ? null : Vector(ZoneShapes.Extent(parsed)),
            AgentRows.Numbers(view, "pos"), AgentRows.Numbers(view, "rotate"), parsed?.EdgeFraction,
            MapLook.Of(Flags(view)), AgentRows.Numbers(view, "property_fog_color"));
    }

    /// <summary>The bits of the <c>property_flags</c> line of a zone, or 0.</summary>
    private static int Flags(SectionView zone) =>
        zone.Lines(VolumePlans.FlagsKey).LastOrDefault() is { Values: [var first, ..] } && first.TryToInt32(out var flags)
            ? flags
            : 0;

    /// <summary>The sections of a volume file without the holes, in file order, with the plain labels of the rule
    /// data.</summary>
    private static IReadOnlyList<VolumeSectionRow> SectionRows(EditSession session, IReadOnlyList<SectionRef> sections,
        bool nebula)
    {
        var rows = new List<VolumeSectionRow>();
        var counts = sections.GroupBy(s => s.Id.Type, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sections.Where(s => !SceneSections.Is(s.Id.Type, ExclusionHoles.SectionType)))
        {
            if (session.Get(section) is not { } view)
                continue;
            var type = section.Id.Type;
            var number = numbers[type] = numbers.GetValueOrDefault(type) + 1;
            var info = VolumeSections.Find(nebula, type);
            var diagnostics = AgentRows.DiagnosticsOf(session, section);
            var keys = ItemQueries.Fields(session, section, view, diagnostics).Select(f =>
            {
                var key = info?.Key(f.Key);
                return new VolumeKeyView(f.Key, key?.Label, f.Lines, f.Origin,
                    session.Schema(section, f.Key)?.RetailReads != false, key?.PlayReads ?? false, f.Problems);
            }).ToList();
            rows.Add(new VolumeSectionRow(ItemRefs.Canonical(session, section), info?.Id, type,
                counts[type] > 1 ? number - 1 : null, info?.Label ?? VolumeCommands.OtherSectionLabel, keys,
                diagnostics.Where(d => d.Key == null).Select(d => AgentRows.ProblemOf(session, d)).ToList()));
        }
        return rows;
    }

    /// <summary>The holes of a volume file in file order, with their zones in the system of the item.</summary>
    /// <param name="volumeZone">The zone of the item as the engine reads it, or null.</param>
    private static IReadOnlyList<VolumeHoleRow> Holes(EditSession session, SectionRef volume,
        IReadOnlyList<SectionRef> sections, UniverseSchema.Zone? volumeZone)
    {
        var zones = session.Sections(volume.Path).Where(s => SceneSections.Is(s.Id.Type, SceneSections.ZoneType) &&
                                                            s.Id.Key != null)
            .GroupBy(s => s.Id.Key!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var rows = new List<VolumeHoleRow>();
        foreach (var section in sections.Where(s => SceneSections.Is(s.Id.Type, ExclusionHoles.SectionType)))
        {
            if (session.WorkingSection(section) is not { } working)
                continue;
            var lines = SectionRuns.Lines(working);
            foreach (var (first, count, name) in ExclusionHoles.All(lines))
            {
                var values = lines.Skip(first + 1).Take(count - 1)
                    .Select(l => new HoleValueRow(VolumePlans.NameOfKey(l.Name), l.Name, AgentRows.Values(l.ToArray())))
                    .ToList();
                if (!zones.TryGetValue(name, out var zone))
                {
                    rows.Add(new VolumeHoleRow(name, null, null, null, null, null, [], values));
                    continue;
                }
                var parsed = ZoneShapes.Read(session, zone);
                HoleInside? inside = null;
                if (parsed != null && volumeZone != null)
                {
                    var depth = ZoneShapes.Immersion(volumeZone, parsed.Pos ?? Vector3.Zero);
                    inside = depth >= 1 ? HoleInside.Inside : depth > 0 ? HoleInside.FadeBand : HoleInside.Outside;
                }
                rows.Add(new VolumeHoleRow(name, ItemRefs.Canonical(session, zone),
                    (parsed?.Shape ?? UniverseSchema.ZoneShape.SPHERE).ToString().ToLowerInvariant(),
                    AgentRows.Numbers(session.Get(zone)!, "size"), parsed == null ? null : Vector(ZoneShapes.Extent(parsed)),
                    inside, Roles(session, zone), values));
            }
        }
        return rows;
    }

    /// <summary>The other roles of a hole zone: a trade lane, encounters, damage, and the nebula and the asteroid field
    /// that the zone holds.</summary>
    private static IReadOnlyList<string> Roles(EditSession session, SectionRef zone)
    {
        var view = session.Get(zone)!;
        var roles = new List<string>();
        if (view.Lines("lane_id").Count > 0 || view.Lines("tradelane_attack").Count > 0)
            roles.Add("trade_lane");
        if (view.Lines("encounter").Count > 0)
            roles.Add("encounters");
        if (view.Lines("damage").Count > 0)
            roles.Add("damage");
        foreach (var held in ScenePlans.VolumesOf(session, zone).Select(v => VolumeChecks.KindOf(v.Id.Type)).Distinct())
            roles.Add(held == true ? "nebula" : "asteroid_field");
        return roles;
    }

    /// <summary>The asteroids of a field file: the asteroid lines of <c>[Cube]</c> and the
    /// <c>[DynamicAsteroids]</c> sections.</summary>
    private static VolumeAsteroidsView Asteroids(IReadOnlyList<Section> file)
    {
        var cube = file.Where(s => SceneSections.Is(s.Name, VolumeSections.CubeType))
            .SelectMany(s => s.Where(e => SceneSections.Is(e.Name, "asteroid") && e.Count >= 7))
            .Select(e => new CubeAsteroidRow(e[0].ToString()!.Trim(),
                [Number(e[1]), Number(e[2]), Number(e[3])], [Number(e[4]), Number(e[5]), Number(e[6])],
                e.Count > 7 ? KindOf(e[7].ToString()!) : CubeAsteroidKind.Rock))
            .ToList();
        var moving = file.Where(s => SceneSections.Is(s.Name, VolumeSections.MovingType))
            .Select(s => new MovingAsteroidRow(VolumeChecks.Value(s, "asteroid") ?? "", First(s, "count"),
                First(s, "placement_radius"), First(s, "placement_offset"), First(s, "max_velocity"),
                First(s, "max_angular_velocity"), All(s, "color_shift")))
            .ToList();
        return new VolumeAsteroidsView(cube, moving);
    }

    /// <summary>The kind of a cube asteroid from the last value of its line.</summary>
    private static CubeAsteroidKind KindOf(string text) => text.Trim().ToLowerInvariant() switch
    {
        "mine" => CubeAsteroidKind.Mine,
        "instant_kill" => CubeAsteroidKind.InstantKill,
        _ => CubeAsteroidKind.Rock,
    };

    /// <summary>The mining loot of a field file. A field drops loot only with moving asteroids that the lists
    /// have.</summary>
    private static VolumeLootView Loot(EditSession session, IReadOnlyList<Section> file) =>
        new(file.Where(s => SceneSections.Is(s.Name, VolumeSections.LootType))
                .Select(s => new LootRowView(VolumeChecks.Value(s, "zone"), VolumeChecks.Value(s, "dynamic_loot_commodity"),
                    VolumeChecks.Value(s, "dynamic_loot_container"), All(s, "dynamic_loot_count"),
                    First(s, "dynamic_loot_difficulty")))
                .ToList(),
            file.Where(s => SceneSections.Is(s.Name, VolumeSections.MovingType)).Any(s => VolumeChecks.MovesRocks(s,
                name => session.Lists.List("dynamic_asteroid")?.Find(name) != null)));

    /// <summary>What OpenLancer Play draws of a volume: the cube places and the far asteroids of a field, or the most
    /// outer puffs of a nebula. A nebula draws up to three rings of <c>max_bits</c> outer puffs, only with outer puff
    /// shapes and a sphere or an ellipsoid zone.</summary>
    private static VolumeRenderView Render(EditSession session, SectionRef volume, bool nebula,
        IReadOnlyList<Section>? file, UniverseSchema.Zone? zone)
    {
        if (!nebula)
        {
            var billboards = file?.LastOrDefault(s => SceneSections.Is(s.Name, VolumeSections.BillboardsType)) is { } section
                ? (int?)(First(section, "count") ?? 0)
                : 0;
            return new VolumeRenderView(session.VolumeCheckState.CubeCount(volume)?.Places, billboards, null);
        }
        var exterior = file?.LastOrDefault(s => SceneSections.Is(s.Name, "Exterior"));
        var puffs = exterior != null && exterior.Any(e => SceneSections.Is(e.Name, "shape") && e.Count > 0) &&
                    zone?.Shape is null or UniverseSchema.ZoneShape.SPHERE or UniverseSchema.ZoneShape.ELLIPSOID
            ? 3 * (int)Math.Max(0, First(exterior, "max_bits") ?? 0)
            : 0;
        return new VolumeRenderView(null, null, puffs);
    }

    /// <summary>The canonical INI text of a file of W.</summary>
    private static string FileText(EditSession session, string path)
    {
        var document = session.OpenDocument(path)!;
        var sections = session.Sections(path);
        return RawText.Canonical(path, sections.Select(s => document.Working[document.IndexOf(s.Id)]).ToList(),
            ids: sections.Select(s => s.Id).ToList()).Text;
    }

    /// <summary>The first value of the last line of a key as a number, or null.</summary>
    private static float? First(Section section, string key) =>
        VolumeChecks.Last(section, key) is { Count: > 0 } line && line[0].TryToSingle(out var value) && float.IsFinite(value)
            ? value
            : null;

    /// <summary>The values of the last line of a key as numbers, or null when a value is not a number.</summary>
    private static float[]? All(Section section, string key)
    {
        if (VolumeChecks.Last(section, key) is not { Count: > 0 } line)
            return null;
        var values = new float[line.Count];
        for (var i = 0; i < values.Length; i++)
        {
            if (!line[i].TryToSingle(out values[i]) || !float.IsFinite(values[i]))
                return null;
        }
        return values;
    }

    /// <summary>A value as a number, or 0 when it is not a finite number.</summary>
    private static float Number(ValueBase value) => value.TryToSingle(out var number) && float.IsFinite(number) ? number : 0;

    private static float[] Vector(Vector3 value) => [value.X, value.Y, value.Z];
}
