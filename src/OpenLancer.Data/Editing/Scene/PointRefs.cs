using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>The axes of the offset of a <see cref="PointForm"/>.</summary>
public enum PointAxes
{
    /// <summary>The axes of the system.</summary>
    System,

    /// <summary>The axes of the item that the point names, turned by its rotation.</summary>
    Local,
}

/// <summary>
/// A point of an agent tool: fixed numbers, or a place near an item (see <see cref="PointRefs"/>). A tool writes the
/// numbers of the place and keeps no link to the item.
/// </summary>
/// <param name="At">The item that the point names, or null for a fixed point. <see cref="PointRefs"/> gives the
/// forms.</param>
/// <param name="Offset">The fixed point, or the offset from the item, in meters.</param>
/// <param name="Axes">The axes of the offset from the item.</param>
public sealed record PointForm(string? At, Vector3 Offset, PointAxes Axes = PointAxes.System)
{
    /// <summary>A fixed point.</summary>
    public static PointForm Fixed(Vector3 point) => new(null, point);
}

/// <summary>A rotation of an agent tool: three angles in degrees, as the Inspector shows a rotation, or the rotation
/// that looks at a point (see <see cref="ThnPose.LookAt"/>).</summary>
public sealed record RotationForm
{
    /// <summary>The angles in degrees, or null for a look-at rotation.</summary>
    public Vector3? Degrees { get; init; }

    /// <summary>The point that the rotation looks at, or null for angles.</summary>
    public PointForm? LookAt { get; init; }

    /// <summary>The direction of the top of the view of a look-at rotation.</summary>
    public Vector3 Up { get; init; } = Vector3.UnitY;
}

/// <summary>
/// The point forms of the agent tools (shared code SH12 of the content plan). A point is fixed numbers, or a place near
/// an item of W plus an offset:
/// <list type="bullet">
/// <item><c>obj:&lt;nickname&gt;</c>: the position of a system object. A new system file of W counts.</item>
/// <item><c>sec:&lt;mission&gt;#MsnShip/&lt;nickname&gt;</c>, also <c>MsnSolar</c> and <c>MsnFormation</c>: the start
/// pose of a mission object (see <see cref="SpaceScenes.StartOf"/>).</item>
/// <item><c>thn:&lt;script&gt;#entity/&lt;name&gt;</c>: the start pose of an entity of the same cutscene.</item>
/// <item><c>anchor</c>: the start pose of the main object of the space line of the cutscene. This is the anchor in the
/// axes of the system. The shot builder has the anchor frame, where the anchor moves with the cutscene.</item>
/// </list>
/// </summary>
/// <remarks>The resolve reads W. A system object gets its pose from its section (see
/// <see cref="EditSession.ObjectPose"/>), because the nickname index holds no pose. The mission objects and the anchor
/// get their start pose from <see cref="EditSession.SpaceScenes"/>.</remarks>
public static class PointRefs
{
    /// <summary>The form of the anchor of the space line.</summary>
    public const string Anchor = "anchor";

    /// <summary>The detail code of a point whose item W does not have.</summary>
    public const string PointRef = "PointRef";

    /// <summary>The detail code of a point at the anchor of a cutscene without a pose of the anchor.</summary>
    public const string NoAnchorPose = "NoAnchorPose";

    /// <summary>The detail code of a point at a mission object without a start pose.</summary>
    public const string NoStartPose = "NoStartPose";

    /// <summary>The rule of the warning about a point at a ship that moves in the game.</summary>
    public const string MovingShip = "MovingShip";

    /// <summary>The rule of the warning about a point at an anchor that can move before the line plays.</summary>
    public const string MovingAnchor = "MovingAnchor";

    /// <summary>The types of the mission sections that a <c>sec:</c> point can name.</summary>
    private static readonly string[] MissionObjects = ["MsnShip", "MsnSolar", "MsnFormation"];

    /// <summary>The mission sections of ships, which move in the game.</summary>
    private static readonly string[] Ships = ["MsnShip", "MsnFormation"];

