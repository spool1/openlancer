using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Prefabs;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>The result of <c>mission_add_space_cutscene</c>: the result of the edit with the inverse of its mission
/// commands, and the condition of the trigger that ends the camera. A step of <c>edit_batch</c> gives the result of the
/// edit only.</summary>
internal sealed record SpaceCutsceneLinkResult : EditToolResult
{
    public SpaceCutsceneLinkResult(EditToolResult result) : base(result)
    {
    }

    /// <summary>The condition of the trigger that ends the camera, as the tool wrote it.</summary>
    public required LineSpec Ends { get; init; }
}

/// <summary>
/// The tool <c>mission_add_space_cutscene</c> (section E.6 of the space cutscene design). It places the built-in prefab
/// "Play space cutscene with lines" and adds the start line to the trigger <c>after</c>, in one request. So the call is
/// one Undo step in strict mode. The tool checks the script of the cutscene first: a script without a view in space
/// and a path that a mission line cannot hold give a refusal before the edit.
/// </summary>
/// <remarks>Without comm lines, the instance removes its members <c>lines</c> and <c>dialog</c>. A removed member is
/// an override of the instance, so the editor shows it with Revert (UI rule 7). The prefab "Play space cutscene" has
/// no system, start and anchor pose fields, and the editor refuses a hand edit of the lines of a member.</remarks>
internal static partial class MissionEditTools
{
    /// <summary>The detail code of a space cutscene without a MONITOR, a CAMERA or a cut at 0 s.</summary>
    public const string NoMonitor = "NoMonitor";

    /// <summary>The rule of the warning about a cutscene with room templates, which the game does not make in
    /// space.</summary>
    public const string RoomTemplates = "RoomTemplates";

    /// <summary>The rule of the warning about a camera that comes back when the last comm line ends.</summary>
    public const string LastLine = "LastLine";

    /// <summary>The most comm lines of one call.</summary>
    public const int MaxCutsceneLines = 20;

    /// <summary>The choices of <c>starts_when</c>.</summary>
    private static readonly string[] StartChoices = ["true", "condition"];

    /// <summary>The choices of <c>ends_when</c>.</summary>
    private static readonly string[] EndChoices = ["auto", "script_end", "last_line", "condition"];

    /// <summary>The members of the prefab that play the comm lines. A call without lines removes them.</summary>
    private static readonly string[] LineMembers = ["lines", "dialog"];

    public static ToolInput AddSpaceCutsceneInput { get; } = WithLines(
        new TextParam("script", true, null, null),
        new TextParam("cutscene", true, null, null),
        new TextParam("anchor", true, null, null),
        new TextParam("system", true, null, null),
        new TextParam("after", false, null, null),
        new TextParam("starts_when", false, StartChoices, StartChoices[0]),
        new LineParam("start_condition", false),
        new GroupParam("anchor_pose", [new PlaceParam("position", true), new PlaceParam("look_at", false)]),
        new RowsParam("lines", false,
            [new TextParam("speaker", true, null, null), new TextParam("listener", true, null, null),
                new TextParam("line", true, null, null)], minItems: 0, maxItems: MaxCutsceneLines),
        new NumberParam("lines_delay", false, 0, fallback: 1),
        new TextParam("ends_when", false, EndChoices, EndChoices[0]),
        new LineParam("end_condition", false),
        new TextParam("id", false, null, null, MissionNames.MaxName, NamePattern),
        new TextListsParam("outputs", false));

