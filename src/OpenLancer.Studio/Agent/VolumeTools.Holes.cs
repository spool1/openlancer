using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;
using UniverseSchema = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// The result of the tools that change the file of a nebula or an asteroid field. These tools are
/// <c>scene_cut_hole</c>, <c>scene_set_hole</c>, <c>scene_set_volume_section</c>, <c>scene_set_field_asteroids</c> and
/// <c>scene_set_field_loot</c>. It is the result of the edit, with the item, the hole zone, the file and the other users
/// of the file. A step of <c>edit_batch</c> gives the result of the edit only.
/// </summary>
internal sealed record VolumeChangeResult : EditResult
{
    public VolumeChangeResult(EditResult result) : base(result)
    {
    }

    /// <summary>The <c>nebula:</c> or <c>field:</c> reference of the item, or null for <c>scene_cut_hole</c>, which can
    /// change more than one item.</summary>
    public string? Volume { get; init; }

    /// <summary>The <c>zone:</c> reference of the hole, or null for a tool that changes no hole.</summary>
    public string? Zone { get; init; }

    /// <summary>The install path of the file of the item, or null for <c>scene_cut_hole</c>. The result gives each
    /// changed file in <c>files</c>.</summary>
    public string? File { get; init; }

    /// <summary>The other nebulae and asteroid fields that use a file that the call changes. The change changes them
    /// too.</summary>
    public IReadOnlyList<VolumeUserRow> SharedBy { get; init; } = [];

    /// <summary>The keys that <c>scene_set_volume_section</c> writes with a default, because OpenLancer Play needs them
    /// and the call does not give them. Empty for the other tools.</summary>
    public IReadOnlyList<string> DefaultsWritten { get; init; } = [];
}

// The tools of the holes and of the nav map look (content phase C7, sections E.5, E.6 and E.10 of the fields design).
internal static partial class VolumeTools
{
    /// <summary>The words of <c>action</c> of <c>scene_set_hole</c> and <c>scene_set_volume_section</c>.</summary>
    public static readonly IReadOnlyList<string> Actions = ["set", "remove"];

    /// <summary>The words of <c>look</c> of <c>scene_set_map_look</c>: the looks of <c>scene_create_volume</c> and
    /// <c>hole</c>.</summary>
    public static IReadOnlyList<string> MapLooks => MapLook.AllNames;

    /// <summary>The names of the hole values in the order of <see cref="HoleValue"/>, as <c>clear</c> of
    /// <c>scene_set_hole</c> takes them.</summary>
    public static readonly IReadOnlyList<string> HoleValueNames = Enum.GetValues<HoleValue>().Select(VolumePlans.NameOf).ToList();

    /// <summary>The arguments of the hole values of <c>scene_cut_hole</c> and <c>scene_set_hole</c>, in the order of
    /// <see cref="HoleValue"/>. A color has three values from 0 to 255.</summary>
    public static IReadOnlyList<ToolParam> HoleValueInputs { get; } =
    [
        new NumberParam("fog_far", false, 0),
        new TextParam("wall", false, null, null),
        new NumberParam("wall_scale", false, 1),
        new NumberParam("wall_opacity", false, 0, 1),
        new NumbersParam("wall_tint", false, 3, 3, minimum: 0, maximum: 255),
        new FlagParam("remove_billboards"),
        new FlagParam("remove_dynamic_asteroids"),
        new NumberParam("empty_cubes", false, 0, 1),
        new WholeParam("billboard_count", 0),
    ];

