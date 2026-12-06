using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>A character of a base scene (tool <c>get_item</c>).</summary>
/// <param name="Ref">The reference of the <c>[Char]</c>.</param>
/// <param name="NpcRef">The reference of the <c>[NPC]</c> of <c>specific_npc.ini</c> that the character shows, or
/// null.</param>
/// <param name="Costume">The costume of that <c>[NPC]</c>, or null.</param>
/// <param name="Name">The text of the name of that <c>[NPC]</c>, or an empty text.</param>
/// <param name="Fidget">The <c>thn:</c> reference of the cutscene that the character plays while it waits, or
/// null.</param>
internal sealed record BaseSceneCharacterRow(string Ref, string? Actor, string? Npc, string? NpcRef, string? Costume,
    string Name, string? Spot, string? Fidget);

/// <summary>A base scene (tool <c>get_item</c> with a <c>list:base_scene/</c> reference).</summary>
/// <param name="Ref">The <c>list:base_scene/</c> reference.</param>
/// <param name="File">The install path of the base scene file.</param>
/// <param name="Encounter">The reference of the <c>[CharacterEncounter]</c>. <c>set_fields</c> changes its fields
/// with it or with <see cref="Ref"/>.</param>
internal sealed record BaseSceneItemView(string Ref, string File, string Encounter, ItemOrigin Origin)
{
    /// <summary>The base of the scene, or null.</summary>
    public string? Base { get; init; }

    /// <summary>The room of the scene, or null.</summary>
    public string? Room { get; init; }

    /// <summary>The <c>thn:</c> reference of the room cutscene that the scene plays, or null.</summary>
    public string? Cutscene { get; init; }

    /// <summary>True when the scene plays when the player enters the room.</summary>
    public bool Autoplay { get; init; }

    /// <summary>The spots of the reserve, in order.</summary>
    public IReadOnlyList<string> Spots { get; init; } = [];

    /// <summary>The spots of the room, or null when the game has no such room.</summary>
    public IReadOnlyList<string>? RoomSpots { get; init; }

    public IReadOnlyList<BaseSceneCharacterRow> Characters { get; init; } = [];

    /// <summary>The mission lines that add, remove or wait for the scene.</summary>
    public IReadOnlyList<MissionReferenceView> MissionLines { get; init; } = [];

    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>
/// The agent tools of the base scenes of the active mod (sections C.11, E.2 and E.3 of the dialogue design):
/// <c>base_scene_create</c>, and the view of a base scene for <c>get_item</c>.
/// </summary>
internal static class BaseSceneTools
{
    /// <summary>The members of a row of the argument <c>characters</c>.</summary>
    private static readonly IReadOnlyList<ToolParam> CharacterRow =
    [
        new TextParam("actor", true, null, null, BaseSceneChecks.ActorLength),
        new TextParam("costume", false, null, null),
        new TextParam("npc", false, null, null),
        new TextParam("spot", false, null, null),
        new TextParam("fidget", false, null, null),
    ];

    /// <summary>The arguments of <c>base_scene_create</c>.</summary>
    public static readonly ToolInput CreateInput = EditTools.Input(false,
        new TextParam("name", true, null, null, pattern: BaseScenePlans.NameForm),
        new TextParam("base", true, null, null),
        new TextParam("room", true, null, null),
        new TextParam("cutscene", true, null, null),
        new RowsParam("characters", false, CharacterRow),
        new TextListParam("spots", false),
        new FlagParam("autoplay", true),
        new TextParam("add_to", false, null, null),
        new FlagParam("repeatable"));

