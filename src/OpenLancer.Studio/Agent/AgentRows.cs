using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>A step of a completeness report (tools <c>get_base</c> and <c>get_cutscene</c>).</summary>
/// <param name="Name">The name of the step. The name of an optional step ends with "(optional)".</param>
/// <param name="Detail">What is missing, for example the message of the first problem of the step, or null.</param>
/// <param name="GoTo">The reference of the item of the step, or null.</param>
internal sealed record CompletenessStepRow(string Name, CompletenessState State, string Reason, string? Detail,
    string? GoTo, bool IsError)
{
    /// <summary>The agent tool that makes a missing step, or null (see <see cref="CompletenessStep.Fix"/>).</summary>
    public string? Fix { get; init; }
}

/// <summary>A completeness report: the steps and the count of the steps that count as done (tools <c>get_base</c> and
/// <c>get_cutscene</c>).</summary>
internal sealed record CompletenessStepsView(int Done, int Total, IReadOnlyList<CompletenessStepRow> Steps);

/// <summary>Where a section or an entry comes from, for a row of a result.</summary>
/// <param name="Layer">The layer of the edit view that gives the item: the base data, a lower mod or the active
/// mod.</param>
/// <param name="Mod">The mod of the layer <see cref="ValueOrigin.LowerMod"/> or <see cref="ValueOrigin.ActiveMod"/>,
/// else null.</param>
/// <param name="Unsaved">True when the item has an edit that the session did not save.</param>
internal sealed record ItemOrigin(ValueOrigin Layer, string? Mod, bool Unsaved);

/// <summary>The helpers that the query tools share: values of lines, origins of sections and problems.</summary>
internal static class AgentRows
{
    /// <summary>The value of an INI value as JSON: a number when the text is a finite number, else the text.</summary>
    public static JsonNode Value(ValueBase value) => Value(value.ToString().Trim());

