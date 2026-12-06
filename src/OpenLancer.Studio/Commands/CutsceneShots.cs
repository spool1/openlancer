using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;

namespace OpenLancer.Studio.Commands;

/// <summary>The kind of a shot of a space cutscene (see <see cref="CutsceneShots"/>).</summary>
public enum ShotKind
{
    /// <summary>A camera that does not turn. In the anchor frame, it rides with the anchor.</summary>
    Fixed,

    /// <summary>A camera that rides with the anchor and turns with it, as the retail flyby cameras do.</summary>
    Follow,

    /// <summary>A camera that keeps a point in the frame, by default the live anchor.</summary>
    Track,

    /// <summary>A camera that moves along a path of points.</summary>
    Path,
}

/// <summary>Where the camera of a shot lives (see <see cref="CutsceneShots"/>).</summary>
public enum ShotFrame
{
    /// <summary>The points are offsets from the live anchor, in the axes of the anchor. The camera or the path attaches
    /// to the <c>main_object</c> entity.</summary>
    Anchor,

    /// <summary>The points are in the axes of the system.</summary>
    System,
}

/// <summary>A key of a path shot: the point, and the point that the camera looks at there, or null.</summary>
public sealed record ShotKey(PointForm Point, PointForm? LookAt = null);

/// <summary>
/// The request of a shot of a space cutscene (see <see cref="CutsceneShots.Plan"/>). The agent tool
/// <c>cutscene_add_shot</c> and the hand tool after 1.0 give it. Each kind and frame takes its own inputs (see
/// <see cref="Inputs"/>), and <see cref="InputProblem"/> refuses the other inputs.
/// </summary>
/// <param name="Kind">The kind of the shot.</param>
/// <param name="Start">The time of the cut to the camera of the shot, in seconds.</param>
/// <param name="Length">The length of the shot, in seconds.</param>
public sealed record ShotSpec(ShotKind Kind, double Start, double Length)
{
    /// <summary>The names of the inputs, as the texts and the agent tool name them.</summary>
    public const string FrameInput = "frame";
    public const string StartInput = "start";
    public const string LengthInput = "length";
    public const string CameraInput = "camera";
    public const string PositionInput = "position";
    public const string LookAtInput = "look_at";
    public const string OffsetInput = "offset";
    public const string PointsInput = "points";

    /// <summary>The fewest and the most keys of a path shot.</summary>
    public const int MinPoints = 2;
    public const int MaxPoints = 64;

    /// <summary>The frame, or null for the default of <see cref="FrameOrDefault"/>.</summary>
    public ShotFrame? Frame { get; init; }

    /// <summary>The name of the new CAMERA, or null for a free name <c>Camera_&lt;n&gt;</c>.</summary>
    public string? Camera { get; init; }

    /// <summary>The place of the camera of a fixed or a track shot.</summary>
    public PointForm? Position { get; init; }

    /// <summary>The point that the camera looks at: for a fixed shot the point of its rotation, for a track or a path
    /// shot the point that the camera keeps in the frame. The anchor form is the live anchor, except for a fixed shot in
    /// the system frame.</summary>
    public PointForm? LookAt { get; init; }

    /// <summary>The place of the camera of a follow shot in the axes of the anchor, in meters, for example
    /// <c>[0, 20, 80]</c> (above and behind).</summary>
    public Vector3? Offset { get; init; }

    /// <summary>The keys of a path shot.</summary>
    public IReadOnlyList<ShotKey> Points { get; init; } = [];

    /// <summary>True when the plan makes the script longer when the shot ends after its end.</summary>
    public bool ExtendDuration { get; init; }

    /// <summary>The frame of the shot: <see cref="Frame"/>, or the anchor frame for a follow shot and when the position
    /// or a point names the anchor, else the system frame.</summary>
    public ShotFrame FrameOrDefault => Frame ?? (Kind == ShotKind.Follow || PointRefs.IsAnchor(Position) ||
                                                 Points.Any(p => PointRefs.IsAnchor(p.Point))
        ? ShotFrame.Anchor
        : ShotFrame.System);

    /// <summary>The inputs that a kind takes in a frame, the required input first, or null when the kind does not take
    /// the frame. A follow shot takes only the anchor frame.</summary>
    public static IReadOnlyList<string>? Inputs(ShotKind kind, ShotFrame frame) => kind switch
    {
        ShotKind.Fixed or ShotKind.Track => [PositionInput, LookAtInput],
        ShotKind.Follow => frame == ShotFrame.Anchor ? [OffsetInput] : null,
        _ => [PointsInput, LookAtInput],
    };

