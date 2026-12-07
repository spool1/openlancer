using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing.Scene;

namespace OpenLancer.Data.Thn;

/// <summary>
/// The script checks of a cutscene that plays in space (section D of the space cutscene design). They are a pure
/// function of the facts of one script (see <see cref="SpaceScriptFacts"/>). They run on the script, and in the mission
/// checks on each <c>Act_CallThorn</c> line that names the script. In space, the game binds only two entities of the
/// script: the last MONITOR drives the view,
/// and the entity with the user property <c>main_object</c> takes the pose of the anchor. The game makes no object of
/// the other entities.
/// </summary>
/// <remarks>
/// <para>The rules:</para>
/// <list type="bullet">
/// <item><see cref="NoViewRule"/> (error): the script has no MONITOR, no CAMERA or no SET_CAMERA at 0 s. The view of
/// the game in space has no start value, so the retail games show an undefined view. Without a CAMERA, OpenLancer stops
/// the cutscene. When the script has exactly one MONITOR, one CAMERA and no SET_CAMERA, the THN loader of the game adds
/// the cut at 0 s, so the check passes.</item>
/// <item><see cref="MonitorsRule"/> (warning): the script has more than one MONITOR. The retail games use the last one,
/// and OpenLancer uses another one.</item>
/// <item><see cref="StandInsRule"/> (warning): a script that plays only in space has SOUND, PSYS or DEFORMABLE
/// entities. The retail games and OpenLancer make none of them in space.</item>
/// </list>
/// <para>The checks count each entity of a type, as the THN loader of the game does.</para>
/// <para>The notes of the elements of a space script are info, not problems (see <see cref="NotesOf"/>). The Inspector
/// and the tool <c>get_item</c> show them.</para>
/// </remarks>
public static class SpaceCutsceneChecks
{
    /// <summary>The rule of a script without a view in space: no MONITOR, no CAMERA or no cut at 0 s.</summary>
    public const string NoViewRule = "SC01";

    /// <summary>The rule of a script with more than one MONITOR.</summary>
    public const string MonitorsRule = "SC02";

    /// <summary>The rule of a script that plays only in space and has entities that the game does not make there.</summary>
    public const string StandInsRule = "SC05";

    private const string MonitorType = "MONITOR";
    private const string CameraType = "CAMERA";
    private const string CutType = "SET_CAMERA";

    /// <summary>The entity types that the retail games do not make in space, in the order of the texts.</summary>
    private static readonly string[] NotMadeInSpace = ["SOUND", "PSYS", "DEFORMABLE"];

    /// <summary>The entity types of the stand-in note: the game makes no object of them in space.</summary>
    private static readonly string[] StandInTypes = ["COMPOUND", "DEFORMABLE", "LIGHT", "PSYS", "SOUND"];

    /// <summary>The path of the lens record of a CAMERA entity.</summary>
    private const string EntityLensRecord = "cameraprops";

    /// <summary>The path of the lens record of a START_CAMERA_PROP_ANIM event.</summary>
    private const string EventLensRecord = "props.cameraprops";

    private const string CameraAnimType = "START_CAMERA_PROP_ANIM";

    /// <summary>The note of an entity of a space script that the game does not make in space: a COMPOUND, a
    /// DEFORMABLE, a LIGHT, a PSYS or a SOUND. Such an entity helps to place the shot in the editor.</summary>
    public const string StandInNote = "Stand-in: in space, the game makes no object of this entity. So the game does " +
                                      "not show or play it. Only the editor preview uses it.";

    /// <summary>The note of the lens values of a space script: the field of view, the aspect and the planes of a CAMERA
    /// or of a START_CAMERA_PROP_ANIM event.</summary>
    public const string LensNote = "The game does not use the field of view, the aspect and the planes in space. " +
                                   "In space, the game uses the lens of its space camera. The Shot mode of the editor " +
                                   "does the same.";

