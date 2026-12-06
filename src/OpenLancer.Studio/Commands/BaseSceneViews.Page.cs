using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;

namespace OpenLancer.Studio.Commands;

/// <summary>A place on the base scene page that a step of its completeness panel goes to.</summary>
internal enum BaseScenePagePart
{
    /// <summary>The raw INI block of the file. In 1.0, the base, the room, the cutscene and the characters change only
    /// there.</summary>
    RawIni,

    /// <summary>The Missions tab, where the user opens a mission to add a trigger line. The trigger step goes there when
    /// the active mod has no mission script.</summary>
    Missions,
}

/// <summary>A character of the base scene page.</summary>
/// <param name="View">The facts of the <c>[Char]</c>.</param>
/// <param name="RoomRole">True when the actor names a character of the room by its role, for example the bartender,
/// and no <c>[NPC]</c> of <c>specific_npc.ini</c> is the character. The game then shows that character.</param>
/// <param name="SpotInRoom">False when the <c>spot</c> line names a spot that the room does not have. The game then
/// reads it as no spot.</param>
internal sealed record BaseScenePageCharacter(BaseSceneCharacterView View, bool RoomRole, bool SpotInRoom);

/// <summary>The facts of the base scene page of a base scene file (section F.1 of the dialogue design).</summary>
/// <param name="Scene">The facts of the file.</param>
/// <param name="Name">The file name without <c>.ini</c>: the name that a rename changes.</param>
/// <param name="LockReason">Why the active mod cannot rename or delete the scene, or null (see
/// <see cref="BaseScenePlans.LockReason"/>).</param>
/// <param name="AutoplayLock">Why the row "Plays when the player enters" cannot change, or null. The row uses the plan
/// of <c>set_fields</c>.</param>
/// <param name="BaseSection">The <c>[Base]</c> of <c>universe.ini</c> of the base, or null.</param>
/// <param name="RoomSection">The <c>[Room]</c> of the base file of the room, or null.</param>
/// <param name="Characters">The characters, in file order.</param>
/// <param name="AddedBy">The <c>Act_AddRTC</c> lines that name the file.</param>
/// <param name="RemovedBy">The <c>Act_RemoveRTC</c> lines that name the file.</param>
/// <param name="WaitedBy">The <c>Cnd_RTCDone</c> lines that name the file.</param>
/// <param name="Completeness">The four parts of a base scene that the game needs.</param>
internal sealed record BaseScenePageView(BaseSceneView Scene, string Name, string? LockReason, string? AutoplayLock,
    SectionRef? BaseSection, SectionRef? RoomSection, IReadOnlyList<BaseScenePageCharacter> Characters,
    IReadOnlyList<MissionNameUse> AddedBy, IReadOnlyList<MissionNameUse> RemovedBy,
    IReadOnlyList<MissionNameUse> WaitedBy, CompletenessReport Completeness)
{
    /// <summary>True when the active mod can rename and delete the scene.</summary>
    public bool CanEdit => LockReason == null;
}

internal static partial class BaseSceneViews
{
    /// <summary>The title of the completeness panel of a base scene.</summary>
    public const string CompletenessTitle = "Base scene";

    /// <summary>The name of the step of the <c>Location</c> line.</summary>
    public const string PlaceStep = "Base and room";

    /// <summary>The name of the step of the room cutscene.</summary>
    public const string CutsceneStep = "Cutscene";

    /// <summary>The name of the step of the characters and their spots.</summary>
    public const string CharactersStep = "Characters with spots";

    /// <summary>The name of the step of the <c>Act_AddRTC</c> line.</summary>
    public const string TriggerStep = "Added by a trigger";

    private const string LocationKey = "location";
    private const string AutoplayKey = "autoplay";

    /// <summary>The keys of <c>[CharacterEncounter]</c> that name a cutscene.</summary>
    private static readonly string[] ScriptKeys = ["action", "offer", "decision", "accept", "reject", "decline"];

