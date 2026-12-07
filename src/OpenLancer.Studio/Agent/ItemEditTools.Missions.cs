using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Prefabs;
using OpenLancer.Data.Thn;

namespace OpenLancer.Studio.Agent;

/// <summary>An item that a generic edit tool names (see <see cref="ItemEditTools.Target"/>): a section of an INI file
/// that is not a mission file, an item of a mission file, an entity or an event of a cutscene, or a cutscene script.
/// Exactly one of the four is not null.</summary>
/// <param name="Script">The install path of a cutscene script, in the form that the session stores. Only
/// <c>rename_item</c> and <c>delete_items</c> take a script.</param>
internal sealed record ItemTarget(SectionRef? Section, MissionTarget? Mission, ThnRef? Cutscene = null,
    string? Script = null);

/// <summary>
/// An item of a mission file that a generic edit tool names (section 7.2 and the first item of section 7.4 of the MCP1
/// design).
/// </summary>
/// <param name="Kind"><see cref="ItemRefKind.Trigger"/> for a trigger section with a nickname,
/// <see cref="ItemRefKind.Section"/> for another section, or <see cref="ItemRefKind.Line"/>,
/// <see cref="ItemRefKind.Label"/> or <see cref="ItemRefKind.Instance"/>.</param>
/// <param name="Path">The mission script, the ship build file of a script, or the template of a prefab in prefab mode
/// (<c>prefab:mod:&lt;id&gt;</c>).</param>
/// <param name="Text">The reference as the call gives it, for an error.</param>
internal sealed record MissionTarget(ItemRefKind Kind, string Path, string Text)
{
    /// <summary>The section of a trigger, a section or a line, else null.</summary>
    public SectionIdentity? Section { get; init; }

    /// <summary>The row of a line.</summary>
    public int Row { get; init; }

    /// <summary>The name of a label or the id of a prefab instance, else empty.</summary>
    public string Name { get; init; } = "";

    public ItemRef Item => new(Path, Section!);

    public TriggerRef Trigger => new(Path, Section!.Key!);

    /// <summary>The item without the text of its reference, so two references of one item are equal.</summary>
    public MissionTarget Key => this with { Text = "" };
}

internal static partial class ItemEditTools
{
    /// <summary>
    /// The item of a reference argument of a generic edit tool. A section of an INI file that is not a mission file is a
    /// section. A mission item is an item of a mission script or of the ship build file of a script: a <c>trg:</c>,
    /// <c>sec:</c>, <c>line:</c>, <c>label:</c> or <c>inst:</c> reference. In prefab mode, a <c>trg:</c>,
    /// <c>sec:</c> or <c>line:</c> reference can name the template of a prefab. The mission command then finds the
    /// item and gives its error. Each tool takes some of these kinds and refuses the others with the detail
    /// <see cref="EditTools.MissionItem"/>. A <c>thn:</c> reference names an entity or an event of a cutscene (see
    /// <see cref="CutsceneTarget"/>). For <c>rename_item</c> and <c>delete_items</c>, a <c>thn:</c> reference without an
    /// element names a cutscene script (see <see cref="ScriptTarget"/>).
    /// </summary>
    /// <remarks>A section of another file under <c>DATA\MISSIONS</c>, for example a pilot file, is a section of an INI
    /// file: the tools change it with the commands of the Inspector, as the user does (section 8.1 of the MCP1 design,
    /// final finding 7 of MCP1-3). A section of the shared ship build file refuses with the detail
    /// <c>SharedBuildChange</c>, because random encounters can use its builds and only <c>mission_edit</c> asks for the
    /// confirmation. An item of a tool group that the user hides gives <c>not_available</c> (decision D725): a mission
    /// item is in the group Missions, and a cutscene item in the group Cutscenes.</remarks>
    /// <param name="field">The argument, for the error.</param>
    /// <param name="guard">The guards of an event reference, or null. Another reference refuses them.</param>
    /// <exception cref="EditException">The reference is not valid, does not resolve, or names an item that the generic
    /// tools do not change.</exception>
    internal static ItemTarget Target(ToolCall call, string text, string field, EventGuard? guard = null) =>
        EditTools.At(field, () =>
    {
        var session = call.Session;
        var reference = ItemRefs.Parse(text);
        if (guard != null && reference.Kind != ItemRefKind.CutsceneEvent)
            throw GuardRefusal(guard, text);
        if (reference.Kind == ItemRefKind.Cutscene && call.Tool is "rename_item" or "delete_items")
            return new ItemTarget(null, null, Script: ScriptTarget(call, reference, text));
        if (EditTools.IsCutscene(reference.Kind))
            return new ItemTarget(null, null, CutsceneTarget(call, reference, text, guard));
        if (!EditTools.IsMission(reference))
        {
            var section = ItemRefs.ResolveSection(session, reference);
            EditTools.RequireGroup(call, section, text);
            if (session.Missions.IsSharedBuildFile(section.Path))
                throw EditTools.WorldFileRefusal(call, section, text);
            if (!session.Missions.IsMissionFile(section.Path))
                return new ItemTarget(section, null);
            return new ItemTarget(null, new MissionTarget(KindOf(section.Id), section.Path, text) { Section = section.Id });
        }
        if (call.Host.HiddenGroups.Contains(ToolGroup.Missions))
            throw new EditException(AgentTools.GroupHidden(ToolGroup.Missions) with { Target = text });
        return new ItemTarget(null, MissionOf(call, reference, text) ?? throw KindRefusal(call, text));
    });

