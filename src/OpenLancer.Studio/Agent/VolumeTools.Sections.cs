using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

// The tools of the sections of a volume file, of the asteroids and of the mining loot. These are content phase C7, and
// sections E.7 to E.9 of the fields design.
internal static partial class VolumeTools
{
    /// <summary>The words of <c>section</c> of <c>scene_set_volume_section</c>. These are the ids of the sections of a
    /// nebula file, then the other ids of an asteroid field file, each in the retail order.</summary>
    public static readonly IReadOnlyList<string> SectionIds =
        VolumePlans.SectionIds(VolumeKind.Nebula).Concat(VolumePlans.SectionIds(VolumeKind.AsteroidField)).Distinct().ToList();

    /// <summary>The words of <c>kind</c> of a cube asteroid, in the order of <see cref="CubeAsteroidKind"/>.</summary>
    public static readonly IReadOnlyList<string> CubeKinds = AgentTools.Names<CubeAsteroidKind>();

    /// <summary>The members of a row of <c>shapes</c> of <c>scene_set_volume_section</c>.</summary>
    public static IReadOnlyList<ToolParam> ShapeRow { get; } =
        [new TextParam("shape", true, null, null), new WholeParam("weight", 0, 1)];

    /// <summary>The members of a row of <c>cube</c> of <c>scene_set_field_asteroids</c>. Each position value is a
    /// share of half the cube size.</summary>
    public static IReadOnlyList<ToolParam> CubeRow { get; } =
    [
        new TextParam("asteroid", true, null, null),
        new PointParam("position", true, 1),
        new PointParam("rotation", false),
        new TextParam("kind", false, CubeKinds, CubeKinds[0]),
    ];

    /// <summary>The members of a row of <c>dynamic</c> of <c>scene_set_field_asteroids</c>.</summary>
    public static IReadOnlyList<ToolParam> MovingRow { get; } =
    [
        new TextParam("asteroid", true, null, null),
        new WholeParam("count", 0, required: true),
        new WholeParam("placement_radius", 0),
        new WholeParam("placement_offset", 0),
        new NumberParam("max_velocity", false, 0),
        new NumberParam("max_angular_velocity", false, 0),
        new NumbersParam("color_shift", false, 3, 3, minimum: 0),
    ];

    /// <summary>The members of a row of <c>loot</c> of <c>scene_set_field_loot</c>.</summary>
    public static IReadOnlyList<ToolParam> LootRow { get; } =
    [
        new TextParam("zone", false, null, null),
        new TextParam("commodity", true, null, null),
        new TextParam("container", true, null, null),
        new NumbersParam("count", false, 2, 2, whole: true, minimum: 1),
        new WholeParam("difficulty", 1, maximum: 100),
    ];

