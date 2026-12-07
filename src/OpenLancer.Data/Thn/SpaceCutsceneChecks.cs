using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing.Scene;

namespace OpenLancer.Data.Thn;

/// <summary>
/// The script checks of a cutscene that plays in space (section D of the space cutscene design). They are a pure
/// function of one script. In space, the game binds only two entities of the script: the last MONITOR drives the view,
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
/// entities. The retail games make none of them in space.</item>
/// </list>
/// <para>The checks count each entity of a type, as the THN loader of the game does.</para>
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

    /// <summary>
    /// The problems of a script that plays in space, each about the whole script.
    /// </summary>
    /// <param name="path">The install path of the script, for the source, the place and the name in the texts.</param>
    /// <param name="script">The script.</param>
    /// <param name="symbols">The THN names, to read a type that the script gives as a number.</param>
    /// <param name="onlyInSpace">True when the game plays the script only in space. Only then does
    /// <see cref="StandInsRule"/> apply.</param>
    public static IReadOnlyList<Diagnostic> Check(string path, ThnScriptModel script,
        IReadOnlyDictionary<string, ThnSymbolInfo> symbols, bool onlyInSpace)
    {
        var name = PointRefs.CutsceneName(path);
        var view = ViewOf(script, symbols);
        var monitors = view.Monitors;

        var problems = new List<Diagnostic>();
        if (!view.HasMonitorAndCamera || !view.StartCut)
        {
            problems.Add(Problem(DiagnosticSeverity.Error, path, NoViewRule,
                $"Cutscene '{name}' plays in space, but it has no MONITOR, no CAMERA or no cut at 0 s. In space, the " +
                "game shows the view of the MONITOR, and a SET_CAMERA moves the MONITOR to a camera. Without them, the " +
                "retail games show an undefined view, and OpenLancer can stop the cutscene. Add a MONITOR, a CAMERA " +
                "and a SET_CAMERA at 0 s."));
        }
        if (monitors.Count > 1)
        {
            var last = ThnScriptModel.NameOf(monitors[^1].Table) ?? "";
            problems.Add(Problem(DiagnosticSeverity.Warning, path, MonitorsRule,
                $"Cutscene '{name}' plays in space and has {monitors.Count} MONITOR entities. The retail games use only " +
                $"the last one, '{last}'. OpenLancer uses another one, so F5 shows another view. Remove the other " +
                $"monitors, or move their cuts to '{last}'."));
        }
        var notMade = NotMadeInSpace.Where(view.Types.Contains).ToList();
        if (onlyInSpace && notMade.Count > 0)
        {
            problems.Add(Problem(DiagnosticSeverity.Warning, path, StandInsRule,
                $"Cutscene '{name}' plays only in space and has {Join(notMade)} entities. The retail games make no " +
                "SOUND, PSYS or DEFORMABLE object of a space cutscene. OpenLancer still makes them, so F5 differs from " +
                "the retail games. Play a voice line with a mission comm line."));
        }
        return problems;
    }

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

    private static Diagnostic Problem(DiagnosticSeverity severity, string path, string rule, string message) =>
        new(severity, path, message) { Cutscene = new ThnLocation(path), Rule = rule };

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