    /// <summary>The mission item of a mission reference, or null for a kind that no generic tool takes: a
    /// <c>msn:</c>, <c>act:</c> or <c>prefab:</c> reference.</summary>
    /// <exception cref="EditException">The section of a trigger or a line does not resolve, or is not in a mission
    /// script or the ship build file of a script.</exception>
    private static MissionTarget? MissionOf(ToolCall call, ItemReference reference, string text)
    {
        var session = call.Session;
        var kind = reference.Kind;
        if (kind is ItemRefKind.Label or ItemRefKind.Instance)
            return new MissionTarget(kind, reference.Path!, text) { Name = reference.Name };
        if (kind is not (ItemRefKind.Trigger or ItemRefKind.Section or ItemRefKind.Line))
            return null;
        if (MissionRefs.IsPrefab(reference.Path!))
        {
            var id = kind == ItemRefKind.Trigger ? new SectionIdentity("Trigger", reference.Name) : reference.Section!;
            return new MissionTarget(kind == ItemRefKind.Line ? kind : KindOf(id), reference.Path!, text)
            {
                Section = id, Row = reference.Row ?? 0,
            };
        }
        var section = ItemRefs.ResolveSection(session, reference);
        if (!session.Missions.IsMissionFile(section.Path))
        {
            throw SectionKeys.IsMissionFile(section.Path)
                ? EditTools.WorldFileRefusal(call, section, text)
                : new EditException(new EditError(EditErrorKind.InvalidArgument, ItemRefs.BadReference,
                    AgentTexts.Error("mission_line_file", ("ref", text))) { Target = text });
        }
        return new MissionTarget(kind == ItemRefKind.Line ? kind : KindOf(section.Id), section.Path, text)
        {
            Section = section.Id, Row = reference.Row ?? 0,
        };
    }

    /// <summary>The kind of the item of a section of a mission file: a trigger with a nickname, or another
    /// section.</summary>
    private static ItemRefKind KindOf(SectionIdentity id) =>
        MissionIndex.Is(id.Type, "Trigger") && id.Key != null ? ItemRefKind.Trigger : ItemRefKind.Section;

    /// <summary>The refusal of a mission reference of a kind that the tool does not take. The text tells the kinds that
    /// the tool takes and the tool for the reference.</summary>
    private static EditException KindRefusal(ToolCall call, string text, string? field = null) =>
        new(new EditError(EditErrorKind.InvalidArgument, EditTools.MissionItem, AgentTexts.Error(call.Tool switch
        {
            "set_fields" => "mission_ref_set_fields",
            "set_text" => "mission_ref_set_text",
            "rename_item" => "mission_ref_rename_item",
            "delete_items" => "mission_ref_delete_items",
            "duplicate_items" => "mission_ref_duplicate_items",
            _ => "edit_mission_item",
        }, ("ref", text), ("tool", call.Tool))) { Target = text, Field = field });

