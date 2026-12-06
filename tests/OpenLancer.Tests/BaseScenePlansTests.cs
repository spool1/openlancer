using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The base scene plans (see <see cref="BaseScenePlans"/>): a new base scene with its file, its new characters in
/// <c>specific_npc.ini</c> and its <c>Act_AddRTC</c> line, the refusals of a request, and the rename and the delete of a
/// scene of the active mod. Each plan is one undo step. The data is made up (see <see cref="BaseSceneWorkspace"/>).
/// </summary>
public sealed class BaseScenePlansTests
{
    private const string Scene = @"DATA\MISSIONS\act\SCENES\ol_bar_meet.ini";
    private const string SceneValue = @"MISSIONS\act\SCENES\ol_bar_meet.ini";
    private static readonly TriggerRef Space = new(BaseSceneWorkspace.MissionPath, "tr_space");

    /// <summary>A request with a character of the base game on its own spot and a new character on the spot of the
    /// reserve. The base, the room and the spots are in another letter case than the game data.</summary>
    private static BaseSceneSpec Meet(string name = "ol_bar_meet") => new(name, "ol01_01_base", "bar",
        BaseSceneWorkspace.CutscenePath)
    {
        Characters =
        [
            new BaseSceneCharacter("juni") { Npc = "ol_juni", Spot = "zs/npc/bar/01/a/stand" },
            new BaseSceneCharacter("trent") { Costume = "OL_COSTUME", Fidget = @"DATA\SCRIPTS\EXTRAS\ol_fidget.thn" },
        ],
        Spots = ["zs/npc/bar/02/a/stand"],
    };

    private static TestWorkspace Workspace()
    {
        var ws = BaseSceneWorkspace.Create(scene: null);
        ws.WriteBase(@"DATA\SCRIPTS\EXTRAS\ol_fidget.thn", "duration = 1\nentities = {}\nevents = {}\n");
        return ws;
    }

    private static BaseScenePlan Run(EditSession session, BaseScenePlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
        return plan;
    }

    private static Diagnostic Refused(BaseScenePlan plan, string detail, string? part)
    {
        Assert.False(plan.CanRun);
        var refusal = Assert.Single(plan.Refusals);
        Assert.Equal((detail, part), (refusal.Rule ?? EditPlan.PlanRefused, plan.RefusedPart));
        return refusal;
    }

    /// <summary>The lines of the sections of a file, one text for each section, or null when W has no such
    /// file.</summary>
    private static List<string>? Sections(EditSession session, string path) =>
        session.WorkingSections(path)?.Select(s => $"[{s.Name}] " + string.Join("; ",
            s.Select(e => $"{e.Name} = {string.Join(", ", e.Select(v => v.ToString()))}"))).ToList();

    /// <summary>The lines of the trigger <c>tr_space</c> of the mission script of the base game.</summary>
    private static List<string> Trigger(EditSession session) =>
        Sections(session, BaseSceneWorkspace.MissionPath)!.Single(s => s.Contains("nickname = tr_space")).Split("; ").ToList();

    private static List<string> Npcs(EditSession session) =>
        Sections(session, BaseSceneWorkspace.SpecificNpcPath)!;

    /// <summary>The mission problems of the base game script that name a base scene value.</summary>
    private static List<string> MissionProblems(EditSession session, string value) =>
        [.. session.Missions.Model(BaseSceneWorkspace.MissionPath).Problems
            .Where(p => p.Message.Contains(value, StringComparison.OrdinalIgnoreCase)).Select(p => p.Rule ?? "")];

    /// <summary>
    /// A new base scene makes its file, one new character in specific_npc.ini and the Act_AddRTC line with repeatable,
    /// as one undo step. The values take the letter case of the game data. The list of the base scenes holds the new
    /// file at once, so the mission line and the save checks find no problem.
    /// </summary>
    [Fact]
    public void ACreateWritesTheFileTheNewCharacterAndTheAddLineAsOneUndoStep()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var npcs = Npcs(session);
        var trigger = Trigger(session);

        var plan = Run(session, BaseScenePlans.Create(session, Meet() with { AddTo = Space, Repeatable = true }));

