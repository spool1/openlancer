using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;

namespace OpenLancer.Data.Thn;

/// <summary>
/// The completeness of a space cutscene (AGENTS.md UI rule 12, section C.8 of the space cutscene design): the parts of
/// the script that give the view in space, the marker of the anchor, and the mission lines that play the script and give
/// the camera back. The report reads W, so an unsaved line or trigger counts at once. The Inspector page of a cutscene
/// and the tool <c>get_cutscene</c> read the same report.
/// </summary>
/// <remarks>
/// <para>The <see cref="CompletenessStep.Fix"/> of a missing step is the agent tool that makes it. The editor has no
/// hand fix for a step of a cutscene. Its button goes to the place of the step.</para>
/// <para>The view steps (<see cref="ViewStep"/> and <see cref="CutStep"/>) are rule SC01 of
/// <see cref="SpaceCutsceneChecks"/>. The step <see cref="CameraStep"/> reads the mission lines as rule G06 does (see
/// <see cref="MissionIndex.CameraComesBack"/>).</para>
/// </remarks>
public static class CutsceneCompleteness
{
    /// <summary>The title of the report.</summary>
    public const string Title = "Space cutscene";

    /// <summary>The step of the MONITOR and the CAMERA of the script (error).</summary>
    public const string ViewStep = "A MONITOR and a camera";

    /// <summary>The step of the SET_CAMERA at 0 s (error).</summary>
    public const string CutStep = "A cut at 0 s";

    /// <summary>The step of the marker of the anchor: the entity with the user property <c>main_object</c>.</summary>
    public const string MarkerStep = "An anchor marker";

    /// <summary>The step of the <c>Act_CallThorn</c> line of W in a trigger that can start.</summary>
    public const string LineStep = "A trigger plays it";

    /// <summary>The step of the <c>Act_RevertCam</c> line after each <c>Act_CallThorn</c> line.</summary>
    public const string CameraStep = "The camera comes back";

    /// <summary>The optional step of the comm lines that play with the cutscene.</summary>
    public const string CommStep = "Comm lines (optional)";

    /// <summary>The fix of a missing MONITOR or a missing marker.</summary>
    public const string AddEntityFix = "cutscene_add_entity";

    /// <summary>The fix of a missing cut when the script has a camera.</summary>
    public const string AddEventFix = "cutscene_add_event";

    /// <summary>The fix of a missing camera, and of a missing cut when the script has no camera. A shot adds a camera
    /// and its cut.</summary>
    public const string AddShotFix = "cutscene_add_shot";

    /// <summary>The fix of the mission steps without a line: the tool adds the trigger that plays the script, the
    /// trigger that gives the camera back and the comm lines.</summary>
    public const string AddSpaceCutsceneFix = "mission_add_space_cutscene";

    /// <summary>The fix of a line whose camera does not come back: a trigger with <c>Act_RevertCam</c>.</summary>
    public const string AddTriggerFix = "mission_add_trigger";

    /// <summary>The fix of the comm lines of a line that exists (an <c>Act_SendComm</c> line), and of a line whose
    /// trigger nothing starts (an <c>Act_ActTrig</c> line in a trigger that has a system).</summary>
    public const string AddActionFix = "mission_add_action";

    private const string ViewReason =
        "In space, the game shows the view of the MONITOR, and a SET_CAMERA moves the MONITOR to a camera.";

    private const string CutReason =
        "Without a cut at 0 s, the retail games show an undefined view, because the view in space has no start value.";

    private const string MarkerReason =
        "The game puts the marker at the pose of the anchor of the mission line, so shots on the marker move with the " +
        "anchor.";

    private const string LineReason = "The game plays a space cutscene only from an Act_CallThorn line in a mission trigger.";

    private const string CameraReason =
        "The camera stays on the cutscene until an Act_RevertCam line gives the view back to the player.";

    private const string CommReason =
        "The game plays no SOUND of a space cutscene, so the voice of a cutscene comes from mission comm lines.";

    private const string NoLine = "No trigger plays the cutscene yet.";

    private const string SpaceKey = "Act_CallThorn";

    /// <summary>The actions that play comm lines.</summary>
    private static readonly string[] CommKeys = ["Act_SendComm", "Act_EtherComm", "Act_StartDialog"];

    /// <summary>
    /// The completeness of a cutscene script in W, or null for a script of the kind room and for a script that the
    /// editor cannot read (see <see cref="EditSession.CutsceneScriptKind"/>).
    /// </summary>
    /// <param name="path">The install path of the script.</param>
    public static CompletenessReport? Of(EditSession session, string path)
    {
        if (session.Cutscene(path) is not { } script ||
            ThnTemplates.KindOf(script, session.PlaysInSpace(path)) != ThnScriptKind.Space)
            return null;
        var view = SpaceCutsceneChecks.ViewOf(script, session.ThnSymbols);
        var whole = new ThnLocation(path);
        var lines = PlayLines(session, path);
        return new CompletenessReport(Title,
        [
            view.HasMonitorAndCamera
                ? Done(ViewStep, ViewReason)
                : new CompletenessStep(ViewStep, CompletenessState.Missing, ViewReason, NoViewDetail(view), whole,
                    view.Monitors.Count == 0 ? AddEntityFix : AddShotFix, IsError: true),
            view.StartCut
                ? Done(CutStep, CutReason)
                : new CompletenessStep(CutStep, CompletenessState.Missing, CutReason,
                    "The script has no SET_CAMERA at 0 s.",
                    view.Monitors.Count > 0
                        ? ThnLocation.Of(script, new ThnRef(path, ThnElementKind.Entity, view.Monitors[^1].Id))
                        : whole,
                    view.Cameras > 0 ? AddEventFix : AddShotFix, IsError: true),
            ThnTemplates.HasMainObject(script)
                ? Done(MarkerStep, MarkerReason)
                : new CompletenessStep(MarkerStep, CompletenessState.Missing, MarkerReason,
                    $"No entity of the script has the user property {ThnTemplates.MainObjectKey}.", whole, AddEntityFix),
            Plays(lines),
            CameraBack(lines),
            Comm(lines),
        ]);
    }

