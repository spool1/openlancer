using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;

namespace OpenLancer.Studio.Agent;

/// <summary>A position and an orientation (tool <c>get_space_context</c>). The orientation is in degrees, as
/// <c>cutscene_add_entity</c> and <c>set_fields</c> take it.</summary>
/// <param name="Position">The position in meters.</param>
/// <param name="Orientation">The rotation in degrees.</param>
internal sealed record PoseView(float[] Position, float[] Orientation)
{
    /// <summary>The view of a pose. A mission orientation can have a length other than 1, so the view uses the unit
    /// rotation of it.</summary>
    internal static PoseView Of(Vector3 position, Quaternion rotation) => new(AgentRows.Vector(position),
        AgentRows.Degrees(rotation.LengthSquared() > 1e-12f ? Quaternion.Normalize(rotation) : Quaternion.Identity));
}

/// <summary>How a space cutscene ends (tool <c>get_space_context</c>): a trigger with <c>Act_RevertCam</c> that the
/// trigger of the mission line starts.</summary>
/// <param name="Trigger">The <c>trg:</c> reference of the trigger with <c>Act_RevertCam</c>.</param>
/// <param name="Condition">The key of the first condition of that trigger, for example <c>Cnd_Timer</c>, or null when
/// it has none.</param>
/// <param name="Wait">The seconds of its <c>Cnd_Timer</c>, or null for another condition.</param>
internal sealed record SpaceEndView(string Trigger, string? Condition, float? Wait);

/// <summary>One space use of a cutscene (tool <c>get_space_context</c>, see <see cref="SpaceUse"/>).</summary>
/// <param name="Trigger">The <c>trg:</c> reference of the trigger of the mission line, or null.</param>
/// <param name="System">The system of the line, or null when no rule finds it.</param>
/// <param name="SystemRule">The rule that gave the system, or null.</param>
/// <param name="MainObject">The anchor of the line: a mission object, a system object or <c>Player</c>.</param>
/// <param name="Start">The start pose of the anchor, or null when no rule finds it.</param>
/// <param name="StartRule">The rule that gave the start pose, or null.</param>
/// <param name="StartExact">True when the start pose is the place of the anchor when the line plays (see
/// <see cref="SpaceStart.Exact"/>).</param>
/// <param name="Ends">The trigger that ends the cutscene, or null.</param>
/// <param name="Problem">What is wrong with the data of the line, or null.</param>
internal sealed record SpaceUseView(string? Trigger, string? System, SpaceSystemRule? SystemRule, string MainObject,
    PoseView? Start, SpaceStartRule? StartRule, bool StartExact, SpaceEndView? Ends, string? Problem);

/// <summary>The kind of an object of a space context (tool <c>get_space_context</c>).</summary>
internal enum SpaceObjectKind
{
    /// <summary>The ship of the player.</summary>
    Player,

    /// <summary>A <c>[MsnShip]</c> that no formation lists.</summary>
    Ship,

    /// <summary>A <c>[MsnShip]</c> that a <c>[MsnFormation]</c> lists.</summary>
    FormationMember,

    /// <summary>A <c>[MsnFormation]</c>.</summary>
    Formation,

    /// <summary>A <c>[MsnSolar]</c>.</summary>
    Solar,

    /// <summary>An object of a system file.</summary>
    Object,
}

/// <summary>The anchor of a space context (tool <c>get_space_context</c>).</summary>
/// <param name="Name">The nickname of the anchor, or <c>Player</c>.</param>
/// <param name="Ref">The <c>sec:</c> reference of a mission object, the <c>obj:</c> reference of a system object, else
/// null.</param>
/// <param name="Kind">The kind of the anchor, or null when the mission and the systems do not have it.</param>
/// <param name="Start">The start pose of the anchor, or null when no rule finds it.</param>
/// <param name="StartRule">The rule that gave the start pose, or null.</param>
/// <param name="Voice">The voice of the anchor as a speaker of the mission, or null.</param>
/// <param name="Moves">True for the player, and for a ship or a formation that a mission line gives an order
/// list.</param>
internal sealed record SpaceAnchorView(string Name, string? Ref, SpaceObjectKind? Kind, PoseView? Start,
    SpaceStartRule? StartRule, string? Voice, bool Moves);