    /// <summary>The error kind of each refusal of <see cref="BaseScenePlans.Create"/>, by its detail code. The refusal
    /// names its argument in <see cref="BaseScenePlan.RefusedPart"/>.</summary>
    private static readonly Dictionary<string, EditErrorKind> CreateRefusals = new()
    {
        [MissionErrors.NameInvalid] = EditErrorKind.InvalidValue,
        [MissionErrors.PathInUse] = EditErrorKind.NameTaken,
        [MissionErrors.NameTaken] = EditErrorKind.NameTaken,
        [MissionErrors.FieldValue] = EditErrorKind.InvalidArgument,
        [BaseScenePlans.BaseNotFound] = EditErrorKind.NotFound,
        [BaseScenePlans.RoomNotFound] = EditErrorKind.NotFound,
        [BaseScenePlans.SpotNotFound] = EditErrorKind.NotFound,
        [BaseScenePlans.TooFewSpots] = EditErrorKind.InvalidArgument,
        [BaseScenePlans.SpaceCutscene] = EditErrorKind.Refused,
        [BaseScenePlans.CutsceneNotFound] = EditErrorKind.NotFound,
        [BaseScenePlans.ActorNotFound] = EditErrorKind.NotFound,
        [BaseScenePlans.ActorRepeated] = EditErrorKind.InvalidArgument,
        [BaseScenePlans.PathTooLong] = EditErrorKind.InvalidValue,
        [BaseScenePlans.NameTooLong] = EditErrorKind.InvalidValue,
        [BaseScenePlans.NpcNotFound] = EditErrorKind.NotFound,
        [BaseScenePlans.CostumeNotFound] = EditErrorKind.NotFound,
        [BaseScenePlans.CostumeAndNpc] = EditErrorKind.InvalidArgument,
    };