    /// <summary>The value of a text as JSON: a whole number or a number when the text is one, else the text.</summary>
    public static JsonNode Value(string text)
    {
        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole))
            return JsonValue.Create(whole);
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
            double.IsFinite(number) && text.Any(char.IsDigit))
            return JsonValue.Create(number);
        return JsonValue.Create(text);
    }

    /// <summary>The three numbers of a vector, as the results give a position.</summary>
    public static float[] Vector(Vector3 value) => [value.X, value.Y, value.Z];

    /// <summary>The Inspector angles of a rotation in degrees, as <c>cutscene_add_entity</c> and <c>set_fields</c> take
    /// them. Each angle is rounded to 0.001 degrees, so that the float error of the math does not show, and -0 is
    /// 0.</summary>
    public static float[] Degrees(Quaternion rotation)
    {
        var degrees = ThnFieldEdit.Degrees(Matrix4x4.CreateFromQuaternion(rotation));
        return [Round(degrees.X), Round(degrees.Y), Round(degrees.Z)];

        static float Round(float angle)
        {
            var rounded = MathF.Round(angle, 3);
            return rounded == 0 ? 0 : rounded;
        }
    }

    /// <summary>The values of a line as a JSON array.</summary>
    public static JsonArray Values(IReadOnlyList<ValueBase> values) => new(values.Select(v => (JsonNode?)Value(v)).ToArray());

    /// <summary>The numbers of the last line of a key, or null when the section has no such line or a value is not a
    /// finite number. JSON has no value for NaN or an infinity, and the parser reads <c>nan</c> and <c>1e39</c> as
    /// such values.</summary>
    public static float[]? Numbers(SectionView view, string key)
    {
        if (view.Lines(key).LastOrDefault() is not { Values.Count: > 0 } line)
            return null;
        var numbers = new float[line.Values.Count];
        for (var i = 0; i < numbers.Length; i++)
        {
            if (!float.TryParse(line.Values[i].ToString().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out numbers[i]) || !float.IsFinite(numbers[i]))
                return null;
        }
        return numbers;
    }

    /// <summary>
    /// Where a section comes from: the active mod when it adds or changes the section, else the layer of its key line,
    /// and if the session has an edit of the section that it did not save.
    /// </summary>
    /// <param name="keyName">The name of the key line, for example <c>nickname</c>.</param>
    public static ItemOrigin OriginOf(EditSession session, SectionRef section, SectionView view, string keyName)
    {
        var unsaved = session.IsUnsaved(section);
        if (view.IsChanged && session.ActiveMod is { } active)
            return new ItemOrigin(ValueOrigin.ActiveMod, active.Id, unsaved);
        var (origin, mod) = session.Origin(section, keyName);
        return new ItemOrigin(origin, mod, unsaved);
    }

    /// <summary>A diagnostic of a check as a problem of a result, with the reference of its section, or of its place in a
    /// cutscene (see <see cref="CutsceneQueries.RefOf"/>). The reference takes the letter case of the file in the
    /// session. An error of a cutscene gets the note of the Problems section of the Cutscene page (see
    /// <see cref="NoteOf"/>).</summary>
    public static Problem ProblemOf(EditSession session, Diagnostic diagnostic) =>
        Problem.From(diagnostic, diagnostic.Target is { } target
            ? ItemRefs.Canonical(session, session.OpenedDocument(target.Path) is { } document ? target with { Path = document.Path } : target)
            : diagnostic.Cutscene is { } place ? CutsceneQueries.RefOf(session, place)
            : null) with { Note = NoteOf(session, diagnostic) };

    /// <summary>
    /// The view of a completeness report. The item of a step is a section, which gives its canonical reference, or a
    /// place in a cutscene (see <see cref="CutsceneQueries.RefOf"/>). A step of a cutscene gives the agent tool of its
    /// fix.
    /// </summary>
    public static CompletenessStepsView StepsOf(EditSession session, CompletenessReport report) =>
        new(report.Done, report.Total, report.Steps.Select(step => new CompletenessStepRow(step.Name, step.State,
            step.Reason, step.Detail, step.GoTo switch
            {
                SectionRef section => ItemRefs.Canonical(session, section),
                ThnLocation place => CutsceneQueries.RefOf(session, place),
                _ => null,
            }, step.IsError) { Fix = step.Fix }).ToList());

    /// <summary>A problem that a call corrected, as a fixed problem of a result (see <see cref="ProblemOf"/>). It has no
    /// note, because the note tells how to correct a problem that stays.</summary>
    public static Problem FixedProblemOf(EditSession session, Diagnostic diagnostic) =>
        ProblemOf(session, diagnostic) with { Note = null };

    /// <summary>The note of an error of a cutscene, as the Problems section of the Cutscene page shows it, or null. Only
    /// a cutscene that the active mod does not change has a note (see
    /// <see cref="EditSession.CutsceneProblemsNote"/>).</summary>
    public static string? NoteOf(EditSession session, Diagnostic diagnostic) =>
        diagnostic is { Severity: DiagnosticSeverity.Error, Target: null, Cutscene: { } place }
            ? session.CutsceneProblemsNote(place.Path)
            : null;

    /// <summary>The diagnostics of the field checks and the list checks of a section, each with a target. A
    /// <c>[system]</c> or a <c>[Base]</c> of <c>universe.ini</c> also gets the problems of the universe checks (see
    /// <see cref="UniverseChecks"/>). An object with a <c>goto</c> line and a <c>[locked_gates]</c> section also get
    /// the problems of the jump connection checks (see <see cref="ConnectionChecks"/>). A trade lane ring and a lane
    /// zone also get the problems of the trade lane checks (see <see cref="LaneChecks"/>). A <c>[Base]</c>, a section
    /// of a base file or of <c>mBases.ini</c>, and an object that docks with a base of another system also get the
    /// problems of the base checks (see <see cref="BaseChecks"/>). A <c>[Nebula]</c>, an <c>[Asteroids]</c> and a
    /// section of their files also get the problems of the volume checks (see <see cref="VolumeChecks"/>). A section of
    /// a base scene file also gets the problems of the base scene checks that name it (see
    /// <see cref="BaseSceneChecks"/>).</summary>
    public static IReadOnlyList<Diagnostic> DiagnosticsOf(EditSession session, SectionRef section) =>
        session.Check(section).Concat(session.Lists.Problems(section).Select(p => p.Diagnostic))
            .Concat(UniverseChecks.Check(session, section))
            .Concat(ConnectionChecks.Check(session, section))
            .Concat(LaneChecks.Check(session, section))
            .Concat(BaseChecks.Check(session, section))
            .Concat(VolumeChecks.Check(session, section, onlyActiveMod: false))
            .Concat(BaseSceneChecks.Check(session, section))
            .Select(d => d with { Target = d.Target ?? section }).ToList();

    /// <summary>
    /// The other sections whose problems of <see cref="DiagnosticsOf"/> read a section, by the rules of the checks
    /// (#97). Examples are the partner of a jump object, the <c>[system]</c> that a jump object leads to, the jump
    /// objects that a gate lock names, the <c>[Base]</c> of a dock object, the other rings of a trade lane, the file
    /// sections of a nebula whose hole a zone is and the other sections of a base scene file. So a change of a section
    /// can change their problems too.
    /// </summary>
    public static IEnumerable<SectionRef> LinkedOf(EditSession session, SectionRef section) =>
        ConnectionChecks.Linked(session, section)
            .Concat(UniverseChecks.Linked(session, section))
            .Concat(LaneChecks.Linked(session, section))
            .Concat(BaseChecks.Linked(session, section))
            .Concat(VolumeChecks.Linked(session, section))
            .Concat(BaseSceneChecks.Linked(session, section))
            .Where(s => !s.Equals(section))
            .Distinct();

    /// <summary>The problems of the field checks and the list checks of a section.</summary>
    public static IReadOnlyList<Problem> ProblemsOf(EditSession session, SectionRef section) =>
        DiagnosticsOf(session, section).Select(d => ProblemOf(session, d)).ToList();

    /// <summary>The problems of an item of <c>check</c> and <c>get_item</c> (see <see cref="ProblemsOf"/>). A base scene
    /// is a whole file, so its reference gives the problems of each section of the file.</summary>
    public static IReadOnlyList<Problem> ItemProblemsOf(EditSession session, ItemReference reference) =>
        ItemRefs.BaseSceneFileOf(session, reference) is { } scene
            ? session.Sections(scene).SelectMany(s => ProblemsOf(session, s)).ToList()
            : ProblemsOf(session, ItemRefs.ResolveSection(session, reference));

    /// <summary>True when a problem shows: each problem, or without <paramref name="baseGame"/> each problem whose origin
    /// is not the base game (decision D519).</summary>
    public static bool Shows(Problem problem, bool baseGame) => baseGame || problem.Origin != OriginKind.BaseGame;
}