        Assert.Equal("Create base scene ol_bar_meet", plan.Label);
        Assert.Equal("Create base scene ol_bar_meet", session.UndoLabel);
        Assert.Equal((Scene, SceneValue), (plan.File, plan.Value));
        Assert.Equal(
        [
            @"[CharacterEncounter] Location = Ol01_01_Base, Bar; action = MISSIONS\OL\ol_bar_talk.thn; autoplay = True",
            "[Reserve] spot = Zs/NPC/Bar/02/A/Stand",
            "[Char] npc = ol_juni; actor = juni; spot = Zs/NPC/Bar/01/A/Stand",
            @"[Char] npc = ol_bar_meet_trent; actor = trent; fidget = SCRIPTS\EXTRAS\ol_fidget.thn",
        ], Sections(session, Scene));
        Assert.Equal([.. npcs, "[NPC] nickname = ol_bar_meet_trent; base_appr = ol_costume; individual_name = 1"],
            Npcs(session));
        Assert.Equal([.. trigger, $"Act_AddRTC = {SceneValue}, repeatable"], Trigger(session));
        Assert.NotNull(session.Get(plan.Encounter!));
        Assert.Equal(plan.Encounter, plan.SelectAfter);
        var npc = Assert.Single(plan.Npcs);
        Assert.NotNull(session.Get(npc));
        Assert.Equal([plan.Encounter!, npc], plan.Adds);
        Assert.Equal("tr_space", Assert.Single(plan.Changes).Id.Key);
        Assert.False(plan.NeedsConfirmation);
        Assert.Contains(SceneValue, session.Lists.List("base_scene")!.Entries.Select(e => e.Value));
        Assert.Empty(MissionProblems(session, SceneValue));
        Assert.DoesNotContain(BaseSceneChecks.SaveProblems(session), p => p.Severity == DiagnosticSeverity.Error);

        session.Undo();

        Assert.Null(Sections(session, Scene));
        Assert.Equal(npcs, Npcs(session));
        Assert.Equal(trigger, Trigger(session));