    // ---- set_fields ----

    /// <summary>
    /// Sets fields of a mission item by the keys of its section: <see cref="SetItemKey"/> for each field, in one
    /// request. Each value has a form of <see cref="MissionLineInput.FieldLines"/>, as in <c>mission_add_item</c>.
    /// <c>null</c> or an empty list removes the key. A trigger refuses, because its lines are conditions and actions:
    /// the mission tools change them.
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.Refused"/> for a trigger or the key line.
    /// <see cref="EditErrorKind.InvalidArgument"/> for a line, a label, a prefab instance or a value without a form.
    /// Each error of the request.</exception>
    private static void SetMissionFields(ToolCall call, EditScope scope, MissionTarget item, JsonObject fields)
    {
        if (item.Kind == ItemRefKind.Trigger)
        {
            throw new EditException(new EditError(EditErrorKind.Refused, EditTools.MissionItem,
                AgentTexts.Error("mission_fields_trigger")) { Target = item.Text, Field = "ref" });
        }
        if (item.Kind != ItemRefKind.Section)
            throw KindRefusal(call, item.Text, "ref");
        if (fields.FirstOrDefault(f => !MissionLineInput.IsField(f.Value)) is { Key: { } bad })
        {
            throw ToolInput.Bad($"fields.{bad}",
                AgentTexts.Error("argument_type", ("name", $"fields.{bad}"), ("expected", MissionLineInput.FieldForms)));
        }
        var type = item.Section!.Type;
        var keyLine = new EditError(EditErrorKind.Refused, MissionErrors.KeyLine, AgentTexts.Error("mission_fields_key_line"));
        var lines = MissionEditTools.ItemFields(fields, type, keyLine, AgentTexts.Error("mission_fields_order"));
        var commands = lines.Select(f => (MissionCommand)new SetItemKey(item.Item, f.Key, f.Lines)).ToList();
        var label = commands.Count == 1 ? "" : $"Set {commands.Count} fields of {item.Section.Key ?? type}";
        scope.RunMission(new MissionBatch(label, commands),
            error => error.Index is { } i && i < lines.Count ? lines[i].Field : "ref");
    }

    // ---- set_text ----

