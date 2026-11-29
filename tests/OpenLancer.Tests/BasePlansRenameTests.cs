using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using Xunit;
using static OpenLancer.Tests.BasePlansDeleteTests;

namespace OpenLancer.Tests;

/// <summary>
/// The rename of a base that the active mod adds (section C.5 of the bases design). The base is the new base
/// Ol01_05_Base of <see cref="BasePlansDeleteTests.CreateHarbor"/>. The data is made up.
/// </summary>
public sealed class BasePlansRenameTests
{
    private const string Renamed = "Ol01_09_Base";
    private const string MissionPath = @"DATA\MISSIONS\OL_TEST\ol_test.ini";
    private static readonly string RenamedFile = ContentPaths.NewBaseFile("act", Renamed);
    private static readonly string RenamedRoom = ContentPaths.NewRoomFile("act", Renamed, "Deck");
    private static readonly SectionRef RenamedEntry = new(BaseWorkspace.UniversePath, new SectionIdentity("Base", Renamed));
    private static readonly SectionRef Ring = new(BaseWorkspace.Ol01Path, new SectionIdentity("Object", "Dock_Ring_Ol01_02"));

    private static TestWorkspace Workspace(bool mission)
    {
        var ws = BasePlansCreateTests.Workspace(fullSystem: true);
        if (mission)
            ws.WriteBase(MissionPath, $"""
                [Mission]
                mission_title = 0
                [Trigger]
                nickname = ol_start
                InitState = ACTIVE
                Cnd_BaseEnter = {New}
                Act_ChangeState = SUCCEED
                """);
        return ws;
    }

    private static bool Exists(EditSession session, string path) => session.OpenDocument(path)?.State.Exists == true;