/// <summary>A <c>[MsnShip]</c>, <c>[MsnSolar]</c> or <c>[MsnFormation]</c> of a space context.</summary>
/// <param name="Ref">The <c>sec:</c> reference.</param>
/// <param name="Archetype">The archetype of a solar, the ship archetype of the ship build of a ship, else null.</param>
/// <param name="Start">The start pose, or null when no rule finds it.</param>
/// <param name="StartRule">The rule that gave the start pose, or null.</param>
/// <param name="Moves">True for a ship or a formation that a mission line gives an order list.</param>
/// <param name="Voice">The voice of the object as a speaker of the mission, or null.</param>
internal sealed record MissionObjectView(string Ref, SpaceObjectKind Kind, string? Archetype, PoseView? Start,
    SpaceStartRule? StartRule, bool Moves, string? Voice);

/// <summary>An objective of a space context with a nav marker.</summary>
/// <param name="Ref">The <c>sec:</c> reference of the <c>[NNObjective]</c>.</param>
/// <param name="Position">The position of the nav marker in meters.</param>
internal sealed record NavPointView(string Ref, float[] Position);

/// <summary>An object of the system of a space context near the anchor.</summary>
/// <param name="Ref">The <c>obj:</c> reference.</param>
/// <param name="Archetype">The archetype, or null.</param>
/// <param name="Position">The position in meters.</param>
/// <param name="Distance">The distance from the center of the context in meters.</param>
internal sealed record SystemObjectView(string Ref, string? Archetype, float[] Position, float Distance);

/// <summary>An entity of the cutscene of a space context, with its start pose.</summary>
/// <param name="Ref">The <c>thn:</c> reference of the entity.</param>
/// <param name="Name">The name of the entity, or null.</param>
/// <param name="Type">The THN name of the type, for example <c>CAMERA</c>, or null.</param>
internal sealed record SpaceEntityView(string Ref, string? Name, string? Type, PoseView Start);

/// <summary>The context of a space cutscene (tool <c>get_space_context</c>).</summary>
/// <param name="Cutscene">The <c>thn:</c> reference of the cutscene, or null.</param>
/// <param name="Uses">Each space use of the cutscene.</param>
/// <param name="Use">The index of the use that gives the context, or null without a use.</param>
/// <param name="Script">The <c>msn:</c> reference of the mission of the context.</param>
/// <param name="System">The system of the context, or null when no rule finds it.</param>
/// <param name="Center">The point that the radius is around: the start position of the anchor, or the origin.</param>
/// <param name="MissionObjects">The mission objects in the system.</param>
/// <param name="NavPoints">The objectives with a nav marker in the system.</param>
/// <param name="SystemObjects">The objects of the system near the center, nearest first.</param>
/// <param name="Entities">The entities of the cutscene.</param>
/// <param name="MainObject">The name of the entity that takes the pose of the anchor, or null.</param>
/// <param name="Notes">The rules of the game for a space cutscene.</param>
internal sealed record SpaceContextView(string? Cutscene, IReadOnlyList<SpaceUseView> Uses, int? Use, string Script,
    string? System, SpaceAnchorView Anchor, float[] Center, IReadOnlyList<MissionObjectView> MissionObjects,
    IReadOnlyList<NavPointView> NavPoints, IReadOnlyList<SystemObjectView> SystemObjects,
    IReadOnlyList<SpaceEntityView> Entities, string? MainObject, IReadOnlyList<string> Notes);

/// <summary>
/// The tool <c>get_space_context</c> (section E.4 of the space cutscene design): what an agent needs to place the
/// cameras of a space cutscene. The context reads W, so an unsaved mission line, a new system and an unsaved object
/// count at once, on both hosts. The start rules are the rules of <see cref="SpaceScenes"/>, and the voices are the
/// speaker voices of the voice index (see <see cref="VoiceIndex.SpeakerVoice"/>).
/// </summary>
internal static class SpaceContextQueries
{
    /// <summary>The detail code of a cutscene without a space use when the call gives no mission and system.</summary>
    public const string NoSpaceUse = "NoSpaceUse";

    /// <summary>The detail code of an <c>anchor</c> argument that names no object of the mission or the systems.</summary>
    public const string AnchorNotFound = "AnchorNotFound";

    /// <summary>The most system objects of a result.</summary>
    public const int MaxSystemObjects = 100;

    /// <summary>The radius around the anchor for the system objects when the call does not give one, in meters.</summary>
    public const double DefaultRadius = 20000;

