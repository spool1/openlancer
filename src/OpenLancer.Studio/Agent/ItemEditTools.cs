using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Editing.Universe;
using OpenLancer.Data.Thn;
using OpenLancer.Runtime.Scene;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// The generic edit tools of section 7.2 of the MCP1 design. Each tool takes the reference of an item. It calls the
/// command of the command layer that the editor UI calls for the item, through the shared edit call of
/// <see cref="EditTools"/>. A section of an INI file gets the commands of the Scene, the Inspector and the Database. An
/// item of a mission file gets the mission commands of the mission studio (the first item of section 7.4, see
/// <c>ItemEditTools.Missions.cs</c>). An entity or an event of a cutscene gets the commands of the Cutscene tab
/// (section 7.5 of the MCP1 design, see <c>ItemEditTools.Cutscenes.cs</c>). A voice, a comm line or a sound gets the
/// voice commands (section E.4 of the dialogue design, see <c>ItemEditTools.Voices.cs</c>). A base scene gets the base
/// scene plans (see <c>ItemEditTools.BaseScenes.cs</c>). One call with items of more than one kind runs all commands in
/// one batch, so it is one Undo step.
/// </summary>
internal static partial class ItemEditTools
{
    /// <summary>The keys of the name and of the infocard of a section, in the order that <c>set_text</c> tries
    /// them.</summary>
    private static readonly string[] NameKeys = ["ids_name", "strid_name"];

    private static readonly string[] InfoKeys = ["ids_info"];

    /// <summary>The most characters of the text of <c>set_text</c>. An infocard of the game data can have some thousand
    /// characters.</summary>
    public const int MaxText = 32768;

    /// <summary>The detail code of a rename of a section that the editor cannot rename, for example a loadout.</summary>
    public const string NotRenamable = "NotRenamable";

