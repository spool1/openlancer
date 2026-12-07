using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer.Data;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.IO;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Cutscene;
using OpenLancer.Runtime.Thn;
using Xunit;
using static OpenLancer.Tests.ThnScripts;

namespace OpenLancer.Tests;

/// <summary>
/// The Space contexts of a script and their plans (test 5.2 item 4 of the cutscene fixes plan): one context for each
/// system, the order, the labels, the plan fields and the notes. The names are synthetic.
/// </summary>
public sealed class PreviewContextSpaceTests : IDisposable
{
    private const string Script = @"DATA\MISSIONS\MX01\a.thn";

    private static readonly SpaceFacts Facts = new(["Zz01", "Zz02"],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, SpaceObjectFact>(StringComparer.OrdinalIgnoreCase));

    private readonly TestWorkspace ws = new();

    public void Dispose() => ws.Dispose();

    private (IReadOnlyList<PreviewContext> Choices, ThnReferences References, GameItemDb Items) Choices(string ini)
    {
        ws.WriteBase(@"DATA\MISSIONS\MX01\mx01.ini", ini);
        // A freelancer.ini without the resource DLLs, so the game data object loads no string resources.
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n");
        ws.WriteBase(@"DATA\SCRIPTS\GenericScripts.ini",
            "[GenericScripts]\nset_segment = fidget\nscript = missions\\mx01\\a.thn\n");
        var view = FileSystem.FromPath(ws.Base);
        var references = ThnReferences.Scan(view);
        var items = new GameItemDb(view);
        var spaces = new SpaceScenes(view, references, Facts);
        return (PreviewContext.Choices(Script, references, items, spaces), references, items);
    }

    /// <summary>The Space contexts come after the fidget and before Script only, one for each system, in the order of
    /// the lines.</summary>
    [Fact]
    public void TheSpaceContextsComeAfterTheRoomsAndBeforeScriptOnly()
    {
        var (choices, _, _) = Choices(
            "[Trigger]\nnickname = t1\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\a.thn\n" +
            "[Trigger]\nnickname = t2\nsystem = zz01\nAct_CallThorn = missions\\mx01\\a.thn, zz_ship\n" +
            "[Trigger]\nnickname = t3\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\a.thn\n");

        Assert.Equal([PreviewContextKind.Fidget, PreviewContextKind.Space, PreviewContextKind.Space,
            PreviewContextKind.ScriptOnly], choices.Select(c => c.Kind));
        Assert.Equal(["Zz02", "Zz01"], choices.Where(c => c.Kind == PreviewContextKind.Space).Select(c => c.System));
        Assert.Equal("t1", choices[1].Use!.Trigger);
        Assert.Equal("Space: Zz02", choices[1].Label);
        Assert.Equal("Script only", choices[^1].Label);
    }

    /// <summary>Same compares the system without case, so a reload of the data keeps the chosen system.</summary>
    [Fact]
    public void SameComparesTheSystemAndAReloadKeepsIt()
    {
        var zz01 = new PreviewContext(PreviewContextKind.Space, null, null, null, null) { System = "Zz01" };
        var zz02 = zz01 with { System = "Zz02" };

        Assert.True(PreviewContext.Same(zz01, zz01 with { System = "ZZ01" }));
        Assert.False(PreviewContext.Same(zz01, zz02));
        Assert.False(PreviewContext.Same(zz01, zz01 with { System = null }));
        Assert.Same(zz02, CutsceneWorkspace.ContextAfterReload([zz01, zz02, PreviewContext.ScriptOnly],
            zz02 with { ShipPackage = "pkg" }));
    }