    /// <summary>
    /// The notes of an element of a space script: <see cref="StandInNote"/> for an entity that the game makes no
    /// object of in space, and <see cref="LensNote"/> for a CAMERA and a START_CAMERA_PROP_ANIM event. They are info,
    /// not problems, so the save gate does not give them. Empty for another element. The caller checks that the script
    /// is of the kind space (see <see cref="ThnTemplates.KindOf"/>).
    /// </summary>
    /// <param name="kind">The kind of the element.</param>
    /// <param name="type">The THN name of the type of the element, or null.</param>
    public static IReadOnlyList<string> NotesOf(ThnElementKind kind, string? type) => kind switch
    {
        ThnElementKind.Entity when type == CameraType => [LensNote],
        ThnElementKind.Entity when IsStandIn(type) => [StandInNote],
        ThnElementKind.Event when type == CameraAnimType => [LensNote],
        _ => [],
    };

    /// <summary>True for an entity type that the game makes no object of in space: COMPOUND, DEFORMABLE, LIGHT, PSYS
    /// and SOUND. In a space script, such an entity gets <see cref="StandInNote"/>.</summary>
    /// <param name="type">The THN name of the type of the entity, or null.</param>
    public static bool IsStandIn(string? type) => type != null && StandInTypes.Contains(type);

    /// <summary>True for the record of the lens values of an element: <c>cameraprops</c> of an entity and
    /// <c>props.cameraprops</c> of an event. In a space script, the Inspector shows it in the closed section
    /// "Advanced" with <see cref="LensNote"/>.</summary>
    /// <param name="kind">The kind of the element.</param>
    /// <param name="path">The path of the record in the element.</param>
    public static bool IsLensRecord(ThnElementKind kind, string path) => kind switch
    {
        ThnElementKind.Entity => path == EntityLensRecord,
        ThnElementKind.Event => path == EventLensRecord,
        _ => false,
    };

    /// <summary>
    /// The problems of a script that plays in space, each about the whole script.
    /// </summary>
    /// <param name="path">The install path of the script, for the source, the place and the name in the texts.</param>
    /// <param name="script">The script.</param>
    /// <param name="symbols">The THN names, to read a type that the script gives as a number.</param>
    /// <param name="onlyInSpace">True when the game plays the script only in space. Only then does
    /// <see cref="StandInsRule"/> apply.</param>
    public static IReadOnlyList<Diagnostic> Check(string path, ThnScriptModel script,
        IReadOnlyDictionary<string, ThnSymbolInfo> symbols, bool onlyInSpace) =>
        Problems(PointRefs.CutsceneName(path), SpaceScriptFacts.Of(script, symbols) with { OnlyInSpace = onlyInSpace })
            .Select(p => new Diagnostic(p.Severity, path, p.Message) { Cutscene = new ThnLocation(path), Rule = p.Rule })
            .ToList();

    /// <summary>
    /// The problems of the facts of a script that plays in space. This is the one source of the texts: the cutscene
    /// gives them about the whole script (see <see cref="Check"/>), and the mission checks give them on each
    /// <c>Act_CallThorn</c> line that names the script. The layer of the script does not change them.
    /// </summary>
    /// <param name="name">The name of the cutscene in the texts: the file name without the extension.</param>
    /// <param name="facts">The facts of the script.</param>
    internal static IReadOnlyList<SpaceScriptProblem> Problems(string name, SpaceScriptFacts facts)
    {
        var problems = new List<SpaceScriptProblem>();
        if (facts.Monitors == 0 || facts.Cameras == 0 || !facts.StartCut)
        {
            problems.Add(new SpaceScriptProblem(NoViewRule, SeverityOf(NoViewRule),
                $"Cutscene '{name}' plays in space, but it has no MONITOR, no CAMERA or no cut at 0 s. In space, the " +
                "game shows the view of the MONITOR, and a SET_CAMERA moves the MONITOR to a camera. Without them, the " +
                "retail games show an undefined view, and OpenLancer can stop the cutscene. Add a MONITOR, a CAMERA " +
                "and a SET_CAMERA at 0 s."));
        }
        if (facts.Monitors > 1)
        {
            var last = facts.LastMonitor ?? "";
            problems.Add(new SpaceScriptProblem(MonitorsRule, SeverityOf(MonitorsRule),
                $"Cutscene '{name}' plays in space and has {facts.Monitors} MONITOR entities. The retail games use only " +
                $"the last one, '{last}'. OpenLancer uses another one, so F5 shows another view. Remove the other " +
                $"monitors, or move their cuts to '{last}'."));
        }
        if (facts.OnlyInSpace && facts.NotMadeInSpace.Count > 0)
        {
            problems.Add(new SpaceScriptProblem(StandInsRule, SeverityOf(StandInsRule),
                $"Cutscene '{name}' plays only in space and has {Join(facts.NotMadeInSpace)} entities. The retail " +
                "games and OpenLancer make no SOUND, PSYS or DEFORMABLE object of a space cutscene. So the game does " +
                "not show or play these entities. Play a voice line with a mission comm line."));
        }
        return problems;
    }