    public static ToolStep SetFields(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var target = Target(call, call.Args.Text("ref")!, "ref", GuardOf(call));
        var fields = call.Args.Node("fields")!.AsObject();
        if (target.Cutscene is { } element)
        {
            SetCutsceneFields(scope, element, fields);
            return;
        }
        if (target.Mission is { } mission)
        {
            SetMissionFields(call, scope, mission, fields);
            return;
        }
        var section = target.Section!;
        scope.Run(FieldCommands.SetFields(scope.Session, section,
            fields.Select(f => KeyValuePair.Create(f.Key, f.Value)).ToList()), [section]);
    });

    /// <summary>
    /// Sets the text of a text key of a section. Only the named section gets the new text, as the Inspector does when it
    /// does not ask. The result warns about each other section of the item that shows the same text, so the agent can
    /// call the tool on it too. A mission item gets the text of a line (see <see cref="SetMissionText"/>).
    /// </summary>
    /// <remarks>The name of a base and the name of its dock objects keep one key (see
    /// <see cref="Data.Editing.Bases.BasePlans.SharedName"/>). So these sections get the new text too, and the result
    /// names each of them in a warning. When no object shows the name of a base of the active mod, the objects of
    /// <see cref="Data.Editing.Bases.BasePlans.UnlinkedObjects"/> get the new name of the base too, and the same
    /// warning names them. A <c>[Nebula]</c> or an <c>[Asteroids]</c> section has no text key. So each text of a nebula
    /// or an asteroid field is a text of its zone (section C.5 of the fields design). Examples are its name and its
    /// infocard.</remarks>
    public static ToolStep SetText(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var session = scope.Session;
        var target = Target(call, call.Args.Text("ref")!, "ref");
        if (target.Mission is { } mission)
        {
            SetMissionText(call, scope, mission, call.Args.Text("field")!, call.Args.Text("text")!);
            return;
        }
        var section = VolumeTools.ZoneOrSelf(session, target.Section!, "ref");
        var name = TextKey(session, section, call.Args.Text("field")!);
        // The shared sections keep the old text, so the check reads them before the edit.
        var linked = Data.Editing.Bases.BasePlans.SharedName(session, section, name)
            .Select(l => l.Section).Distinct().ToList();
        var shared = ItemEdits.SharedText(session, section, name).Where(s => !linked.Contains(s)).ToList();
        var plan = FieldCommands.SetText(session, section, name, call.Args.Text("text")!);
        if (!plan.CanRun)
        {
            var refusal = EditTools.RefusalOf(session, plan);
            throw new EditException(refusal with { Field = refusal.Kind == EditErrorKind.InvalidArgument ? "field" : "text" });
        }
        scope.Run(plan, [section]);
        if (shared.Count == 0 && linked.Count == 0)
            return;
        Problem Warning(SectionRef other, string text) => new(DiagnosticSeverity.Warning,
            AgentTexts.Error(text, ("ref", ItemRefs.Canonical(session, other)), ("key", name)))
        {
            Ref = ItemRefs.Canonical(session, other),
        };
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Warnings = [.. linked.Select(s => Warning(s, "text_base_name")), .. shared.Select(s => Warning(s, "text_shared"))],
        });
    });

    /// <summary>
    /// Gives an item a new nickname with each line that names it. An item of a system calls the rename of the Scene
    /// (decisions D12, D231 and D257). A mission item calls the rename of the mission studio (see
    /// <see cref="RenameMissionItem"/>). A <c>[system]</c> of <c>universe.ini</c> calls the rename of a system (see
    /// <see cref="SystemPlans.Rename"/>), which changes only a system that the active mod adds. A <c>[Base]</c> calls
    /// the rename of a base (see <see cref="BaseCommands.Rename"/>), which changes only a base that the active mod adds
    /// and moves its files. A voice, a comm line or a sound calls the rename of the voice plans (see
    /// <see cref="RenameVoiceItem"/>), which changes only an item of the active mod and moves its audio. A base scene calls
    /// the rename of the base scenes (see <see cref="RenameBaseScene"/>), which moves only a file of the active mod and
    /// changes the mission lines that name it. A new cutscene script of the active mod calls the rename of
    /// <see cref="CutsceneFiles"/> (see <see cref="RenameCutsceneFile"/>). Another item calls the rename of the Database, which changes only an item that the active mod adds (review finding R4 of
    /// MCP1-2). The result gives the old and the new reference.
    /// </summary>
    public static ToolStep RenameItem(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var session = scope.Session;
        var target = Target(call, call.Args.Text("ref")!, "ref");
        var name = call.Args.Text("new_name")!;
        if (target.Cutscene is { } entity)
        {
            RenameCutsceneEntity(scope, entity, name);
            return;
        }
        if (target.Script is { } script)
        {
            RenameCutsceneFile(scope, script, name);
            return;
        }
        if (target.Mission is { } mission)
        {
            RenameMissionItem(call, scope, mission, name);
            return;
        }
        var section = target.Section!;
        if (session.IsSystemSection(section))
        {
            RenameSystem(scope, section, name);
            return;
        }
        if (session.IsBaseSection(section))
        {
            RenameBase(scope, section, name);
            return;
        }
        if (VoicePlans.ItemAt(session, section) is { } voiceItem)
        {
            RenameVoiceItem(scope, section, voiceItem, name);
            return;
        }
        if (IsBaseScene(session, section))
        {
            RenameBaseScene(scope, section, name);
            return;
        }
        var scene = SceneSections.KindOf(session, section) != null;
        var item = scene ? ScenePlans.RenameTarget(session, section) : section;
        var from = ItemRefs.Canonical(session, item);
        // The Database renames only the sections of the ship, equipment and goods files, for example not a loadout.
        if (!scene && session.Items.KindOf(item.Path) == null)
        {
            throw new EditException(new EditError(EditErrorKind.Refused, NotRenamable,
                AgentTexts.Error("rename_kind", ("ref", from))) { Target = from, Field = "ref" });
        }
        var plan = scene ? SceneCommands.Rename(session, section, name) : DatabaseCommands.Rename(session, item, name);
        scope.Run(plan, [item]);
        var renamed = plan.SelectAfter ?? item with { Id = item.Id with { Key = name.Trim() } };
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Renames = [new ResultRename(from, ItemRefs.Canonical(session, renamed))],
        });
    });

    /// <summary>
    /// Deletes items. Items of a system go with the cascade of decision D81: the children, and the lines that a rule
    /// removes. A jump gate or a jump hole goes with its pair. The other lines that name them show "Missing". A
    /// <c>[system]</c> of <c>universe.ini</c> goes with its file, its bases and the partners of its jump objects (see
    /// <see cref="SystemPlans.Delete"/>). Each system delete is one plan. The bases of the call go in one plan (see
    /// <see cref="BaseCommands.Delete"/>), and the characters of bases in one plan (see
    /// <see cref="BaseCommands.DeleteCharacters"/>). The voices, the comm lines and the sounds go in one plan (see
    /// <see cref="DeleteVoiceItems"/>), and the base scenes in one plan (see <see cref="DeleteBaseScenes"/>). The plan of
    /// the other items of the system files runs last. These
    /// plans do not take the items that went with a deleted system. The editor has no delete of a data item, so such a
    /// reference refuses (review finding R4 of MCP1-2). Mission items go with the deletes of the mission studio (see
    /// <see cref="DeleteMissionItems"/>). A delete of a nebula or an asteroid field adds the notes of section C.4 of the
    /// fields design (see <see cref="VolumeTools.DeleteNotes"/>). The new cutscene scripts of the active mod go last, in
    /// one plan (see <see cref="DeleteCutsceneFiles"/>).
    /// </summary>
    public static ToolStep DeleteItems(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var session = scope.Session;
        var (scene, missions, cutscene, scripts) = Split(call, scope, "Delete");
        foreach (var system in scene.Where(session.IsSystemSection))
            scope.Run(SystemPlans.Delete(session, system.Id.Key!), [system]);
        var bases = scene.Where(s => session.IsBaseSection(s) && session.Get(s) != null).ToList();
        if (bases.Count > 0)
            scope.Run(BaseCommands.Delete(session, bases), bases);
        var characters = scene.Where(s => session.IsCharacterSection(s) && session.Get(s) != null).ToList();
        if (characters.Count > 0)
            scope.Run(BaseCommands.DeleteCharacters(session, characters), characters);
        var voices = scene.Where(s => PlanOf(session, s) == DeletePlan.Voice).ToList();
        if (voices.Count > 0)
            DeleteVoiceItems(call, scope, voices);
        var baseScenes = scene.Where(s => PlanOf(session, s) == DeletePlan.BaseScene).ToList();
        if (baseScenes.Count > 0)
            DeleteBaseScenes(call, scope, baseScenes);
        var items = scene.Where(s => PlanOf(session, s) == DeletePlan.Items && session.Get(s) != null).ToList();
        if (items.Count > 0)
        {
            var plan = SceneCommands.Delete(session, items);
            var notes = VolumeTools.DeleteNotes(session, plan);
            scope.Run(plan, items);
            if (notes() is { Count: > 0 } added)
                scope.Report(new EditResult(EditStatus.Applied) { Notes = added });
        }
        if (missions.Count > 0)
            DeleteMissionItems(call, scope, missions);
        if (cutscene.Count > 0)
            DeleteCutsceneItems(scope, cutscene);
        if (scripts.Count > 0)
            DeleteCutsceneFiles(scope, scripts);
    });

    /// <summary>
    /// Copies items. Items of a system get their copies with their children (decisions D241, D259 and D262). A nebula or
    /// a field gets a copy of its zone, and a zone gets a copy of its nebulae and fields. Each copy of a nebula or a
    /// field shares the file of its original, and the result warns about it. The copies are at the place of their
    /// items. With an offset, the same batch moves each copy and each copy of a child by the offset (review finding R6
    /// of MCP1-2). A copy without a position does not move, and the result warns about it. A nebula or a field moves
    /// with its zone, so it gets no such warning. So the result tells the agent each copy that is not at the offset.
    /// Mission items get the copies of the mission
    /// studio (see <see cref="DuplicateMissionItems"/>), and cutscene events get the copies of the Timeline (see
    /// <see cref="DuplicateCutsceneEvents"/>). The offset does not move these copies either, and the result warns about
    /// them too. A base refuses, because <c>base_create</c> makes a new base from a template base. A voice, a comm line
    /// and a sound refuse, because a copy needs new audio. A base scene refuses, because <c>base_scene_create</c> makes a
    /// new scene. With
    /// <c>volume_files: copy</c>, each copy of a nebula or a field gets its own file in the active mod (see
    /// <see cref="VolumePlans.Copies"/>). A note names the new files.
    /// </summary>
    public static ToolStep DuplicateItems(ToolCall call) => EditTools.Apply(call, scope =>
    {
        var (scene, missions, cutscene, _) = Split(call, scope, "Duplicate");
        // A copy of a [Base] would have no base file, rooms or bar data of its own (section E.5 of the bases design).
        if (scene.FirstOrDefault(scope.Session.IsBaseSection) is { } entry)
        {
            var reference = ItemRefs.Canonical(scope.Session, entry);
            throw new EditException(new EditError(EditErrorKind.Refused, BaseTools.BaseCopy,
                AgentTexts.Error("base_copy", ("ref", reference))) { Field = "refs", Target = reference });
        }
        // A copy of a voice, a comm line or a sound would have no audio of its own (section E.4 of the dialogue design).
        if (scene.FirstOrDefault(s => VoicePlans.ItemAt(scope.Session, s) != null) is { } voice)
            throw VoiceCopyRefusal(scope.Session, voice);
        if (scene.FirstOrDefault(s => IsBaseScene(scope.Session, s)) is { } baseScene)
            throw BaseSceneCopyRefusal(scope.Session, baseScene);
        var offset = call.Args.Point("offset") is { } point && point != Vector3.Zero ? point : (Vector3?)null;
        var timeOffset = call.Args.Number("time_offset");
        if (timeOffset != null && cutscene.Count == 0)
            throw ToolInput.Bad("time_offset", AgentTexts.Error("cutscene_time_offset"));
        var files = call.Args.Text("volume_files") == "copy" ? VolumeFileMode.Copy : VolumeFileMode.Share;
        var volumes = scene.Count > 0 && DuplicateSceneItems(scope, scene, offset, files);
        if (call.Args.Has("volume_files") && !volumes)
            throw ToolInput.Bad("volume_files", AgentTexts.Error("copy_volume_files"));
        if (missions.Count > 0)
            DuplicateMissionItems(call, scope, missions, offset != null);
        if (cutscene.Count > 0)
            DuplicateCutsceneEvents(scope, cutscene, timeOffset, offset != null);
    });

    /// <summary>Gives a system that the active mod adds a new nickname (see <see cref="SystemPlans.Rename"/>). The
    /// result gives the old and the new <c>system:</c> reference.</summary>
    private static void RenameSystem(EditScope scope, SectionRef system, string name)
    {
        var session = scope.Session;
        var from = ItemRefs.Canonical(session, system);
        var plan = SystemPlans.Rename(session, system.Id.Key!, name);
        scope.Run(plan, [system]);
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Renames = [new ResultRename(from, ItemRefs.Canonical(session, plan.System!))],
        });
    }

    /// <summary>Gives a base that the active mod adds a new nickname (see <see cref="BaseCommands.Rename"/>). The result
    /// gives the old and the new <c>base:</c> reference.</summary>
    private static void RenameBase(EditScope scope, SectionRef entry, string name)
    {
        var session = scope.Session;
        var from = ItemRefs.Canonical(session, entry);
        var plan = BaseCommands.Rename(session, entry, name);
        scope.Run(plan, [entry]);
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Renames = [new ResultRename(from, ItemRefs.Canonical(session, plan.Base!))],
        });
    }

    /// <summary>The plans of a delete of INI sections. A delete runs one plan for each system and one for the bases.
    /// It runs one more for the characters of bases, one for the voices, the comm lines and the sounds, one for the base
    /// scenes and one for the other items.</summary>
    private enum DeletePlan
    {
        System,
        Base,
        Character,
        Voice,
        BaseScene,
        Items,
    }

    /// <summary>The plan of a delete that takes a section (see <see cref="DeleteItems"/>).</summary>
    private static DeletePlan PlanOf(EditSession session, SectionRef section) =>
        session.IsSystemSection(section) ? DeletePlan.System
        : session.IsBaseSection(section) ? DeletePlan.Base
        : session.IsCharacterSection(section) ? DeletePlan.Character
        : VoicePlans.ItemAt(session, section) != null ? DeletePlan.Voice
        : IsBaseScene(session, section) ? DeletePlan.BaseScene
        : DeletePlan.Items;

    /// <summary>Copies items of a system, then moves the copies with a position by the offset. A copy of a nebula or a
    /// field has no position, but it moves with the copy of its zone, so the result does not warn about it. A note names
    /// each new file of a copy of a nebula or a field. A copy that uses the file of its original gets a note that names
    /// the ways to a separate file.</summary>
    /// <param name="files">How a copy of a nebula or a field gets its file.</param>
    /// <returns>True when the call copies a nebula or an asteroid field.</returns>
    private static bool DuplicateSceneItems(EditScope scope, IReadOnlyList<SectionRef> targets, Vector3? offset,
        VolumeFileMode files)
    {
        var session = scope.Session;
        var plan = VolumeCommands.Duplicate(session, targets, files);
        scope.Run(plan, targets);
        var volumes = plan.Adds.Where(s => SceneSections.IsVolume(session, s)).ToList();
        var notes = new List<string>();
        if (plan.NewFiles.Count > 0)
            notes.Add(AgentTexts.Error("copy_new_files", ("files", string.Join(", ", plan.NewFiles))));
        // The share warning of the plan is also the text of the Scene, so it does not name the agent tools.
        if (files == VolumeFileMode.Share && volumes.Any(v => VolumeTools.FileOf(session, v) != null))
            notes.Add(AgentTexts.Error("copy_shared_files"));
        if (notes.Count > 0)
            scope.Report(new EditResult(EditStatus.Applied) { Notes = notes });
        if (offset == null)
            return volumes.Count > 0;
        var placed = plan.Adds.Where(s => !SceneSections.IsVolume(session, s))
            .ToLookup(s => session.Get(s)?.Lines("pos").Count > 0);
        var moves = placed[true].Select(s => new TransformMove(s, new TransformChange(Position: offset))).ToList();
        if (moves.Count > 0)
            scope.Run(SceneCommands.Transform(session, moves, TransformMode.Relative), moves.Select(m => m.Item));
        if (!placed[false].Any())
            return volumes.Count > 0;
        scope.Report(new EditResult(EditStatus.Applied)
        {
            Warnings = placed[false].Select(s => ItemRefs.Canonical(session, s)).Select(copy =>
                new Problem(DiagnosticSeverity.Warning, AgentTexts.Error("copy_not_moved", ("ref", copy))) { Ref = copy })
                .ToList(),
        });
        return volumes.Count > 0;
    }

    /// <summary>
    /// The items of the argument <c>refs</c> of <c>delete_items</c> and <c>duplicate_items</c>, each one time. They are
    /// the sections of INI files that are not mission files, the mission items, the cutscene elements and the cutscene
    /// scripts. Each item other than a section has the place of its reference in the list. Only <c>delete_items</c>
    /// takes a script. The rows of <c>expect_events</c> guard the cutscene events. A call that runs
    /// more than one plan gets the label "{verb} {count} items": a call with items of more than one kind, a call with
    /// items of two cutscenes, and a delete of a cutscene entity with other cutscene items.
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.Limit"/> above the item limit, or the error of a
    /// reference with the place of the reference in the list as the field.</exception>
    private static (IReadOnlyList<SectionRef> Scene, IReadOnlyList<(int Index, MissionTarget Item)> Missions,
        IReadOnlyList<(int Index, ThnRef Element)> Cutscene, IReadOnlyList<(int Index, string Path)> Scripts)
        Split(ToolCall call, EditScope scope, string verb)
    {
        var targets = Refs(call).Select((r, i) => (Index: i, Target: Target(call, r, $"refs[{i}]"))).ToList();
        var scene = targets.Select(t => t.Target.Section).OfType<SectionRef>().Distinct().ToList();
        var missions = targets.Where(t => t.Target.Mission != null).Select(t => (t.Index, Item: t.Target.Mission!))
            .DistinctBy(t => t.Item.Key).ToList();
        var cutscene = targets.Where(t => t.Target.Cutscene != null).Select(t => (t.Index, Element: t.Target.Cutscene!))
            .DistinctBy(t => t.Element).ToList();
        var scripts = targets.Where(t => t.Target.Script != null).Select(t => (t.Index, Path: t.Target.Script!))
            .DistinctBy(t => t.Path, OpenLancer.Data.IO.VfsPath.Comparer).ToList();
        CheckGuards(call, cutscene);
        var cutscenePlans = cutscene.GroupBy(t => t.Element.Path, OpenLancer.Data.IO.VfsPath.Comparer)
            .Sum(g => verb == "Delete"
                ? (g.Any(t => t.Element.Kind == ThnElementKind.Event) ? 1 : 0) +
                  g.Count(t => t.Element.Kind == ThnElementKind.Entity)
                : 1);
        // A delete runs one plan for each system and one plan for each other kind of section (see DeletePlan). A copy
        // runs one plan.
        var scenePlans = verb == "Delete"
            ? scene.Select(s => PlanOf(call.Session, s)).GroupBy(k => k).Sum(g => g.Key == DeletePlan.System ? g.Count() : 1)
            : scene.Count > 0 ? 1 : 0;
        if (scenePlans + (missions.Count > 0 ? 1 : 0) + cutscenePlans + (scripts.Count > 0 ? 1 : 0) > 1)
            scope.Batch.Label ??= $"{verb} {scene.Count + missions.Count + cutscene.Count + scripts.Count} items";
        return (scene, missions, cutscene, scripts);
    }

    /// <summary>The sections of the argument <c>refs</c> of a tool that changes only sections of INI files that are not
    /// mission files, each one time. <c>prop_group_save</c> uses it.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.Limit"/> above the item limit, or the error of a
    /// reference with the place of the reference in the list as the field.</exception>
    internal static IReadOnlyList<SectionRef> Targets(ToolCall call) =>
        Refs(call).Select((r, i) => EditTools.Section(call, r, $"refs[{i}]")).Distinct().ToList();

    /// <summary>The argument <c>refs</c>. A call names at most the item limit of the host.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.Limit"/> above the limit.</exception>
    private static IReadOnlyList<string> Refs(ToolCall call)
    {
        var refs = call.Args.Texts("refs")!;
        EditTools.RequireItemLimit(call, refs.Count, "limit_items", "refs");
        return refs;
    }

    /// <summary>The INI key of the field argument of <c>set_text</c>. <c>name</c> and <c>info</c> give the key of the
    /// name and of the infocard of the section. Another text is the INI key itself.</summary>
    internal static string TextKey(EditSession session, SectionRef section, string field)
    {
        var keys = field.ToLowerInvariant() switch
        {
            "name" => NameKeys,
            "info" => InfoKeys,
            _ => null,
        };
        if (keys == null)
            return field;
        var view = session.Get(section);
        return keys.FirstOrDefault(k => session.Schema(section, k) != null || view?.Lines(k).Count > 0) ?? keys[0];
    }
}