    /// <summary>
    /// The rename gives the [Base], the [BaseInfo] and the [MBase] the new nickname. It changes the base lines of the
    /// market and of the news, and the mission line. It changes the dock lines of the new station and of an object of
    /// the game.
    /// The base file and the room copy move to the places of the new nickname, and the [Base] and the [Room] name the
    /// new places. The name keeps its text key. The plan asks, because it changes a mission line.
    /// </summary>
    [Fact]
    public void ARenameMovesTheFilesAndChangesEachLineThatNamesTheBase()
    {
        using var ws = Workspace(mission: true);
        var session = ws.Session("act");
        CreateHarbor(session);
        // An object of the game that docks with the new base: the rename changes its line through a patch.
        session.Execute(EditCommand.SetLines(Ring, "dock_with", [[new LibreLancer.Data.Ini.StringValue(New)]]));
        var name = session.Base(New)!.Name;

        var plan = BasePlans.Rename(session, New, Renamed);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.Equal("Rename Ol01_05_Base to Ol01_09_Base", plan.Label);
        Assert.True(plan.NeedsConfirmation);
        Assert.Equal(RenamedEntry, plan.Base);
        Assert.Equal(RenamedEntry, plan.SelectAfter);
        Assert.Equal(RenamedFile, plan.File);
        Assert.Equal([RoomCopy, NewFile], plan.RemovedFiles);
        Assert.Equal([RenamedRoom, RenamedFile], plan.Files);
        Assert.Equal("A save game that ended at Ol01_05_Base does not find the base after the rename. The base file " +
                     $"moves to {RenamedFile}.", Assert.Single(plan.Warnings).Message);
        Assert.Contains(plan.Changes, c => string.Equals(c.Path, MissionPath, System.StringComparison.OrdinalIgnoreCase));

        session.Execute(plan.Command!);

        Assert.Null(session.Base(New));
        var view = session.Base(Renamed)!;
        Assert.Equal(RenamedFile, view.File, ignoreCase: true);
        Assert.False(Exists(session, NewFile));
        Assert.False(Exists(session, RoomCopy));
        Assert.True(session.OpenDocument(RenamedFile)!.IsWholeFile);
        Assert.Equal([Renamed], EditSessionTests.Values(session, view.Info!, "nickname"));
        Assert.Equal(RenamedRoom, Assert.Single(view.Rooms).File, ignoreCase: true);
        Assert.True(view.Rooms[0].Own);
        Assert.Equal(Renamed, view.MBase!.Id.Key);
        Assert.Equal(4, view.MBaseParts.Count);
        Assert.Equal(2, view.Market.Count);
        Assert.Equal(2, session.Sections(BaseWorkspace.NewsPath).Count(s => EditSessionTests.Values(session, s, "base").Contains(Renamed)));
        Assert.Equal([Renamed], EditSessionTests.Values(session, Station, "dock_with"));
        Assert.Equal([Renamed], EditSessionTests.Values(session, Station, "base"));
        Assert.Equal([Renamed], EditSessionTests.Values(session, Ring, "dock_with"));
        Assert.Equal(name, view.Name);
        Assert.NotNull(view.NamedObject);
        Assert.Contains(session.OpenDocument(MissionPath)!.Working[1], e => e.Name == "Cnd_BaseEnter" && e[0].ToString() == Renamed);
        Assert.DoesNotContain(BaseChecks.Problems(session, Renamed), p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>One Undo after the rename gives back each file, each section and the text. The new places of the files
    /// do not exist after the undo.</summary>
    [Fact]
    public void OneUndoAfterTheRenameGivesBackEachFileSectionAndText()
    {
        using var ws = Workspace(mission: true);
        var session = ws.Session("act");
        CreateHarbor(session);
        var before = State(session, NewFile, RoomCopy, MissionPath);
        var text = session.CurrentText;

        session.Execute(BasePlans.Rename(session, New, Renamed).Command!);
        session.Undo();

        Assert.Equal(before, State(session, NewFile, RoomCopy, MissionPath));
        Assert.True(Exists(session, NewFile));
        Assert.True(Exists(session, RoomCopy));
        Assert.False(Exists(session, RenamedFile));
        Assert.False(Exists(session, RenamedRoom));
        Assert.Same(text, session.CurrentText);
        Assert.NotNull(session.Base(New));
        Assert.Null(session.Base(Renamed));
    }

    /// <summary>A rename that changes no mission line, no line that the editor cannot change and no story file does not
    /// ask. It still warns about the save games.</summary>
    [Fact]
    public void ARenameWithoutMissionLinesDoesNotAsk()
    {
        using var ws = Workspace(mission: false);
        var session = ws.Session("act");
        CreateHarbor(session);

        var plan = BasePlans.Rename(session, New, Renamed);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        Assert.False(plan.NeedsConfirmation);
        Assert.Single(plan.Warnings);
        Assert.Empty(plan.Mentions);
    }

    /// <summary>A base of the game refuses with LowerBase. Four nicknames refuse with the detail of the create. These are a
    /// change of letter case only, a break of the rule, the prefix "intro" and a taken nickname.
    /// A base that W does not have refuses with ItemNotFound.</summary>
    [Fact]
    public void ARenameRefusesABaseOfTheGameAndBadNicknames()
    {
        using var ws = Workspace(mission: false);
        var session = ws.Session("act");
        CreateHarbor(session);

        var game = BasePlans.Rename(session, BaseWorkspace.Station, "Ol01_19_Base");
        Assert.Equal((BasePlans.LowerBase, "The active mod does not add the base Ol01_01_Base. In this version, the editor " +
                                           "renames only a base that the active mod adds."),
            (game.Refusals[0].Rule, game.Refusals[0].Message));
        AssertSte(game);
        Assert.Equal((MissionErrors.NameInvalid, "new_name"),
            (BasePlans.Rename(session, New, "OL01_05_BASE").Refusals[0].Rule, BasePlans.Rename(session, New, "OL01_05_BASE").RefusedPart));
        Assert.Equal(MissionErrors.NameInvalid, BasePlans.Rename(session, New, "9base").Refusals[0].Rule);
        Assert.Equal(MissionErrors.NameInvalid, BasePlans.Rename(session, New, "intro_base").Refusals[0].Rule);
        var taken = BasePlans.Rename(session, New, BaseWorkspace.Pirate);
        Assert.Equal(MissionErrors.NameTaken, taken.Refusals[0].Rule);
        Assert.Equal("The base nickname Ol02_01_Base is taken by the base Ol02_01_Base.", taken.Refusals[0].Message);
        Assert.Equal(MissionErrors.ItemNotFound, BasePlans.Rename(session, "Xx99_Base", "Xx98_Base").Refusals[0].Rule);
    }

    /// <summary>
    /// A second new base from the first new base as the template shares the room copy of the first base. A rename of
    /// the first base moves its base file, but the room copy stays, because the second base uses it. The renamed base
    /// still names the room copy, and neither base has an error.
    /// </summary>
    [Fact]
    public void ARenameKeepsARoomCopyThatAnotherNewBaseUses()
    {
        const string second = "Ol01_06_Base";
        using var ws = Workspace(mission: false);
        var session = ws.Session("act");
        CreateHarbor(session);
        var copy = BasePlans.Create(session, new BaseSpec(second, "Ol01", New, "Second Rock")
        {
            Dock = new DockSpec { Position = new System.Numerics.Vector3(9000, 0, -3000) },
            Text = BasePlansCreateTests.Texts(session),
        });
        Assert.True(copy.CanRun, string.Join("\n", copy.Refusals.Select(r => r.Message)));
        session.Execute(copy.Command!);
        Assert.Equal(RoomCopy, Assert.Single(session.Base(second)!.Rooms).File, ignoreCase: true);

        var plan = BasePlans.Rename(session, New, Renamed);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.Equal([NewFile], plan.RemovedFiles);
        Assert.Equal([RenamedFile], plan.Files);
        session.Execute(plan.Command!);
        Assert.True(Exists(session, RoomCopy));
        Assert.False(Exists(session, RenamedRoom));
        Assert.Equal(RoomCopy, Assert.Single(session.Base(Renamed)!.Rooms).File, ignoreCase: true);
        Assert.DoesNotContain(BaseChecks.Problems(session, second), p => p.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(BaseChecks.Problems(session, Renamed), p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>
    /// A base file that another base uses stays in its place. The rename then gives the [BaseInfo] of the file the new
    /// nickname in place, and the room copy stays with the base file. The [Base] keeps its file line, and the plan
    /// removes and adds no file.
    /// </summary>
    [Fact]
    public void ARenameOfABaseWithASharedBaseFileRenamesItsBaseInfoInPlace()
    {
        using var ws = Workspace(mission: false);
        var session = ws.Session("act");
        CreateHarbor(session);
        session.Execute(EditCommand.AddSection(BaseWorkspace.UniversePath, "Base",
        [
            ListWorkspace.Line("nickname", "Ol01_06_Base"), ListWorkspace.Line("system", "Ol01"),
            ListWorkspace.Line("file", ContentPaths.DataValue(NewFile)!),
        ]));

        var plan = BasePlans.Rename(session, New, Renamed);

        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        AssertSte(plan);
        Assert.Empty(plan.RemovedFiles);
        Assert.Empty(plan.Files);
        Assert.Equal(NewFile, plan.File, ignoreCase: true);
        Assert.Equal("A save game that ended at Ol01_05_Base does not find the base after the rename.",
            plan.Warnings[0].Message);
        var info = new SectionRef(NewFile, new SectionIdentity("BaseInfo", Renamed));
        Assert.Contains(plan.Changes, c => c.Path.Equals(NewFile, System.StringComparison.OrdinalIgnoreCase) &&
                                           c.Id.Type == "BaseInfo");
        session.Execute(plan.Command!);
        Assert.True(Exists(session, NewFile));
        Assert.True(Exists(session, RoomCopy));
        Assert.False(Exists(session, RenamedFile));
        var view = session.Base(Renamed)!;
        Assert.Equal(NewFile, view.File, ignoreCase: true);
        Assert.Equal([Renamed], EditSessionTests.Values(session, view.Info!, "nickname"));
        Assert.Equal(info.Id.Key, view.Info!.Id.Key);
        Assert.Equal(RoomCopy, Assert.Single(view.Rooms).File, ignoreCase: true);
        Assert.DoesNotContain(BaseChecks.Problems(session, Renamed), p => p.Severity == DiagnosticSeverity.Error);

        session.Undo();
        Assert.Equal([New], EditSessionTests.Values(session, session.Base(New)!.Info!, "nickname"));
    }

    /// <summary>A save after the rename writes the base file at its new place and removes the old file from the
    /// mod.</summary>
    [Fact]
    public void ASaveAfterTheRenameWritesTheFilesAtTheirNewPlaces()
    {
        using var ws = Workspace(mission: false);
        var session = ws.Session("act");
        CreateHarbor(session);
        Assert.True(session.Save().Saved);
        string ModFile(string path) =>
            System.IO.Path.Combine(ws.ModFolder("act"), "files", path.Replace('\\', System.IO.Path.DirectorySeparatorChar));
        var old = ModFile(NewFile);
        Assert.True(System.IO.File.Exists(old));

        session.Execute(BasePlans.Rename(session, New, Renamed).Command!);
        var result = session.Save();

        Assert.True(result.Saved, string.Join("\n", result.Problems));
        Assert.DoesNotContain(result.Problems, p => p.Severity == DiagnosticSeverity.Error);
        Assert.False(System.IO.File.Exists(old));
        Assert.True(System.IO.File.Exists(ModFile(RenamedFile)));
        Assert.True(System.IO.File.Exists(ModFile(RenamedRoom)));
        Assert.False(System.IO.File.Exists(ModFile(RoomCopy)));
    }
}
