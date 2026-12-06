using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Missions;

/// <summary>A character of a new base scene (see <see cref="BaseScenePlans.Create"/>).</summary>
/// <param name="Actor">The <c>userprops.Actor</c> value of a DEFORMABLE entity of the cutscene of the scene. The
/// cutscene moves the character through it.</param>
public sealed record BaseSceneCharacter(string Actor)
{
    /// <summary>The costume of a new character, from the list <c>costume</c>, or null. The plan adds an <c>[NPC]</c> to
    /// <c>specific_npc.ini</c> with it. Give the costume or <see cref="Npc"/>, not both.</summary>
    public string? Costume { get; init; }

    /// <summary>The nickname of an <c>[NPC]</c> of <c>specific_npc.ini</c>, or null. Give it or
    /// <see cref="Costume"/>, not both.</summary>
    public string? Npc { get; init; }

    /// <summary>The spot of the room where the character stands, or null. A character without a spot takes the next
    /// spot of the reserve.</summary>
    public string? Spot { get; init; }

    /// <summary>The install path of the cutscene that the character plays while it waits, or null.</summary>
    public string? Fidget { get; init; }
}

/// <summary>The request of a new base scene (see <see cref="BaseScenePlans.Create"/>).</summary>
/// <param name="Name">The file name without <c>.ini</c>: letters, digits, <c>_</c> and <c>-</c>, at most 48
/// characters.</param>
/// <param name="Base">The nickname of the base of the scene.</param>
/// <param name="Room">The nickname of a room of the base, for example <c>Bar</c>.</param>
/// <param name="Cutscene">The install path of the room cutscene that the scene plays.</param>
public sealed record BaseSceneSpec(string Name, string Base, string Room, string Cutscene)
{
    /// <summary>The characters of the scene, in order.</summary>
    public IReadOnlyList<BaseSceneCharacter> Characters { get; init; } = [];

    /// <summary>The spots of the reserve, in order: one spot of the room for each character without its own
    /// spot.</summary>
    public IReadOnlyList<string> Spots { get; init; } = [];

    /// <summary>True when the scene plays when the player enters the room.</summary>
    public bool Autoplay { get; init; } = true;

    /// <summary>The trigger that gets an <c>Act_AddRTC</c> line for the scene, or null.</summary>
    /// <remarks>The plan adds the line with the file in one command, for a caller without the mission tool rules. The
    /// agent tool <c>base_scene_create</c> does not set it. It runs <see cref="BaseScenePlans.AddLine"/> through the
    /// mission commands of the agent, which give strict mode, the inverse and the versions of the script.</remarks>
    public TriggerRef? AddTo { get; init; }

    /// <summary>True to keep the scene until an <c>Act_RemoveRTC</c> line. Only with <see cref="AddTo"/>.</summary>
    public bool Repeatable { get; init; }
}

/// <summary>
/// The plan of a command of the base scenes (see <see cref="BaseScenePlans"/>): it makes, renames or deletes a base
/// scene of the active mod. A plan with a refusal has no command.
/// </summary>
/// <remarks>A plan reads W when it is made. Its command runs only while W and the text are as the plan read them, so
/// make the plan and run it at once.</remarks>
public sealed class BaseScenePlan : EditPlan
{
    internal BaseScenePlan(string label) : base(label)
    {
    }

    /// <summary>The install path of the new base scene file, or of the file after a rename. Null when the plan refuses,
    /// and for a delete.</summary>
    public string? File { get; internal set; }

    /// <summary>The value of a mission line that names <see cref="File"/>: its path relative to the data folder. The
    /// list <c>base_scene</c> holds the file with this value.</summary>
    public string? Value { get; internal set; }

    /// <summary>The <c>[CharacterEncounter]</c> of <see cref="File"/>, or null.</summary>
    public SectionRef? Encounter { get; internal set; }