    /// <summary>The rules of the game for a space cutscene (section B.2 of the space cutscene design).</summary>
    internal static readonly string[] Notes =
    [
        "In space, only two entities do something. The last MONITOR gives the view, and the main_object entity takes " +
        "the pose of the anchor. The game makes no COMPOUND, DEFORMABLE, LIGHT, PSYS or SOUND object.",
        "The frame of the script is the system: the positions are positions in the system. A camera that must move " +
        "with the anchor attaches to the main_object entity.",
        "The start pose of an object is its pose at the start of the mission. A relocate or a spawn line, for example " +
        "in the trigger of the line, gives the pose of that line. When start_exact is false, the anchor can be far " +
        "from its start pose when the line plays.",
        "The game counts the time of the script in whole milliseconds of each frame. So the script plays a little " +
        "slower than a Cnd_Timer, for example about 4 percent at 60 frames each second.",
    ];

    /// <summary>
    /// Gives the context of a space cutscene (see <see cref="Choose"/>). Without <c>cutscene</c>, <c>script</c> and
    /// <c>system</c> are necessary.
    /// </summary>
    public static ToolStep GetSpaceContext(ToolCall call)
    {
        var session = call.Session;
        var args = call.Args;
        var cutscene = args.Text("cutscene") is { } text
            ? EditTools.At("cutscene", () => ItemRefs.ResolveCutscene(session, ItemRefs.Parse(text)))
            : null;
        var uses = cutscene != null ? session.SpaceScenes.Of(cutscene) : [];
        var choice = Choose(session, args, uses, missing => cutscene != null
            ? new EditException(new EditError(EditErrorKind.Refused, NoSpaceUse,
                AgentTexts.Error("space_context_no_use")) { Field = "cutscene" })
            : ToolInput.Bad(missing, AgentTexts.Error("space_context_input")));
        var center = choice.Start?.Position ?? Vector3.Zero;
        var radius = (float)(args.Number("radius") ?? DefaultRadius);
        var script = cutscene != null ? session.Cutscene(cutscene) : null;
        return ToolResult.Of(new SpaceContextView(
            cutscene != null ? CutsceneQueries.Ref(cutscene) : null,
            uses.Select(u => UseView(session, u)).ToList(),
            choice.Index,
            new ScriptRef(choice.Mission).ToString(),
            choice.System,
            choice.Anchor,
            AgentRows.Vector(center),
            choice.Facts.MissionObjects(),
            choice.Facts.NavPoints(),
            choice.System != null ? SystemObjects(session, choice.System, center, radius) : [],
            script == null ? [] : Entities(session, cutscene!, script),
            script != null && ThnTemplates.MainObjectOf(script) is { } main ? ThnScriptModel.NameOf(main.Table) : null,
            Notes));
    }

    /// <summary>
    /// The space context of a call of <c>get_space_context</c> or <c>render_cutscene</c>. The input <c>use</c> picks a
    /// space use of the cutscene. The inputs <c>script</c>, <c>system</c> and <c>anchor</c> replace the mission, the
    /// system and the anchor of the use. Without a use, <c>script</c> and <c>system</c> are necessary, and the anchor is
    /// <c>Player</c> by default. The start pose of the anchor is the start of the use when no input replaces a part of
    /// the use. Else the start rules give it with the trigger of the use, when the mission is the mission of the use.
    /// </summary>
    /// <param name="uses">The space uses of the cutscene of the call, or empty.</param>
    /// <param name="noUse">The refusal of a call without a use when it does not give <c>script</c> or <c>system</c>.
    /// It gets the name of the missing argument.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidValue"/> for a <c>use</c> after the last use,
    /// the refusal of <paramref name="noUse"/>, the error of a <c>script</c> or a <c>system</c> that W does not have,
    /// and <see cref="EditErrorKind.NotFound"/> with the detail <see cref="AnchorNotFound"/> for an <c>anchor</c> that
    /// names no object.</exception>
    internal static Choice Choose(EditSession session, ToolArgs args, IReadOnlyList<SpaceUse> uses,
        Func<string, EditException> noUse)
    {
        var scriptText = args.Text("script");
        var systemText = args.Text("system");
        int? index = null;
        if (uses.Count > 0)
        {
            var row = args.Whole("use") ?? 0;
            if (row >= uses.Count)
            {
                throw new EditException(new EditError(EditErrorKind.InvalidValue, ToolInput.BadArgument,
                    AgentTexts.Error("space_context_use", ("use", row), ("last", uses.Count - 1)))
                {
                    Field = "use",
                });
            }
            index = (int)row;
        }
        else if (scriptText == null || systemText == null)
        {
            throw noUse(scriptText == null ? "script" : "system");
        }

        var use = index is { } at ? uses[at] : null;
        var mission = scriptText != null
            ? EditTools.At("script", () => session.Missions.Model(ScriptRef.Parse(scriptText).Path).Script)
            : VfsPath.Normalize(use!.Line.File) ?? use!.Line.File;
        var system = systemText != null
            ? EditTools.At("system", () => SceneQueries.System(session, systemText).Nickname)
            : use!.System;
        var anchorText = args.Text("anchor")?.Trim();
        var sameFile = use != null && VfsPath.Comparer.Equals(use.Line.File, mission);
        var trigger = sameFile && use!.Trigger.Length > 0 ? use.Trigger : null;
        var facts = new Context(session, mission, system, trigger);

        var anchor = anchorText ?? use?.MainObject ?? SpaceUse.Player;
        var ofUse = sameFile && anchorText == null &&
                    string.Equals(system, use!.System, StringComparison.OrdinalIgnoreCase);
        var (start, rule) = ofUse ? (use!.Start, use.StartRule) : facts.StartOf(anchor);
        var anchorView = facts.Anchor(anchor, start, rule);
        if (anchorText != null && anchorView.Kind == null)
        {
            throw new EditException(new EditError(EditErrorKind.NotFound, AnchorNotFound,
                AgentTexts.Error("space_context_anchor", ("anchor", anchorText))) { Field = "anchor" });
        }
        return new Choice(index, use, mission, system, anchorView, start, facts);
    }

