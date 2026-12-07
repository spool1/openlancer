using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>The result of <c>cutscene_create</c>: the result of the edit, with the length of the INI value of the new
/// script. A step of <c>edit_batch</c> gives the result of the edit only.</summary>
internal sealed record CutsceneCreateResult : EditResult
{
    public CutsceneCreateResult(EditResult result) : base(result)
    {
    }

    /// <summary>The characters of the INI value of the new script, for example
    /// <c>MODS\my_mod\CUTSCENES\flyby.thn</c>. A mission line holds at most
    /// <see cref="CutsceneCommands.SpacePathLimit"/>.</summary>
    public int PathLength { get; init; }
}

/// <summary>The result of <c>cutscene_add_shot</c>: the result of the edit, with the new shot. A step of
/// <c>edit_batch</c> gives the result of the edit only.</summary>
internal sealed record CutsceneShotResult : EditResult
{
    public CutsceneShotResult(EditResult result) : base(result)
    {
    }

    /// <summary>The new shot.</summary>
    public required NewShotView Shot { get; init; }
}

/// <summary>A new shot of <c>cutscene_add_shot</c> (see <see cref="CutsceneShots"/>).</summary>
/// <param name="Camera">The <c>thn:</c> reference of the new CAMERA.</param>
/// <param name="Frame">The frame of the shot: <c>anchor</c> or <c>system</c>.</param>
/// <param name="Start">The time of the cut to the camera in seconds, on the 1 ms grid.</param>
/// <param name="End">The end of the shot in seconds, on the 1 ms grid.</param>
/// <param name="Events">The <c>thn:</c> references of the new events, in the order of the script.</param>
internal sealed record NewShotView(string Camera, string Frame, float Start, float End, IReadOnlyList<string> Events);

/// <summary>
/// The cutscene tools of section 7.5 of the MCP1 design (milestone MCP1-4). Each tool calls a command of
/// <see cref="CutsceneCommands"/>, as the Cutscene tab does, and runs its plan in the batch of the call. So each call
/// is one Undo step with the edit origin Agent, and the result gives the <c>thn:</c> references of the items that the
/// call adds, changes and deletes (see <see cref="CutsceneResults"/>).
/// </summary>
/// <remarks>
/// <para>An event reference holds the index of the event, with the optional guards <c>expect_type</c> and
/// <c>expect_time</c> (decision D767). A guard that does not match gives <c>stale_revision</c> with the detail
/// <c>RowChanged</c>, and nothing changes.</para>
/// <para>Each argument that names a cutscene item takes only its own kind of <c>thn:</c> reference: a script, an
/// entity or an event. Another reference gives <c>invalid_argument</c>.</para>
/// </remarks>
internal static class CutsceneEditTools
{
    /// <summary>The detail code of the events of more than one cutscene in one call.</summary>
    public const string OneCutscene = "OneCutscene";

    /// <summary>The row of an event with its guards (decision D767 of the MCP1 design).</summary>
    public static readonly IReadOnlyList<ToolParam> EventRow =
    [
        new TextParam("ref", true, null, null),
        new TextParam("expect_type", false, null, null),
        new NumberParam("expect_time", false, double.NegativeInfinity),
    ];