    /// <summary>
    /// Sets the text of a text id of a mission item with <see cref="SetLineText"/>: the text goes into the
    /// <c>strings.json</c> of the active mod, and the line gets its placeholder. With a <c>line:</c> reference, the
    /// field is the name of the value. With a trigger or another section, the field is a key of the section, and the
    /// tool sets the first text id of the first line of the key. A section without such a line gets the line in the same
    /// request, as the "Set" button of the page and the text field do in the mission studio. A trigger without such a
    /// line refuses, because the line is an action.
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a key without a text id, a label
    /// or a prefab instance. Each error of the request.</exception>
    private static void SetMissionText(ToolCall call, EditScope scope, MissionTarget item, string field, string text)
    {
        static string FieldOf(EditError error) => error.Detail switch
        {
            MissionErrors.NoSuchValue or MissionErrors.NotTextId => "field",
            MissionErrors.ValueKind => "text",
            _ => "ref",
        };

        if (item.Kind == ItemRefKind.Line)
        {
            scope.RunMission(new MissionBatch("", [new SetLineText(new RowRef(item.Item, item.Row), field, text)]), FieldOf);
            return;
        }
        if (item.Kind is not (ItemRefKind.Trigger or ItemRefKind.Section))
            throw KindRefusal(call, item.Text, "ref");
        var type = item.Section!.Type;
        var entries = EntriesOf(scope.Session, item);
        if (TextSpec(type, field) is not { } spec)
        {
            var keys = item.Kind == ItemRefKind.Trigger
                ? entries.Select(e => e.Name).Where(k => TextSpec(type, k) != null).Distinct(StringComparer.OrdinalIgnoreCase)
                : MissionLineInput.SectionSpec(type)?.Keys.Where(k => k.ValueSpecs.Any(s => s.Kind == MissionValueKind.TextId))
                    .Select(k => k.Key) ?? [];
            var names = string.Join(", ", keys);
            throw new EditException(new EditError(EditErrorKind.InvalidArgument, MissionErrors.NotTextId, names.Length == 0
                ? AgentTexts.Error("mission_text_none", ("ref", item.Text))
                : AgentTexts.Error("mission_text_key", ("key", field), ("ref", item.Text), ("keys", names)))
            {
                Target = item.Text, Field = "field",
            });
        }
        var label = new SetLineText(new RowRef(item.Item, 0), spec.Name, text).HistoryLabel;
        var row = Row(entries, field);
        if (row < 0)
        {
            if (item.Kind == ItemRefKind.Trigger)
            {
                throw new EditException(new EditError(EditErrorKind.InvalidArgument, MissionErrors.RowNotFound,
                    AgentTexts.Error("mission_text_no_line", ("ref", item.Text), ("key", field)))
                {
                    Target = item.Text, Field = "field",
                });
            }
            // The new line has no values yet. The next command gives it the text id, so the strict check at the end of
            // the batch sees a whole line.
            scope.RunMission(new MissionBatch(label, [new SetItemKey(item.Item, field, [LineSpec.Raw(field)])]), FieldOf);
            row = Row(EntriesOf(scope.Session, item), field);
        }
        scope.RunMission(new MissionBatch(label, [new SetLineText(new RowRef(item.Item, row), spec.Name, text)]), FieldOf);
    }

    /// <summary>The first spec of a text id of a key of a section type, or null for a key without a text id or a key
    /// that the section does not have.</summary>
    private static MissionValueSpec? TextSpec(string type, string key)
    {
        try
        {
            return MissionValues.Key(MissionSchema.Retail, type, LinePlace.Section, key).Specs
                .FirstOrDefault(s => s.Kind == MissionValueKind.TextId);
        }
        catch (EditException)
        {
            return null;
        }
    }

    /// <summary>The row of the first line of a key, or -1.</summary>
    private static int Row(IReadOnlyList<Entry> entries, string key)
    {
        for (var row = 0; row < entries.Count; row++)
        {
            if (MissionIndex.Is(entries[row].Name, key.Trim()))
                return row;
        }
        return -1;
    }

    /// <summary>The lines of the section of a mission item now, in the batch of the call.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.NotFound"/>: the file has no such section.</exception>
    private static IReadOnlyList<Entry> EntriesOf(EditSession session, MissionTarget item) =>
        SectionOf(session, item)?.ToList() ?? throw new EditException(NotFound(item).Error with { Field = "ref" });

    /// <summary>The section of a trigger or of another section of a mission file now, in the batch of the call, or
    /// null. The template of a prefab comes from its analysis in prefab mode.</summary>
    private static Section? SectionOf(EditSession session, MissionTarget item)
    {
        var id = item.Section!;
        return MissionRefs.IsPrefab(item.Path)
            ? session.Missions.AnalysisOf(item.Path)?.Document.Find(new SectionRef(item.Path, id))?.Section
            : session.OpenDocument(item.Path) is { } document && document.IndexOf(id) is >= 0 and var index
                ? document.Working[index]
                : null;
    }

    /// <summary>The error of a trigger or of another section of a mission file that does not exist, as the mission
    /// commands give it.</summary>
    private static EditException NotFound(MissionTarget item)
    {
        var id = item.Section!;
        var name = id.Key ?? id.Type;
        return new EditException((MissionIndex.Is(id.Type, "Trigger")
            ? MissionErrors.TriggerNotFoundError(item.Path, name)
            : MissionErrors.ItemNotFoundError(item.Path, MissionNames.KindWord(id.Type), name)) with { Target = item.Text });
    }

    // ---- rename_item ----