    /// <summary>The plan of a Space context has the system, the main object, its start and the note. It plays the
    /// script as a cutscene, so the letterbox shows.</summary>
    [Fact]
    public void TheSpacePlanHasTheSystemTheMainObjectAndTheNote()
    {
        var (choices, references, items) = Choices(
            "[MsnShip]\nnickname = zz_ship\nposition = 1, 2, 3\n" +
            "[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = missions\\mx01\\a.thn, zz_ship, 4, 5\n");
        var space = choices.Single(c => c.Kind == PreviewContextKind.Space);

        var plan = space.Plan(Script, items, references);

        Assert.Equal("Zz01", plan.System);
        Assert.Equal("zz_ship", plan.MainObject);
        Assert.Equal(new SpacePose(new Vector3(1, 2, 3), Quaternion.Identity), plan.MainObjectStart);
        Assert.Null(plan.ScriptPosition);
        Assert.Equal(Script, plan.Cutscene, StringComparer.OrdinalIgnoreCase);
        Assert.Equal([Script], plan.Scripts, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("The game plays this script in space with the mission objects. It makes none of the script " +
                     "objects. The preview shows the system Zz01, and the script objects as stand-ins.", plan.Note);
    }

    /// <summary>A script without a <c>main_object</c> marker gets no main object: nothing binds to it.</summary>
    [Fact]
    public void AScriptWithoutAMainObjectMarkerGetsNoMainObject()
    {
        var (choices, references, items) = Choices(
            "[MsnShip]\nnickname = zz_ship\nposition = 1, 2, 3\n" +
            "[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = missions\\mx01\\a.thn, zz_ship\n");
        var space = choices.Single(c => c.Kind == PreviewContextKind.Space);
        var plain = ThnScriptModel.From(Evaluate(
            "duration = 1\nentities = { { entity_name = \"Mk\", type = MARKER } }\nevents = {}"), ThnElementId.Counter());
        var marked = ThnScriptModel.From(Evaluate(
            "duration = 1\nentities = { { entity_name = \"Mk\", type = MARKER, userprops = { Main_Object = 1 } } }\n" +
            "events = {}"), ThnElementId.Counter());

        var without = space.Plan(Script, items, references, plain);
        var with = space.Plan(Script, items, references, marked);

        Assert.Equal("Zz01", without.System);
        Assert.Null(without.MainObject);
        Assert.Null(without.MainObjectStart);
        Assert.Equal("zz_ship", with.MainObject);
        Assert.NotNull(with.MainObjectStart);
    }

    /// <summary>The position of the form <c>script, x, y, z</c> goes into the plan, for its banner.</summary>
    [Fact]
    public void TheScriptPositionGoesIntoThePlan()
    {
        var (choices, references, items) = Choices(
            "[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = missions\\mx01\\a.thn, 4, 5, 6\n");

        var plan = choices.Single(c => c.Kind == PreviewContextKind.Space).Plan(Script, items, references);

        Assert.Equal(new Vector3(4, 5, 6), plan.ScriptPosition);
        Assert.Equal(SpaceUse.Player, plan.MainObject);
    }

    /// <summary>A script whose lines give no system gets one Space context without a system. Its plan plays the script
    /// alone, and the note tells how to fix the mission line.</summary>
    [Fact]
    public void AScriptWithoutASystemGetsOneSpaceContextWithoutASystem()
    {
        var (choices, references, items) = Choices(
            "[Trigger]\nnickname = t1\nAct_CallThorn = missions\\mx01\\a.thn\n" +
            "[Trigger]\nnickname = t2\nAct_CallThorn = missions\\mx01\\a.thn\n");

        var space = Assert.Single(choices, c => c.Kind == PreviewContextKind.Space);
        var plan = space.Plan(Script, items, references);

        Assert.Null(space.System);
        Assert.Equal("Space", space.Label);
        Assert.Null(plan.System);
        Assert.Equal("No rule finds the system of the mission line of the trigger t1. The preview shows the script " +
                     "without a system. Give the trigger a system key, or a condition that names a system or a base.",
            plan.Note);
    }

    /// <summary>The Space context of a system takes the first line of that system that gives a start. The order of the
    /// systems stays the order of their first lines.</summary>
    [Fact]
    public void ASystemTakesItsFirstLineThatGivesAStart()
    {
        var (choices, references, items) = Choices(
            "[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = missions\\mx01\\a.thn\n" +
            "[Trigger]\nnickname = t2\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\a.thn\n" +
            "[Trigger]\nnickname = t3\nsystem = Zz01\nAct_SetInitialPlayerPos = 1, 2, 3\n" +
            "Act_CallThorn = missions\\mx01\\a.thn\n");

        var spaces = choices.Where(c => c.Kind == PreviewContextKind.Space).ToList();

        Assert.Equal(["Zz01", "Zz02"], spaces.Select(c => c.System));
        Assert.Equal(["t3", "t2"], spaces.Select(c => c.Use!.Trigger));
        Assert.Equal(new Vector3(1, 2, 3), spaces[0].Plan(Script, items, references).MainObjectStart!.Position);
    }

    /// <summary>The note of a line outside a trigger names the file and the problem. It has no advice for a
    /// trigger.</summary>
    [Fact]
    public void TheNoteOfALineOutsideATriggerNamesItsFile()
    {
        var (choices, references, items) = Choices("[Mission]\nAct_CallThorn = missions\\mx01\\a.thn\n");

        var space = Assert.Single(choices, c => c.Kind == PreviewContextKind.Space);
        var plan = space.Plan(Script, items, references);

        Assert.Equal("", space.Use!.Trigger);
        Assert.Contains("[Trigger]", space.Use.Problem);
        Assert.Equal($"No rule finds the system of the mission line in {space.Use.Line.File}. {space.Use.Problem} The " +
                     "preview shows the script without a system.", plan.Note);
    }

    /// <summary>The note of a system key that names no system of the data tells the reason.</summary>
    [Fact]
    public void TheNoteOfAnUnknownSystemKeyTellsTheReason()
    {
        var (choices, references, items) = Choices(
            "[Trigger]\nnickname = t1\nsystem = Qq99\nAct_CallThorn = missions\\mx01\\a.thn\n");

        var plan = Assert.Single(choices, c => c.Kind == PreviewContextKind.Space).Plan(Script, items, references);

        Assert.Equal("No rule finds the system of the mission line of the trigger t1. The system key of the trigger " +
                     "names Qq99, but the game data has no such system. So the game never runs the trigger. The " +
                     "preview shows the script without a system. Give the trigger a system key, or a condition that " +
                     "names a system or a base.", plan.Note);
    }

    /// <summary>
    /// The Space rows of the Cutscene tab come from W (test H.1 item 6 of the space cutscene design). An unsaved
    /// <c>Act_CallThorn</c> line gives a row at once, with the ship package of Play. Its undo removes the row, and the
    /// chosen row then goes to the first choice.
    /// </summary>
    [Fact]
    public void AnUnsavedLineGivesASpaceRowAndItsUndoRemovesIt()
    {
        using var install = SpaceScenesTests.Install("[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
                                                     "[Trigger]\nnickname = t1\nsystem = Zz01\n");
        var session = install.Session("act");
        var choices = WorkingChoices(install, session);
        Assert.Equal([PreviewContext.ScriptOnly with { ShipPackage = Package }], choices);

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1")), "Act_CallThorn",
            [@"missions\\mx01\\a.thn, zz_escort"])));

        choices = WorkingChoices(install, session);
        Assert.Equal([PreviewContextKind.Space, PreviewContextKind.ScriptOnly], choices.Select(c => c.Kind));
        var space = choices[0];
        Assert.Equal(("Space: Zz01", "t1", "zz_escort", Package),
            (space.Label, space.Use!.Trigger, space.Use.MainObject, space.ShipPackage));
        Assert.Equal(new Vector3(1, 2, 3), space.Use.Start!.Position);
        Assert.Same(space, CutsceneWorkspace.ContextAfterReload(choices, space with { }));

        session.Undo();

        choices = WorkingChoices(install, session);
        Assert.Equal([PreviewContextKind.ScriptOnly], choices.Select(c => c.Kind));
        Assert.Equal(PreviewContextKind.ScriptOnly, CutsceneWorkspace.ContextAfterReload(choices, space).Kind);
    }

    /// <summary>
    /// A new system of W that is not saved gives a Space row at once. The game data does not have the system, so the
    /// preview plays the script alone, and the banner of the system replaces the note that says that the preview shows
    /// the system. A plan without a system has no such system.
    /// </summary>
    [Fact]
    public void ARowOfASystemThatIsNotSavedPlaysTheScriptAloneWithABanner()
    {
        using var install = SpaceScenesTests.Install(
            "[Trigger]\nnickname = t1\nCnd_SpaceEnter = Zz03\nAct_CallThorn = missions\\mx01\\a.thn\n");
        var session = install.Session("act");
        var (references, items) = (ThnReferences.Scan(FileSystem.FromPath(install.Base)), ItemsWithoutSystems());
        Assert.Null(WorkingChoices(install, session)[0].System);

        SpaceScenesTests.AddSystemZz03(session);

        var space = WorkingChoices(install, session)[0];
        Assert.Equal("Space: Zz03", space.Label);
        var plan = space.Plan(Script, items, references);
        Assert.Equal("Zz03", CutsceneWorkspace.NotSavedSystemOf(plan, items));
        var banner = CutsceneWorkspace.NotSavedSystemLine("Zz03");
        Assert.Equal([banner], CutsceneWorkspace.BannersOf(plan, null, false, null, banner));
        Assert.Null(CutsceneWorkspace.NotSavedSystemOf(PreviewContext.ScriptOnly.Plan(Script, items, references), items));
    }

    /// <summary>
    /// The choices of the Cutscene tab go out of date only after an INI edit that changed the revision of the session.
    /// An edit of a script alone does not make them out of date, and a step of a transaction waits for the commit.
    /// </summary>
    [Fact]
    public void TheChoicesGoOutOfDateOnlyAfterAnIniEditThatChangedTheRevision()
    {
        var age = new CutsceneWorkspace.ChoicesAge();
        age.Made(4);
        Assert.False(age.IsStale(4));

        age.Note(new EditChange([], false, false, [Script]));
        Assert.False(age.IsStale(5));

        age.Note(new EditChange([], false, false, []) { Files = [SpaceScenesTests.MissionPath] });
        Assert.False(age.IsStale(4));
        Assert.True(age.IsStale(5));

        age.Made(5);
        Assert.False(age.IsStale(5));
        Assert.False(age.IsStale(6));
    }

    /// <summary>
    /// The edits of a session make the choices out of date: not the step of a transaction, but its commit, and an undo.
    /// After new choices, they are up to date.
    /// </summary>
    [Fact]
    public void ACommitAndAnUndoOfAMissionLineMakeTheChoicesOutOfDate()
    {
        using var install = SpaceScenesTests.Install("[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
                                                     "[Trigger]\nnickname = t1\nsystem = Zz01\n");
        var session = install.Session("act");
        var age = new CutsceneWorkspace.ChoicesAge();
        session.Changed += age.Note;
        age.Made(session.Revision);

        using (var gesture = session.Begin("Call the script"))
        {
            gesture.Apply(MissionTestData.Raw(EditCommand.SetLinesFromText(
                new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1")), "Act_CallThorn",
                [@"missions\\mx01\\a.thn, zz_escort"])));
            Assert.False(age.IsStale(session.Revision));
            gesture.Commit();
        }

        Assert.True(age.IsStale(session.Revision));
        age.Made(session.Revision);
        Assert.False(age.IsStale(session.Revision));

        session.Undo();
        Assert.True(age.IsStale(session.Revision));
    }

    /// <summary>
    /// The key of the stand-ins of the mission objects changes after an INI edit of W, when the Cutscene tab makes the
    /// choices again. So the slot makes a new set of stand-ins, and an unsaved mission line shows at once. An edit of a
    /// script alone keeps the key and the stand-ins.
    /// </summary>
    [Fact]
    public void AnIniEditGivesANewKeyOfTheStandInsAndAScriptEditKeepsIt()
    {
        var stage = new object();
        var context = new PreviewContext(PreviewContextKind.Space, null, null, null, null) { System = "Zz01" };
        var age = new CutsceneWorkspace.ChoicesAge();
        age.Made(4);
        var slot = new CutsceneWorkspace.StandInSlot<FakeStandIns>();
        var made = 0;
        FakeStandIns Make() => new(++made);

        var first = slot.Get(CutsceneWorkspace.StandInKey(stage, context, age), Make)!;
        age.Note(new EditChange([], false, false, [Script]));
        Assert.False(age.IsStale(5));
        Assert.Same(first, slot.Get(CutsceneWorkspace.StandInKey(stage, context, age), Make));

        age.Note(new EditChange([], false, false, []) { Files = [SpaceScenesTests.MissionPath] });
        Assert.True(age.IsStale(6));
        age.Made(6);
        var second = slot.Get(CutsceneWorkspace.StandInKey(stage, context, age), Make)!;

        Assert.Equal((2, 2), (second.Number, made));
        Assert.True(first.Disposed);
        Assert.False(second.Disposed);
    }

    /// <summary>A set of stand-ins for the tests of the slot.</summary>
    private sealed class FakeStandIns(int number) : IDisposable
    {
        public int Number { get; } = number;

        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    /// <summary>
    /// New choices keep the chosen row. The preview builds again only when the record of the row changed, for example
    /// after an edit of the start of the main object, or when the row is gone.
    /// </summary>
    [Fact]
    public void NewChoicesChangeTheContextOnlyWhenItsRowChangedOrIsGone()
    {
        using var install = SpaceScenesTests.Install("[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
                                                     "[Trigger]\nnickname = t1\nsystem = Zz01\n" +
                                                     "Act_CallThorn = missions\\mx01\\a.thn, zz_escort\n");
        var session = install.Session("act");
        var space = WorkingChoices(install, session)[0];
        Assert.Equal(PreviewContextKind.Space, space.Kind);
        Assert.Null(CutsceneWorkspace.ContextAfterRemake(WorkingChoices(install, session), space));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("MsnShip", "zz_escort")), "position",
            ["4, 5, 6"])));

        var moved = CutsceneWorkspace.ContextAfterRemake(WorkingChoices(install, session), space);
        Assert.Equal((PreviewContextKind.Space, new Vector3(4, 5, 6)), (moved!.Kind, moved.Use!.Start!.Position));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1")), "Act_CallThorn", [])));

        Assert.Equal(PreviewContextKind.ScriptOnly,
            CutsceneWorkspace.ContextAfterRemake(WorkingChoices(install, session), moved)!.Kind);
    }

    /// <summary>
    /// An image of the agent uses the chosen context of the open cutscene and makes no choices for it. While the choices
    /// are out of date, it takes the new record of the chosen row, or the first choice when the row is gone. Another
    /// cutscene, or no chosen context, takes the first choice.
    /// </summary>
    [Fact]
    public void AnImageTakesTheChosenContextOrItsNewRecordWhenTheChoicesAreOutOfDate()
    {
        var space = new PreviewContext(PreviewContextKind.Space, null, null, null, null) { System = "Zz01" };
        var moved = space with { ShipPackage = Package };
        IReadOnlyList<PreviewContext> fresh = [moved, PreviewContext.ScriptOnly];
        IReadOnlyList<PreviewContext> gone = [PreviewContext.ScriptOnly];
        Func<IReadOnlyList<PreviewContext>> none = () => throw new InvalidOperationException("No choices are made.");
        const string other = @"DATA\MISSIONS\MX01\b.thn";

        Assert.Same(space, CutsceneWorkspace.ShotContext(Script, Script.ToLowerInvariant(), space, false, none));
        Assert.Same(moved, CutsceneWorkspace.ShotContext(Script, Script, space, true, () => fresh));
        Assert.Same(PreviewContext.ScriptOnly, CutsceneWorkspace.ShotContext(Script, Script, space, true, () => gone));
        Assert.Same(moved, CutsceneWorkspace.ShotContext(other, Script, PreviewContext.ScriptOnly, false, () => fresh));
        Assert.Same(moved, CutsceneWorkspace.ShotContext(Script, null, null, false, () => fresh));
        Assert.Same(moved, CutsceneWorkspace.ShotContext(Script, Script, null, false, () => fresh));
    }

    /// <summary>
    /// A system of the game data whose file has unsaved edits gets the banner of the unsaved edits. A new system that is
    /// not saved gets only its own banner, although its new file is an unsaved edit.
    /// </summary>
    [Fact]
    public void ASystemThatIsNotSavedGetsNoBannerOfUnsavedEdits()
    {
        using var install = SpaceScenesTests.Install(
            "[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = missions\\mx01\\a.thn\n" +
            "[Trigger]\nnickname = t3\nCnd_SpaceEnter = Zz03\nAct_CallThorn = missions\\mx01\\a.thn\n");
        var session = install.Session("act");
        var (references, items) = (ThnReferences.Scan(FileSystem.FromPath(install.Base)), ItemsWithoutSystems());
        items.Systems.Add(new StarSystem
            { Nickname = "Zz01", CRC = FLHash.CreateID("Zz01"), SourceFile = @"DATA\UNIVERSE\SYSTEMS\ZZ01\zz01.ini" });
        SpaceScenesTests.AddSystemZz03(session);

        var plans = WorkingChoices(install, session).Where(c => c.Kind == PreviewContextKind.Space)
            .ToDictionary(c => c.System!, c => c.Plan(Script, items, references));
        var zz03 = plans["Zz03"];
        Assert.Contains(session.SystemPath("Zz03")!, session.EditedPaths, VfsPath.Comparer);
        Assert.Equal("Zz03", CutsceneWorkspace.NotSavedSystemOf(zz03, items));
        Assert.Null(CutsceneWorkspace.UnsavedSystemOf(zz03, session, items));
        Assert.Null(CutsceneWorkspace.UnsavedSystemOf(plans["Zz01"], session, items));

        session.Execute(EditCommand.AddSection(session.SystemPath("Zz01")!, "Object",
            [ListWorkspace.Line("nickname", "zz01_buoy"), ListWorkspace.Line("pos", "1, 2, 3")]));

        Assert.Equal("Zz01", CutsceneWorkspace.UnsavedSystemOf(plans["Zz01"], session, items));
        Assert.Null(CutsceneWorkspace.UnsavedSystemOf(zz03, session, items));
        Assert.Null(CutsceneWorkspace.UnsavedSystemOf(null, session, items));
    }

    private const string Package = "zz_package";

    /// <summary>The choices of the Cutscene tab for <see cref="Script"/>: the rooms of the files of the install and the
    /// Space rows of W.</summary>
    private List<PreviewContext> WorkingChoices(TestWorkspace install, EditSession session) =>
        CutsceneWorkspace.ChoicesOf(Script, ThnReferences.Scan(FileSystem.FromPath(install.Base)), ItemsWithoutSystems(),
            session, Package);

    /// <summary>Game data without systems and rooms. Its freelancer.ini has no resource DLLs, so the game data object
    /// loads no string resources.</summary>
    private GameItemDb ItemsWithoutSystems()
    {
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n");
        return new GameItemDb(FileSystem.FromPath(ws.Base));
    }
}