    /// <summary>
    /// Makes a new cutscene of the active mod, as New cutscene of the Cutscenes tab does. The script goes into
    /// <c>DATA\MODS\&lt;mod id&gt;\CUTSCENES</c>, with a camera, a monitor and a cut to the camera at 0. The kind
    /// picks the template (see <see cref="CutsceneCommands.Create(EditSession, string, ThnScriptKind, float)"/>). The
    /// result gives the length of the INI value of the script.
    /// </summary>
    public static ToolStep Create(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var kind = call.Args.Text("kind") == SpaceKind ? ThnScriptKind.Space : ThnScriptKind.Room;
            var seconds = call.Args.Number("duration") is { } duration ? (float)duration : ThnTemplates.NewScriptDuration;
            var plan = CutsceneCommands.Create(scope.Session, call.Args.Text("name")!, kind, seconds);
            Run(scope, plan, "duration", "name");
            var length = CutsceneCommands.IniValueLength(plan.Path) ?? 0;
            finish = result => new CutsceneCreateResult(result) { PathLength = length };
        }, result => finish(result));
    }

    /// <summary>The choices of the argument <c>kind</c> of <c>cutscene_create</c>, in the order of
    /// <see cref="ThnScriptKind"/>.</summary>
    public static readonly IReadOnlyList<string> Kinds = [RoomKind, SpaceKind];

    private const string RoomKind = "room";
    private const string SpaceKind = "space";

    /// <summary>
    /// Adds an entity at the end of the entities of a script, with the records that the engine needs for its type (see
    /// <see cref="CutsceneCommands.AddEntity"/>). The position is a point form, and the orientation is Euler degrees, as
    /// the Inspector shows a rotation, or a look-at rotation from the position (see <see cref="PointRefs"/>). Without a
    /// position, the look-at rotation turns from the position of the fields, else from the origin. The fields then go
    /// through the rules of <c>set_fields</c> in the same Undo step. The result adds the warnings of the point forms of
    /// the entity and of its fields, each text one time.
    /// </summary>
    public static ToolStep AddEntity(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var session = scope.Session;
        var path = Script(call, "cutscene");
        var warnings = new List<Problem>();
        var position = call.Args.Place("position") is { } place
            ? EditTools.At("position", () => Take(PointRefs.Resolve(session, place, path), warnings))
            : (Vector3?)null;
        var fields = call.Args.Node("fields") as JsonObject;
        var rotation = call.Args.Rotation("orientation") is { } turn
            ? EditTools.At("orientation", () => Take(PointRefs.Rotation(session, turn,
                position ?? (turn.LookAt != null ? FieldsPosition(session, fields, path, warnings) : null) ??
                Vector3.Zero, path), warnings))
            : (Matrix4x4?)null;
        var type = call.Args.Text("type")!;
        var plan = CutsceneCommands.AddEntity(session, path, type, call.Args.Text("name")!.Trim(),
            call.Args.Text("template"), position, rotation);
        Run(scope, plan, error => error.Detail switch
        {
            MissionErrors.NameTaken or MissionErrors.NameInvalid => "name",
            MissionErrors.NoPlace => position != null ? "position" : "orientation",
            // A known type refuses only a value of its template.
            MissionErrors.FieldValue when ThnTemplates.EntityTypes.Contains(type) => "template",
            MissionErrors.FieldValue or MissionErrors.OneScene => "type",
            _ => "cutscene",
        });
        if (fields != null)
            ItemEditTools.SetCutsceneFields(scope, plan.Added(session)[0], fields, warnings);
        ReportPointWarnings(scope, warnings);
    });

    /// <summary>The position of the point form or the numbers of the start position in the fields of a new entity, or
    /// null when the fields do not give it. A new entity without a position is at the origin.</summary>
    private static Vector3? FieldsPosition(EditSession session, JsonObject? fields, string path, List<Problem> warnings)
    {
        var key = ThnPose.PositionPath.Text;
        var value = fields?.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
        return PlaceParam.Form(value) is { } place
            ? EditTools.At($"fields.{key}", () => Take(PointRefs.Resolve(session, place, path), warnings))
            : null;
    }

    /// <summary>The value of a resolve of a point form or a rotation form. Its warnings go into a list.</summary>
    internal static T Take<T>((T Value, IReadOnlyList<Problem> Warnings) resolved, List<Problem> warnings)
    {
        warnings.AddRange(resolved.Warnings);
        return resolved.Value;
    }

    /// <summary>Adds the warnings of the point forms of a call to its result, each text one time. Two points can name
    /// one ship.</summary>
    internal static void ReportPointWarnings(EditScope scope, IReadOnlyList<Problem> warnings)
    {
        if (warnings.Count > 0)
            scope.Report(new EditResult(EditStatus.Applied) { Warnings = warnings.DistinctBy(w => (w.Rule, w.Message)).ToList() });
    }

    /// <summary>
    /// Adds an event at the end of the events of a script, with the usual props of its type (see
    /// <see cref="CutsceneCommands.AddEvent"/>). Each target must fit the role of its place. The fields then go through
    /// the rules of <c>set_fields</c> in the same Undo step. The error of a type that the editor cannot add also names
    /// the resource of the event types.
    /// </summary>
    public static ToolStep AddEvent(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var session = scope.Session;
        var path = Script(call, "cutscene");
        var type = call.Args.Text("type")!;
        var time = call.Args.Number("time")!.Value;
        var plan = CutsceneCommands.AddEvent(session, path, type, time, call.Args.Texts("targets")!,
            call.Args.Number("length"));
        try
        {
            Run(scope, plan, error => error.Detail switch
            {
                MissionErrors.TargetCount or MissionErrors.TargetType or MissionErrors.ItemNotFound => "targets",
                MissionErrors.FieldValue when ThnTemplates.Role(type) == null => "type",
                MissionErrors.FieldValue when ThnEdits.OnGrid(time) is var grid && (!float.IsFinite(grid) || grid < 0) => "time",
                MissionErrors.FieldValue => "length",
                _ => "cutscene",
            });
        }
        catch (EditException e) when (e.Error.Field == "type")
        {
            throw new EditException(e.Error with { Message = $"{e.Error.Message} {AgentTexts.Error("cutscene_event_types")}" });
        }
        catch (EditException e) when (TargetRefHint(e.Error, call.Args.Texts("targets")!) is { } hinted)
        {
            throw new EditException(hinted);
        }
        AddFields(scope, call, plan);
    });

    /// <summary>
    /// The error of a target that no entity has, with a hint when a target is a <c>thn:</c> reference. A result gives
    /// the reference of a new entity, and the server instructions tell the agent to pass references on. But
    /// <c>targets</c> takes entity names, as the event in the file holds them. Gives null for another error.
    /// </summary>
    internal static EditError? TargetRefHint(EditError error, IReadOnlyList<string> targets) =>
        error.Detail == MissionErrors.ItemNotFound &&
        targets.Any(t => t.TrimStart().StartsWith("thn:", StringComparison.OrdinalIgnoreCase))
            ? error with { Message = $"{error.Message} {AgentTexts.Error("cutscene_target_ref")}" }
            : null;

    /// <summary>The choices of the argument <c>kind</c> of <c>cutscene_add_shot</c>, in the order of
    /// <see cref="ShotKind"/>.</summary>
    public static readonly IReadOnlyList<string> ShotKinds = [.. Enum.GetValues<ShotKind>().Select(ShotSpec.Name)];

    /// <summary>The choices of the argument <c>frame</c> of <c>cutscene_add_shot</c>, in the order of
    /// <see cref="ShotFrame"/>.</summary>
    public static readonly IReadOnlyList<string> ShotFrames = [.. Enum.GetValues<ShotFrame>().Select(ShotSpec.Name)];

    /// <summary>The row of a key of a path shot: the point, and the point that the camera looks at there.</summary>
    public static readonly IReadOnlyList<ToolParam> ShotKeyRow =
    [
        new PlaceParam("point", true),
        new PlaceParam(ShotSpec.LookAtInput, false),
    ];

    /// <summary>
    /// Adds a shot to a space cutscene: a camera with the space lens, the attachments or the path that move it, and a
    /// cut to it (see <see cref="CutsceneShots.Plan"/>). A refusal names the argument that it is about, for example
    /// <c>points</c>. The result selects the camera and gives the shot with the references of its new events.
    /// </summary>
    public static ToolStep AddShot(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var path = Script(call, "cutscene");
            var spec = Spec(call.Args);
            var plan = CutsceneShots.Plan(session, path, spec);
            Run(scope, plan, _ => plan.Refusals.FirstOrDefault()?.Key ?? "cutscene");
            var added = plan.Added(session);
            var (start, _, end) = spec.OnGrid();
            var shot = new NewShotView(ItemRefs.Of(session, added[0]), ShotSpec.Name(spec.FrameOrDefault), start, end,
                [.. added.Where(a => a.Kind == ThnElementKind.Event).Select(a => ItemRefs.Of(session, a))]);
            finish = result => new CutsceneShotResult(result) { Shot = shot };
        }, result => finish(result));
    }

    /// <summary>The request of a shot from the arguments of <c>cutscene_add_shot</c>. The schema checked the forms, and
    /// the plan checks which inputs the kind and the frame take.</summary>
    private static ShotSpec Spec(ToolArgs args) =>
        new(Enum.GetValues<ShotKind>().Single(k => ShotSpec.Name(k) == args.Text("kind")),
            args.Number(ShotSpec.StartInput)!.Value, args.Number(ShotSpec.LengthInput)!.Value)
        {
            Frame = args.Text(ShotSpec.FrameInput) is { } frame
                ? Enum.GetValues<ShotFrame>().Single(f => ShotSpec.Name(f) == frame)
                : null,
            Camera = args.Text(ShotSpec.CameraInput),
            Position = args.Place(ShotSpec.PositionInput),
            LookAt = args.Place(ShotSpec.LookAtInput),
            Offset = args.Point(ShotSpec.OffsetInput),
            Points = args.Rows(ShotSpec.PointsInput)?
                .Select(row => new ShotKey(row.Place("point")!, row.Place(ShotSpec.LookAtInput))).ToList() ?? [],
            ExtendDuration = args.Flag("extend_duration"),
        };

    /// <summary>Sets the argument <c>fields</c> on the element that a plan added, with the rules of
    /// <c>set_fields</c>. An error names the field, for example <c>fields.spatialprops.pos</c>.</summary>
    private static void AddFields(EditScope scope, ToolCall call, CutscenePlan plan)
    {
        if (call.Args.Node("fields") is JsonObject fields)
            ItemEditTools.SetCutsceneFields(scope, plan.Added(scope.Session)[0], fields);
    }

    /// <summary>Sets the duration of a script, as the duration field of the Inspector does. The value does not
    /// round.</summary>
    public static ToolStep SetDuration(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var path = Script(call, "cutscene");
        Run(scope, CutsceneCommands.SetDuration(scope.Session, path, (float)call.Args.Number("seconds")!.Value),
            "seconds", "cutscene");
    });

    /// <summary>Sets the flags of an entity that the Inspector shows. The flags that the list does not name go off,
    /// and the other bits of the value keep their state.</summary>
    public static ToolStep SetFlags(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var entity = Entity(call, "entity");
        var flags = call.Args.Texts("flags")!.ToHashSet(StringComparer.Ordinal);
        Run(scope, CutsceneCommands.SetFlags(scope.Session, entity, flags), "flags", "entity");
    });

    /// <summary>
    /// Moves events of one cutscene in time and changes their length, as a drag on the Timeline does. The new times and
    /// lengths round to the 1 ms grid. Each row can guard its event (decision D767).
    /// </summary>
    public static ToolStep MoveEvents(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var rows = call.Args.Rows("events")!;
        EditTools.RequireItemLimit(call, rows.Count, "limit_events", "events");
        var events = rows.Select((row, i) => Event(call, row, $"events[{i}]")).ToList();
        if (events.Select(e => e.Path).Distinct(VfsPath.Comparer).Count() > 1)
        {
            throw new EditException(new EditError(EditErrorKind.InvalidArgument, OneCutscene,
                AgentTexts.Error("cutscene_events_one_cutscene")) { Field = "events" });
        }
        var time = (float)(call.Args.Number("time_delta") ?? 0);
        var length = (float)(call.Args.Number("length_delta") ?? 0);
        // Two rows can name one event. The move changes it once, so the label counts it once.
        var moved = events.Distinct().ToList();
        var plan = CutsceneCommands.MoveEvents(scope.Session, moved, time, length);
        // A refusal of a value is about length_delta when the move of the times alone can run.
        var valueField = !plan.CanRun && length != 0 &&
                         CutsceneCommands.MoveEvents(scope.Session, moved, time, 0).CanRun
            ? "length_delta"
            : "time_delta";
        var before = Tables(scope.Session, moved);
        Run(scope, plan, valueField, "events");
        // A change below the grid rounds to the old values. The call then changes nothing, and the result tells why.
        if ((time != 0 || length != 0) && before.SequenceEqual(Tables(scope.Session, moved)))
        {
            scope.Report(new EditResult(EditStatus.Applied)
            {
                Warnings = [new Problem(DiagnosticSeverity.Warning, AgentTexts.Error("cutscene_move_rounds"))],
            });
        }
    });

    /// <summary>The tables of elements in W, or null for an element that W does not have.</summary>
    private static List<ThnTable?> Tables(EditSession session, IEnumerable<ThnRef> elements) =>
        elements.Select(e => session.Cutscene(e.Path)?.Element(e.Kind, e.Id)?.Table).ToList();

    /// <summary>
    /// The install path of the cutscene script that an argument names. The argument takes only a <c>thn:</c>
    /// reference of a script, without an entity or an event.
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for another reference, and
    /// <see cref="EditErrorKind.NotFound"/> for a script that the edit view does not have.</exception>
    internal static string Script(ToolCall call, string field) => EditTools.At(field, () =>
    {
        var text = call.Args.Text(field)!;
        var reference = Kind(ItemRefs.Parse(text), ItemRefKind.Cutscene, text, "cutscene_script_ref");
        return ItemRefs.ResolveCutscene(call.Session, reference);
    });

    /// <summary>The entity of a cutscene that an argument names: the last entity with the name, as the engine uses
    /// it.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a reference that is not a
    /// reference of an entity, and <see cref="EditErrorKind.NotFound"/>.</exception>
    internal static ThnRef Entity(ToolCall call, string field) => EditTools.At(field, () =>
    {
        var text = call.Args.Text(field)!;
        var reference = Kind(ItemRefs.Parse(text), ItemRefKind.CutsceneEntity, text, "cutscene_entity_ref");
        return ItemRefs.ResolveCutsceneElement(call.Session, reference);
    });

    /// <summary>The event of a row with its guards (decision D767 of the MCP1 design).</summary>
    /// <param name="field">The argument of the row, for example <c>events[0]</c>.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a reference that is not a
    /// reference of an event, <see cref="EditErrorKind.NotFound"/>, and <see cref="EditErrorKind.StaleRevision"/> with
    /// the detail <c>RowChanged</c> for a guard that does not match.</exception>
    internal static ThnRef Event(ToolCall call, ToolArgs row, string field) => EditTools.At($"{field}.ref", () =>
    {
        var text = row.Text("ref")!;
        var reference = Kind(ItemRefs.Parse(text), ItemRefKind.CutsceneEvent, text, "cutscene_event_ref");
        var time = row.Number("expect_time");
        return ItemRefs.ResolveCutsceneElement(call.Session, reference, row.Text("expect_type"),
            time is { } seconds ? (float)seconds : null);
    });

    /// <summary>A reference of one kind of cutscene item.</summary>
    /// <param name="text">The key of the error text in <c>agent-tools.json</c>.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> with the detail
    /// <see cref="ItemRefs.BadReference"/> for a reference of another kind.</exception>
    private static ItemReference Kind(ItemReference reference, ItemRefKind kind, string given, string text) =>
        reference.Kind == kind
            ? reference
            : throw new EditException(new EditError(EditErrorKind.InvalidArgument, ItemRefs.BadReference,
                AgentTexts.Error(text, ("ref", given))) { Target = given });

    /// <summary>Runs a plan in the scope. A refusal of a value names the argument of the value, and another refusal
    /// names the argument of the item, for example the reason why a cutscene takes no edits.</summary>
    private static void Run(EditScope scope, CutscenePlan plan, string valueField, string itemField) =>
        Run(scope, plan, error => error.Detail == MissionErrors.FieldValue ? valueField : itemField);

    /// <summary>Runs a plan in the scope. A refusal that names no argument names the argument that
    /// <paramref name="fieldOf"/> gives.</summary>
    private static void Run(EditScope scope, CutscenePlan plan, Func<EditError, string> fieldOf)
    {
        try
        {
            scope.Run(plan);
        }
        catch (EditException e) when (e.Error.Field == null)
        {
            throw new EditException(e.Error with { Field = fieldOf(e.Error) });
        }
    }
}