    private static CompletenessStep Done(string name, string reason, bool optional = false) =>
        new(name, CompletenessState.Done, reason, Optional: optional);

    private static string NoViewDetail(SpaceView view) => (view.Monitors.Count, view.Cameras) switch
    {
        (0, 0) => "The script has no MONITOR and no CAMERA.",
        (0, _) => "The script has no MONITOR.",
        _ => "The script has no CAMERA.",
    };

    /// <summary>
    /// The step <see cref="LineStep"/>: a line names the script, and its trigger can start (see
    /// <see cref="MissionIndex.NothingStarts"/>). <c>mission_add_space_cutscene</c> without a trigger <c>after</c>, and
    /// the prefab <c>spaceCutscene</c>, add a trigger that nothing starts. So the step then goes to that trigger, and the
    /// fix adds the <c>Act_ActTrig</c> line. A line whose trigger the mission editor cannot read counts as a line that
    /// plays.
    /// </summary>
    private static CompletenessStep Plays(IReadOnlyList<PlayLine> lines)
    {
        if (lines.Count == 0)
        {
            return new CompletenessStep(LineStep, CompletenessState.Missing, LineReason,
                "No Act_CallThorn line of a mission names the script.", Fix: AddSpaceCutsceneFix);
        }
        if (lines.Any(l => l.Trigger is not { } trigger || !l.Index!.NothingStarts(trigger)))
            return Done(LineStep, LineReason);
        var first = lines[0].Trigger!;
        return new CompletenessStep(LineStep, CompletenessState.Missing, LineReason,
            $"Nothing starts the trigger '{first.Nickname}' of the line, so the game never plays it. Start it with " +
            "Act_ActTrig from a trigger that has a system.", first.Section.Ref, AddActionFix);
    }

    /// <summary>The step <see cref="CameraStep"/>: the camera of each line comes back. The step goes to the trigger of
    /// the first line whose camera does not come back.</summary>
    private static CompletenessStep CameraBack(IReadOnlyList<PlayLine> lines)
    {
        if (lines.Count == 0)
            return new CompletenessStep(CameraStep, CompletenessState.Missing, CameraReason, NoLine,
                Fix: AddSpaceCutsceneFix);
        var stuck = lines.FirstOrDefault(l => l.Trigger is not { } trigger || l.Call is not { } call ||
                                              !l.Index!.CameraComesBack(trigger, call));
        if (stuck == null)
            return Done(CameraStep, CameraReason);
        var detail = stuck.Trigger == null
            ? $"The editor cannot read the trigger of the mission line in {stuck.Line.File}."
            : $"No trigger after '{stuck.Trigger.Nickname}' ends the camera.";
        return new CompletenessStep(CameraStep, CompletenessState.Missing, CameraReason, detail,
            stuck.Trigger?.Section.Ref, AddTriggerFix);
    }

    /// <summary>The optional step <see cref="CommStep"/>: a comm line plays after a line in its trigger, or in a
    /// trigger that its trigger starts. The step goes to the trigger of the first line. Without a line, the fix adds the
    /// line with its comm lines.</summary>
    private static CompletenessStep Comm(IReadOnlyList<PlayLine> lines)
    {
        static bool Plays(MissionTrigger trigger) => CommKeys.Any(k => trigger.ActionsOf(k).Any());
        if (lines.Any(l => l.Trigger is { } trigger && l.Call is { } call &&
                           (CommKeys.Any(k => trigger.ActionsOf(k).Any(a => a.Entry > call.Entry)) ||
                            l.Index!.Links.Any(k => k.Source == trigger && k.Kind == MissionLinkKind.Start &&
                                                    k.Target is { } target && Plays(target)))))
            return Done(CommStep, CommReason, optional: true);
        var first = lines.FirstOrDefault(l => l.Trigger != null)?.Trigger;
        return new CompletenessStep(CommStep, CompletenessState.Missing, CommReason,
            first == null ? NoLine : $"No comm line plays after the cutscene line of trigger '{first.Nickname}'.",
            first?.Section.Ref, lines.Count == 0 ? AddSpaceCutsceneFix : AddActionFix, Optional: true);
    }

    /// <summary>The <c>Act_CallThorn</c> lines of W that name a script (see <see cref="EditSession.CutsceneUsedBy"/>),
    /// each with its mission, its trigger and its line. A line of a file that the mission editor cannot read has no
    /// trigger.</summary>
    private static List<PlayLine> PlayLines(EditSession session, string path) =>
    [
        .. session.CutsceneUsedBy(path).Where(r => r.Key.Trim().Equals(SpaceKey, StringComparison.OrdinalIgnoreCase))
            .Select(r =>
            {
                var index = session.Missions.AnalysisOf(VfsPath.Normalize(r.File) ?? r.File)?.Index;
                var trigger = index?.Triggers.FirstOrDefault(t => t.Section.Index == r.SectionIndex);
                return new PlayLine(r, index, trigger, trigger?.ActionsOf(SpaceKey).ElementAtOrDefault(r.KeyLine));
            }),
    ];

    /// <param name="Index">The mission of the line, or null when the mission editor cannot read the file.</param>
    /// <param name="Trigger">The trigger of the line, or null.</param>
    /// <param name="Call">The line in the mission, or null.</param>
    private sealed record PlayLine(ThnReference Line, MissionIndex? Index, MissionTrigger? Trigger, MissionLine? Call);
}
