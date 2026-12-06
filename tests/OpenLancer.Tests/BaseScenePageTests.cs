using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The base scene page of the Inspector (section F.1 of the dialogue design): the view of a base scene file from W (see
/// <see cref="BaseSceneViews.Page"/>), its completeness panel with the target of each missing step, its rows, and the
/// hand edits of the page: "Plays when the player enters" with undo, the rename and the delete through
/// <see cref="BaseScenePlans"/>. The data is made up (see <see cref="BaseSceneWorkspace"/>).
/// </summary>
public sealed class BaseScenePageTests
{
    private const string ModScript = @"DATA\MISSIONS\act\act_story.ini";

    private static readonly SectionRef Encounter = EncounterOf(BaseSceneWorkspace.ScenePath);

    private static readonly TriggerRef Space = new(BaseSceneWorkspace.MissionPath, "tr_space");

    private static SectionRef EncounterOf(string path) => new(path, new SectionIdentity("CharacterEncounter", null));

    private static BaseScenePageView Page(EditSession session, SectionRef? section = null) =>
        Assert.IsType<BaseScenePageView>(BaseSceneViews.Page(session, section ?? Encounter));

    private static CompletenessStep Step(BaseScenePageView page, string name) =>
        page.Completeness.Steps.Single(s => s.Name == name);

    private static void Run(EditSession session, EditPlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    private static void Apply(EditSession session, MissionCommand command) =>
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(command).Status);

    /// <summary>The scene of the active mod has a known base and room, a room cutscene and two characters with spots.
    /// No trigger adds it, and the mod has no mission, so the trigger step goes to the Missions tab. The rows give the
    /// base, the room, the cutscene, the characters with their NPC, costume, spot and fidget, and the reserve.</summary>
    [Fact]
    public void ASceneWithoutATriggerMissesOnlyTheTriggerStep()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");

        var page = Page(session);

        Assert.Equal("ol_bar_talk", page.Name);
        Assert.Equal(("Ol01_01_Base", "Bar", true), (page.Scene.Base, page.Scene.Room, page.Scene.Autoplay));
        Assert.Equal(BaseSceneWorkspace.CutscenePath, page.Scene.Cutscene, StringComparer.OrdinalIgnoreCase);
        Assert.True(page.CanEdit);
        Assert.Null(page.AutoplayLock);
        Assert.Equal("ol01_01_base", page.BaseSection?.Id.Key, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Room", page.RoomSection?.Id.Type, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["Zs/NPC/Bar/02/A/Stand"], page.Scene.Reserve);
        Assert.Equal(BaseSceneWorkspace.BarSpots, page.Scene.RoomSpots);
        Assert.Equal(
        [
            ("juni", "ol_juni", "ol_costume", "Zs/NPC/Bar/01/A/Stand", true, false),
            ("trent", "ol_trent", "ol_costume", null, true, false),
        ], page.Characters.Select(c => (c.View.Actor, c.View.Npc, c.View.Costume, c.View.Spot, c.SpotInRoom, c.RoomRole)));
        Assert.Equal(new SectionRef(BaseSceneWorkspace.SpecificNpcPath, new SectionIdentity("NPC", "ol_juni")),
            page.Characters[0].View.NpcSection);
        Assert.Equal(@"DATA\SCRIPTS\EXTRAS\ol_fidget.thn", page.Characters[0].View.Fidget, StringComparer.OrdinalIgnoreCase);
        Assert.Null(page.Characters[1].View.Fidget);

        Assert.Equal("3 of 4 steps complete", page.Completeness.Summary);
        Assert.Equal(
            [BaseSceneViews.PlaceStep, BaseSceneViews.CutsceneStep, BaseSceneViews.CharactersStep, BaseSceneViews.TriggerStep],
            page.Completeness.Steps.Select(s => s.Name));
        var trigger = Assert.Single(page.Completeness.Missing);
        Assert.Equal(BaseSceneViews.TriggerStep, trigger.Name);
        Assert.Equal(BaseScenePagePart.Missions, trigger.GoTo);
        Assert.False(trigger.IsError);
        Assert.Contains("the active mod has no mission. In the Missions tab, open a mission", trigger.Detail);
        Assert.Contains(BaseSceneWorkspace.SceneValue, trigger.Detail);
        Assert.Empty(page.AddedBy);
    }

    /// <summary>The trigger step goes to the first mission of the active mod. An Act_AddRTC line completes the scene,
    /// and the page lists it with the Act_RemoveRTC and Cnd_RTCDone lines that name the file.</summary>
    [Fact]
    public void TheTriggerStepOpensAMissionOfTheModAndTheLinesThatNameTheSceneShow()
    {
        using var ws = BaseSceneWorkspace.Create(modFiles: new Dictionary<string, string>
        {
            [ModScript] = "[Mission]\n\n[Trigger]\nnickname = tr_act\nInitState = ACTIVE\nCnd_True = no_params\n",
        });
        var session = ws.Session("act");

        var goTo = Assert.IsType<MissionRef>(Step(Page(session), BaseSceneViews.TriggerStep).GoTo);
        Assert.Equal(ModScript, goTo.Script, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("In the Mission tab", Step(Page(session), BaseSceneViews.TriggerStep).Detail);

        Apply(session, new AddAction(Space, LineSpec.Raw("Act_AddRTC", BaseSceneWorkspace.SceneValue)));
        Apply(session, new AddAction(Space, LineSpec.Raw("Act_RemoveRTC", "missions/act/scenes/OL_BAR_TALK.ini")));
        Apply(session, new AddTrigger(new ScriptRef(BaseSceneWorkspace.MissionPath))
            { Nickname = "tr_after", Condition = LineSpec.Raw("Cnd_RTCDone", BaseSceneWorkspace.SceneValue) });

        var page = Page(session);
        Assert.True(page.Completeness.Complete);
        Assert.Equal("All 4 steps complete.", page.Completeness.Summary);
        var added = Assert.Single(page.AddedBy);
        Assert.Equal(("Act_AddRTC", "tr_space"), (added.Key, added.Section.Id.Key));
        Assert.Equal(BaseSceneWorkspace.MissionPath, added.Script, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("missions/act/scenes/OL_BAR_TALK.ini", Assert.Single(page.RemovedBy).Name);
        Assert.Equal("tr_after", Assert.Single(page.WaitedBy).Section.Id.Key);
    }

    /// <summary>A scene without an action line misses the cutscene step, which goes to the raw INI block. A problem of
    /// the reserve and a [Char] for which the game finds no character make the characters step an error. It goes to the
    /// section of the first problem and counts the others.</summary>
    [Fact]
    public void TheCutsceneAndCharacterStepsGoToTheRawBlockAndToTheSectionOfTheFirstProblem()
    {
        using var ws = BaseSceneWorkspace.Create("""
            [CharacterEncounter]
            Location = Ol01_01_Base, Bar
            [Reserve]
            spot = Zs/NPC/Bar/09/A/Stand
            [Char]
            npc = ol_nobody
            actor = nobody
            spot = Zs/NPC/Bar/08/A/Stand
            """);
        var session = ws.Session("act");

        var page = Page(session);

        Assert.True(Step(page, BaseSceneViews.PlaceStep).State == CompletenessState.Done);
        var cutscene = Step(page, BaseSceneViews.CutsceneStep);
        Assert.Equal((CompletenessState.Missing, false), (cutscene.State, cutscene.IsError));
        Assert.Equal(BaseScenePagePart.RawIni, cutscene.GoTo);
        Assert.Equal("The scene has no action line, so it plays no cutscene.", cutscene.Detail);
        var characters = Step(page, BaseSceneViews.CharactersStep);
        Assert.Equal((CompletenessState.Missing, true), (characters.State, characters.IsError));
        var sections = session.Sections(BaseSceneWorkspace.ScenePath);
        Assert.Equal(sections[1], characters.GoTo);
        Assert.Contains("Zs/NPC/Bar/09/A/Stand", characters.Detail);
        Assert.EndsWith("The checks give 2 more problems for the characters and the spots.", characters.Detail);
        Assert.True(page.Completeness.HasError);
        var character = Assert.Single(page.Characters);
        Assert.Equal((false, false), (character.SpotInRoom, character.RoomRole));
        Assert.Null(character.View.NpcSection);
    }

    /// <summary>A Location line with a room that the base does not have makes the place step an error that goes to the
    /// raw INI block. A scene without characters misses the characters step.</summary>
    [Fact]
    public void AnUnknownRoomAndNoCharactersMissTheirSteps()
    {
        using var ws = BaseSceneWorkspace.Create("""
            [CharacterEncounter]
            Location = Ol01_01_Base, ol_no_room
            action = missions\ol\ol_bar_talk.thn
            """);
        var session = ws.Session("act");

        var page = Page(session);

        var place = Step(page, BaseSceneViews.PlaceStep);
        Assert.Equal((CompletenessState.Missing, true, BaseScenePagePart.RawIni),
            (place.State, place.IsError, (BaseScenePagePart?)place.GoTo));
        Assert.Contains("ol_no_room", place.Detail);
        var characters = Step(page, BaseSceneViews.CharactersStep);
        Assert.Equal((CompletenessState.Missing, false), (characters.State, characters.IsError));
        Assert.Equal("The scene has no characters. The game plays only its cutscene in the room.", characters.Detail);
        Assert.Null(page.RoomSection);
        Assert.Null(page.Scene.RoomSpots);
        Assert.Equal("1 of 4 steps complete", page.Completeness.Summary);
    }

    /// <summary>A scene of the base game is read-only: the page gives the reason of the rename and the delete and of
    /// the autoplay row. Its missing steps are hidden, because the base game misses them too, so the panel counts each
    /// step as done.</summary>
    [Fact]
    public void ASceneOfTheBaseGameIsReadOnlyAndHidesItsMissingSteps()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");
        var encounter = EncounterOf(BaseSceneWorkspace.BaseScenePath);

        var page = Page(session, encounter);

        Assert.False(page.CanEdit);
        Assert.StartsWith(@"The editor can rename or delete only a base scene that the active mod adds in", page.LockReason);
        Assert.NotNull(page.AutoplayLock);
        Assert.False(page.Scene.Autoplay);
        Assert.True(page.Completeness.Complete);
        Assert.Equal(
            [CompletenessState.Done, CompletenessState.Done, CompletenessState.Hidden, CompletenessState.Hidden],
            page.Completeness.Steps.Select(s => s.State));
        Assert.Equal(1, page.Completeness.HiddenMessages);
        Assert.False(BaseSceneCommands.SetAutoplay(session, encounter, true).CanRun);
    }

    /// <summary>Only the [CharacterEncounter] has the page. Each other section of the file links to it, and a section
    /// of another file has no page.</summary>
    [Fact]
    public void OnlyTheEncounterHasThePageAndTheOtherSectionsLinkToIt()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");
        var sections = session.Sections(BaseSceneWorkspace.ScenePath);
        var mission = session.Sections(BaseSceneWorkspace.MissionPath)[0];

        Assert.Equal(Encounter, sections[0]);
        Assert.True(BaseSceneViews.IsPageSection(session, sections[0]));
        Assert.All(sections.Skip(1), s => Assert.False(BaseSceneViews.IsPageSection(session, s)));
        Assert.All(sections.Skip(1), s => Assert.Equal(Encounter, BaseSceneViews.EncounterOfPart(session, s)));
        Assert.Null(BaseSceneViews.EncounterOfPart(session, Encounter));
        Assert.Null(BaseSceneViews.EncounterOfPart(session, mission));
        Assert.Null(BaseSceneViews.Page(session, sections[2]));
        Assert.Null(BaseSceneViews.Page(session, mission));
    }

    /// <summary>The row "Plays when the player enters" changes the autoplay line through the plan of set_fields. The
    /// retail games play the scene when the line is there and do not read its value. So off removes the line, and on
    /// writes it with the value true. Each change is one entry of the history with a plain label, and undo puts each
    /// state back.</summary>
    [Fact]
    public void TheAutoplayRowRemovesOrAddsTheLineAndUndoPutsItBack()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");

        Run(session, BaseSceneCommands.SetAutoplay(session, Encounter, false));

        Assert.Equal("Do not play ol_bar_talk when the player enters", session.UndoLabel);
        Assert.False(Page(session).Scene.Autoplay);
        Assert.Empty(session.Get(Encounter)!.Lines("autoplay"));

        Run(session, BaseSceneCommands.SetAutoplay(session, Encounter, true));
        Assert.Equal("Play ol_bar_talk when the player enters", session.UndoLabel);
        Assert.True(Page(session).Scene.Autoplay);
        Assert.Equal("true", session.Get(Encounter)!.Lines("autoplay").Single().Values[0].ToString(),
            StringComparer.OrdinalIgnoreCase);

        session.Undo();

        Assert.False(Page(session).Scene.Autoplay);
        Assert.Empty(session.Get(Encounter)!.Lines("autoplay"));

        session.Undo();

        Assert.True(Page(session).Scene.Autoplay);
        Assert.Single(session.Get(Encounter)!.Lines("autoplay"));
    }

    /// <summary>A line <c>autoplay = false</c>, for example from set_fields, still plays the scene in the retail games.
    /// So the row shows on, and off removes the line.</summary>
    [Fact]
    public void AnAutoplayLineWithTheValueFalseShowsOn()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");

        Run(session, FieldCommands.SetFields(session, Encounter,
            [new KeyValuePair<string, JsonNode?>("autoplay", false)]));

        Assert.Single(session.Get(Encounter)!.Lines("autoplay"));
        Assert.True(Page(session).Scene.Autoplay);

        Run(session, BaseSceneCommands.SetAutoplay(session, Encounter, false));

        Assert.False(Page(session).Scene.Autoplay);
        Assert.Empty(session.Get(Encounter)!.Lines("autoplay"));
    }

    /// <summary>A [Char] without an npc line whose actor is a character role of the room, for example the bartender,
    /// shows the character of the room. Its spot is a spot of the room.</summary>
    [Fact]
    public void ACharacterOfARoomRoleShowsTheCharacterOfTheRoom()
    {
        using var ws = BaseSceneWorkspace.Create("""
            [CharacterEncounter]
            Location = Ol01_01_Base, Bar
            action = missions\ol\ol_bar_talk.thn
            [Char]
            actor = bartender
            spot = Zs/NPC/Bar/03/A/Sit
            [Char]
            actor = nobody
            """);
        var session = ws.Session("act");

        var page = Page(session);

        Assert.Equal(
        [
            ("bartender", true, true),
            ("nobody", true, false),
        ], page.Characters.Select(c => (c.View.Actor, c.SpotInRoom, c.RoomRole)));
        Assert.All(page.Characters, c => Assert.Null(c.View.NpcSection));
    }

    /// <summary>The rename of the page moves the file through the plan. The page of the old place goes, and the page of
    /// the new place has the new name and the changed Act_AddRTC line. Undo puts the scene back.</summary>
    [Fact]
    public void TheRenameMovesTheSceneAndTheNewPageShowsIt()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");
        Apply(session, new AddAction(Space, LineSpec.Raw("Act_AddRTC", BaseSceneWorkspace.SceneValue)));
        var page = Page(session);

        var plan = BaseScenePlans.Rename(session, page.Scene.File, "ol_bar_meet");
        Assert.True(plan.NeedsConfirmation);
        Run(session, plan);

        Assert.Null(BaseSceneViews.Page(session, Encounter));
        var renamed = Page(session, plan.SelectAfter);
        Assert.Equal("ol_bar_meet", renamed.Name);
        Assert.Equal(@"MISSIONS\act\SCENES\ol_bar_meet.ini", Assert.Single(renamed.AddedBy).Name);
        Assert.True(renamed.Completeness.Complete);

        session.Undo();

        Assert.Equal("ol_bar_talk", Page(session).Name);
    }

    /// <summary>The delete of the page takes the file through the plan. A scene that a trigger adds needs a
    /// confirmation, because its line shows "Missing". After the delete, the section has no page.</summary>
    [Fact]
    public void TheDeleteTakesTheSceneAndAsksFirstWhenALineNamesIt()
    {
        using var ws = BaseSceneWorkspace.Create();
        var session = ws.Session("act");
        Assert.False(BaseScenePlans.Delete(session, [BaseSceneWorkspace.ScenePath]).NeedsConfirmation);
        Apply(session, new AddAction(Space, LineSpec.Raw("Act_AddRTC", BaseSceneWorkspace.SceneValue)));

        var plan = BaseScenePlans.Delete(session, [Page(session).Scene.File]);
        Assert.True(plan.NeedsConfirmation);
        Assert.Equal("Act_AddRTC", Assert.Single(plan.MissionMissing).Key);
        Run(session, plan);

        Assert.Null(BaseSceneViews.Page(session, Encounter));
        Assert.Null(session.Get(Encounter));

        session.Undo();

        Assert.Single(Page(session).AddedBy);
    }

    /// <summary>The help texts, the tooltips, the lock reason and the texts of the steps of the page pass the STE
    /// checks. The tooltip of the spots of the room names at most 20 spots and counts the others.</summary>
    [Fact]
    public void TheTextsOfThePagePassTheSteChecks()
    {
        using var ws = BaseSceneWorkspace.Create("""
            [CharacterEncounter]
            Location = Ol01_01_Base, Bar
            """, new Dictionary<string, string> { [ModScript] = "[Mission]\n" });
        var session = ws.Session("act");
        var page = Page(session);
        var locked = Page(session, EncounterOf(BaseSceneWorkspace.BaseScenePath));
        HelpText[] helps =
        [
            BaseScenePage.SceneHelp, BaseScenePage.CompletenessHelp, BaseScenePage.CharactersHelp,
            BaseScenePage.ReserveHelp, BaseScenePage.LinesHelp,
        ];
        var spots = Enumerable.Range(1, 22).Select(i => $"Zs/NPC/Bar/{i:00}/A/Stand").ToList();
        string[] texts =
        [
            .. helps.SelectMany(h => new[] { h.WhatItIs, h.WhatItWrites }), BaseScenePage.NameTip,
            BaseScenePage.LockedNameTip, BaseScenePage.AutoplayTip, BaseScenePage.RoomSpotsText(null),
            BaseScenePage.RoomSpotsText([]), BaseScenePage.RoomSpotsText(BaseSceneWorkspace.BarSpots), locked.LockReason!,
            .. page.Completeness.Steps.SelectMany(s => new[] { s.Reason, s.Detail ?? "" }),
        ];

        Assert.All(texts, t => Assert.True(SteLint.Problems(t).Count == 0, $"{t}: {string.Join(", ", SteLint.Problems(t))}"));
        Assert.EndsWith("Zs/NPC/Bar/20/A/Stand and 2 more.", BaseScenePage.RoomSpotsText(spots));
        Assert.Equal(3, page.Completeness.Missing.Count());
    }
}