    /// <summary>
    /// Sets, adds or removes one section of the file of a nebula or an asteroid field, as one Undo step (see
    /// <see cref="VolumePlans.SetSection"/>). The values come by INI key, as <c>set_fields</c> takes them. The schema of
    /// each key checks its value. A new section also gets each key that OpenLancer Play needs, and the result names
    /// them in <c>defaults_written</c>.
    /// </summary>
    public static ToolStep SetSection(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var volume = EditTools.Section(call, args.Text("ref")!, "ref");
            var fields = (args.Node("fields") as JsonObject)?
                .Select(f => (f.Key, Lines: FieldCommands.LineTexts(f.Key, f.Value))).ToList() ?? [];
            var edit = new VolumeSectionEdit(args.Text("section")!)
            {
                Index = (int)args.Whole("index")!.Value,
                Remove = args.Text("action") == "remove",
                // The plan takes one line for each key. The check below refuses a key with more lines.
                Values = fields.Select(f => KeyValuePair.Create(f.Key, f.Lines.FirstOrDefault())).ToList(),
                Shapes = args.Rows("shapes")?.Select(r => new ShapeRow(r.Text("shape")!, (int)r.Whole("weight")!.Value))
                    .ToList(),
                Files = args.Texts("files"),
                MapColor = args.Flag("map_color"),
            };
            var plan = VolumeCommands.SetSection(session, volume, edit);
            UniverseTools.Run(scope, Checked(session, plan, volume, edit.Section, fields), error => error.Detail switch
            {
                VolumePlans.NotAVolume or VolumePlans.TemplateIncomplete => (EditErrorKind.InvalidValue, "ref"),
                VolumePlans.SectionOfOtherKind or VolumePlans.FogRequired or VolumePlans.FieldRequired or
                    VolumePlans.PanelsRequired or MissionErrors.WordNotInSet => (EditErrorKind.InvalidValue, "section"),
                VolumePlans.KeyUnknown or VolumePlans.UseRows => (EditErrorKind.InvalidArgument, "fields"),
                VolumePlans.NoSuchIndex => (EditErrorKind.InvalidValue, "index"),
                VolumePlans.ShapesLimit => (EditErrorKind.Limit, "shapes"),
                VolumePlans.NotPatchable => (EditErrorKind.Refused, "ref"),
                MissionErrors.ValueKind => (EditErrorKind.InvalidArgument, edit.Remove ? "action" : "fields"),
                MissionErrors.FieldValue => (EditErrorKind.InvalidValue,
                    edit.Shapes != null ? "shapes" : edit.Files != null ? "files" : "fields"),
                _ => null,
            }, [volume]);
            var reference = ItemRefs.Canonical(session, volume);
            var shared = SharedBy(session, plan.ChangedFiles, [volume]);
            finish = result => new VolumeChangeResult(result)
            {
                Volume = reference, File = plan.File, SharedBy = shared, DefaultsWritten = plan.DefaultsWritten,
            };
        }, result => finish(result));
    }

    /// <summary>
    /// Sets the cube asteroids and the moving asteroids of an asteroid field, as one Undo step (see
    /// <see cref="VolumePlans.SetAsteroids"/>). Each asteroid of a row must be in its list. The cube rows replace the
    /// asteroids of each cube, and the moving rows replace the moving asteroids.
    /// </summary>
    public static ToolStep SetAsteroids(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var field = EditTools.Section(call, args.Text("ref")!, "ref");
            var cube = args.Rows("cube")?.Select(r => new CubeRow(r.Text("asteroid")!, r.Point("position")!.Value,
                r.Point("rotation") ?? Vector3.Zero, Enum.Parse<CubeAsteroidKind>(r.Text("kind")!.Replace("_", ""),
                    ignoreCase: true))).ToList();
            var moving = args.Rows("dynamic")?.Select(r => new MovingRow(r.Text("asteroid")!, (int)r.Whole("count")!.Value)
            {
                PlacementRadius = (int?)r.Whole("placement_radius"),
                PlacementOffset = (int?)r.Whole("placement_offset"),
                MaxVelocity = (float?)r.Number("max_velocity"),
                MaxAngularVelocity = (float?)r.Number("max_angular_velocity"),
                ColorShift = Color(r, "color_shift"),
            }).ToList();
            var plan = VolumeCommands.SetAsteroids(session, field, cube, moving);
            if (plan.CanRun)
            {
                for (var i = 0; i < (cube?.Count ?? 0); i++)
                {
                    RequireListed(session, plan.File!, VolumeSections.CubeType, $"cube[{i}]",
                        [("asteroid", cube![i].Asteroid, $"cube[{i}].asteroid")]);
                }
                for (var i = 0; i < (moving?.Count ?? 0); i++)
                {
                    RequireListed(session, plan.File!, VolumeSections.MovingType, $"dynamic[{i}]",
                        [("asteroid", moving![i].Asteroid, $"dynamic[{i}].asteroid")]);
                }
            }
            UniverseTools.Run(scope, plan, error => error.Detail switch
            {
                VolumePlans.NotAVolume or VolumePlans.TemplateIncomplete or VolumePlans.KindMismatch =>
                    (EditErrorKind.InvalidValue, "ref"),
                VolumePlans.NotPatchable => (EditErrorKind.Refused, "ref"),
                MissionErrors.ValueMissing => (EditErrorKind.InvalidArgument, "cube"),
                MissionErrors.FieldValue or MissionErrors.RepeatedNickname => (EditErrorKind.InvalidValue,
                    RowOf(error, cube != null ? "cube" : "dynamic")),
                _ => null,
            }, [field]);
            var reference = ItemRefs.Canonical(session, field);
            var shared = SharedBy(session, plan.ChangedFiles, [field]);
            finish = result => new VolumeChangeResult(result) { Volume = reference, File = plan.File, SharedBy = shared };
        }, result => finish(result));
    }

    /// <summary>
    /// Sets the mining loot of an asteroid field, as one Undo step (see <see cref="VolumePlans.SetLoot"/>). Each
    /// commodity and each loot crate of a row must be in its list. The rows replace the loot of the field, and an empty
    /// list removes it. Each result has the note that OpenLancer Play drops no loot.
    /// </summary>
    public static ToolStep SetLoot(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var field = EditTools.Section(call, args.Text("ref")!, "ref");
            var rows = args.Rows("loot")!.Select((r, i) => new LootRow(
                r.Text("zone") is { } zone ? EditTools.Section(call, zone, $"loot[{i}].zone") : null,
                r.Text("commodity")!, r.Text("container")!,
                r.Wholes("count") is [var least, var most] ? (least, most) : null,
                (int?)r.Whole("difficulty"))).ToList();
            var plan = VolumeCommands.SetLoot(session, field, rows);
            if (plan.CanRun)
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    RequireListed(session, plan.File!, VolumeSections.LootType, $"loot[{i}]",
                    [
                        ("dynamic_loot_commodity", rows[i].Commodity, $"loot[{i}].commodity"),
                        ("dynamic_loot_container", rows[i].Container, $"loot[{i}].container"),
                    ]);
                }
            }
            UniverseTools.Run(scope, plan, error => error.Detail switch
            {
                VolumePlans.NotAVolume or VolumePlans.TemplateIncomplete or VolumePlans.KindMismatch =>
                    (EditErrorKind.InvalidValue, "ref"),
                VolumePlans.SharedAcrossSystems => (EditErrorKind.Refused, "ref"),
                VolumePlans.TwoFieldRows => (EditErrorKind.InvalidValue, "loot"),
                MissionErrors.ItemNotFound => (EditErrorKind.NotFound, RowOf(error, "loot")),
                MissionErrors.FieldValue or MissionErrors.RepeatedNickname => (EditErrorKind.InvalidValue,
                    RowOf(error, "loot")),
                _ => null,
            }, [field]);
            var reference = ItemRefs.Canonical(session, field);
            var shared = SharedBy(session, plan.ChangedFiles, [field]);
            finish = result => new VolumeChangeResult(result) { Volume = reference, File = plan.File, SharedBy = shared };
        }, result => finish(result));
    }

    /// <summary>
    /// The plan of a section change, after the check of the values of the request with the schema of their keys, as
    /// <c>set_fields</c> checks them. A plan that refuses comes first, so the refusal of an unknown key or of a key of
    /// rows names the right argument.
    /// </summary>
    /// <remarks>The engine has no schema for <c>[Lightning]</c>, which only the retail games read. The session gives its
    /// keys the types that the retail games read (see <see cref="VolumeSection.RetailSchema"/>).</remarks>
    /// <param name="id">The id of the section of the request.</param>
    /// <param name="fields">The line texts of each key of the request.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidValue"/> with the detail
    /// <see cref="MissionErrors.FieldValue"/> for a value that the schema of its key refuses, and for a key with more
    /// than one line.</exception>
    private static VolumePlan Checked(EditSession session, VolumePlan plan, SectionRef volume, string id,
        IReadOnlyList<(string Key, List<string> Lines)> fields)
    {
        if (!plan.CanRun || plan.File == null ||
            VolumeSections.Of(IsNebula(volume)).FirstOrDefault(s => s.Id == id) is not { } info)
            return plan;
        var section = new SectionRef(plan.File, new SectionIdentity(info.Type, null));
        foreach (var (key, lines) in fields)
        {
            var schema = session.Schema(section, key) ?? info.Key(key)?.RetailSchema;
            var parse = FieldEdit.Parse(schema, string.Join("\n", lines));
            var error = lines.Count > 1 ? AgentTexts.Error("volume_key_one_line", ("key", key)) : parse.Error;
            if (error != null)
                throw new EditException(new EditError(EditErrorKind.InvalidValue, MissionErrors.FieldValue, error) { Field = key });
        }
        return plan;
    }

    /// <summary>
    /// Refuses names that are not in their lists, as the list checks of the editor find them (decision D290 of the M23
    /// design). Only an error refuses. A warning of a list that takes other names shows in the new problems of the
    /// result.
    /// </summary>
    /// <param name="file">The install path of the volume file.</param>
    /// <param name="type">The section type of the lines.</param>
    /// <param name="row">The row of the names, for example <c>cube[2]</c>, or the argument without a row.</param>
    /// <param name="lines">The key, the name and the argument of each line, for example <c>cube[2].asteroid</c>. A line
    /// without an argument gives the context of the other lines, for example the start line of a hole, and the check of
    /// its name does not count.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidValue"/> with the detail
    /// <see cref="MissionErrors.FieldValue"/>. The argument is the argument of the first line with an error.</exception>
    private static void RequireListed(EditSession session, string file, string type, string row,
        IReadOnlyList<(string Key, string Name, string? Argument)> lines)
    {
        if (BuilderText.Entries(session, file, lines.Select(l => (l.Key, l.Name.Trim())), out _) is not { } entries)
            return;
        string? Argument(ListProblem problem) =>
            lines.FirstOrDefault(l => l.Key.Equals(problem.Diagnostic.Key, StringComparison.OrdinalIgnoreCase)).Argument;
        var errors = BuilderText.ListErrors(session, file, type, row, entries, new HashSet<string>(), [])
            .Where(e => Argument(e) != null).ToList();
        if (errors.Count == 0)
            return;
        throw new EditException(new EditError(EditErrorKind.InvalidValue, MissionErrors.FieldValue,
            string.Join(" ", errors.Select(e => $"{Argument(e)}: {e.Reason} {e.Consequence}"))) { Field = Argument(errors[0]) });
    }

    /// <summary>The row that the text of a refusal starts with, for example <c>cube[2]</c>, or the list argument
    /// without a row.</summary>
    private static string RowOf(EditError error, string list) =>
        RowStart().Match(error.Message) is { Success: true } match ? match.Value : list;

    [GeneratedRegex(@"^(cube|dynamic|loot)\[\d+\]")]
    private static partial Regex RowStart();
}