    /// <summary>The start, the length and the end of the shot on the 1 ms grid, as the plan writes them. A value that is
    /// not finite stays so, and the plan refuses it.</summary>
    public (float Start, float Length, float End) OnGrid()
    {
        var start = ThnEdits.OnGrid(Start);
        var length = ThnEdits.OnGrid(Length);
        return (start, length, ThnEdits.OnGrid((double)start + length));
    }

    /// <summary>The name of a kind in the texts, for example <c>fixed</c>.</summary>
    public static string Name(ShotKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>The name of a frame in the texts, for example <c>anchor</c>.</summary>
    public static string Name(ShotFrame frame) => frame.ToString().ToLowerInvariant();

    /// <summary>
    /// Why the inputs do not fit the kind and the frame, with the input that the problem is about, or null. An input
    /// that the pair does not take, a missing required input, a follow shot in the system frame and a path with too few
    /// or too many keys refuse.
    /// </summary>
    public (string Message, string Input)? InputProblem()
    {
        var frame = FrameOrDefault;
        if (Inputs(Kind, frame) is not { } inputs)
            return ($"Shot kind {Name(Kind)} takes only frame anchor. It cannot use frame {Name(frame)}.", FrameInput);
        var given = new (string Input, bool Given)[]
        {
            (PositionInput, Position != null), (LookAtInput, LookAt != null), (OffsetInput, Offset != null),
            (PointsInput, Points.Count > 0),
        };
        if (given.FirstOrDefault(g => g.Given && !inputs.Contains(g.Input)).Input is { } other)
        {
            return ($"Shot kind {Name(Kind)} with frame {Name(frame)} takes {string.Join(" and ", inputs)}. It cannot " +
                    $"use {other}.", other);
        }
        if (!given.Single(g => g.Input == inputs[0]).Given)
            return ($"Shot kind {Name(Kind)} with frame {Name(frame)} needs {inputs[0]}.", inputs[0]);
        if (Kind == ShotKind.Path && Points.Count is < MinPoints or > MaxPoints)
            return ($"A path shot takes {MinPoints} to {MaxPoints} points. The shot has {Points.Count}.", PointsInput);
        return null;
    }
}

/// <summary>
/// The shot builder of space cutscenes (section C.4 of the space cutscene design). A shot adds a camera with the space
/// lens, the attachments or the path that move it, and a cut to it, in one Undo step. The agent tool
/// <c>cutscene_add_shot</c> and the hand tool after 1.0 call it.
/// </summary>
/// <remarks>
/// <para>In the game, the entity with the user property <c>main_object</c> takes the pose of the anchor in each frame.
/// The other entities stay at their system positions. So a camera of the anchor frame attaches to that entity:</para>
/// <list type="bullet">
/// <item>fixed: POSITION and ENTITY_RELATIVE at the offset of the position. Without a look point, ORIENTATION too, so
/// the camera turns with the anchor. With a look point, a second attach with LOOK_AT and ENTITY_RELATIVE at the offset
/// of the look point. The game copies the rotation of the anchor with ORIENTATION and then skips LOOK_AT, so a rotation
/// of its own needs the second attach.</item>
/// <item>follow: POSITION, ORIENTATION and ENTITY_RELATIVE at the offset, as the retail flyby cameras do.</item>
/// <item>track: POSITION and ENTITY_RELATIVE, and an attach with LOOK_AT to the live anchor or to a MARKER
/// <c>&lt;camera&gt;_target</c> at a point of the system. In the anchor frame, the look at the anchor has
/// ENTITY_RELATIVE, so its offset is in the axes of the anchor.</item>
/// <item>path: a MOTION_PATH <c>&lt;camera&gt;_path</c> (<see cref="PathType"/>, OPEN) with the keys in the axes of
/// the anchor, attached with POSITION, ORIENTATION and ENTITY_RELATIVE. The system frame has no such attach.</item>
/// </list>
/// <para>In the system frame, a fixed camera stands at its position with the rotation of its look point. A look at the
/// anchor then looks at the start pose of the anchor, so the plan warns with <see cref="FixedLook"/>. A track or a path
/// camera looks at the live anchor. The offset of that look is in the axes of the system, as for each point form, so
/// the attach has no ENTITY_RELATIVE. With <see cref="PointAxes.Local"/>, the offset is in the axes of the anchor, and
/// the attach has ENTITY_RELATIVE. A point of the system frame at the anchor is the start pose of the anchor (see
/// <see cref="PointRefs"/>), with the warnings and the refusals of the point forms.</para>
/// <para>The cut goes from the last MONITOR to the camera at the start, because the game uses the last MONITOR. A
/// SET_CAMERA at that time gets the camera, and the plan adds no second cut, because the order of two events at one time
/// is not known in retail. The times round to the 1 ms grid. A path key looks at the look point of its row, else at the
/// look point of the shot when it is a point in the axes of the keys, else along the path.</para>
/// <para>The plan never writes REFERENCE. It refuses when the new script has an error of
/// <see cref="ThnChecks.Errors"/> that the script did not have, so a shot cannot make the game crash.</para>
/// <para>The plan reads W of the script and of the INI files. It runs only while both stay the same, so make it and
/// run it at once. A refusal that is about one input of the shot names the input in its <see cref="Diagnostic.Key"/>,
/// for example <c>points</c>.</para>
/// </remarks>
public static class CutsceneShots
{
    /// <summary>The detail code of an input that does not fit the kind and the frame of the shot.</summary>
    public const string ShotInput = "ShotInput";