    /// <summary>
    /// The point of a form in the axes of the system, with its warnings. The offset turns with the item for
    /// <see cref="PointAxes.Local"/>.
    /// </summary>
    /// <param name="script">The install path of the cutscene of the point. A <c>thn:</c> point names an entity of this
    /// script, and <c>anchor</c> is the anchor of its space line.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a form that is not a point
    /// form, <see cref="EditErrorKind.NotFound"/> with the detail <see cref="PointRef"/> for an item that W does not
    /// have, and <see cref="EditErrorKind.Refused"/> for an item without a pose.</exception>
    public static (Vector3 Point, IReadOnlyList<Problem> Warnings) Resolve(EditSession session, PointForm form,
        string script)
    {
        if (form.At == null)
            return (form.Offset, []);
        var warnings = new List<Problem>();
        var pose = Target(session, form.At.Trim(), script, warnings);
        var offset = form.Axes == PointAxes.Local ? Vector3.Transform(form.Offset, pose.Orientation) : form.Offset;
        return (pose.Position + offset, warnings);
    }

    /// <summary>The rotation matrix of a form, with the warnings of its point.</summary>
    /// <param name="from">The position of the entity that turns. A look-at rotation looks from it.</param>
    /// <param name="script">The install path of the cutscene (see <see cref="Resolve"/>).</param>
    /// <exception cref="EditException">The errors of <see cref="Resolve"/>, and
    /// <see cref="EditErrorKind.InvalidValue"/> with the detail <see cref="MissionErrors.FieldValue"/> when the point is
    /// at <paramref name="from"/> or the up vector is parallel to the view.</exception>
    public static (Matrix4x4 Rotation, IReadOnlyList<Problem> Warnings) Rotation(EditSession session, RotationForm form,
        Vector3 from, string script)
    {
        if (form.LookAt == null)
            return (ThnPose.Rotation(form.Degrees ?? Vector3.Zero), []);
        var (to, warnings) = Resolve(session, form.LookAt, script);
        if (ThnPose.LookAtProblem(from, to, form.Up) is { } problem)
            throw new EditException(new EditError(EditErrorKind.InvalidValue, MissionErrors.FieldValue, problem));
        return (ThnPose.LookAt(from, to, form.Up), warnings);
    }

    /// <summary>True when a form names the anchor (see <see cref="Anchor"/>).</summary>
    public static bool IsAnchor(PointForm? form) => form?.At is { } at && IsAnchor(at);

    /// <summary>The name of a cutscene in the texts of the point forms and of the shots: the file name without
    /// <c>.thn</c>.</summary>
    internal static string CutsceneName(string script) => Path.GetFileNameWithoutExtension(script.Replace('\\', '/'));

    private static bool IsAnchor(string at) => at.Trim().Equals(Anchor, StringComparison.OrdinalIgnoreCase);

    /// <summary>The pose of the item of a form, in the axes of the system.</summary>
    private static SpacePose Target(EditSession session, string at, string script, List<Problem> warnings)
    {
        if (IsAnchor(at))
            return AnchorPose(session, script, warnings);
        ItemReference reference;
        try
        {
            reference = ItemRefs.Parse(at);
        }
        catch (EditException e) when (e.Error.Kind == EditErrorKind.InvalidArgument)
        {
            throw NotAForm(at);
        }
        return reference.Kind switch
        {
            ItemRefKind.Object => Found(at, () =>
            {
                var section = ItemRefs.ResolveSection(session, reference);
                var (point, rotation) = EditSession.ObjectPose(session.Get(section)!);
                // The engine puts an object without a position at the origin.
                return new SpacePose(point ?? Vector3.Zero, rotation);
            }),
            ItemRefKind.Section when MissionObjects.Any(t => t.Equals(reference.Section!.Type, StringComparison.OrdinalIgnoreCase)) &&
                                     reference.Section!.Parent == null && reference.Section.Key != null =>
                MissionPose(session, reference, at, script, warnings),
            ItemRefKind.CutsceneEntity when VfsPath.Comparer.Equals(reference.Path, VfsPath.Normalize(script) ?? script) =>
                Found(at, () => EntityPose(session, reference)),
            _ => throw NotAForm(at),
        };
    }

    /// <summary>The start pose of an entity of a cutscene (see <see cref="ThnPose.StartPose"/>).</summary>
    private static SpacePose EntityPose(EditSession session, ItemReference reference)
    {
        var element = ItemRefs.ResolveCutsceneElement(session, reference);
        var pose = ThnPose.StartPose(session.Cutscene(element.Path)!.Element(element.Kind, element.Id)!.Table);
        return new SpacePose(pose.Position, pose.Rotation);
    }