        session.Redo();
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        var text = ws.ReadModFile($@"files\{Scene}").ReplaceLineEndings("\n");
        Assert.Contains("autoplay = true\n", text);
        Assert.Contains("[Char]\nnpc = ol_bar_meet_trent\nactor = trent\n", text);
        Assert.Contains("nickname = ol_bar_meet_trent", ws.ReadModPatch(BaseSceneWorkspace.SpecificNpcPath));
    }

    /// <summary>A request without a trigger, without autoplay and without characters makes only the file: no autoplay
    /// line, no reserve and no mission line.</summary>
    [Fact]
    public void ACreateWithoutATriggerMakesOnlyTheFile()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var plan = Run(session, BaseScenePlans.Create(session,
            new BaseSceneSpec("ol_quiet", "Ol01_01_Base", "Bar", BaseSceneWorkspace.CutscenePath) { Autoplay = false }));

        Assert.Equal([@"[CharacterEncounter] Location = Ol01_01_Base, Bar; action = MISSIONS\OL\ol_bar_talk.thn"],
            Sections(session, @"DATA\MISSIONS\act\SCENES\ol_quiet.ini"));
        Assert.Empty(plan.Npcs);
        Assert.Empty(plan.Changes);
        Assert.Null(plan.MissionPart);
    }

    /// <summary>Each part of a request that the game cannot play refuses the plan, with its detail code and the part of
    /// the request.</summary>
    [Fact]
    public void EachProblemOfTheRequestRefusesThePlan()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        BaseScenePlan Plan(BaseSceneSpec spec) => BaseScenePlans.Create(session, spec);
        BaseSceneSpec WithCharacters(params BaseSceneCharacter[] characters) => Meet() with { Characters = characters };

        Refused(Plan(Meet("bad name")), MissionErrors.NameInvalid, "name");
        Assert.Contains("device", Refused(Plan(Meet("con")), MissionErrors.NameInvalid, "name").Message);
        Assert.Equal("The game has no base Ol09_01_Base.",
            Refused(Plan(Meet() with { Base = "Ol09_01_Base" }), BaseScenePlans.BaseNotFound, "base").Message);
        Assert.StartsWith("The base Ol01_01_Base has no room Kitchen. Its rooms are: ",
            Refused(Plan(Meet() with { Room = "Kitchen" }), BaseScenePlans.RoomNotFound, "room").Message);
        Assert.Equal(@"No mod and no game folder has the cutscene DATA\MISSIONS\OL\nothing.thn.",
            Refused(Plan(Meet() with { Cutscene = @"DATA\MISSIONS\OL\nothing.thn" }), BaseScenePlans.CutsceneNotFound,
                "cutscene").Message);
        Assert.Equal(@"The cutscene MISSIONS\OL\ol_space.thn plays only in space. A base scene needs a room cutscene.",
            Refused(Plan(Meet() with { Cutscene = BaseSceneWorkspace.SpaceCutscenePath }), BaseScenePlans.SpaceCutscene,
                "cutscene").Message);

        Assert.Equal("The room Bar has no spot Zs/NPC/Bar/09/A/Stand. Its spots are: Zs/NPC/Bar/01/A/Stand, " +
                     "Zs/NPC/Bar/02/A/Stand, Zs/NPC/Bar/03/A/Sit.",
            Refused(Plan(WithCharacters(new BaseSceneCharacter("juni") { Npc = "ol_juni", Spot = "Zs/NPC/Bar/09/A/Stand" })),
                BaseScenePlans.SpotNotFound, "characters[0].spot").Message);
        // A camera of the set script is no spot.
        Refused(Plan(Meet() with { Spots = ["Camera_0"] }), BaseScenePlans.SpotNotFound, "spots");
        Assert.Equal("2 characters have no spot of their own, and the reserve has only 1 spot. The game puts each such " +
                     "character at the next spot of the reserve. Give a spot of the room for each one.",
            Refused(Plan(WithCharacters(new BaseSceneCharacter("juni") { Npc = "ol_juni" }, new BaseSceneCharacter("trent") { Npc = "ol_trent" })),
                BaseScenePlans.TooFewSpots, "spots").Message);

        Assert.Equal(@"The cutscene MISSIONS\OL\ol_bar_talk.thn has no DEFORMABLE entity with userprops.Actor = extra. " +
                     "Add it with cutscene_add_entity and fields {\"userprops.Actor\": \"extra\"}.",
            Refused(Plan(WithCharacters(new BaseSceneCharacter("extra") { Npc = "ol_juni", Spot = "Zs/NPC/Bar/01/A/Stand" })),
                BaseScenePlans.ActorNotFound, "characters[0].actor").Message);
        Refused(Plan(WithCharacters(new BaseSceneCharacter("juni") { Npc = "ol_juni" }, new BaseSceneCharacter("JUNI") { Costume = "ol_costume" })),
            BaseScenePlans.ActorRepeated, "characters[1].actor");
        Refused(Plan(WithCharacters(new BaseSceneCharacter(" ") { Npc = "ol_juni" })), MissionErrors.FieldValue, "characters[0].actor");
        Assert.Equal("specific_npc.ini has no NPC ol_nobody.",
            Refused(Plan(WithCharacters(new BaseSceneCharacter("juni") { Npc = "ol_nobody" })), BaseScenePlans.NpcNotFound,
                "characters[0].npc").Message);
        Refused(Plan(WithCharacters(new BaseSceneCharacter("juni") { Costume = "no_costume" })), BaseScenePlans.CostumeNotFound,
            "characters[0].costume");
        Assert.Equal("Give costume or npc for each character, not both.",
            Refused(Plan(WithCharacters(new BaseSceneCharacter("juni") { Npc = "ol_juni", Costume = "ol_costume" })),
                BaseScenePlans.CostumeAndNpc, "characters[0].npc").Message);
        Assert.Equal("Give costume or npc for the character juni.",
            Refused(Plan(WithCharacters(new BaseSceneCharacter("juni"))), BaseScenePlans.CostumeAndNpc, "characters[0]").Message);
        // The new character of the scene "ol" with the actor "juni" gets the nickname of an NPC of the base game.
        Refused(Plan(Meet("ol") with { Characters = [new("juni") { Costume = "ol_costume", Spot = "Zs/NPC/Bar/01/A/Stand" }] }),
            MissionErrors.NameTaken, "characters[0].actor");
        Refused(Plan(WithCharacters(new BaseSceneCharacter("juni") { Npc = "ol_juni", Fidget = @"DATA\SCRIPTS\EXTRAS\none.thn" })),
            BaseScenePlans.CutsceneNotFound, "characters[0].fidget");

        Refused(Plan(Meet() with { AddTo = Space with { Name = "tr_none" } }), MissionErrors.TriggerNotFound, "add_to");
        Refused(Plan(Meet() with { AddTo = new TriggerRef(@"DATA\MISSIONS\OL\none.ini", "tr_space") }),
            MissionErrors.ScriptNotFound, "add_to");
        Refused(Plan(Meet() with { Repeatable = true }), MissionErrors.FieldValue, "repeatable");

        Run(session, Plan(Meet()));
        Refused(Plan(Meet("OL_BAR_MEET")), MissionErrors.PathInUse, "name");
    }

    /// <summary>The engine binds a character through the userprops.Actor value of a DEFORMABLE entity. An entity with
    /// the name of the actor and no such value does not count.</summary>
    [Fact]
    public void AnEntityWithTheNameOfTheActorButNoActorValueDoesNotCount()
    {
        using var ws = Workspace();
        ws.WriteBase(@"DATA\MISSIONS\OL\ol_bar_named.thn", """
            duration = 5
            entities = {
                { entity_name = "lonnigan", type = DEFORMABLE, template_name = "ol_costume" }
            }
            events = {}
            """);
        var session = ws.Session("act");

        Refused(BaseScenePlans.Create(session, Meet() with
        {
            Cutscene = @"DATA\MISSIONS\OL\ol_bar_named.thn",
            Characters = [new("lonnigan") { Costume = "ol_costume", Spot = "Zs/NPC/Bar/01/A/Stand" }],
        }), BaseScenePlans.ActorNotFound, "characters[0].actor");
    }

    /// <summary>The plan keeps the retail length limits: 63 characters of the path of the cutscene or of the room, and
    /// 31 characters of the base or of an actor.</summary>
    [Fact]
    public void AValueAboveTheRetailLengthLimitRefusesThePlan()
    {
        using var ws = Workspace();
        var longName = new string('l', 50);
        ws.WriteBase($@"DATA\MISSIONS\OL\{longName}.thn", "duration = 1\nentities = {}\nevents = {}\n");
        var longBase = "Ol01_09_Base".PadRight(32, 'b');
        var longRoom = new string('r', 64);
        ws.WriteBase(BaseWorkspace.UniversePath, BaseWorkspace.Universe + $"""

            [Base]
            nickname = {longBase}
            system = Ol01
            strid_name = 1009
            file = Universe\Systems\Ol01\Bases\ol_long.ini
            [Base]
            nickname = Ol01_08_Base
            system = Ol01
            strid_name = 1008
            file = Universe\Systems\Ol01\Bases\ol_room.ini
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\OL01\BASES\ol_room.ini", $"""
            [BaseInfo]
            nickname = Ol01_08_Base
            start_room = {longRoom}
            [Room]
            nickname = {longRoom}
            file = Universe\Systems\Ol01\Bases\Rooms\ol_shared_bar.ini
            """);
        var session = ws.Session("act");

        Assert.Equal($"The base {longBase} has 32 characters. The game reads at most 31, so the scene does not play as it " +
                     "should.",
            Refused(BaseScenePlans.Create(session, Meet() with { Base = longBase }), BaseScenePlans.NameTooLong, "base")
                .Message);
        Assert.Equal($"The room {longRoom} has 64 characters. The game reads at most 63, so the scene does not play as it " +
                     "should.",
            Refused(BaseScenePlans.Create(session, Meet() with { Base = "Ol01_08_Base", Room = longRoom }),
                BaseScenePlans.NameTooLong, "room").Message);

        Assert.Equal($@"The path MISSIONS\OL\{longName}.thn has 66 characters. The game reads at most 63, so the scene never " +
                     "plays. Use a shorter name.",
            Refused(BaseScenePlans.Create(session, Meet() with { Cutscene = $@"DATA\MISSIONS\OL\{longName}.thn" }),
                BaseScenePlans.PathTooLong, "cutscene").Message);
        var actor = new string('a', 32);
        Assert.Equal($"The actor {actor} has 32 characters. The game reads at most 31, so the scene does not play as it " +
                     "should.",
            Refused(BaseScenePlans.Create(session, Meet() with { Characters = [new(actor) { Npc = "ol_juni" }] }),
                BaseScenePlans.NameTooLong, "characters[0].actor").Message);
        Refused(BaseScenePlans.Create(session, Meet(new string('n', 49))), MissionErrors.NameInvalid, "name");
    }

    /// <summary>A mod with a long id gives a long path to the Act_AddRTC line: MISSIONS\&lt;id&gt;\SCENES\&lt;name&gt;.ini.
    /// The plan refuses a new name or a rename that makes the path longer than 127 characters, and it accepts
    /// 127.</summary>
    [Fact]
    public void ANameThatMakesTheAddPathTooLongRefusesTheCreateAndTheRename()
    {
        using var ws = Workspace();
        var id = "m".PadRight(59, 'o');
        ws.Mod(id, new());
        ws.WriteProfile("lower", id);
        var session = ws.Session(id);
        var tooLong = new string('n', 48);

        Assert.Equal(127, BaseScenePlans.AddPathLength);
        Assert.Equal($@"The path MISSIONS\{id}\SCENES\{tooLong}.ini has 128 characters. The game reads at most 127, so the " +
                     "scene never plays. Use a shorter name.",
            Refused(BaseScenePlans.Create(session, Meet(tooLong)), BaseScenePlans.PathTooLong, "name").Message);
        Assert.Equal(127, Run(session, BaseScenePlans.Create(session, Meet(new string('n', 47)))).Value!.Length);
        Run(session, BaseScenePlans.Create(session, Meet("ol_s") with { Characters = [], Spots = [] }));

        Refused(BaseScenePlans.Rename(session, $@"DATA\MISSIONS\{id}\SCENES\ol_s.ini", tooLong), BaseScenePlans.PathTooLong,
            "new_name");
    }

    /// <summary>
    /// A rename moves the file and gives each mission line that names it the new path, also a line with another
    /// spelling of the path. It needs a confirmation, because it changes a mission script. One undo gives back the old
    /// file and the old lines.
    /// </summary>
    [Fact]
    public void ARenameMovesTheFileAndChangesTheMissionLinesAsOneUndoStep()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, BaseScenePlans.Create(session, Meet() with { AddTo = Space }));
        var applied = session.Missions.Apply(new AddAction(Space,
            LineSpec.Raw("Act_RemoveRTC", "missions/ACT/scenes/ol_bar_meet.ini")));
        Assert.Equal(EditStatus.Applied, applied.Status);
        var sections = Sections(session, Scene);
        var trigger = Trigger(session);

        var plan = Run(session, BaseScenePlans.Rename(session, Scene, "ol_bar_talk2"));

        const string renamed = @"DATA\MISSIONS\act\SCENES\ol_bar_talk2.ini";
        Assert.Equal("Rename base scene ol_bar_meet to ol_bar_talk2", session.UndoLabel);
        Assert.Equal((renamed, @"MISSIONS\act\SCENES\ol_bar_talk2.ini"), (plan.File, plan.Value));
        Assert.Equal([Scene], plan.RemovedFiles);
        Assert.Null(Sections(session, Scene));
        Assert.Equal(sections, Sections(session, renamed));
        Assert.Equal([@"Act_AddRTC = MISSIONS\act\SCENES\ol_bar_talk2.ini", @"Act_RemoveRTC = MISSIONS\act\SCENES\ol_bar_talk2.ini"],
            Trigger(session).Where(l => l.Contains("RTC")));
        Assert.True(plan.NeedsConfirmation);
        // The Act_RemoveRTC line did not match the Act_AddRTC line before the rename. After it, the two lines match.
        Assert.StartsWith(@"The mission lines name ol_bar_meet with 2 spellings of its path: MISSIONS\act\SCENES\ol_bar_meet.ini, " +
                          @"missions/ACT/scenes/ol_bar_meet.ini. The rename gives each line the path MISSIONS\act\SCENES\ol_bar_talk2.ini.",
            Assert.Single(plan.Warnings).Message);
        Assert.Contains(plan.Changes, c => c.Id.Key == "tr_space");
        Assert.Equal(plan.Encounter, plan.SelectAfter);
        Assert.NotNull(session.Get(plan.Encounter!));
        Assert.Empty(MissionProblems(session, "ol_bar_talk2"));

        session.Undo();

        Assert.Equal(sections, Sections(session, Scene));
        Assert.Null(Sections(session, renamed));
        Assert.Equal(trigger, Trigger(session));
    }

    /// <summary>A rename gives no spelling warning when the lines that compare the path have the spelling of the
    /// Act_AddRTC line, or when only Act_AddRTC lines have other spellings. An Act_AddRTC line compares no
    /// path.</summary>
    [Fact]
    public void ARenameWarnsOnlyWhenALineThatComparesThePathHasAnotherSpelling()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, BaseScenePlans.Create(session, Meet() with { AddTo = Space }));
        Assert.Equal(EditStatus.Applied,
            session.Missions.Apply(new AddAction(Space, LineSpec.Raw("Act_RemoveRTC", SceneValue))).Status);
        Run(session, BaseScenePlans.Create(session, Meet("ol_adds") with { Characters = [], Spots = [], AddTo = Space }));
        Assert.Equal(EditStatus.Applied,
            session.Missions.Apply(new AddAction(Space, LineSpec.Raw("Act_AddRTC", "missions/act/scenes/OL_ADDS.ini"))).Status);

        var same = BaseScenePlans.Rename(session, Scene, "ol_bar_one");
        var adds = BaseScenePlans.Rename(session, @"DATA\MISSIONS\act\SCENES\ol_adds.ini", "ol_adds_two");

        Assert.Equal((0, true), (same.Warnings.Count, same.NeedsConfirmation));
        Assert.Equal((0, true), (adds.Warnings.Count, adds.NeedsConfirmation));
    }

    /// <summary>A rename refuses the old name in another letter case, a path that a file has, a base scene of the base
    /// game and a file that is no base scene.</summary>
    [Fact]
    public void ARenameRefusesTheSameNameATakenPathAndAFileThatTheModDoesNotAdd()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, BaseScenePlans.Create(session, Meet()));
        Run(session, BaseScenePlans.Create(session, Meet("ol_other") with { Characters = [], Spots = [] }));

        Refused(BaseScenePlans.Rename(session, Scene, "OL_BAR_MEET"), MissionErrors.NameInvalid, "new_name");
        Refused(BaseScenePlans.Rename(session, Scene, "ol bar"), MissionErrors.NameInvalid, "new_name");
        Refused(BaseScenePlans.Rename(session, Scene, "ol_other"), MissionErrors.PathInUse, "new_name");
        var other = Refused(BaseScenePlans.Rename(session, BaseSceneWorkspace.BaseScenePath, "ol_new"),
            BaseScenePlans.NotOwnFile, null);
        Refused(BaseScenePlans.Rename(session, BaseSceneWorkspace.MissionPath, "ol_new"), MissionErrors.ItemNotFound, null);

        Assert.Equal(new SectionRef(BaseSceneWorkspace.BaseScenePath, new SectionIdentity("CharacterEncounter", null)),
            other.Target);
    }

    /// <summary>
    /// A list:base_scene/ reference names the [CharacterEncounter] of its file, also of a new file before the save. The
    /// mission lines of the reference are the lines that name the file in any letter case and with either slash. The
    /// sec: reference of another section of the file names no base scene. The Act_AddRTC command of the plans writes
    /// repeatable only when asked.
    /// </summary>
    [Fact]
    public void ABaseSceneReferenceNamesTheEncounterAndFindsTheLinesOfEachSpelling()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, BaseScenePlans.Create(session, Meet() with { AddTo = Space }));
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(
            BaseScenePlans.AddLine(Space, "missions/act/scenes/OL_BAR_MEET.ini", repeatable: false)).Status);
        var reference = ItemRefs.OfBaseScene(SceneValue);
        var encounter = new SectionRef(Scene, new SectionIdentity("CharacterEncounter", null));

        var lines = session.Missions.Queries.FindReferences(reference);

        Assert.Equal(@"list:base_scene/MISSIONS\act\SCENES\ol_bar_meet.ini", reference);
        Assert.Equal(encounter, ItemRefs.ResolveSection(session, ItemRefs.Parse(reference)));
        Assert.Equal(Scene, ItemRefs.BaseSceneFileOf(session, ItemRefs.Parse(reference)));
        Assert.Equal(Scene, ItemRefs.BaseSceneFileOf(session, ItemRefs.Parse(ItemRefs.Of(encounter))));
        Assert.Null(ItemRefs.BaseSceneFileOf(session,
            ItemRefs.Parse(ItemRefs.Of(new SectionRef(Scene, new SectionIdentity("Char", null))))));
        Assert.Null(ItemRefs.BaseSceneFileOf(session, ItemRefs.Parse("list:costume/ol_costume")));
        Assert.Equal(["Act_AddRTC", "Act_AddRTC"], lines.Select(l => l.Key));
        Assert.Equal(@"Act_AddRTC = missions/act/scenes/OL_BAR_MEET.ini", Trigger(session)[^1]);
        Assert.Throws<EditException>(() =>
            ItemRefs.ResolveSection(session, ItemRefs.Parse(@"list:base_scene/MISSIONS\act\SCENES\ol_none.ini")));
    }

    /// <summary>
    /// A delete takes the file and the new character of the scene. A character of the base game stays. Each mission line
    /// that names the file shows "Missing" with what the game does with its key, and stops the save. So the delete needs
    /// a confirmation. One undo gives back the file, the character and the mission lines without a problem.
    /// </summary>
    [Fact]
    public void ADeleteTakesTheFileAndItsNewCharacterAndLeavesAMissingLine()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, BaseScenePlans.Create(session, Meet() with { AddTo = Space }));
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new AddTrigger(new ScriptRef(BaseSceneWorkspace.MissionPath))
            { Nickname = "tr_after", Condition = LineSpec.Raw("Cnd_RTCDone", SceneValue) }).Status);
        Assert.Equal(EditStatus.Applied,
            session.Missions.Apply(new AddAction(Space, LineSpec.Raw("Act_RemoveRTC", SceneValue))).Status);
        var sections = Sections(session, Scene);
        var npcs = Npcs(session);

        var plan = Run(session, BaseScenePlans.Delete(session, [Scene]));

        Assert.Equal("Delete base scene ol_bar_meet", session.UndoLabel);
        Assert.Null(Sections(session, Scene));
        Assert.DoesNotContain(Npcs(session), s => s.Contains("ol_bar_meet_trent"));
        Assert.Contains(Npcs(session), s => s.Contains("nickname = ol_juni"));
        Assert.Equal([(DeleteReason.Target, null), (DeleteReason.Cascade, "npc = ol_bar_meet_trent")],
            plan.Deletes.Select(d => (d.Why, d.Cause)));
        Assert.Equal(
        [
            ("Act_AddRTC", true, "The game loads no base scene for this line, because the file is gone."),
            ("Act_RemoveRTC", true, "This line has no effect in the game, because the base scene file is gone."),
            ("Cnd_RTCDone", true, "The trigger never starts, because the base scene of this line never plays."),
        ], plan.MissionMissing.Select(m => (m.Key, m.BlocksSave, m.Consequence)).OrderBy(m => m.Key, StringComparer.Ordinal));
        Assert.True(plan.NeedsConfirmation);
        Assert.Null(plan.SelectAfter);
        Assert.Equal([Scene], plan.RemovedFiles);
        Assert.Equal(["M22", "M22", "M22"], MissionProblems(session, SceneValue));
        Assert.DoesNotContain(SceneValue, session.Lists.List("base_scene")!.Entries.Select(e => e.Value));

        session.Undo();

        Assert.Equal(sections, Sections(session, Scene));
        Assert.Equal(npcs, Npcs(session));
        Assert.Empty(MissionProblems(session, SceneValue));
    }

    /// <summary>A new character that another base scene names stays after the delete. A delete of scenes without
    /// mission lines needs no confirmation, and a delete of a base scene of the base game refuses.</summary>
    [Fact]
    public void ADeleteKeepsACharacterThatAnotherSceneNames()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Run(session, BaseScenePlans.Create(session, Meet()));
        Run(session, BaseScenePlans.Create(session, Meet("ol_again") with
        {
            Characters = [new("trent") { Npc = "ol_bar_meet_trent", Spot = "Zs/NPC/Bar/01/A/Stand" }],
        }));

        var plan = Run(session, BaseScenePlans.Delete(session, [Scene, Scene.ToUpperInvariant()]));

        Assert.Equal("Delete base scene ol_bar_meet", plan.Label);
        Assert.Contains(Npcs(session), s => s.Contains("ol_bar_meet_trent"));
        Assert.Equal(DeleteReason.Target, Assert.Single(plan.Deletes).Why);
        Assert.False(plan.NeedsConfirmation);

        var both = Run(session, BaseScenePlans.Delete(session, [@"DATA\MISSIONS\act\SCENES\ol_again.ini"]));
        Assert.Equal(DeleteReason.Cascade, both.Deletes[1].Why);
        Assert.DoesNotContain(Npcs(session), s => s.Contains("ol_bar_meet_trent"));

        Refused(BaseScenePlans.Delete(session, [BaseSceneWorkspace.BaseScenePath]), BaseScenePlans.NotOwnFile, null);
        Refused(BaseScenePlans.Delete(session, []), EditPlan.PlanRefused, null);
    }
}