    /// <summary>
    /// The tool <c>mission_add_space_cutscene</c>: <see cref="PlacePrefabInstance"/> of "Play space cutscene with
    /// lines" with the values of the arguments, and the start line in <c>after</c>, in one mission request. The default
    /// end waits for the end of the script (see <see cref="SpaceCutsceneChecks.RevertWait"/>).
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for arguments that do not go
    /// together. <see cref="EditErrorKind.InvalidValue"/> with <see cref="CutsceneCommands.PathLength"/> for a path
    /// that a mission line cannot hold. <see cref="EditErrorKind.Refused"/> with <see cref="NoMonitor"/> for a script
    /// without a view in space. <see cref="EditErrorKind.NewErrors"/> for a comm line that is not in the voice of its
    /// speaker. Each error of <c>mission_place_prefab</c>.</exception>
    public static ToolStep AddSpaceCutscene(ToolCall call)
    {
        var args = call.Args;
        var script = EditTools.At("script", () => ScriptRef.Parse(args.Text("script")!));
        var lines = args.Node("lines")?.AsArray() ?? [];
        var endsWhen = args.Text("ends_when")!;
        var startCondition = Paired(args, "start_condition", "starts_when", StartChoices[1]);
        var endCondition = Paired(args, "end_condition", "ends_when", EndChoices[3]);
        if (lines.Count == 0 && endsWhen == EndChoices[2])
            throw ToolInput.Bad("ends_when", AgentTexts.Error("space_cutscene_last_line_no_lines"));
        if (lines.Count == 0 && args.Has("lines_delay"))
            throw ToolInput.Bad("lines_delay", AgentTexts.Error("space_cutscene_delay_no_lines"));
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var cutscene = CutsceneEditTools.Script(call, "cutscene");
            var name = PointRefs.CutsceneName(cutscene);
            var value = CutsceneValue(cutscene);
            var facts = SpaceScriptFacts.Of(session.Cutscene(cutscene)!, session.ThnSymbols);
            // The problem is a struct, so the message tells if the script has the problem.
            if (SpaceCutsceneChecks.Problems(name, facts).Where(p => p.Rule == SpaceCutsceneChecks.NoViewRule)
                    .Select(p => p.Message).FirstOrDefault() is { } noView)
                throw new EditException(new EditError(EditErrorKind.Refused, NoMonitor, noView) { Field = "cutscene" });
            var anchor = args.Text("anchor")!.Trim();
            var system = args.Text("system")!.Trim();
            var template = session.Missions.Prefab(PrefabRef.BuiltinOf(SpaceCutscenePrefabs.WithLines))!.Template!;
            var id = args.Text("id")?.Trim() ?? session.Missions.FreeInstanceId(script.Path, template);
            var warnings = new List<Problem>();
            var values = new List<PrefabFieldInput>
            {
                FieldInput(template, "file", JsonValue.Create(value), "cutscene", script.Path),
                FieldInput(template, "anchor", JsonValue.Create(anchor), "anchor", script.Path),
                FieldInput(template, "system", JsonValue.Create(system), "system", script.Path),
            };
            if (lines.Count > 0)
            {
                values.Add(FieldInput(template, "lines", lines.DeepClone(), "lines", script.Path));
                values.Add(FieldInput(template, "linesDelay", JsonValue.Create(args.Number("lines_delay")!.Value),
                    "lines_delay", script.Path));
            }
            var (endsNode, endsField) = endsWhen switch
            {
                "last_line" => (TextLine("Cnd_CommComplete", LastCommLine(lines)), "ends_when"),
                "condition" => (endCondition!, "end_condition"),
                _ => (TextLine("Cnd_Timer", Number(SpaceCutsceneChecks.RevertWait(facts.Duration))), "ends_when"),
            };
            values.Add(FieldInput(template, "endsWhen", endsNode, endsField, script.Path));
            var (endsKey, endsTexts) = MissionLineInput.LineTexts(endsNode, endsField, LinePlace.Condition);
            var ends = LineSpec.Raw(endsKey, [.. endsTexts]);
            if (startCondition != null)
                values.Add(FieldInput(template, "startsWhen", startCondition, "start_condition", script.Path));
            if (args.Group("anchor_pose") is { } pose)
            {
                var relocate = AnchorPose(session, script.Path, system, anchor, pose, cutscene, warnings);
                values.Add(FieldInput(template, "anchorPose", new JsonArray(relocate), "anchor_pose", script.Path));
            }
            var place = new PlacePrefabInstance(script, PrefabRef.BuiltinOf(SpaceCutscenePrefabs.WithLines))
            {
                Id = id,
                Values = values,
                Ports = Outputs(template, args.Node("outputs")?.AsObject(), script.Path),
                Removed = lines.Count > 0 ? [] : LineMembers,
            };
            var play = PrefabCompiler.MadeName(template.Section("play")!, id);
            List<MissionCommand> commands = [place];
            if (args.Text("after") is { } after)
            {
                var source = new TriggerRef(script.Path, NameIn(after, script.Path, "after"));
                commands.Add(StartLink(session.Missions.AnalysisOf(script.Path), source, play, LinkKind.Start));
            }
            scope.RunMission(new MissionBatch($"Place prefab {template.Name}", commands), error =>
                error.Index is > 0 ? "after" : error.Detail switch
                {
                    MissionErrors.NameInvalid or MissionErrors.NameTaken or MissionErrors.NameIdTaken => "id",
                    MissionErrors.PortNotFound => "outputs",
                    _ => "script",
                });
            if (lines.Count > 0)
            {
                RefuseLinesInOtherVoices(session, script.Path,
                    PrefabCompiler.MadeName(template.Section("dialog")!, id));
            }
            if (facts.RoomTemplates)
            {
                warnings.Add(new Problem(DiagnosticSeverity.Warning,
                    AgentTexts.Error("space_cutscene_room_templates", ("name", name))) { Rule = RoomTemplates });
            }
            if (endsWhen == EndChoices[2])
            {
                warnings.Add(new Problem(DiagnosticSeverity.Warning, AgentTexts.Error("space_cutscene_last_line",
                    ("line", ends.Texts![0]), ("seconds", Number(facts.Duration)))) { Rule = LastLine });
            }
            if (warnings.Count > 0)
            {
                scope.Report(new EditResult(EditStatus.Applied)
                {
                    Warnings = warnings.DistinctBy(w => (w.Rule, w.Message)).ToList(),
                });
            }
            finish = result => new SpaceCutsceneLinkResult(result as EditToolResult ?? new EditToolResult(result))
            {
                Ends = ends,
            };
        }, result => finish(result));
    }

    /// <summary>The condition of a pair of a choice and a condition, for example <c>ends_when</c> and
    /// <c>end_condition</c>: the condition goes with the choice <c>condition</c>, and only with it.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/>: the choice is <c>condition</c>
    /// without the condition, or the condition comes with another choice.</exception>
    private static JsonNode? Paired(ToolArgs args, string condition, string choice, string word)
    {
        var line = args.Node(condition);
        if (args.Text(choice) == word && line == null)
        {
            throw ToolInput.Bad(condition,
                AgentTexts.Error("space_cutscene_condition_missing", ("name", choice), ("condition", condition)));
        }
        if (args.Text(choice) != word && line != null)
        {
            throw ToolInput.Bad(condition,
                AgentTexts.Error("space_cutscene_condition_unused", ("name", choice), ("condition", condition)));
        }
        return line;
    }

    /// <summary>The INI value of a script in an <c>Act_CallThorn</c> line (see <see cref="ContentPaths.DataValue"/>).
    /// The value must fit the buffer of the game.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a script outside the data
    /// folder, and <see cref="EditErrorKind.InvalidValue"/> with <see cref="CutsceneCommands.PathLength"/> for a value
    /// that is too long, with the text of the mission check of a long value.</exception>
    private static string CutsceneValue(string cutscene)
    {
        var value = ContentPaths.DataValue(cutscene) ?? throw ToolInput.Bad("cutscene",
            AgentTexts.Error("space_cutscene_outside_data", ("path", cutscene)));
        var buffer = MissionSchema.Retail.Buffers["cutscenePath"];
        if (value.Length > buffer.Max)
        {
            throw new EditException(new EditError(EditErrorKind.InvalidValue, CutsceneCommands.PathLength,
                MissionChecks.BufferMessage(buffer, value)) { Field = "cutscene" });
        }
        return value;
    }

    /// <summary>The comm line of the last row of <c>lines</c>.</summary>
    private static string LastCommLine(JsonArray lines) => lines[^1]!["line"]!.GetValue<string>().Trim();

    /// <summary>
    /// The <c>Act_RelocateShip</c> line of an anchor pose: the anchor, the point of <c>position</c> and the rotation
    /// that looks at <c>look_at</c>. Without <c>look_at</c>, the anchor keeps the rotation of its start pose. So the
    /// start pose of the cutscene line is the pose at the cut, in the editor and in the game.
    /// </summary>
    /// <param name="cutscene">The install path of the cutscene. A point form of the cutscene names its entities and its
    /// anchor (see <see cref="PointRefs.Resolve"/>).</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for an anchor that is not a ship of
    /// the mission, and each error of the point forms.</exception>
    private static JsonObject AnchorPose(EditSession session, string script, string system, string anchor,
        ToolArgs pose, string cutscene, List<Problem> warnings)
    {
        var objects = new SpaceMissionObjects(session, script, system, null);
        if (anchor.Equals(SpaceUse.Player, StringComparison.OrdinalIgnoreCase))
            throw ToolInput.Bad("anchor_pose", AgentTexts.Error("space_cutscene_pose_player"));
        if (objects.Find(anchor) is not
            { Kind: SpaceMissionObjectKind.Ship or SpaceMissionObjectKind.FormationMember } ship)
            throw ToolInput.Bad("anchor_pose", AgentTexts.Error("space_cutscene_pose_ship", ("anchor", anchor)));
        var (point, pointWarnings) = EditTools.At("anchor_pose.position",
            () => PointRefs.Resolve(session, pose.Place("position")!, cutscene));
        warnings.AddRange(pointWarnings);
        var rotation = ship.Start?.Orientation ?? Quaternion.Identity;
        if (pose.Place("look_at") is { } lookAt)
        {
            var (matrix, lookWarnings) = EditTools.At("anchor_pose.look_at",
                () => PointRefs.Rotation(session, new RotationForm { LookAt = lookAt }, point, cutscene));
            warnings.AddRange(lookWarnings);
            rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));
        }
        return new JsonObject
        {
            ["key"] = "Act_RelocateShip",
            ["values"] = new JsonObject
            {
                ["ship"] = ship.Nickname,
                ["position"] = new JsonArray(point.X, point.Y, point.Z),
                ["rotation"] = new JsonArray(rotation.W, rotation.X, rotation.Y, rotation.Z),
            },
        };
    }

    /// <summary>A line with one value text, in the form of a line argument.</summary>
    private static JsonObject TextLine(string key, string text) =>
        new() { ["key"] = key, ["texts"] = new JsonArray(JsonValue.Create(text)) };

    /// <summary>
    /// Refuses the comm lines of the new conversation that are not in the voice of their speakers. Strict mode refuses
    /// them at the end of the request too, but this error names the row and tells how to find a line in the voice.
    /// </summary>
    /// <param name="dialog">The nickname of the conversation of the new instance.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.NewErrors"/> with the field of the first such
    /// row.</exception>
    private static void RefuseLinesInOtherVoices(EditSession session, string script, string dialog)
    {
        var model = session.Missions.Model(script);
        var section = model.Document.Sections.FirstOrDefault(s =>
            MissionIndex.Is(s.Type, "Dialog") && string.Equals(s.Nickname, dialog, StringComparison.OrdinalIgnoreCase));
        if (section == null)
            return;
        var errors = model.Problems.Where(p => p.Rule == "V09" &&
                                               p.Severity == DiagnosticSeverity.Error && p.Target?.Id == section.Ref.Id)
            .ToList();
        if (errors.Count == 0)
            return;
        var first = errors.MinBy(p => p.EntryIndex)!;
        var row = section.Section.Take(first.EntryIndex).Count(e => MissionIndex.Is(e.Name, "line"));
        throw new EditException(MissionErrors.NewErrorsError(errors.Count, 0,
            $"{first.Message} {AgentTexts.Error("space_cutscene_voice")}") with { Field = $"lines[{row}]" });
    }

    /// <summary>A number in the text form of a mission line.</summary>
    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