    /// <summary>Renames a trigger with <see cref="RenameTrigger"/>, or another mission item with
    /// <see cref="RenameItem"/>, as F2 in the graph and the Hierarchy does. Each line that names the item
    /// changes.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a line, a label or a prefab
    /// instance. <see cref="EditErrorKind.Refused"/> for a second trigger with the nickname of an earlier trigger. Each
    /// error of the request: a name that is not valid or that the file has names <c>new_name</c>.</exception>
    private static void RenameMissionItem(ToolCall call, EditScope scope, MissionTarget item, string name)
    {
        MissionCommand command = item.Kind switch
        {
            ItemRefKind.Trigger when item.Section!.Ordinal > 0 => throw DuplicateTriggerRefusal(call, item, "ref"),
            ItemRefKind.Trigger => new RenameTrigger(item.Trigger, name.Trim()),
            ItemRefKind.Section => new RenameItem(item.Item, name.Trim()),
            _ => throw KindRefusal(call, item.Text, "ref"),
        };
        scope.RunMission(new MissionBatch("", [command]), error =>
            error.Detail is MissionErrors.NameInvalid or MissionErrors.NameTaken or MissionErrors.NameIdTaken ? "new_name" : "ref");
    }

    /// <summary>The refusal of a second trigger with the nickname of an earlier trigger, which the game never runs (TR4).
    /// The rename and the copy of a trigger find it by its nickname, so they would change the first trigger. The text
    /// tells the agent to delete the second trigger.</summary>
    private static EditException DuplicateTriggerRefusal(ToolCall call, MissionTarget item, string field) =>
        new(new EditError(EditErrorKind.Refused, EditTools.MissionItem,
            AgentTexts.Error("mission_duplicate_trigger", ("ref", item.Text), ("name", item.Section!.Key!), ("tool", call.Tool)))
        {
            Target = item.Text, Field = field,
        });

    // ---- delete_items ----

    /// <summary>
    /// Deletes mission items in one Undo step, with the commands of Delete in the graph and the Hierarchy: a trigger
    /// with <see cref="RemoveTrigger"/>, a mission ship with its unused parts with <see cref="RemoveMissionShip"/>
    /// (decision D669), and another item with <see cref="RemoveItem"/>. A prefab instance goes with the commands of
    /// <see cref="PrefabLinks.DeleteCommands"/>. Each line that names a deleted item stays and shows "Missing", so the
    /// call needs <c>confirm: true</c>.
    /// </summary>
    /// <remarks>An item that an earlier delete of the call removes is not deleted again, as the graph does not delete
    /// the triggers of a prefab frame that it deletes: a member of a deleted prefab instance, and the NPC and the ship
    /// build that a deleted mission ship removes. So the deletes go in the order of <see cref="DeleteStep"/>, and the
    /// order of the references does not change the result. Each item resolves before the first delete, so an item that
    /// does not exist gives <c>not_found</c>.</remarks>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a line or a label.
    /// <see cref="EditErrorKind.Refused"/> for the <c>[Mission]</c> section. Each error of a request names the
    /// reference of its item.</exception>
    private static void DeleteMissionItems(ToolCall call, EditScope scope, IReadOnlyList<(int Index, MissionTarget Item)> items)
    {
        var session = scope.Session;
        // Each item resolves before the first request. So an item that does not exist gives not_found, and a later
        // request skips only an item that an earlier request removed.
        foreach (var (index, item) in items)
            EditTools.At($"refs[{index}]", () => DeleteCommandsOf(call, session, item));
        var label = items.Count == 1 ? null : $"Delete {items.Count} items";
        foreach (var request in items.GroupBy(t => DeleteStep(t.Item).Request).OrderBy(g => g.Key))
        {
            var commands = new List<MissionCommand>();
            var owners = new List<int>();
            // A section with a larger ordinal goes first, so a delete does not change the identity of a later
            // section with the same nickname.
            foreach (var (index, item) in request.OrderBy(t => DeleteStep(t.Item).Order)
                         .ThenByDescending(t => t.Item.Section?.Ordinal ?? 0))
            {
                if (!Exists(session, item))
                    continue;
                var (made, itemLabel) = DeleteCommandsOf(call, session, item);
                commands.AddRange(made);
                owners.AddRange(made.Select(_ => index));
                label ??= itemLabel;
            }
            if (commands.Count > 0)
            {
                scope.RunMission(new MissionBatch(label!, commands),
                    error => error.Index is { } i && i < owners.Count ? $"refs[{owners[i]}]" : "refs");
            }
        }
    }