    /// <summary>
    /// The start pose of a mission object. The trigger of the first space line of the script in the same mission file
    /// gives the rules of <see cref="SpaceStartRule.Relocate"/> and <see cref="SpaceStartRule.PlayerPosition"/>. A ship
    /// or a formation moves in the game, so the point warns.
    /// </summary>
    private static SpacePose MissionPose(EditSession session, ItemReference reference, string at, string script,
        List<Problem> warnings)
    {
        var section = Found(at, () => ItemRefs.ResolveSection(session, reference));
        var name = section.Id.Key!;
        var scenes = session.SpaceScenes;
        var trigger = scenes.Of(script).FirstOrDefault(u => VfsPath.Comparer.Equals(u.Line.File, section.Path) &&
                                                             u.Trigger.Length > 0)?.Trigger;
        var start = scenes.StartOf(section.Path, name, trigger: trigger) ?? throw new EditException(new EditError(
            EditErrorKind.Refused, NoStartPose,
            $"No rule finds the start pose of '{name}' in {section.Path}. Give it a position in the mission, or use " +
            "another point.") { Target = at });
        if (Ships.Any(t => t.Equals(section.Id.Type, StringComparison.OrdinalIgnoreCase)))
        {
            warnings.Add(new Problem(DiagnosticSeverity.Warning,
                $"Ship '{name}' moves in the game. The point is at its start position at the start of the mission. " +
                "Only the anchor moves with the cutscene.") { Rule = MovingShip, Ref = at });
        }
        return start.Pose;
    }

    /// <summary>
    /// The start pose of the anchor of the space line of a script: the first use with a start pose. The point warns
    /// when the anchor can move before the line plays (see <see cref="SpaceUse.StartExact"/>). A solar and a system
    /// object do not move, so their start is exact and gives no warning. The <c>Act_RelocateShip</c> line that
    /// <c>anchor_pose</c> of <c>mission_add_space_cutscene</c> writes in the play trigger also gives an exact start.
    /// </summary>
    private static SpacePose AnchorPose(EditSession session, string script, List<Problem> warnings)
    {
        var uses = session.SpaceScenes.Of(script);
        var name = CutsceneName(script);
        if (uses.Count == 0)
        {
            throw new EditException(new EditError(EditErrorKind.Refused, NoAnchorPose,
                $"Cutscene '{name}' has no mission line yet, so the anchor has no pose. Use frame anchor, or add the " +
                "line with mission_add_space_cutscene first.") { Target = Anchor });
        }
        if (uses.FirstOrDefault(u => u.Start != null) is not { } use)
        {
            var main = uses[0].MainObject;
            throw new EditException(new EditError(EditErrorKind.Refused, NoAnchorPose,
                $"No rule finds the start pose of '{main}', the anchor of the mission line of cutscene '{name}'. So " +
                $"the anchor has no pose. Use frame anchor, or give '{main}' a start position in the mission.")
            {
                Target = Anchor,
            });
        }
        if (!use.StartExact)
        {
            // anchor_pose moves only a ship, so the player needs its own move line.
            var fix = use.MainObject.Equals(SpaceUse.Player, StringComparison.OrdinalIgnoreCase)
                ? "Use frame anchor, or add an Act_MovePlayer line to the trigger of the line with mission_add_action."
                : "Use frame anchor, or give anchor_pose in mission_add_space_cutscene. For a line that exists, add an " +
                  "Act_RelocateShip line for the ship to the trigger of the line with mission_add_action.";
            warnings.Add(new Problem(DiagnosticSeverity.Warning,
                $"The pose of '{use.MainObject}' is its place at the start of the mission. When the trigger runs, the " +
                $"ship can be far from it. {fix}")
            {
                Rule = MovingAnchor,
                Ref = Anchor,
            });
        }
        return use.Start!;
    }

    /// <summary>Runs a resolve, and gives a reference that W does not have the detail <see cref="PointRef"/>.</summary>
    private static T Found<T>(string at, Func<T> resolve)
    {
        try
        {
            return resolve();
        }
        catch (EditException e) when (e.Error.Kind == EditErrorKind.NotFound)
        {
            throw new EditException(new EditError(EditErrorKind.NotFound, PointRef,
                $"No item has the reference {at}. get_space_context gives the objects near the anchor.") { Target = at });
        }
    }

    /// <summary>The error of a text that is not a point form.</summary>
    private static EditException NotAForm(string at) =>
        new(new EditError(EditErrorKind.InvalidArgument, ItemRefs.BadReference,
            $"'{at}' is not a point. A point takes at: obj:<nickname>, sec:<mission>#MsnShip/<nickname>, " +
            "thn:<script>#entity/<name> of the same cutscene, or anchor. MsnSolar and MsnFormation also work in place " +
            "of MsnShip.") { Target = at });
}