    /// <summary>The new <c>[NPC]</c> sections of <c>specific_npc.ini</c>, in order.</summary>
    public IReadOnlyList<SectionRef> Npcs { get; internal set; } = [];

    /// <summary>The install paths of the files that the command deletes: the base scene files of a delete, or the old
    /// place of the file of a rename.</summary>
    public IReadOnlyList<string> RemovedFiles { get; internal set; } = [];

    /// <summary>The mission part of the command, or null: the <c>Act_AddRTC</c> line of a new scene. After the run, its
    /// draft gives the reference of the new line.</summary>
    internal MissionPlanCommand? MissionPart { get; set; }

    /// <summary>
    /// The part of the request that the refusal names, or null when the refusal names the request as a whole. Examples
    /// are <c>name</c>, <c>room</c>, <c>spots</c> and <c>characters[1].actor</c>. A caller shows the refusal at that
    /// part.
    /// </summary>
    public string? RefusedPart { get; private set; }

    /// <summary>Gives the plan a refusal, so it cannot run.</summary>
    /// <param name="detail">The detail code of the refusal, or null for <see cref="EditPlan.PlanRefused"/>.</param>
    /// <param name="part">The part of the request that the refusal names, or null (see <see cref="RefusedPart"/>).</param>
    internal BaseScenePlan Refuse(string path, string message, string? detail = null, string? part = null,
        SectionRef? target = null)
    {
        Command = null;
        Refusals = [Diagnostic.Error(path, message) with { Target = target, Rule = detail }];
        RefusedPart = part;
        return this;
    }
}

/// <summary>
/// The plans of the base scenes of the active mod (content phase C9): make, rename and delete a base scene. Each plan
/// gives one command, which runs as one entry of the edit history, also when it changes the base scene file,
/// <c>specific_npc.ini</c> and a mission script together.
/// </summary>
/// <remarks>
/// <para>A base scene is an INI file with <c>[CharacterEncounter]</c>, <c>[Reserve]</c> and one <c>[Char]</c> for each
/// character. An <c>Act_AddRTC</c> line of a mission adds it to its room. A new base scene file goes into
/// <see cref="ContentPaths.BaseSceneFolder"/>, because the list of the base scenes holds only the files below
/// <c>DATA\MISSIONS</c>.</para>
/// <para>Retail facts: the games read at most 127 characters of the path of an <c>Act_AddRTC</c> line, 63 characters of
/// a script path or of the room, and 31 characters of the base or of an actor (see <see cref="BaseSceneChecks"/>). The
/// games keep a spot only when the room has it. A character without its own spot takes the next spot of the reserve.
/// The OpenLancer engine binds the object of a character through the <c>userprops.Actor</c> value of a DEFORMABLE
/// entity of the cutscene, not through the name of the entity.</para>
/// <para>The plans refuse a base scene of the base game or of a lower mod. They change only what the active mod
/// adds.</para>
/// </remarks>
public static partial class BaseScenePlans
{
    /// <summary>The detail code of a base that the game data does not have.</summary>
    public const string BaseNotFound = "BaseNotFound";

    /// <summary>The detail code of a room that the base does not have.</summary>
    public const string RoomNotFound = "RoomNotFound";

    /// <summary>The detail code of a spot that the room does not have.</summary>
    public const string SpotNotFound = "SpotNotFound";

    /// <summary>The detail code of a reserve with fewer spots than the characters without their own spot.</summary>
    public const string TooFewSpots = "TooFewSpots";

    /// <summary>The detail code of a cutscene that the game plays only in space.</summary>
    public const string SpaceCutscene = "SpaceCutscene";

    /// <summary>The detail code of a cutscene that no layer has.</summary>
    public const string CutsceneNotFound = "CutsceneNotFound";

    /// <summary>The detail code of an actor that no DEFORMABLE entity of the cutscene has in
    /// <c>userprops.Actor</c>.</summary>
    public const string ActorNotFound = "ActorNotFound";

    /// <summary>The detail code of an actor that two characters of the request have.</summary>
    public const string ActorRepeated = "ActorRepeated";