    /// <summary>
    /// The place of the delete of a mission item in a call: the request, and the order in the request. A delete can
    /// remove items of a later request, but no item of its own request. The first request deletes the prefab
    /// instances, which remove their members. The second request deletes the triggers, the other items and then the
    /// mission ships. A formation that names the NPC of a ship goes first, so the ship can remove its NPC. A ship
    /// removes its NPC and its ship build when nothing else uses them. The last request deletes the NPCs and then the
    /// ship builds, because an <c>[NPC]</c> that a ship names and a ship build that an <c>[NPC]</c> names refuse the
    /// delete (<c>RequiredBy</c>).
    /// </summary>
    private static (int Request, int Order) DeleteStep(MissionTarget item) => item.Kind switch
    {
        ItemRefKind.Instance => (0, 0),
        ItemRefKind.Trigger => (1, 0),
        _ when MissionIndex.Is(item.Section!.Type, "MsnShip") => (1, 2),
        _ when MissionIndex.Is(item.Section!.Type, "NPC") => (2, 0),
        _ when MissionIndex.Is(item.Section!.Type, "NPCShipArch") => (2, 1),
        _ => (1, 1),
    };

    /// <summary>True when the item of a mission reference exists now, in the batch of the call.</summary>
    private static bool Exists(EditSession session, MissionTarget item) =>
        item.Kind == ItemRefKind.Instance ? FindInstance(session, item) != null : SectionOf(session, item) != null;

    /// <summary>The commands that delete one mission item, and the label of a call that deletes only this
    /// item.</summary>
    /// <exception cref="EditException">The item does not exist, or the tool does not delete it.</exception>
    private static (IReadOnlyList<MissionCommand> Commands, string Label) DeleteCommandsOf(ToolCall call, EditSession session,
        MissionTarget item)
    {
        if (item.Kind == ItemRefKind.Instance)
        {
            var (script, instance) = InstanceOf(session, item);
            return (PrefabLinks.DeleteCommands(script, instance, instance.Claimed), PrefabLinks.DeleteLabel(instance));
        }
        if (item.Kind is not (ItemRefKind.Trigger or ItemRefKind.Section))
            throw KindRefusal(call, item.Text);
        if (MissionIndex.Is(item.Section!.Type, "Mission"))
        {
            throw new EditException(new EditError(EditErrorKind.Refused, EditTools.MissionItem,
                AgentTexts.Error("mission_delete_header")) { Target = item.Text });
        }
        _ = SectionOf(session, item) ?? throw NotFound(item);
        MissionCommand command = item.Kind switch
        {
            // A duplicate trigger, which the game never runs (TR4), goes by its section, as in the Hierarchy.
            ItemRefKind.Trigger when item.Section.Ordinal == 0 => new RemoveTrigger(item.Trigger),
            ItemRefKind.Section when MissionIndex.Is(item.Section.Type, "MsnShip") => new RemoveMissionShip(item.Item),
            _ => new RemoveItem(item.Item),
        };
        return ([command], command.HistoryLabel);
    }

    /// <summary>The prefab instance of an <c>inst:</c> reference in the analysis of its script now, with the path of
    /// the script as the session stores it.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.NotFound"/> with the closest ids.</exception>
    private static (string Script, MissionPrefabInstance Instance) InstanceOf(EditSession session, MissionTarget item)
    {
        var analysis = session.Missions.AnalysisOf(item.Path) ??
                       throw new EditException(MissionErrors.ScriptNotFoundError(item.Path) with { Target = item.Text });
        var instances = analysis.Prefabs?.Instances ?? [];
        var instance = FindInstance(session, item) ??
                       throw new EditException(MissionErrors.ItemNotFoundError(analysis.Script.Path, "prefab instance",
                           item.Name, ItemRefs.Hint(item.Name, instances.Select(i => i.Id))) with { Target = item.Text });
        return (analysis.Script.Path, instance);
    }