    /// <summary>A space context after the resolve of the inputs of a call (see <see cref="Choose"/>).</summary>
    /// <param name="Index">The row of the use in the uses of the cutscene, or null for a context of script and
    /// system.</param>
    /// <param name="Use">The space use of the row, or null.</param>
    /// <param name="Mission">The install path of the mission script.</param>
    /// <param name="System">The nickname of the system, or null when no rule finds it.</param>
    /// <param name="Anchor">The anchor with its kind, start pose and voice. Its name is the nickname that the main
    /// object takes.</param>
    /// <param name="Start">The start pose of the anchor, or null.</param>
    /// <param name="Facts">The mission objects and the nav points of the mission in the system.</param>
    internal sealed record Choice(int? Index, SpaceUse? Use, string Mission, string? System, SpaceAnchorView Anchor,
        SpacePose? Start, Context Facts);

    /// <summary>The view of a space use, with the trigger that ends it.</summary>
    private static SpaceUseView UseView(EditSession session, SpaceUse use)
    {
        var path = VfsPath.Normalize(use.Line.File) ?? use.Line.File;
        var index = use.Trigger.Length > 0 ? session.Missions.AnalysisOf(path)?.Index : null;
        return new SpaceUseView(CutsceneQueries.SectionOf(session, use.Line), use.System, use.SystemRule,
            use.MainObject, use.Start is { } start ? PoseView.Of(start.Position, start.Orientation) : null, use.StartRule,
            use.StartExact, index != null ? Ends(session, index, use.Trigger) : null, use.Problem);
    }