    /// <summary>The detail code of a path that is longer than the retail games read.</summary>
    public const string PathTooLong = "PathTooLong";

    /// <summary>The detail code of a base, a room or an actor that is longer than the retail games read.</summary>
    public const string NameTooLong = "NameTooLong";

    /// <summary>The detail code of an <c>[NPC]</c> that <c>specific_npc.ini</c> does not have.</summary>
    public const string NpcNotFound = "NpcNotFound";

    /// <summary>The detail code of a costume that the list <c>costume</c> does not have.</summary>
    public const string CostumeNotFound = "CostumeNotFound";

    /// <summary>The detail code of a character with both a costume and an NPC, or with neither.</summary>
    public const string CostumeAndNpc = "CostumeAndNpc";

    /// <summary>The detail code of a base scene file that is not a new file of the active mod in its base scene
    /// folder.</summary>
    public const string NotOwnFile = "NotOwnFile";

    /// <summary>The most characters of a base scene name.</summary>
    public const int MaxName = 48;

    /// <summary>The form of a base scene name, for a pattern of a tool schema.</summary>
    public const string NameForm = "^[A-Za-z0-9_-]{1,48}$";

    private const string EncounterType = BaseFiles.BaseSceneType;
    private const string CharType = "Char";
    private const string NpcType = "NPC";

    [GeneratedRegex(NameForm)]
    private static partial Regex NamePattern();

    /// <summary>The most characters of the path of an <c>Act_AddRTC</c> line that the retail games read.</summary>
    internal static int AddPathLength => MissionSchema.Retail.Buffers["baseScenePath"].Max;