    /// <summary>
    /// Makes a base scene of the active mod (see <see cref="BaseScenePlans.Create"/>): its file, an <c>[NPC]</c> of
    /// <c>specific_npc.ini</c> for each character with a costume, and with <c>add_to</c> an <c>Act_AddRTC</c> line. The
    /// call is one Undo step. The result gives the <c>list:base_scene/</c> reference first in its adds.
    /// </summary>
    /// <remarks>The <c>Act_AddRTC</c> line goes through the mission commands, as the line of <c>mission_add_action</c>.
    /// So it runs in strict mode, and the result gives its inverse and the version of the script. The call does not set
    /// <see cref="BaseSceneSpec.AddTo"/>, because the plan command has no strict mode and no inverse.</remarks>
    public static ToolStep Create(ToolCall call)
    {
        var args = call.Args;
        var rows = args.Rows("characters") ?? [];
        var spots = args.Texts("spots") ?? [];
        EditTools.RequireItemLimit(call, rows.Count, "limit_base_scene", "characters");
        EditTools.RequireItemLimit(call, spots.Count, "limit_base_scene", "spots");
        // The references are read before the session part, so a reference that is not valid changes nothing.
        var addTo = args.Text("add_to") is { } trigger ? MissionEditTools.TriggerOf(trigger, "add_to") : null;
        var baseName = BaseOf(args.Text("base")!);
        var cutscene = Reference(args.Text("cutscene")!, "cutscene");
        var fidgets = rows.Select((row, i) => row.Text("fidget") is { } fidget
            ? Reference(fidget, $"characters[{i}].fidget")
            : null).ToList();
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var spec = new BaseSceneSpec(args.Text("name")!, baseName, args.Text("room")!,
                Cutscene(session, cutscene, "cutscene"))
            {
                Characters = rows.Select((row, i) => new BaseSceneCharacter(row.Text("actor")!)
                {
                    Costume = row.Text("costume"),
                    Npc = row.Text("npc"),
                    Spot = row.Text("spot"),
                    Fidget = fidgets[i] is { } fidget ? Cutscene(session, fidget, $"characters[{i}].fidget") : null,
                }).ToList(),
                Spots = spots,
                Autoplay = args.Flag("autoplay"),
                // The tool adds the line itself below. So the plan gets no trigger, and it gets repeatable only to
                // refuse it without a trigger.
                Repeatable = addTo == null && args.Flag("repeatable"),
            };
            var plan = BaseScenePlans.Create(session, spec);
            if (plan.Value is { } value)
                scope.Report(new EditResult(EditStatus.Applied) { Adds = [ItemRefs.OfBaseScene(value)] });
            UniverseTools.Run(scope, plan,
                error => (CreateRefusals.GetValueOrDefault(error.Detail ?? "", error.Kind), plan.RefusedPart));
            if (addTo != null)
            {
                scope.RunMission(new MissionBatch("", [BaseScenePlans.AddLine(addTo, plan.Value!, args.Flag("repeatable"))]),
                    _ => "add_to");
            }
        });
    }

    /// <summary>The view of a base scene file for <c>get_item</c>: the base, the room, the cutscene, the characters,
    /// the spots, the mission lines that name the scene and the problems of the file.</summary>
    /// <param name="path">The install path of a base scene file of W.</param>
    public static BaseSceneItemView View(ToolCall call, string path)
    {
        var session = call.Session;
        var scene = BaseSceneViews.Of(session, path)!;
        var reference = RefOf(session, scene.File);
        var (layer, mod, unsaved) = session.FileOrigin(scene.File);
        string Ref(SectionRef section) => ItemRefs.Canonical(session, section);
        return new BaseSceneItemView(reference, scene.File, Ref(scene.Encounter), new ItemOrigin(layer, mod, unsaved))
        {
            Base = scene.Base,
            Room = scene.Room,
            Cutscene = scene.Cutscene is { } cutscene ? CutsceneQueries.Ref(cutscene) : null,
            Autoplay = scene.Autoplay,
            Spots = scene.Reserve,
            RoomSpots = scene.RoomSpots,
            Characters = scene.Characters.Select(c => new BaseSceneCharacterRow(Ref(c.Section), c.Actor, c.Npc,
                c.NpcSection is { } npc ? Ref(npc) : null, c.Costume,
                c.NpcSection is { } named ? call.Texts.TextOf(named, "individual_name") : "", c.Spot,
                c.Fidget is { } fidget ? CutsceneQueries.Ref(fidget) : null)).ToList(),
            MissionLines = session.Missions.Queries.FindReferences(reference),
            Problems = AgentRows.ItemProblemsOf(session, ItemRefs.Parse(reference)),
        };
    }

    /// <summary>The <c>list:base_scene/</c> reference of a base scene file, with the value as the list of the base
    /// scenes spells it.</summary>
    /// <param name="file">The install path of a base scene file.</param>
    internal static string RefOf(EditSession session, string file)
    {
        var value = ContentPaths.DataValue(file)!;
        return ItemRefs.OfBaseScene(session.Lists.List(ItemRefs.BaseSceneList)?.Find(value)?.Value ?? value);
    }

    /// <summary>The nickname of the base of an argument: a nickname, or the name of a <c>base:</c> reference. The plan
    /// refuses a base that the game does not have.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a reference of another
    /// kind.</exception>
    private static string BaseOf(string text) => EditTools.At("base", () =>
    {
        // No nickname holds a ':' (section 5.6 of the MCP1 design), so a text with one is a reference.
        if (!text.Contains(':'))
            return text.Trim();
        var reference = ItemRefs.Parse(text);
        return reference.Kind == ItemRefKind.Base
            ? reference.Name
            : throw ToolInput.Bad("base", AgentTexts.Error("base_ref", ("name", "base"), ("ref", text)));
    });

    /// <summary>The parts of a reference of an argument.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a text that is not a reference,
    /// with the argument.</exception>
    private static ItemReference Reference(string text, string field) => EditTools.At(field, () => ItemRefs.Parse(text));

    /// <summary>The install path of the cutscene of a <c>thn:</c> reference.</summary>
    /// <exception cref="EditException">The errors of <see cref="ItemRefs.ResolveCutscene"/>, with the argument.</exception>
    private static string Cutscene(EditSession session, ItemReference reference, string field) =>
        EditTools.At(field, () => ItemRefs.ResolveCutscene(session, reference));
}