    /// <summary>True for a section that has the base scene page: the <c>[CharacterEncounter]</c> of a base scene file.
    /// The other sections of the file show their keys with a link to the scene.</summary>
    public static bool IsPageSection(EditSession session, SectionRef section) =>
        section.Equals(ItemRefs.BaseSceneEncounter(session, section.Path));

    /// <summary>The <c>[CharacterEncounter]</c> of the base scene file of another section of that file, for example of
    /// a <c>[Char]</c>, or null for a section of another file and for the <c>[CharacterEncounter]</c> itself.</summary>
    public static SectionRef? EncounterOfPart(EditSession session, SectionRef section) =>
        ItemRefs.BaseSceneEncounter(session, section.Path) is { } encounter && !encounter.Equals(section)
            ? encounter
            : null;

    /// <summary>The facts of the base scene page of a <c>[CharacterEncounter]</c>, or null for another section. The
    /// view reads the checks and the mission scripts, so make it once for each change of W.</summary>
    public static BaseScenePageView? Page(EditSession session, SectionRef section)
    {
        if (!IsPageSection(session, section) || Of(session, section.Path) is not { } scene)
            return null;
        var references = session.Missions.References;
        var uses = references.Uses(MissionReferences.BaseSceneKinds,
            references.Names(MissionReferences.BaseSceneKinds, BaseScenePlans.NamesFile(scene.File)));
        List<MissionNameUse> Lines(string key) =>
            uses.Where(u => u.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        var added = Lines("Act_AddRTC");

        var place = scene.Base is { } baseName ? session.Base(baseName) : null;
        var room = place?.Rooms.FirstOrDefault(r => r.Nickname.Equals(scene.Room, StringComparison.OrdinalIgnoreCase));
        var characters = scene.Characters.Select(c => new BaseScenePageCharacter(c,
            c.NpcSection == null && c.Actor != null && scene.Base != null && scene.Room != null &&
            BasePlans.FixtureOf(session, scene.Base, scene.Room, c.Actor) != null,
            c.Spot == null || scene.RoomSpots == null ||
            scene.RoomSpots.Contains(c.Spot, StringComparer.OrdinalIgnoreCase))).ToList();
        var autoplayLock = session.Get(scene.Encounter) is { } view
            ? FieldBinding.Create(session, scene.Encounter, view, AutoplayKey).ReadOnlyReason
            : null;
        return new BaseScenePageView(scene, System.IO.Path.GetFileNameWithoutExtension(scene.File),
            BaseScenePlans.LockReason(session, scene.File), autoplayLock, place?.Entry, room?.Section, characters,
            added, Lines("Act_RemoveRTC"), Lines("Cnd_RTCDone"), Completeness(session, scene, added));
    }

    /// <summary>
    /// The four parts of a base scene that the game needs: a known base and room, a room cutscene, characters with
    /// spots and an <c>Act_AddRTC</c> line. A step is missing when the checks give a problem for it (see
    /// <see cref="BaseSceneChecks"/>). A step with only problems of the base game is hidden, and so is another missing
    /// step of a scene of the base game, because the base game misses it too.
    /// </summary>
    private static CompletenessReport Completeness(EditSession session, BaseSceneView scene,
        IReadOnlyList<MissionNameUse> added)
    {
        var origin = session.FileOrigin(scene.File).Origin;
        var missing = origin == ValueOrigin.Base ? CompletenessState.Hidden : CompletenessState.Missing;
        var problems = BaseSceneChecks.ProblemsOf(session, scene.File);
        var encounter = problems.Where(p => scene.Encounter.Equals(p.Target)).ToList();

        const string placeReason = "The game plays the scene only in the room of its Location line.";
        var placeProblem = encounter.FirstOrDefault(p => KeyIs(p.Key, LocationKey));
        var place = placeProblem != null
            ? new CompletenessStep(PlaceStep, StateOf([placeProblem]), placeReason, placeProblem.Message,
                BaseScenePagePart.RawIni, IsError: placeProblem.Severity == DiagnosticSeverity.Error)
            : new CompletenessStep(PlaceStep, CompletenessState.Done, placeReason);

        const string cutsceneReason = "When the scene starts, the game plays the room cutscene of its action line.";
        var cutsceneProblem = encounter.FirstOrDefault(p => ScriptKeys.Any(k => KeyIs(p.Key, k)));
        var cutscene = cutsceneProblem != null
            ? new CompletenessStep(CutsceneStep, StateOf([cutsceneProblem]), cutsceneReason, cutsceneProblem.Message,
                BaseScenePagePart.RawIni, IsError: cutsceneProblem.Severity == DiagnosticSeverity.Error)
            : scene.Cutscene == null
                ? new CompletenessStep(CutsceneStep, missing, cutsceneReason,
                    "The scene has no action line, so it plays no cutscene.", BaseScenePagePart.RawIni)
                : new CompletenessStep(CutsceneStep, CompletenessState.Done, cutsceneReason);

        const string charactersReason = "The game puts each character at its spot. A character without a spot takes " +
                                        "the next free spot of the reserve.";
        var parts = problems.Where(p => p.Target is { } target && !target.Equals(scene.Encounter)).ToList();
        var characters = parts.Count > 0
            ? new CompletenessStep(CharactersStep, StateOf(parts), charactersReason, PartsDetail(parts),
                parts[0].Target, IsError: parts.Any(p => p.Severity == DiagnosticSeverity.Error))
            : scene.Characters.Count == 0
                ? new CompletenessStep(CharactersStep, missing, charactersReason,
                    "The scene has no characters. The game plays only its cutscene in the room.",
                    BaseScenePagePart.RawIni)
                : new CompletenessStep(CharactersStep, CompletenessState.Done, charactersReason);

        const string triggerReason = "An Act_AddRTC line of a trigger adds the scene to its room. Without it, the " +
                                     "game never plays the scene.";
        var trigger = added.Count > 0
            ? new CompletenessStep(TriggerStep, CompletenessState.Done, triggerReason)
            : ModScript(session) is { } script
                ? new CompletenessStep(TriggerStep, missing, triggerReason,
                    $"No trigger adds the scene. In the Mission tab, add an Act_AddRTC line with {scene.Value} to a " +
                    "trigger.", MissionRef.Of(script))
                : new CompletenessStep(TriggerStep, missing, triggerReason,
                    $"No trigger adds the scene, and the active mod has no mission. In the Missions tab, open a " +
                    $"mission, then add an Act_AddRTC line with {scene.Value} to a trigger.", BaseScenePagePart.Missions);
        return new CompletenessReport(CompletenessTitle, [place, cutscene, characters, trigger])
        {
            HiddenMessages = BaseGameMessages.Count(problems),
        };
    }

    /// <summary>The state of a step with problems: hidden when each problem is a problem of the base game, else
    /// missing.</summary>
    private static CompletenessState StateOf(IReadOnlyList<Diagnostic> problems) =>
        problems.All(p => p.Origin?.IsBaseGame == true) ? CompletenessState.Hidden : CompletenessState.Missing;

    /// <summary>The detail of the characters step: the first problem of a <c>[Char]</c> or a <c>[Reserve]</c>, and the
    /// number of the other problems.</summary>
    private static string PartsDetail(IReadOnlyList<Diagnostic> problems) => problems.Count == 1
        ? problems[0].Message
        : $"{problems[0].Message} The checks give {problems.Count - 1} more " +
          $"{(problems.Count == 2 ? "problem" : "problems")} for the characters and the spots.";

    /// <summary>The first mission script of the active mod, or null. "Go to" of the trigger step opens it.</summary>
    private static string? ModScript(EditSession session) =>
        session.ActiveMod == null
            ? null
            : session.Missions.ScriptPaths().FirstOrDefault(p => session.FileOrigin(p).Origin == ValueOrigin.ActiveMod);

    private static bool KeyIs(string? key, string name) =>
        string.Equals(key?.Trim(), name, StringComparison.OrdinalIgnoreCase);
}