    /// <summary>
    /// Plans a new base scene of the active mod, as one entry of the edit history: "Create base scene &lt;name&gt;".
    /// </summary>
    /// <remarks>
    /// <para>The entry makes, in this order:</para>
    /// <list type="number">
    /// <item>The whole file <c>DATA\MISSIONS\&lt;mod id&gt;\SCENES\&lt;name&gt;.ini</c> with <c>[CharacterEncounter]</c>
    /// (<c>Location</c>, <c>action</c> and <c>autoplay</c> when asked), one <c>[Reserve]</c> with the spots when the
    /// request has spots, and one <c>[Char]</c> for each character (<c>npc</c>, <c>actor</c>, then <c>spot</c> and
    /// <c>fidget</c> when given).</item>
    /// <item>For each character with a costume, an <c>[NPC]</c> at the end of <c>specific_npc.ini</c> with
    /// <c>nickname = &lt;name&gt;_&lt;actor&gt;</c>, <c>base_appr = &lt;costume&gt;</c> and
    /// <c>individual_name = 1</c>, as the retail extras have. The text of the name can change later.</item>
    /// <item>With a trigger, an <c>Act_AddRTC</c> line at the end of the trigger through the mission commands, with
    /// <c>repeatable</c> when asked.</item>
    /// </list>
    /// <para>The values take the letter case of the game data: the base, the room and the spots.</para>
    /// </remarks>
    public static BaseScenePlan Create(EditSession session, BaseSceneSpec spec)
    {
        var name = spec.Name.Trim();
        var plan = new BaseScenePlan($"Create base scene {name}");
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (NameProblem(name) is { } nameProblem)
            return plan.Refuse("", nameProblem, MissionErrors.NameInvalid, "name");
        var path = ContentPaths.NewBaseSceneFile(active.Id, name);
        var value = ContentPaths.DataValue(path)!;
        if (TooLongPath(plan, path, value, AddPathLength, "name") || PathTaken(session, plan, path, "name"))
            return plan;
        if (Room(session, plan, spec, path) is not var (baseName, room, spots))
            return plan;
        if (Cutscene(session, plan, path, spec.Cutscene, "cutscene") is not var (action, cutscene))
            return plan;
        if (BaseSceneChecks.ActorsOf(session, cutscene) is not { } actors)
            return plan.Refuse(path, $"The editor cannot read the cutscene {action}.", CutsceneNotFound, "cutscene");

        var npcFile = session.Bases.SpecificNpcPath;
        var npcs = BaseSceneChecks.SpecificNpcs(session);
        var chars = new List<SectionEntries>();
        var newNpcs = new List<(string Nickname, string Costume)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var waiting = 0;
        for (var i = 0; i < spec.Characters.Count; i++)
        {
            if (Character(session, plan, path, name, spec.Characters[i], $"characters[{i}]", action, actors, room, spots,
                    npcs, seen) is not var (lines, newNpc))
                return plan;
            if (newNpc is { } added)
            {
                if (npcFile == null)
                    return plan.Refuse(path, "freelancer.ini names no data folder, so the game has no specific_npc.ini " +
                                             "for a new character.", part: $"characters[{i}].costume");
                newNpcs.Add(added);
            }
            if (spec.Characters[i].Spot == null)
                waiting++;
            chars.Add(new SectionEntries(CharType, lines));
        }
        var reserve = new List<string>();
        foreach (var spot in spec.Spots)
        {
            if (SpotOf(plan, path, room, spot, spots, "spots") is not { } found)
                return plan;
            reserve.Add(found);
        }
        if (waiting > reserve.Count)
        {
            return plan.Refuse(path, $"{Count(waiting, "character")} {(waiting == 1 ? "has" : "have")} no spot of " +
                                     $"{(waiting == 1 ? "its" : "their")} own, and the reserve has only " +
                                     $"{Count(reserve.Count, "spot")}. The game puts each such character at the next spot " +
                                     "of the reserve. Give a spot of the room for each one.", TooFewSpots, "spots");
        }
        if (spec.Repeatable && spec.AddTo == null)
            return plan.Refuse(path, "repeatable keeps the scene until a Remove base scene line. Give it only with the " +
                                     "trigger that adds the scene.", MissionErrors.FieldValue, "repeatable");
        SectionRef? trigger = null;
        if (spec.AddTo is { } addTo && (trigger = TriggerOf(session, plan, path, addTo)) == null)
            return plan;
        if (newNpcs.Count > 0 && session.OpenDocument(npcFile!) is not { State.Exists: true })
            return plan.Refuse(npcFile!, $"The game data has no file {npcFile}, so the editor cannot add a character to " +
                                         "it.", part: "characters");
        if (newNpcs.Count > 0 && session.OpenDocument(npcFile!)!.ReadOnlyReason is { } npcLock)
            return plan.Refuse(npcFile!, $"{SceneSections.FileName(npcFile!)}: {npcLock}", part: "characters");

        List<(string, string)> encounter = [("Location", $"{baseName}, {room}"), ("action", action)];
        if (spec.Autoplay)
            encounter.Add(("autoplay", "true"));
        var sections = new List<SectionEntries> { new(EncounterType, Entries(encounter)) };
        if (reserve.Count > 0)
            sections.Add(new SectionEntries("Reserve", Entries(reserve.Select(s => ("spot", s)))));
        sections.AddRange(chars);

        var commands = new List<EditCommand> { EditCommand.NewFile(path, sections) };
        foreach (var (nickname, costume) in newNpcs)
        {
            commands.Add(EditCommand.AddSection(npcFile!, NpcType,
                Entries([("nickname", nickname), ("base_appr", costume), ("individual_name", "1")])));
        }
        if (spec.AddTo is { } target)
        {
            plan.MissionPart = new MissionPlanCommand($"Add base scene {name} to {target.Name}", session.Missions,
                [AddLine(target, value, spec.Repeatable)]);
            commands.Add(plan.MissionPart);
        }

        var encounterRef = new SectionRef(path, new SectionIdentity(EncounterType, null));
        plan.File = path;
        plan.Value = value;
        plan.Encounter = encounterRef;
        plan.Npcs = newNpcs.Select(n => new SectionRef(npcFile!, new SectionIdentity(NpcType, n.Nickname))).ToList();
        plan.Adds = [encounterRef, .. plan.Npcs];
        plan.Changes = trigger is { } changed ? [changed] : [];
        plan.SelectAfter = encounterRef;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>The mission command that adds a base scene to a trigger: an <c>Act_AddRTC</c> line at the end of the
    /// trigger, with <c>repeatable</c> when asked. The scene then stays until an <c>Act_RemoveRTC</c> line.</summary>
    /// <param name="value">The path of the base scene file relative to the data folder (see
    /// <see cref="BaseScenePlan.Value"/>).</param>
    public static MissionCommand AddLine(TriggerRef trigger, string value, bool repeatable) =>
        new AddAction(trigger, LineSpec.Raw("Act_AddRTC", repeatable ? [value, "repeatable"] : [value]));

    /// <summary>Why a text cannot be the name of a base scene, or null.</summary>
    internal static string? NameProblem(string name)
    {
        if (name.Length is 0 or > MaxName || !NamePattern().IsMatch(name))
            return $"A base scene name has letters, digits, '_' and '-', and at most {MaxName} characters. The game " +
                   "reads the scene from the file of the name.";
        return InstallPaths.IsDeviceName(name)
            ? $"Windows uses the name {name} for a device, so the game cannot have the file {name}.ini. Use another name."
            : null;
    }

    /// <summary>The active mod, or null after a refusal of the plan: the session is read-only or has no active
    /// mod.</summary>
    private static Mod? ActiveModOf(EditSession session, BaseScenePlan plan)
    {
        if (session.ReadOnlyReason is { } locked)
            plan.Refuse("", locked);
        else if (session.ActiveMod is not { } active)
            plan.Refuse("", "The profile has no active mod.");
        else
            return active;
        return null;
    }

    /// <summary>True after a refusal of the plan for a path that the game data, a mod or W has.</summary>
    private static bool PathTaken(EditSession session, BaseScenePlan plan, string path, string part)
    {
        if (!ContentPaths.Taken(session, path))
            return false;
        plan.Refuse(path, $"The game data, a mod or an unsaved edit has the file {path}. Use another name.",
            MissionErrors.PathInUse, part);
        return true;
    }

    /// <summary>True after a refusal of the plan for a path that is longer than the retail games read.</summary>
    private static bool TooLongPath(BaseScenePlan plan, string file, string path, int most, string part)
    {
        if (path.Length <= most)
            return false;
        plan.Refuse(file, $"The path {path} has {Number(path.Length)} characters. The game reads at most {most}, so the " +
                          "scene never plays. Use a shorter name.", PathTooLong, part);
        return true;
    }

    /// <summary>True after a refusal of the plan for a name that is longer than the retail games read.</summary>
    private static bool TooLongName(BaseScenePlan plan, string file, string what, string name, int most, string part)
    {
        if (name.Length <= most)
            return false;
        plan.Refuse(file, $"The {what} {name} has {Number(name.Length)} characters. The game reads at most {most}, so the " +
                          "scene does not play as it should.", NameTooLong, part);
        return true;
    }

    /// <summary>The base and the room of the request in the letter case of the game data, and the spots of the room, or
    /// null after a refusal of the plan.</summary>
    private static (string Base, string Room, IReadOnlyList<string> Spots)? Room(EditSession session, BaseScenePlan plan,
        BaseSceneSpec spec, string file)
    {
        var requested = spec.Base.Trim();
        if (!session.Bases.Has(requested))
        {
            plan.Refuse(file, $"The game has no base {requested}.", BaseNotFound, "base");
            return null;
        }
        var baseName = session.Bases.Nicknames.First(n => n.Equals(requested, StringComparison.OrdinalIgnoreCase));
        if (TooLongName(plan, file, "base", baseName, BaseSceneChecks.BaseLength, "base"))
            return null;
        var rooms = session.Bases.RoomsOf(baseName);
        if (rooms.FirstOrDefault(r => r.Nickname.Equals(spec.Room.Trim(), StringComparison.OrdinalIgnoreCase)) is not
            { } room)
        {
            plan.Refuse(file, $"The base {baseName} has no room {spec.Room.Trim()}. Its rooms are: " +
                              $"{SceneSections.Join(rooms.Select(r => r.Nickname))}.", RoomNotFound, "room");
            return null;
        }
        if (TooLongName(plan, file, "room", room.Nickname, BaseSceneChecks.RoomLength, "room"))
            return null;
        return (baseName, room.Nickname, RoomSpots.Of(session, RoomSpots.SetScriptOf(session, room.File)) ?? []);
    }

    /// <summary>The value of a line that names a room cutscene, and its install path, or null after a refusal of the
    /// plan.</summary>
    private static (string Value, string Path)? Cutscene(EditSession session, BaseScenePlan plan, string file,
        string cutscene, string part)
    {
        if (InstallPaths.TryParse(cutscene) is not { } parsed || !session.HasCutsceneFile(parsed) ||
            ContentPaths.DataValue(session.CutscenePath(parsed) ?? parsed) is not { } value)
        {
            plan.Refuse(file, $"No mod and no game folder has the cutscene {cutscene.Trim()}.", CutsceneNotFound, part);
            return null;
        }
        if (session.PlaysOnlyInSpace(parsed))
        {
            plan.Refuse(file, $"The cutscene {value} plays only in space. A base scene needs a room cutscene.",
                SpaceCutscene, part);
            return null;
        }
        return TooLongPath(plan, file, value, BaseSceneChecks.ScriptLength, part) ? null : (value, parsed);
    }

    /// <summary>The lines of the <c>[Char]</c> of a character, and the <c>[NPC]</c> that it adds, or null after a
    /// refusal of the plan.</summary>
    /// <param name="seen">The actors of the characters before, without letter case. The method adds the actor.</param>
    private static (List<EntryView> Lines, (string Nickname, string Costume)? Npc)? Character(EditSession session,
        BaseScenePlan plan, string file, string name, BaseSceneCharacter character, string part, string action,
        HashSet<string> actors, string room, IReadOnlyList<string> spots, HashSet<string> npcs, HashSet<string> seen)
    {
        var actor = character.Actor.Trim();
        if (actor.Length == 0)
        {
            plan.Refuse(file, "Each character needs an actor: the userprops.Actor value of a character entity of the " +
                              "cutscene.", MissionErrors.FieldValue, $"{part}.actor");
            return null;
        }
        if (TooLongName(plan, file, "actor", actor, BaseSceneChecks.ActorLength, $"{part}.actor"))
            return null;
        if (!actors.Contains(actor))
        {
            plan.Refuse(file, $"The cutscene {action} has no DEFORMABLE entity with userprops.Actor = {actor}. Add it with " +
                              $"cutscene_add_entity and fields {{\"userprops.Actor\": \"{actor}\"}}.", ActorNotFound,
                $"{part}.actor");
            return null;
        }
        if (!seen.Add(actor))
        {
            plan.Refuse(file, $"Two characters have the actor {actor}. The cutscene moves one object for each actor, so " +
                              "give each character its own actor.", ActorRepeated, $"{part}.actor");
            return null;
        }
        var costume = character.Costume?.Trim() is { Length: > 0 } c ? c : null;
        var npc = character.Npc?.Trim() is { Length: > 0 } n ? n : null;
        if ((costume == null) == (npc == null))
        {
            plan.Refuse(file, costume == null
                    ? $"Give costume or npc for the character {actor}."
                    : "Give costume or npc for each character, not both.", CostumeAndNpc,
                costume == null ? part : $"{part}.npc");
            return null;
        }
        (string, string)? newNpc = null;
        if (costume != null)
        {
            if (session.Lists.List("costume")?.Find(costume) is not { } entry)
            {
                plan.Refuse(file, $"The game data has no costume {costume}. Get the costumes from list_values with the " +
                                  "list costume.", CostumeNotFound, $"{part}.costume");
                return null;
            }
            npc = $"{name}_{actor}";
            if (npcs.Contains(npc))
            {
                plan.Refuse(file, $"specific_npc.ini has an NPC {npc}. The new character gets this nickname, so use " +
                                  "another scene name or actor.", MissionErrors.NameTaken, $"{part}.actor");
                return null;
            }
            newNpc = (npc, entry.Value);
        }
        else if (!npcs.Contains(npc!))
        {
            plan.Refuse(file, $"specific_npc.ini has no NPC {npc}.", NpcNotFound, $"{part}.npc");
            return null;
        }

        List<(string, string)> lines = [("npc", npc!), ("actor", actor)];
        if (character.Spot != null)
        {
            if (SpotOf(plan, file, room, character.Spot, spots, $"{part}.spot") is not { } spot)
                return null;
            lines.Add(("spot", spot));
        }
        if (character.Fidget != null)
        {
            if (InstallPaths.TryParse(character.Fidget) is not { } fidget || !session.HasCutsceneFile(fidget) ||
                ContentPaths.DataValue(session.CutscenePath(fidget) ?? fidget) is not { } fidgetValue)
            {
                plan.Refuse(file, $"No mod and no game folder has the cutscene {character.Fidget.Trim()}.",
                    CutsceneNotFound, $"{part}.fidget");
                return null;
            }
            lines.Add(("fidget", fidgetValue));
        }
        return (Entries(lines), newNpc);
    }

    /// <summary>A spot of the room in the letter case of the set script, or null after a refusal of the plan.</summary>
    private static string? SpotOf(BaseScenePlan plan, string file, string room, string spot, IReadOnlyList<string> spots,
        string part)
    {
        if (spots.FirstOrDefault(s => s.Equals(spot.Trim(), StringComparison.OrdinalIgnoreCase)) is { } found)
            return found;
        var list = spots.Count == 0 ? "none" : string.Join(", ", spots);
        plan.Refuse(file, $"The room {room} has no spot {spot.Trim()}. Its spots are: {list}.", SpotNotFound, part);
        return null;
    }

    /// <summary>The <c>[Trigger]</c> of a mission script of W, or null after a refusal of the plan: the script or the
    /// trigger does not exist, or the editor cannot change it.</summary>
    private static SectionRef? TriggerOf(EditSession session, BaseScenePlan plan, string file, TriggerRef trigger)
    {
        if (session.OpenDocument(trigger.Script) is not { State.Exists: true, HoldsScript: true } script)
        {
            plan.Refuse(file, $"The game data has no mission script {trigger.Script}.", MissionErrors.ScriptNotFound,
                "add_to");
            return null;
        }
        var index = MissionDraft.TriggerIndex(script, trigger.Name);
        if (index < 0)
        {
            plan.Refuse(file, $"The mission script {script.Path} has no trigger {trigger.Name.Trim()}.",
                MissionErrors.TriggerNotFound, "add_to");
            return null;
        }
        var section = new SectionRef(script.Path, script.IdentityAt(index));
        if (script.ReadOnlyReasonAt(index) is { } locked)
        {
            plan.Refuse(script.Path, $"The editor cannot change the trigger {trigger.Name.Trim()}: {locked}",
                MissionErrors.NotEditable, "add_to", section);
            return null;
        }
        return section;
    }

    /// <summary>The lines of a new section from their text.</summary>
    private static List<EntryView> Entries(IEnumerable<(string Name, string Text)> lines) =>
        ScenePlans.Entries(lines, binary: false, out var error) ??
        throw new InvalidOperationException($"A line of a base scene does not read: {error}");

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Count(int n, string noun) => $"{Number(n)} {noun}{(n == 1 ? "" : "s")}";
}
