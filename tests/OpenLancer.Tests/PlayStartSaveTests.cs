using System;
using System.IO;
using System.Linq;
using System.Numerics;
using LibreLancer.Data;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Runtime.Play;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>The read of a start save in the play process (section 5.6 of the M6c design): the place, the ship part and
/// the mission part.</summary>
public sealed class PlayStartSaveTests : IDisposable
{
    private readonly string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openlancer-tests",
        Guid.NewGuid().ToString("N"));

    public PlayStartSaveTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    private string Write(StartSavePlace place, string trigger = "t_chosen", StartSaveShip? ship = null)
    {
        var plan = StartPlan.Make(Index(StartPlanTests.Script), StartPlanTests.Host, MissionStartPoint.At(trigger));
        var file = System.IO.Path.Combine(folder, "start.fl");
        File.WriteAllText(file, StartSaveText.OpenLancer(plan, place, DateTime.Now, ship));
        return file;
    }

    /// <summary>The ship part that the editor writes reads back with the same ship, equipment and cargo.</summary>
    [Fact]
    public void TheShipPartOfTheTextReadsBackWithTheSameShipEquipmentAndCargo()
    {
        var ship = StartSaveTextTests.Ship;

        var start = PlayStartSave.Read(Write(StartSavePlace.AtBase("ol_sys_a", "ol_base_a"), ship: ship));

        Assert.True(start.HasShip);
        var player = start.Save.Player!;
        Assert.Equal(FLHash.CreateID(ship.Ship), (uint)player.ShipArchetype);
        Assert.Equal(ship.Equip.Select(e => (FLHash.CreateID(e.Item), e.Hardpoint)),
            player.Equip.Select(e => ((uint)e.Item, e.Hardpoint)));
        Assert.Equal(ship.Cargo.Select(c => (FLHash.CreateID(c.Item), c.Count)),
            player.Cargo.Select(c => ((uint)c.Item, c.Count)));
        Assert.Equal(new PlayStart.AtBase("ol_base_a"), start.Place);
    }

    [Fact]
    public void AStartSaveWithoutShipLinesHasNoShip()
    {
        Assert.False(PlayStartSave.Read(Write(StartSavePlace.AtBase("ol_sys_a", "ol_base_a"))).HasShip);
    }

    [Fact]
    public void ASpaceStartGivesThePointWithTheHeadingOfRotate()
    {
        var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 3);
        var file = Write(new StartSavePlace("ol_sys_a", null, new Vector3(1, 2, 3), heading));

        var start = PlayStartSave.Read(file);

        var space = Assert.IsType<PlayStart.InSpace>(start.Place);
        Assert.Equal(("ol_sys_a", new Vector3(1, 2, 3)), (space.System, space.Position));
        Assert.True(MathF.Abs(Quaternion.Dot(heading, space.Orientation)) > 0.9999f);
        Assert.Equal("Mission_99", start.Save.StoryInfo!.Mission);
        Assert.Single(start.Save.TriggerSave);
    }

    [Fact]
    public void ABaseStartGivesTheBase()
    {
        var file = Write(StartSavePlace.AtBase("ol_sys_a", "ol_base_a"));

        Assert.Equal(new PlayStart.AtBase("ol_base_a"), PlayStartSave.Read(file).Place);
    }

    [Fact]
    public void AFileWithoutAMissionOrAPlaceIsNoStartSave()
    {
        var noMission = System.IO.Path.Combine(folder, "a.fl");
        File.WriteAllText(noMission, "[Player]\r\nsystem = ol_sys_a\r\npos = 0, 0, 0\r\n");
        var noPlace = System.IO.Path.Combine(folder, "b.fl");
        File.WriteAllText(noPlace, "[Player]\r\ndescription = 0041\r\n\r\n[StoryInfo]\r\nMission = Mission_99\r\n");

        Assert.Contains("names no mission", Assert.Throws<InvalidDataException>(() => PlayStartSave.Read(noMission)).Message);
        Assert.Contains("names no system and no base",
            Assert.Throws<InvalidDataException>(() => PlayStartSave.Read(noPlace)).Message);
        Assert.Null(PlayStartSave.TryRead(System.IO.Path.Combine(folder, "missing.fl"), out var problem));
        Assert.Contains("cannot be read", problem);
    }

    private const string NewMission = "m1b_rescue";

    private const string NewScript = @"missions\m1b\rescue.ini";

    /// <summary>
    /// The mission part of a start save of a new mission outside the story slots (section 5.2 of the mission list
    /// design), docked at a base. <paramref name="olMissions"/> holds the lines of <c>[OLMissions]</c> after the
    /// version, or null for no such section.
    /// </summary>
    private string WriteNewMission(string? olMissions)
    {
        var file = System.IO.Path.Combine(folder, "new.fl");
        var section = olMissions == null ? "" : $"[OLMissions]\r\nversion = 2\r\n{olMissions}\r\n";
        File.WriteAllText(file, "[Player]\r\ndescription = 0041\r\nsystem = ol_sys_a\r\nbase = ol_base_a\r\n\r\n" +
                                "[StoryInfo]\r\nMission = No_Mission\r\nMissionNum = 12\r\ndelta_worth = -1\r\n\r\n" +
                                section + "\r\n[MissionState]\r\nmission_accepted = 0\r\n\r\n[BStoryMissionDone]\r\n");
        return file;
    }

    /// <summary>The game data of the reason checks: the script of the new mission, and a <c>freelancer.ini</c> without
    /// the resource DLLs, so that the data reads no DLL.</summary>
    private static GameItemDb Items(TestWorkspace ws)
    {
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n");
        ws.WriteBase(@"DATA\MISSIONS\M1B\rescue.ini", "[Mission]\n");
        return new GameItemDb(ws.Build().CreateFileSystem());
    }

    /// <summary>A start save of a new mission reads back with the story values and the running mission.</summary>
    [Fact]
    public void AStartSaveOfANewMissionGivesTheRunningMissionAndItsScript()
    {
        var start = PlayStartSave.Read(WriteNewMission($"running = {NewMission}\r\nscript = {NewScript}"));

        Assert.Equal(("No_Mission", 12, -1), (start.Save.StoryInfo!.Mission, start.Save.StoryInfo.MissionNum,
            start.Save.StoryInfo.DeltaWorth));
        Assert.Equal((NewMission, NewScript), (start.Save.OLMissions!.Running, start.Save.OLMissions.Script));
        Assert.Equal(0, start.Save.MissionState!.MissionAccepted);
        Assert.Equal(new PlayStart.AtBase("ol_base_a"), start.Place);
    }

    /// <summary>A start save with no story mission can start when <c>[OLMissions]</c> names a running mission whose
    /// script the game data has. Upper-case and lower-case letters of the path are the same.</summary>
    [Fact]
    public void AStartSaveOfANewMissionWhoseScriptTheDataHasCanStart()
    {
        using var ws = new TestWorkspace();
        var items = Items(ws);

        var start = PlayStartSave.Read(WriteNewMission($"running = {NewMission}\r\nscript = {NewScript}"));

        Assert.Null(PlaySave.MissionProblem(items, start.Save));
    }

    /// <summary>
    /// A start from the link (section 5.2 of the mission list design) has <c>[OLMissions]</c> with no running mission.
    /// It can start, because the start rule of the link starts the mission after the load. The section can also name
    /// the new missions with a success.
    /// </summary>
    /// <param name="olMissions">The lines of <c>[OLMissions]</c> after the version.</param>
    [Theory]
    [InlineData("")]
    [InlineData("done = m1b_intro")]
    public void AStartSaveOfAStartFromTheLinkWithNoRunningMissionCanStart(string olMissions)
    {
        using var ws = new TestWorkspace();
        var items = Items(ws);

        var start = PlayStartSave.Read(WriteNewMission(olMissions));

        Assert.Null(PlaySave.MissionProblem(items, start.Save));
        Assert.Null(start.Save.OLMissions!.Running);
    }

    /// <summary>The reasons of a start save with no story mission whose new mission cannot start.</summary>
    /// <param name="olMissions">The lines of <c>[OLMissions]</c> after the version, with a <c>|</c> between two lines,
    /// or null for no such section.</param>
    [Theory]
    [InlineData(null,
        "The start save names the mission 'No_Mission' and has no section [OLMissions]. The game loads no mission.")]
    [InlineData("running = m1b_rescue",
        "The start save names the new mission 'm1b_rescue' in [OLMissions], but it has no script line. The game loads " +
        "no mission.")]
    [InlineData(@"running = m1b_rescue|script = missions\m1b\gone.ini",
        @"The start save names the script 'missions\m1b\gone.ini' of the new mission 'm1b_rescue'. The game cannot " +
        "load the script: script file not found.")]
    [InlineData(@"running = m1b_rescue|script = missions\m1b\a_script_path_that_is_longer_than_the_game_allows.ini",
        @"The start save names the script 'missions\m1b\a_script_path_that_is_longer_than_the_game_allows.ini' of the " +
        "new mission 'm1b_rescue'. The game cannot load the script: script path has more than 59 characters.")]
    public void AStartSaveWithNoStoryMissionGivesTheReasonWhenItsNewMissionCannotStart(string? olMissions,
        string expected)
    {
        using var ws = new TestWorkspace();
        var items = Items(ws);

        var start = PlayStartSave.Read(WriteNewMission(olMissions?.Replace("|", "\r\n")));

        Assert.Equal(expected, PlaySave.MissionProblem(items, start.Save));
        Assert.Empty(SteLint.Problems(expected));
    }
}