    /// <summary>
    /// Cuts a hole in one or more nebulae and asteroid fields of one system, as one Undo step (see
    /// <see cref="VolumePlans.CutHole"/>). The hole is a new zone, a new zone around an object, or a zone of the system.
    /// Each file of the items gets one hole line. The result gives the hole zone and the other users of the changed
    /// files.
    /// </summary>
    public static ToolStep CutHole(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var volumes = args.Texts("refs")!.Select((text, i) => EditTools.Section(call, text, $"refs[{i}]")).ToList();
            var zone = new HoleZone(
                args.Text("zone") is { } zoneText ? EditTools.Section(call, zoneText, "zone") : null,
                args.Text("around") is { } aroundText ? EditTools.Section(call, aroundText, "around") : null,
                args.Point("position"),
                args.Text("shape") is { } shape ? Enum.Parse<UniverseSchema.ZoneShape>(shape, ignoreCase: true) : null,
                args.Numbers("size"), args.Point("rotation"), args.Text("nickname"));
            var values = HoleValuesOf(args);
            var plan = VolumeCommands.CutHole(session, volumes, zone, values);
            RequireListedWall(session, plan, values);
            UniverseTools.Run(scope, plan, error => error.Detail switch
            {
                VolumePlans.NotAVolume or VolumePlans.TemplateIncomplete or VolumePlans.OtherSystem =>
                    (EditErrorKind.InvalidValue, "refs"),
                VolumePlans.NebulaHoleShape => (EditErrorKind.InvalidValue, args.Has("zone") ? "zone" : "shape"),
                VolumePlans.OwnZone => (EditErrorKind.InvalidValue, "zone"),
                VolumePlans.WrongKindValue => (EditErrorKind.InvalidArgument,
                    WrongKindValue(Given(values), volumes.Select(IsNebula).Distinct().ToList())),
                VolumePlans.NeedsPlace => (EditErrorKind.InvalidArgument, "position"),
                VolumePlans.WallValueNeedsWall => (EditErrorKind.InvalidArgument, "wall"),
                VolumePlans.SharedAcrossSystems => (EditErrorKind.Refused, "refs"),
                MissionErrors.ItemNotFound => (EditErrorKind.NotFound, args.Has("zone") ? "zone" : "around"),
                MissionErrors.NameInvalid => (EditErrorKind.InvalidValue, "nickname"),
                MissionErrors.NameTaken => (EditErrorKind.NameTaken, "nickname"),
                MissionErrors.FieldValue => (EditErrorKind.InvalidValue, "size"),
                _ => null,
            }, volumes);
            var hole = ItemRefs.Canonical(session, plan.Zone!);
            var shared = SharedBy(session, plan.ChangedFiles, volumes);
            finish = result => new VolumeChangeResult(result) { Zone = hole, SharedBy = shared };
        }, result => finish(result));
    }

    /// <summary>
    /// Changes or removes one hole of a nebula or an asteroid field, as one Undo step (see
    /// <see cref="VolumePlans.SetHole"/> and <see cref="VolumePlans.RemoveHole"/>). A given value replaces its line, and
    /// a value in <c>clear</c> removes its line. A remove keeps the zone.
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a remove with values, and for a
    /// set without a value and without <c>clear</c>.</exception>
    public static ToolStep SetHole(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var volume = EditTools.Section(call, args.Text("ref")!, "ref");
            var zone = EditTools.Section(call, args.Text("zone")!, "zone");
            var values = HoleValuesOf(args);
            var clear = (args.Texts("clear") ?? []).Select(name => Enum.GetValues<HoleValue>()
                .First(v => VolumePlans.NameOf(v) == name)).ToList();
            var given = Given(values);
            VolumePlan plan;
            if (args.Text("action") == "remove")
            {
                if (given.Select(VolumePlans.NameOf).Append(args.Has("clear") ? "clear" : null).OfType<string>()
                        .FirstOrDefault() is { } extra)
                    throw ToolInput.Bad(extra, AgentTexts.Error("hole_remove_values", ("argument", extra)));
                plan = VolumeCommands.RemoveHole(session, volume, zone);
            }
            else
            {
                if (given.Count == 0 && clear.Count == 0)
                {
                    throw new EditException(new EditError(EditErrorKind.InvalidArgument, MissionErrors.ValueMissing,
                        AgentTexts.Error("hole_set_nothing")) { Field = "action" });
                }
                plan = VolumeCommands.SetHole(session, volume, zone, values, clear);
                RequireListedWall(session, plan, values);
            }
            UniverseTools.Run(scope, plan, error => error.Detail switch
            {
                VolumePlans.NotAVolume or VolumePlans.TemplateIncomplete => (EditErrorKind.InvalidValue, "ref"),
                VolumePlans.NotAHole => (EditErrorKind.InvalidValue, "zone"),
                VolumePlans.SetAndClear => (EditErrorKind.InvalidArgument, "clear"),
                VolumePlans.WrongKindValue => (EditErrorKind.InvalidArgument,
                    WrongKindValue(given, [IsNebula(volume)]) ?? "clear"),
                // Without a clear of the wall, the request gives a wall value without a wall.
                VolumePlans.WallValueNeedsWall => (EditErrorKind.InvalidArgument,
                    clear.Contains(HoleValue.Wall) ? "clear" : "wall"),
                VolumePlans.SharedAcrossSystems => (EditErrorKind.Refused, "ref"),
                _ => null,
            }, [volume]);
            var reference = ItemRefs.Canonical(session, volume);
            var hole = ItemRefs.Canonical(session, zone);
            var shared = SharedBy(session, plan.ChangedFiles, [volume]);
            finish = result => new VolumeChangeResult(result)
            {
                Volume = reference, Zone = hole, File = plan.File, SharedBy = shared,
            };
        }, result => finish(result));
    }

    /// <summary>
    /// Sets how the nav map shows a zone, a nebula or an asteroid field, as one Undo step (see
    /// <see cref="VolumePlans.SetMapLook"/>). With a nebula or an asteroid field, the tool changes the zone of the item.
    /// The look <c>hole</c> draws the area black. A color applies to the nebula look. The tool changes only the system
    /// file, so it does not ask.
    /// </summary>
    public static ToolStep SetMapLook(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var args = call.Args;
        var target = EditTools.Section(call, args.Text("ref")!, "ref");
        var plan = VolumeCommands.SetMapLook(scope.Session, target, args.Text("look"), Color(args, "color"));
        UniverseTools.Run(scope, plan, error => error.Detail switch
        {
            VolumePlans.NotAVolume or MissionErrors.ItemNotFound => (EditErrorKind.InvalidValue, "ref"),
            VolumePlans.ColorNeedsNebula => (EditErrorKind.InvalidArgument, "color"),
            MissionErrors.ValueMissing => (EditErrorKind.InvalidArgument, "look"),
            MissionErrors.FieldValue => (EditErrorKind.InvalidValue, "look"),
            _ => null,
        }, [target]);
    });

    /// <summary>The hole values of a call of <c>scene_cut_hole</c> or <c>scene_set_hole</c>. A flag counts only when
    /// the call gives it, so a missing flag keeps the line.</summary>
    private static HoleValues HoleValuesOf(ToolArgs args) => new(
        FogFar: (float?)args.Number("fog_far"),
        Wall: args.Text("wall"),
        WallScale: (float?)args.Number("wall_scale"),
        WallOpacity: (float?)args.Number("wall_opacity"),
        WallTint: Color(args, "wall_tint"),
        RemoveBillboards: args.Has("remove_billboards") ? args.Flag("remove_billboards") : null,
        RemoveDynamicAsteroids: args.Has("remove_dynamic_asteroids") ? args.Flag("remove_dynamic_asteroids") : null,
        EmptyCubes: (float?)args.Number("empty_cubes"),
        BillboardCount: args.Whole("billboard_count") is { } count ? (int)count : null);

    /// <summary>
    /// Refuses a wall that is not in the list <c>zone_shell</c>, as the asteroid rows refuse a name outside their list
    /// (see <see cref="RequireListed"/>). The retail games crash when they draw a wall model that does not exist.
    /// The check reads the wall line in a hole, after the start line that names the zone of the hole.
    /// </summary>
    private static void RequireListedWall(EditSession session, VolumePlan plan, HoleValues values)
    {
        if (!plan.CanRun || values.Wall is not { Length: > 0 } wall || plan.Zone?.Id.Key is not { } zone ||
            plan.ChangedFiles.FirstOrDefault(f => VolumeCommands.KindOfFile(session, f) == true) is not { } file)
            return;
        RequireListed(session, file, ExclusionHoles.SectionType, "wall",
            [(ExclusionHoles.StartKey, zone, null), (ExclusionHoles.WallKey, wall, "wall")]);
    }

    /// <summary>The hole values with a value, in the order of <see cref="HoleValue"/>.</summary>
    private static List<HoleValue> Given(HoleValues values) => values.Given().Select(g => g.Value).ToList();

    /// <summary>
    /// The name of the first given hole value that works only for another kind of item, as the plan finds it. Null when
    /// each given value fits.
    /// </summary>
    /// <param name="kinds">The kinds of the items of the request: true for a nebula, false for an asteroid field.</param>
    private static string? WrongKindValue(IReadOnlyList<HoleValue> given, IReadOnlyCollection<bool> kinds) =>
        given.Where(v => kinds.Any(nebula => nebula != VolumePlans.ForNebula(v))).Select(VolumePlans.NameOf)
            .FirstOrDefault();

    /// <summary>True for a <c>[Nebula]</c> section, false for another section.</summary>
    private static bool IsNebula(SectionRef section) => VolumeChecks.KindOf(section.Id.Type) == true;

    /// <summary>A color of three values from 0 to 255 for red, green and blue, or null without the argument.</summary>
    private static Vector3? Color(ToolArgs args, string name) =>
        args.Numbers(name) is [var red, var green, var blue] ? new Vector3(red, green, blue) : null;
}