    /// <summary>
    /// The shortest wait in whole seconds of a trigger that ends the camera of a space cutscene after its shot: the
    /// length of the script times 1.15, rounded up. The view comes back by itself at the end of the script, and an
    /// earlier end of the camera cuts the shot. The clock of a cutscene runs slower than real time at a high frame
    /// rate, so the factor gives a margin. It is a rule of thumb, not a limit.
    /// </summary>
    /// <param name="duration">The length of the script in seconds.</param>
    internal static double RevertWait(float duration) => Math.Ceiling(Math.Round(duration * 1.15, 4));

    /// <summary>The severity of a rule of the script checks: <see cref="NoViewRule"/> is an error, the others are
    /// warnings.</summary>
    internal static DiagnosticSeverity SeverityOf(string rule) =>
        rule == NoViewRule ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;

    /// <summary>The entity types of a script that the retail games do not make in space, in the order of the
    /// texts.</summary>
    internal static IReadOnlyList<string> NotMadeInSpaceOf(IReadOnlySet<string> types) =>
        NotMadeInSpace.Where(types.Contains).ToList();

    /// <summary>
    /// The parts of a script that give the view in space (rule <see cref="NoViewRule"/>). The completeness of a space
    /// cutscene reads the same parts (see <see cref="CutsceneCompleteness"/>).
    /// </summary>
    /// <param name="symbols">The THN names, to read a type that the script gives as a number.</param>
    internal static SpaceView ViewOf(ThnScriptModel script, IReadOnlyDictionary<string, ThnSymbolInfo> symbols)
    {
        var entities = script.Entities
            .Select(e => (Entity: e, Type: ThnSchema.TypeOf(ThnElementKind.Entity, e.Table, symbols))).ToList();
        var monitors = entities.Where(e => e.Type == MonitorType).Select(e => e.Entity).ToList();
        var cameras = entities.Count(e => e.Type == CameraType);
        var cuts = script.Events.Where(e => ThnSchema.TypeOf(ThnElementKind.Event, e.Table, symbols) == CutType).ToList();
        var cutAtStart = cuts.Any(c => c.Table.List is [ThnNumber { Value: <= 0 }, ..]);
        var loaderCut = cuts.Count == 0 && monitors.Count == 1 && cameras == 1;
        return new SpaceView(monitors, cameras, cutAtStart || loaderCut,
            entities.Select(e => e.Type).OfType<string>().ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>The words joined with ", " and a last "and", for example "SOUND and PSYS".</summary>
    private static string Join(IReadOnlyList<string> words) =>
        words.Count == 1 ? words[0] : string.Join(", ", words.Take(words.Count - 1)) + " and " + words[^1];
}

/// <summary>The parts of a script that give the view in space (see <see cref="SpaceCutsceneChecks.ViewOf"/>).</summary>
/// <param name="Monitors">The MONITOR entities, in the order of the script.</param>
/// <param name="Cameras">The number of CAMERA entities.</param>
/// <param name="StartCut">True when a SET_CAMERA starts at 0 s, or when the THN loader of the game adds that cut: the
/// script has exactly one MONITOR, one CAMERA and no SET_CAMERA.</param>
/// <param name="Types">The types of the entities.</param>
internal sealed record SpaceView(IReadOnlyList<ThnElement> Monitors, int Cameras, bool StartCut, IReadOnlySet<string> Types)
{
    /// <summary>True when the script has a MONITOR and a CAMERA.</summary>
    public bool HasMonitorAndCamera => Monitors.Count > 0 && Cameras > 0;
}

/// <summary>A problem of the script checks of a space cutscene (see <see cref="SpaceCutsceneChecks.Problems"/>).</summary>
/// <param name="Rule">The rule, for example <see cref="SpaceCutsceneChecks.NoViewRule"/>.</param>
/// <param name="Severity">The severity of the rule.</param>
/// <param name="Message">The text: what is wrong, what the games do, and the fix.</param>
internal readonly record struct SpaceScriptProblem(string Rule, DiagnosticSeverity Severity, string Message);

/// <summary>
/// The plain facts of a cutscene script that a mission line can play in space (section D of the space cutscene
/// design). The UI thread makes them from W, and the worker of the mission checks reads only them (see
/// <see cref="Missions.MissionWorld.CutsceneOf"/>). Two facts compare by value, so the mission world stays the same
/// when an edit of the script does not change them.
/// </summary>
internal sealed record SpaceScriptFacts
{
    /// <summary>The number of MONITOR entities.</summary>
    public int Monitors { get; init; }

    /// <summary>The name of the last MONITOR, which the retail games use, or null without a MONITOR.</summary>
    public string? LastMonitor { get; init; }

    /// <summary>The number of CAMERA entities.</summary>
    public int Cameras { get; init; }

    /// <summary>True when a SET_CAMERA starts at 0 s, or when the THN loader of the game adds that cut: the script has
    /// exactly one MONITOR, one CAMERA and no SET_CAMERA.</summary>
    public bool StartCut { get; init; }

    /// <summary>The entity types of the script that the retail games do not make in space: SOUND, PSYS and
    /// DEFORMABLE, in that order.</summary>
    public IReadOnlyList<string> NotMadeInSpace { get; init; } = [];

    /// <summary>True when an entity has the user property <c>main_object</c>, so it follows the anchor of the
    /// line.</summary>
    public bool MainObject { get; init; }

    /// <summary>The length of the script in seconds.</summary>
    public float Duration { get; init; }

    /// <summary>True when an entity has a template (<c>template_name</c>). In space, the game makes no object of a
    /// template. Only a room does.</summary>
    public bool RoomTemplates { get; init; }

    /// <summary>True when the game plays the script only in space: each INI line that names it is an
    /// <c>Act_CallThorn</c> line (see <see cref="ThnReferences.OnlyInSpace(IEnumerable{ThnReference})"/>).</summary>
    public bool OnlyInSpace { get; init; }

    /// <summary>True when the active mod adds or changes the script in W: a new script, a whole file, a patch or an
    /// unsaved edit. False for a script of the base game or of a lower mod. The mission checks give the script problems
    /// only for a script of the active mod.</summary>
    public bool OwnLayer { get; init; }

    /// <summary>The facts of the parts of a script, without <see cref="OnlyInSpace"/> and
    /// <see cref="OwnLayer"/>.</summary>
    /// <param name="symbols">The THN names, to read a type that the script gives as a number.</param>
    public static SpaceScriptFacts Of(ThnScriptModel script, IReadOnlyDictionary<string, ThnSymbolInfo> symbols)
    {
        var view = SpaceCutsceneChecks.ViewOf(script, symbols);
        return new SpaceScriptFacts
        {
            Monitors = view.Monitors.Count,
            LastMonitor = view.Monitors.Count > 0 ? ThnScriptModel.NameOf(view.Monitors[^1].Table) ?? "" : null,
            Cameras = view.Cameras,
            StartCut = view.StartCut,
            NotMadeInSpace = SpaceCutsceneChecks.NotMadeInSpaceOf(view.Types),
            MainObject = ThnTemplates.HasMainObject(script),
            Duration = script.Duration,
            RoomTemplates = script.Entities.Any(e => e.Table["template_name"] is ThnText { Value.Length: > 0 }),
        };
    }

    public bool Equals(SpaceScriptFacts? other) =>
        other is not null && (ReferenceEquals(this, other) ||
                              Monitors == other.Monitors && LastMonitor == other.LastMonitor &&
                              Cameras == other.Cameras && StartCut == other.StartCut &&
                              NotMadeInSpace.SequenceEqual(other.NotMadeInSpace) && MainObject == other.MainObject &&
                              Duration.Equals(other.Duration) && RoomTemplates == other.RoomTemplates &&
                              OnlyInSpace == other.OnlyInSpace && OwnLayer == other.OwnLayer);

    public override int GetHashCode() =>
        HashCode.Combine(Monitors, LastMonitor, Cameras, StartCut, MainObject, Duration, OnlyInSpace, OwnLayer);
}