    /// <summary>The detail code of a shot that ends after the end of the script.</summary>
    public const string ShotEnd = "ShotEnd";

    /// <summary>The detail code of a script without a MONITOR.</summary>
    public const string NoMonitor = "NoMonitor";

    /// <summary>The detail code of a script without an entity with the user property <c>main_object</c>.</summary>
    public const string NoMainObject = "NoMainObject";

    /// <summary>The rule of the warning about a fixed camera of the system frame that looks at the anchor.</summary>
    public const string FixedLook = "FixedLook";

    /// <summary>The path type of the MOTION_PATH of a path shot, as retail writes it for a camera path with
    /// orientations. The engine does not read it.</summary>
    public const string PathType = "CV_CROrientationSplinePath";

    private const string MonitorType = "MONITOR";
    private const string CameraType = "CAMERA";
    private const string MarkerType = "MARKER";
    private const string PathEntityType = "MOTION_PATH";
    private const string CutType = "SET_CAMERA";
    private const string AttachType = "ATTACH_ENTITY";
    private const string PathAnimationType = "START_PATH_ANIMATION";

    private static readonly ThnPath FlagsPath = new("props.flags");
    private static readonly ThnPath OffsetPath = new("props.offset");
    private static readonly ThnPath PathTypePath = new("pathprops.path_type");

    /// <summary>The bits of an attachment, from the row of the schema.</summary>
    private static readonly ThnKeyRow AttachFlags = ThnSchema.Find(ThnElementKind.Event, AttachType, FlagsPath)!;
    private static readonly int Position = Bit("POSITION");
    private static readonly int Orientation = Bit("ORIENTATION");
    private static readonly int LookAt = Bit("LOOK_AT");
    private static readonly int Relative = Bit("ENTITY_RELATIVE");

    /// <summary>
    /// Plans a shot: one <see cref="EditCommand.Group"/> of the THN commands (see <see cref="ThnEdits"/>) that adds the
    /// camera, its path or its look marker, the events and the cut, and sets a longer duration with
    /// <see cref="ShotSpec.ExtendDuration"/>. The new camera is the first new entity of
    /// <see cref="CutscenePlan.Added"/>.
    /// </summary>
    /// <remarks>
    /// <para>Refusals: <see cref="ShotInput"/> for the inputs (see <see cref="ShotSpec.InputProblem"/>) and for a point
    /// of the anchor frame that is not an offset from the anchor. <see cref="MissionErrors.FieldValue"/> for a time or a
    /// length that is not a number or is out of range, and for a look point at the camera. <see cref="ShotEnd"/> for a
    /// shot after the end of the script without <see cref="ShotSpec.ExtendDuration"/>. <see cref="NoMonitor"/>, and
    /// <see cref="NoMainObject"/> for the anchor frame and a live look at the anchor. <see cref="MissionErrors.NameTaken"/>
    /// and <see cref="MissionErrors.NameInvalid"/> for the name of the camera, its path and its marker. The point forms
    /// add their codes, for example <see cref="PointRefs.NoAnchorPose"/> and <see cref="PointRefs.PointRef"/>.</para>
    /// <para>Warnings: <see cref="FixedLook"/>, and the warnings of the point forms, for example
    /// <see cref="PointRefs.MovingAnchor"/>.</para>
    /// </remarks>
    /// <param name="path">The install path of the script.</param>
    public static CutscenePlan Plan(EditSession session, string path, ShotSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        path = CutsceneCommands.ScriptPath(session, path);
        var label = $"Add {ShotSpec.Name(spec.Kind)} shot";
        if (session.CutsceneReadOnlyReason(path) is { } reason)
            return CutscenePlan.Refused(label, path, reason);
        try
        {
            return new Builder(session, path, spec, label).Plan();
        }
        catch (EditException e)
        {
            return CutscenePlan.Refused(label, path, e.Error.Message, e.Error.Detail, e.Error.Field);
        }
    }