    /// <summary>
    /// The trigger that ends a space cutscene: the first trigger with <c>Act_RevertCam</c> that the trigger of the line
    /// starts with <c>Act_ActTrig</c>, with its first condition. The game ends the view of the script with
    /// <c>Act_RevertCam</c>, and no condition fires when a script ends. Null when no such trigger exists.
    /// </summary>
    private static SpaceEndView? Ends(EditSession session, MissionIndex index, string trigger)
    {
        if (index.Trigger(trigger) is not { } play)
            return null;
        var revert = play.ActionsOf("Act_ActTrig").Select(l => l.Value(0)).OfType<string>().Select(index.Trigger)
            .OfType<MissionTrigger>().FirstOrDefault(t => t.ActionsOf("Act_RevertCam").Any());
        if (revert == null)
            return null;
        var condition = revert.Conditions.FirstOrDefault();
        float? wait = condition != null && MissionIndex.Is(condition.Key, "Cnd_Timer") &&
                      float.TryParse(condition.Value(0), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : null;
        return new SpaceEndView(ItemRefs.Canonical(session, revert.Section.Ref), condition?.Key.Trim(), wait);
    }

    /// <summary>The objects of a system file of W within a radius of a center, nearest first, then in file order. An
    /// object without a position is at the origin, as the engine puts it.</summary>
    private static IReadOnlyList<SystemObjectView> SystemObjects(EditSession session, string system, Vector3 center,
        float radius)
    {
        if (session.SystemPath(system) is not { } path)
            return [];
        return SceneQueries.Items(session, path).Where(i => i.Kind == SceneKind.Object)
            .Select(i => (i.Section, View: session.Get(i.Section)!))
            .Select(o => (o.Section, o.View, Position: EditSession.ObjectPose(o.View).Point ?? Vector3.Zero))
            .Select(o => (o.Section, o.View, o.Position, Distance: Vector3.Distance(center, o.Position)))
            .Where(o => o.Distance <= radius)
            .OrderBy(o => o.Distance)
            .Take(MaxSystemObjects)
            .Select(o => new SystemObjectView(ItemRefs.Canonical(session, o.Section), SceneSections.Last(o.View, "archetype"),
                AgentRows.Vector(o.Position), o.Distance))
            .ToList();
    }

    /// <summary>The entities of a cutscene with their start poses (see <see cref="ThnPose.StartPose"/>).</summary>
    private static IReadOnlyList<SpaceEntityView> Entities(EditSession session, string path, ThnScriptModel script) =>
        script.Entities.Select(e =>
        {
            var pose = ThnPose.StartPose(e.Table);
            return new SpaceEntityView(ItemRefs.Of(session, new ThnRef(path, ThnElementKind.Entity, e.Id)),
                ThnScriptModel.NameOf(e.Table), ThnSchema.TypeOf(ThnElementKind.Entity, e.Table, session.ThnSymbols),
                PoseView.Of(pose.Position, pose.Rotation));
        }).ToList();

    /// <summary>The mission of a space context with its system: the mission objects with their voices and start rules
    /// (see <see cref="SpaceMissionObjects"/>), and the nav points. A mission file that is not a script of the edit view
    /// has no objects.</summary>
    /// <param name="trigger">The trigger of the mission line, or null. It gives the start rules that read a trigger (see
    /// <see cref="SpaceScenes.StartOf"/>).</param>
    internal sealed class Context(EditSession session, string mission, string? system, string? trigger)
    {
        private readonly SpaceMissionObjects objects = new(session, mission, system, trigger);
        private readonly MissionAnalysis? analysis = session.Missions.AnalysisOf(mission);

        /// <summary>The start pose of an object by the rules of <see cref="SpaceScenes.StartOf"/>.</summary>
        public (SpacePose? Start, SpaceStartRule? Rule) StartOf(string name) =>
            objects.StartOf(name) is { } start ? (start.Pose, start.Rule) : (null, null);

        public SpaceAnchorView Anchor(string name, SpacePose? start, SpaceStartRule? rule)
        {
            var pose = start != null ? PoseView.Of(start.Position, start.Orientation) : null;
            if (name.Equals(SpaceUse.Player, StringComparison.OrdinalIgnoreCase))
                return new SpaceAnchorView(SpaceUse.Player, null, SpaceObjectKind.Player, pose, rule, objects.Voice(name), true);
            if (objects.Find(name) is { } item)
                return new SpaceAnchorView(name, item.Ref, KindOf(item.Kind), pose, rule, objects.Voice(name), item.Moves);
            var found = session.Nicknames.Find(name, zone: false);
            return new SpaceAnchorView(name, found != null ? ItemRefs.Canonical(session, found.Section) : null,
                found != null ? SpaceObjectKind.Object : null, pose, rule, objects.Voice(name), false);
        }

        /// <summary>The facts of the mission objects in the system (see <see cref="SpaceMissionObjects.InSystem"/>).</summary>
        public IReadOnlyList<SpaceMissionObject> Objects() => objects.InSystem();

        /// <summary>The views of the mission objects in the system.</summary>
        public IReadOnlyList<MissionObjectView> MissionObjects() => objects.InSystem()
            .Select(o => new MissionObjectView(o.Ref, KindOf(o.Kind), o.Archetype,
                o.Start != null ? PoseView.Of(o.Start.Position, o.Start.Orientation) : null, o.StartRule, o.Moves,
                o.Voice))
            .ToList();

        /// <summary>The objectives of the mission with a nav marker in the system (see
        /// <see cref="MissionPlacements.Markers"/>).</summary>
        public IReadOnlyList<NavPointView> NavPoints() => analysis == null || system == null
            ? []
            : MissionPlacements.Markers(analysis.Index, system, _ => null)
                .Select(m => new NavPointView(ItemRefs.Canonical(session, m.Section.Ref), AgentRows.Vector(m.Position)))
                .ToList();

        private static SpaceObjectKind KindOf(SpaceMissionObjectKind kind) => kind switch
        {
            SpaceMissionObjectKind.Ship => SpaceObjectKind.Ship,
            SpaceMissionObjectKind.FormationMember => SpaceObjectKind.FormationMember,
            SpaceMissionObjectKind.Formation => SpaceObjectKind.Formation,
            _ => SpaceObjectKind.Solar,
        };
    }
}