    /// <summary>The prefab instance of an <c>inst:</c> reference in the analysis of its script now, or null.</summary>
    private static MissionPrefabInstance? FindInstance(EditSession session, MissionTarget item) =>
        session.Missions.AnalysisOf(item.Path)?.Prefabs?.Instances
            .FirstOrDefault(i => string.Equals(i.Id, item.Name, StringComparison.OrdinalIgnoreCase));

    // ---- duplicate_items ----

    /// <summary>
    /// Copies mission items in one request, with the commands of Ctrl+D in the graph and the Hierarchy: a trigger with
    /// <see cref="DuplicateTrigger"/> and a free name after its own name, and another item with
    /// <see cref="DuplicateItem"/>. The copies are at the end of their files. An offset does not move a mission copy, so
    /// the result warns about each copy, as for a copy of a system without a position. The warning of a copy with a
    /// position tells the agent to set it with <c>set_fields</c>.
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for a line, a label or a prefab
    /// instance. <see cref="EditErrorKind.Refused"/> for a second trigger with the nickname of an earlier trigger. Each
    /// error of the request names the reference of its item.</exception>
    private static void DuplicateMissionItems(ToolCall call, EditScope scope, IReadOnlyList<(int Index, MissionTarget Item)> items,
        bool offset)
    {
        var session = scope.Session;
        var taken = new Dictionary<string, HashSet<string>>(VfsPath.Comparer);
        var commands = items.Select(t => t.Item.Kind switch
        {
            ItemRefKind.Trigger when t.Item.Section!.Ordinal > 0 => throw DuplicateTriggerRefusal(call, t.Item, $"refs[{t.Index}]"),
            ItemRefKind.Trigger => new DuplicateTrigger(t.Item.Trigger) { NewName = FreeCopyName(session, taken, t.Item) },
            ItemRefKind.Section => (MissionCommand)new DuplicateItem(t.Item.Item),
            _ => throw KindRefusal(call, t.Item.Text, $"refs[{t.Index}]"),
        }).ToList();
        var label = commands.Count == 1 ? "" : $"Duplicate {commands.Count} items";
        var result = scope.RunMission(new MissionBatch(label, commands),
            error => error.Index is { } i && i < items.Count ? $"refs[{items[i].Index}]" : "refs");
        if (!offset || result.Adds.Count == 0)
            return;
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Warnings = result.Adds.Select(copy => new Problem(DiagnosticSeverity.Warning,
                AgentTexts.Error(HasPosition(copy) ? "mission_copy_not_moved" : "mission_copy_no_position", ("ref", copy)))
            {
                Ref = copy,
            }).ToList(),
        });
    }

    /// <summary>True for the reference of a mission item whose section type has the key <c>position</c>, for example a
    /// ship or a formation. A trigger has no position.</summary>
    private static bool HasPosition(string reference) =>
        ItemRefs.Parse(reference) is { Kind: ItemRefKind.Section, Section: { } id } &&
        MissionLineInput.SectionSpec(id.Type)?.Key("position") != null;

    /// <summary>A free name for the copy of a trigger: its own name with <c>_2</c>, <c>_3</c> and so on, as Ctrl+D
    /// gives it (see <see cref="MissionNaming.Free"/>). The names of the triggers of the script and of the earlier copies
    /// of the call are taken.</summary>
    private static string FreeCopyName(EditSession session, Dictionary<string, HashSet<string>> taken, MissionTarget item)
    {
        if (!taken.TryGetValue(item.Path, out var names))
        {
            names = (session.Missions.AnalysisOf(item.Path)?.Index.Triggers ?? []).Select(t => t.Nickname)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            taken[item.Path] = names;
        }
        var name = MissionNaming.Free(item.Path, "Trigger", names, item.Section!.Key);
        names.Add(name);
        return name;
    }
}