    private static int Bit(string name) => AttachFlags.Bits.Single(b => b.Name == name).Bit;

    private static EditException Error(EditErrorKind kind, string detail, string message, string? input) =>
        new(new EditError(kind, detail, message) { Field = input });

    private static string Seconds(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A look of the camera that an attach keeps: the entity, the offset and the flags, with the point in the
    /// axes of the system at the start, for the rotation that the camera has before the attach runs.</summary>
    private sealed record LiveLook(string Target, Vector3 Offset, int Flags, Vector3 Start);

    /// <summary>The state of one plan.</summary>
    private sealed class Builder(EditSession session, string path, ShotSpec spec, string label)
    {
        private readonly ThnScriptModel working = session.Cutscene(path)!;
        private readonly ShotFrame frame = spec.FrameOrDefault;
        private readonly List<Diagnostic> warnings = [];
        private readonly List<ThnTable> entities = [];
        private readonly List<ThnTable> events = [];
        private string? mainObject;
        private ThnPoseValue anchor = new(Vector3.Zero, Quaternion.Identity);
        private string camera = "";
        private float start;
        private float length;

        public CutscenePlan Plan()
        {
            if (spec.InputProblem() is { } input)
                throw Error(EditErrorKind.InvalidArgument, ShotInput, input.Message, input.Input);
            var end = Times();
            var name = PointRefs.CutsceneName(path);
            var monitor = LastOfType(MonitorType) ?? throw Error(EditErrorKind.Refused, NoMonitor,
                $"Cutscene '{name}' has no MONITOR. Add one with cutscene_add_entity, type MONITOR.", null);
            if (ThnTemplates.MainObjectOf(working) is { } main)
            {
                mainObject = ThnScriptModel.NameOf(main.Table);
                anchor = ThnPose.StartPose(main.Table);
            }
            if (mainObject == null && (frame == ShotFrame.Anchor || LooksAtLiveAnchor()))
            {
                throw Error(EditErrorKind.Refused, NoMainObject,
                    $"Cutscene '{name}' has no entity with the user property main_object. In space, only that entity " +
                    "moves with the anchor. Add a MARKER with cutscene_add_entity and the field " +
                    $"userprops.{ThnTemplates.MainObjectKey} = {ThnWriter.Value(ThnTemplates.MainObjectValue)}.", null);
            }
            camera = CameraName();
            switch (spec.Kind)
            {
                case ShotKind.Fixed:
                    Fixed();
                    break;
                case ShotKind.Follow:
                    var offset = Finite(spec.Offset!.Value, ShotSpec.OffsetInput);
                    AddCamera(Scene(offset), Matrix4x4.CreateFromQuaternion(anchor.Rotation));
                    events.Add(Attach(camera, mainObject!, Position | Orientation | Relative, offset));
                    break;
                case ShotKind.Track:
                    Track();
                    break;
                default:
                    PathShot();
                    break;
            }

            var cuts = working.Events.Where(e => Type(e.Table) == CutType && TimelineClip.TimeOf(e.Table) == start)
                .ToList();
            var changedCuts = cuts.ToDictionary(e => e.Id, e => CutTo(e.Table, monitor));
            if (cuts.Count == 0)
                events.Insert(0, ThnTemplates.NewEvent(CutType, start, monitor, camera));
            var duration = spec.ExtendDuration && end > working.Duration ? end : (float?)null;
            CheckNoNewError(changedCuts, duration);

            var changed = cuts.Select(e => new ThnRef(path, ThnElementKind.Event, e.Id)).ToList();
            var current = Current();
            return CutscenePlan.Of(label, path, () =>
                {
                    var commands = new List<EditCommand>();
                    if (duration is { } seconds)
                        commands.Add(ThnEdits.SetDuration(path, seconds));
                    commands.AddRange(entities.Select(e => ThnEdits.AddEntity(path, e)));
                    commands.AddRange(changed.Select(c => ThnEdits.Set(c, CutsceneCommands.TargetsPath,
                        CutsceneCommands.TargetsPath.ValueIn(ThnElementKind.Event, changedCuts[c.Id])!)));
                    commands.AddRange(events.Select(e => ThnEdits.AddEvent(path, e)));
                    return EditCommand.Group(label, commands, current);
                }, changed: changed, newEntities: entities.Count, newEvents: events.Count,
                warnings: warnings.DistinctBy(w => (w.Rule, w.Message)).ToList(), selectedAdd: 0);
        }

        /// <summary>The start and the length on the 1 ms grid, and the end of the shot (see
        /// <see cref="ShotSpec.OnGrid"/>).</summary>
        private float Times()
        {
            (start, length, var end) = spec.OnGrid();
            if (!float.IsFinite(start))
                throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue, ThnNumber.NotFiniteMessage, ShotSpec.StartInput);
            if (start < 0)
                throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue, ThnEdits.StartsBeforeZero, ShotSpec.StartInput);
            if (!float.IsFinite(length))
                throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue, ThnNumber.NotFiniteMessage, ShotSpec.LengthInput);
            if (length <= 0)
            {
                throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue,
                    "A shot must have a length of 1 ms or more.", ShotSpec.LengthInput);
            }
            if (!float.IsFinite(end))
                throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue, ThnNumber.NotFiniteMessage, ShotSpec.LengthInput);
            if (end > working.Duration && !spec.ExtendDuration)
            {
                throw Error(EditErrorKind.InvalidValue, ShotEnd,
                    $"The shot ends at {Seconds(end)} s, after the end of the cutscene at {Seconds(working.Duration)} s. " +
                    "Give extend_duration: true, or a shorter length.", ShotSpec.LengthInput);
            }
            return end;
        }

        /// <summary>True when an attach of the shot looks at the live anchor: a track shot without a look point, and a
        /// track or a path shot whose look point is an offset from the anchor.</summary>
        private bool LooksAtLiveAnchor() => spec.Kind switch
        {
            ShotKind.Track => spec.LookAt == null || IsAnchorOffset(spec.LookAt),
            ShotKind.Path => spec.LookAt != null && IsAnchorOffset(spec.LookAt),
            _ => false,
        };

        /// <summary>True when a look point of a track or a path shot is an offset from the live anchor: the anchor
        /// form, and in the anchor frame also fixed numbers.</summary>
        private bool IsAnchorOffset(PointForm form) =>
            PointRefs.IsAnchor(form) || frame == ShotFrame.Anchor && form.At == null;

        private void Fixed()
        {
            if (frame == ShotFrame.Anchor)
            {
                var offset = AnchorOffset(spec.Position!, ShotSpec.PositionInput);
                if (spec.LookAt == null)
                {
                    AddCamera(Scene(offset), Matrix4x4.CreateFromQuaternion(anchor.Rotation));
                    events.Add(Attach(camera, mainObject!, Position | Orientation | Relative, offset));
                    return;
                }
                if (spec.LookAt.At != null && !PointRefs.IsAnchor(spec.LookAt))
                {
                    throw Error(EditErrorKind.InvalidArgument, ShotInput,
                        "In frame anchor, a fixed shot can look only at a point that moves with the anchor. Use track " +
                        $"to keep {spec.LookAt.At.Trim()} in the frame.", ShotSpec.LookAtInput);
                }
                var look = Finite(spec.LookAt.Offset, ShotSpec.LookAtInput);
                AddCamera(Scene(offset), Aim(Scene(offset), Scene(look), ShotSpec.LookAtInput));
                events.Add(Attach(camera, mainObject!, Position | Relative, offset));
                events.Add(Attach(camera, mainObject!, LookAt | Relative, look));
                return;
            }
            var position = Resolve(spec.Position!, ShotSpec.PositionInput);
            var rotation = Matrix4x4.Identity;
            if (spec.LookAt != null)
            {
                rotation = Aim(position, Resolve(spec.LookAt, ShotSpec.LookAtInput), ShotSpec.LookAtInput);
                if (PointRefs.IsAnchor(spec.LookAt))
                {
                    warnings.Add(Diagnostic.Warning(path, "A fixed camera does not turn. It looks at the start pose of " +
                                                          "the anchor. Use track to keep the anchor in the frame.") with
                    {
                        Rule = FixedLook,
                    });
                }
            }
            AddCamera(position, rotation);
        }

        private void Track()
        {
            Vector3 position;
            Vector3? offset = null;
            if (frame == ShotFrame.Anchor)
            {
                offset = AnchorOffset(spec.Position!, ShotSpec.PositionInput);
                position = Scene(offset.Value);
            }
            else
                position = Resolve(spec.Position!, ShotSpec.PositionInput);
            var look = Look();
            AddCamera(position, Toward(position, look.Start));
            if (offset is { } value)
                events.Add(Attach(camera, mainObject!, Position | Relative, value));
            events.Add(Attach(camera, look.Target, look.Flags, look.Offset));
        }

        private void PathShot()
        {
            var points = spec.Points;
            var keys = new Vector3[points.Count];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = KeyPoint(points[i].Point);
                if (i > 0 && keys[i] == keys[i - 1])
                {
                    throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue,
                        $"Point {i + 1} of the path is at the place of point {i}. Give each point a new place.",
                        ShotSpec.PointsInput);
                }
            }
            var look = spec.LookAt != null ? Look() : null;
            // The look point of the shot in the axes of the keys, when it has one there: an offset from the anchor in
            // the anchor frame, a point of the system in the system frame.
            Vector3? shotTarget = look == null ? null
                : IsAnchorOffset(spec.LookAt!) ? frame == ShotFrame.Anchor ? spec.LookAt!.Offset : null
                : frame == ShotFrame.System ? look.Start : null;
            var oriented = new ThnPathKey[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                var target = points[i].LookAt is { } rowLook ? KeyPoint(rowLook) : shotTarget;
                var rotation = target is { } at
                    ? Aim(keys[i], at, ShotSpec.PointsInput, i)
                    : AlongPath(keys[i], Tangent(keys, i));
                oriented[i] = new ThnPathKey(keys[i], Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rotation)));
            }

            var pathName = camera + "_path";
            var pathPose = frame == ShotFrame.Anchor ? anchor : new ThnPoseValue(Vector3.Zero, Quaternion.Identity);
            var first = Quaternion.Normalize(pathPose.Rotation * oriented[0].Orientation!.Value);
            AddCamera(pathPose.Position + Vector3.Transform(keys[0], pathPose.Rotation),
                Matrix4x4.CreateFromQuaternion(first));
            var data = ThnMotionPath.Write(new ThnPathKeys(false, [.. oriented]));
            var entity = ThnTemplates.NewEntity(PathEntityType, pathName, null, pathPose.Position,
                Matrix4x4.CreateFromQuaternion(pathPose.Rotation));
            entity = ThnElementPaths.Set(ThnElementKind.Entity, entity, PathTypePath, new ThnText(PathType));
            entities.Add(ThnElementPaths.Set(ThnElementKind.Entity, entity, ThnMotionPath.Path, new ThnText(data)));

            if (frame == ShotFrame.Anchor)
                events.Add(Attach(pathName, mainObject!, Position | Orientation | Relative, Vector3.Zero));
            var animation = ThnTemplates.NewEvent(PathAnimationType, start, camera, pathName);
            events.Add(ThnElementPaths.Set(ThnElementKind.Event, animation, CutsceneCommands.LengthPath,
                new ThnNumber(length)));
            if (look != null)
                events.Add(Attach(camera, look.Target, look.Flags, look.Offset));
        }

        /// <summary>A key of a path in the axes of the keys: an offset from the anchor in the anchor frame, a point of
        /// the system in the system frame.</summary>
        private Vector3 KeyPoint(PointForm form) => frame == ShotFrame.Anchor
            ? AnchorOffset(form, ShotSpec.PointsInput)
            : Resolve(form, ShotSpec.PointsInput);

        /// <summary>The look of a track or a path shot: the live anchor at an offset, or a MARKER
        /// <c>&lt;camera&gt;_target</c> at a point of the system. The offset from the anchor is in the axes of the anchor
        /// in the anchor frame and with <see cref="PointAxes.Local"/>, else in the axes of the system.</summary>
        private LiveLook Look()
        {
            if (spec.LookAt == null)
                return new LiveLook(mainObject!, Vector3.Zero, LookAt | Relative, anchor.Position);
            if (IsAnchorOffset(spec.LookAt))
            {
                var offset = Finite(spec.LookAt.Offset, ShotSpec.LookAtInput);
                // Without ENTITY_RELATIVE, the game adds the offset to the anchor in the axes of the scene.
                return frame == ShotFrame.Anchor || spec.LookAt.Axes == PointAxes.Local
                    ? new LiveLook(mainObject!, offset, LookAt | Relative, Scene(offset))
                    : new LiveLook(mainObject!, offset, LookAt, anchor.Position + offset);
            }
            var point = Resolve(spec.LookAt, ShotSpec.LookAtInput);
            var marker = camera + "_target";
            entities.Add(ThnTemplates.NewEntity(MarkerType, marker, null, point, null));
            return new LiveLook(marker, Vector3.Zero, LookAt, point);
        }

        /// <summary>The offset from the anchor of a point of the anchor frame: fixed numbers, or the offset of the anchor
        /// form. The offset is in the axes of the anchor.</summary>
        private static Vector3 AnchorOffset(PointForm form, string input)
        {
            if (form.At == null || PointRefs.IsAnchor(form))
                return Finite(form.Offset, input);
            throw Error(EditErrorKind.InvalidArgument, ShotInput,
                "In frame anchor, each point is an offset from the anchor: [x, y, z] or { \"at\": \"anchor\", " +
                $"\"offset\": [x, y, z] }}. Use frame system for the point {form.At.Trim()}.", input);
        }

        /// <summary>A point of the system frame (see <see cref="PointRefs.Resolve"/>), with its warnings.</summary>
        private Vector3 Resolve(PointForm form, string input)
        {
            try
            {
                var (point, problems) = PointRefs.Resolve(session, form, path);
                warnings.AddRange(problems.Select(p => new Diagnostic(p.Severity, path, p.Message) { Rule = p.Rule }));
                return Finite(point, input);
            }
            catch (EditException e) when (e.Error.Field == null)
            {
                throw new EditException(e.Error with { Field = input });
            }
        }

        /// <summary>A point or an offset of an input, or a refusal when a number is not finite.</summary>
        private static Vector3 Finite(Vector3 value, string input) =>
            float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z)
                ? value
                : throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue, ThnNumber.NotFiniteMessage, input);

        /// <summary>The place in the system at the start of an offset from the anchor: the offset in the axes of the
        /// start pose of the <c>main_object</c> entity.</summary>
        private Vector3 Scene(Vector3 offset) => anchor.Position + Vector3.Transform(offset, anchor.Rotation);

        /// <summary>The rotation that looks from a point at another point with the up axis of the system, or a
        /// refusal.</summary>
        /// <param name="row">The index of the key of a path, or null.</param>
        private static Matrix4x4 Aim(Vector3 from, Vector3 to, string input, int? row = null)
        {
            if (ThnPose.LookAtProblem(from, to, Vector3.UnitY) is { } problem)
            {
                var text = row is { } index ? $"Point {index + 1} of the path: {problem}" : problem;
                throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue, text, input);
            }
            return ThnPose.LookAt(from, to, Vector3.UnitY);
        }

        /// <summary>The rotation that looks from a point at another point, or no turn when the points are at one
        /// place. An attach with LOOK_AT turns the camera from the start of the shot, so this rotation shows only
        /// before it.</summary>
        private static Matrix4x4 Toward(Vector3 from, Vector3 to) =>
            ThnPose.LookAtProblem(from, to, Vector3.UnitY) == null ? ThnPose.LookAt(from, to, Vector3.UnitY)
            : Matrix4x4.Identity;

        /// <summary>The rotation of a key that looks along the path. A key that looks straight up or down keeps the top
        /// of the view toward the Z axis of the system.</summary>
        private static Matrix4x4 AlongPath(Vector3 key, Vector3 tangent) =>
            ThnPose.LookAtProblem(key, key + tangent, Vector3.UnitY) == null
                ? ThnPose.LookAt(key, key + tangent, Vector3.UnitY)
                : ThnPose.LookAt(key, key + tangent, Vector3.UnitZ);

        /// <summary>The direction of a Catmull-Rom path at a key: from the key before to the key after, or the direction
        /// of the first or the last segment. Two neighbours at one place give the segment after the key.</summary>
        private static Vector3 Tangent(Vector3[] keys, int i)
        {
            var before = keys[Math.Max(i - 1, 0)];
            var after = keys[Math.Min(i + 1, keys.Length - 1)];
            var tangent = after - before;
            return tangent.LengthSquared() > 0 ? tangent : keys[i + 1] - keys[i];
        }

        /// <summary>Adds the CAMERA of the shot with the space lens, as the first new entity.</summary>
        private void AddCamera(Vector3 position, Matrix4x4 rotation) => entities.Insert(0,
            ThnTemplates.NewEntity(CameraType, camera, null, position, rotation, ThnScriptKind.Space));

        /// <summary>An ATTACH_ENTITY of an entity to a parent from the start for the length of the shot.</summary>
        private ThnTable Attach(string child, string parent, int flags, Vector3 offset)
        {
            var ev = ThnTemplates.NewEvent(AttachType, start, child, parent);
            ev = ThnElementPaths.Set(ThnElementKind.Event, ev, CutsceneCommands.LengthPath, new ThnNumber(length));
            ev = ThnElementPaths.Set(ThnElementKind.Event, ev, OffsetPath, ThnPose.Vector(offset));
            return ThnElementPaths.Set(ThnElementKind.Event, ev, FlagsPath, new ThnNumber(flags));
        }

        /// <summary>A SET_CAMERA with the camera of the shot. It keeps its monitor.</summary>
        private ThnTable CutTo(ThnTable cut, string monitor)
        {
            var targets = CutsceneCommands.TargetsPath.ValueIn(ThnElementKind.Event, cut) as ThnTable;
            var value = targets is { List.Length: >= 2 }
                ? ThnFieldEdit.TargetsValue(targets, 1, camera)
                : ThnTable.FromList(new ThnText(monitor), new ThnText(camera));
            return ThnElementPaths.Set(ThnElementKind.Event, cut, CutsceneCommands.TargetsPath, value);
        }

        /// <summary>The name of the camera: the name of the request, or the first free name <c>Camera_&lt;n&gt;</c>.
        /// The path and the marker of the shot take the name with <c>_path</c> and <c>_target</c>, so they must be free
        /// too.</summary>
        private string CameraName()
        {
            if (spec.Camera is { } requested)
            {
                var name = requested.Trim();
                if (NameProblem(name) is { } problem)
                    throw Error(problem.Kind, problem.Detail, problem.Message, ShotSpec.CameraInput);
                return name;
            }
            for (var n = 1;; n++)
            {
                var name = $"Camera_{n:D2}";
                if (NameProblem(name) == null)
                    return name;
            }
        }

        /// <summary>Why the camera, its path or its marker cannot have names from a camera name, or null.</summary>
        private (EditErrorKind Kind, string Detail, string Message)? NameProblem(string name)
        {
            var names = new List<string> { name };
            if (spec.Kind == ShotKind.Path)
                names.Add(name + "_path");
            if (spec.LookAt != null && spec.Kind != ShotKind.Fixed && !IsAnchorOffset(spec.LookAt))
                names.Add(name + "_target");
            foreach (var each in names)
            {
                if (ThnTemplates.NewEntityProblem(MarkerType, each, null, true) is { } bad)
                    return (EditErrorKind.InvalidValue, bad.Detail, bad.Message);
                if (ThnEdits.NameTakenRefusal(working, each) is { } taken)
                    return (EditErrorKind.NameTaken, MissionErrors.NameTaken, taken);
            }
            return null;
        }

        /// <summary>The name of the last entity of a type, or null.</summary>
        private string? LastOfType(string type) => working.Entities
            .LastOrDefault(e => ThnSchema.TypeOf(ThnElementKind.Entity, e.Table, session.ThnSymbols) == type) is { } entity
            ? ThnScriptModel.NameOf(entity.Table)
            : null;

        private string? Type(ThnTable ev) => ThnSchema.TypeOf(ThnElementKind.Event, ev, session.ThnSymbols);

        /// <summary>Refuses when the script after the shot has an error of the checks that it did not have.</summary>
        private void CheckNoNewError(IReadOnlyDictionary<ThnElementId, ThnTable> changedCuts, float? duration)
        {
            var id = -1L;
            ThnElement New(ThnTable table) => new(new ThnElementId(id--), -1, table);
            var after = working with
            {
                Duration = duration ?? working.Duration,
                Entities = working.Entities.AddRange(entities.Select(New)),
                Events = working.Events
                    .Select(e => changedCuts.TryGetValue(e.Id, out var cut) ? e with { Table = cut } : e)
                    .Concat(events.Select(New)).ToImmutableList(),
            };
            var evaluator = session.ThnEvaluator;
            var before = ThnChecks.Errors(path, working.ToGlobals(), evaluator);
            if (Diagnostic.NewIn(before, ThnChecks.Errors(path, after.ToGlobals(), evaluator)).FirstOrDefault() is { } crash)
            {
                throw Error(EditErrorKind.InvalidValue, MissionErrors.FieldValue,
                    $"{EditSession.CutsceneCrash} {crash.Message}", null);
            }
        }

        /// <summary>The test that the plan can still run: W of the INI files (see <see cref="EditSession.Snapshot"/>)
        /// and W of the script did not change. The plan holds the start poses and the elements that it read.</summary>
        private Func<bool> Current()
        {
            var files = session.Snapshot();
            return () => files() && ReferenceEquals(session.Cutscene(path), working);
        }
    }
}
