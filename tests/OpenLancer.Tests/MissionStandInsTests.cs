using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.IO;
using LibreLancer.Resources;
using LibreLancer.World;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Thn;
using OpenLancer.Runtime.Thn;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The mission objects of a space use and their stand-ins (content phase C11, section E.8 of the space cutscene design).
/// The tests cover the facts of <see cref="SpaceMissionObjects"/> and the plan of <see cref="MissionStandIns"/> with its
/// notes and the anchor pose. They also cover an unsaved line of W and the objects of a plan in a world without a
/// renderer. The mission is the mission of <see cref="AgentSpaceContextTests"/>. The names are synthetic. A world logs to the global engine
/// log, so the class runs in the collection of the tests that capture it.
/// </summary>
[Collection(nameof(EngineLogCollection))]
public sealed class MissionStandInsTests
{
    internal const string Fighter = "zz_fighter";
    private const string Buoy = "zz_buoy_arch";

    /// <summary>The archetypes of the loaded game data of the tests.</summary>
    private static bool Known(StandInKind kind, string name) =>
        kind == StandInKind.Ship ? name == Fighter : name == Buoy;

    private static string Row(StandIn s) =>
        $"{s.Nickname}|{s.Kind}|{s.Archetype}|{s.Pose.Position.X},{s.Pose.Position.Y},{s.Pose.Position.Z}";

    private static string Row(StandInNote n) => $"{n.Nickname}|{n.Gap}|{n.Archetype ?? "-"}";

    private static SpaceUse UseOf(EditSession session, string script, int use = 0) =>
        session.SpaceScenes.Of(script)[use];

    private static SpaceMissionObject Fact(string nickname, SpaceMissionObjectKind kind, string? archetype,
        Vector3? start) => new(nickname, "sec:" + nickname, kind, archetype,
        start is { } at ? new SpacePose(at, Quaternion.Identity) : null, start != null ? SpaceStartRule.MissionObject : null,
        false, null);

    /// <summary>
    /// The facts of the mission objects in the system of a use. Each fact has the reference, the kind and the archetype
    /// of the ship build or of the solar. It also has the start pose with its rule, the moves and the voice. A ship of another system is not in
    /// the system, but <see cref="SpaceMissionObjects.Find"/> finds it.
    /// </summary>
    [Fact]
    public void TheFactsGiveEachMissionObjectOfTheSystem()
    {
        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");
        var facts = SpaceMissionObjects.Of(session, UseOf(session, PointRefsTests.ScriptA));

        Assert.Equal(
        [
            $"zz_escort|sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_escort|Ship|{Fighter}|10,20,30|Relocate|True|zz_voice_escort",
            $"zz_buoy|sec:{SpaceScenesTests.MissionPath}#MsnSolar/zz_buoy|Solar|{Buoy}|4,5,6|MissionObject|False|zz_voice_buoy",
            $"zz_pirate|sec:{SpaceScenesTests.MissionPath}#MsnShip/zz_pirate|FormationMember|{Fighter}|7,8,9|Formation|False|zz_voice_escort",
            $"zz_group|sec:{SpaceScenesTests.MissionPath}#MsnFormation/zz_group|Formation|-|7,8,9|Formation|False|zz_voice_escort",
        ], facts.InSystem().Select(o =>
            $"{o.Nickname}|{o.Ref}|{o.Kind}|{o.Archetype ?? "-"}|{o.Start!.Position.X},{o.Start.Position.Y}," +
            $"{o.Start.Position.Z}|{o.StartRule}|{o.Moves}|{o.Voice}"));
        Assert.Equal(SpaceMissionObjectKind.Ship, facts.Find("ZZ_FAR")?.Kind);
        Assert.Null(facts.Find("zz02_ring_1"));
    }

    /// <summary>
    /// The stand-ins are the ships, the ships of the formation and the solars at their start poses. The formation has
    /// no model of its own and no note. A ship of another system has no stand-in.
    /// </summary>
    [Fact]
    public void TheStandInsAreTheShipsAndTheSolarsAtTheirStartPoses()
    {
        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");

        var plan = MissionStandIns.Plan(session, UseOf(session, PointRefsTests.ScriptA), null, Known);

        Assert.Equal(
            [$"zz_escort|Ship|{Fighter}|10,20,30", $"zz_buoy|Solar|{Buoy}|4,5,6", $"zz_pirate|Ship|{Fighter}|7,8,9"],
            plan.StandIns.Select(Row));
        Assert.Empty(plan.Notes);
    }

    /// <summary>
    /// The anchor pose replaces the start pose of the anchor only. It also gives a pose to an anchor without a start
    /// pose. An anchor that is not a mission object, for example <c>Player</c>, changes no stand-in.
    /// </summary>
    [Fact]
    public void TheAnchorPoseReplacesOnlyTheStartPoseOfTheAnchor()
    {
        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");
        var use = UseOf(session, PointRefsTests.ScriptA);
        var at = new SpacePose(new Vector3(100, 0, -50), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1));

        var plan = MissionStandIns.Plan(session, use, at, Known);

        Assert.Equal("zz_escort", use.MainObject);
        Assert.Equal(
            [$"zz_escort|Ship|{Fighter}|100,0,-50", $"zz_buoy|Solar|{Buoy}|4,5,6", $"zz_pirate|Ship|{Fighter}|7,8,9"],
            plan.StandIns.Select(Row));
        Assert.Same(at, plan.StandIns[0].Pose);

        var noStart = Fact("zz_lost", SpaceMissionObjectKind.Ship, Fighter, null);
        Assert.Equal([$"zz_lost|Ship|{Fighter}|100,0,-50"],
            MissionStandIns.Plan([noStart], " ZZ_LOST ", at, Known).StandIns.Select(Row));
        var player = MissionStandIns.Plan(SpaceMissionObjects.Of(session, use).InSystem(), SpaceUse.Player, at, Known);
        Assert.Equal($"zz_escort|Ship|{Fighter}|10,20,30", Row(player.StandIns[0]));
    }

    /// <summary>
    /// An object without an archetype gets a note and no stand-in. So does an object without a start pose. So does an
    /// object with an archetype that the game data does not have, for example a new ship that is not saved yet.
    /// </summary>
    [Fact]
    public void EachObjectThatThePlanLeavesOutGetsANote()
    {
        var plan = MissionStandIns.Plan(
        [
            Fact("zz_bare", SpaceMissionObjectKind.Ship, null, Vector3.Zero),
            Fact("zz_new", SpaceMissionObjectKind.FormationMember, "zz_new_fighter", Vector3.Zero),
            Fact("zz_rock", SpaceMissionObjectKind.Solar, Fighter, Vector3.Zero),
            Fact("zz_lost", SpaceMissionObjectKind.Solar, Buoy, null),
            Fact("zz_group", SpaceMissionObjectKind.Formation, null, null),
            Fact("zz_ok", SpaceMissionObjectKind.Solar, Buoy, Vector3.One),
        ], null, null, Known);

        Assert.Equal([$"zz_ok|Solar|{Buoy}|1,1,1"], plan.StandIns.Select(Row));
        Assert.Equal(
        [
            "zz_bare|NoArchetype|-",
            "zz_new|UnknownArchetype|zz_new_fighter",
            $"zz_rock|UnknownArchetype|{Fighter}",
            $"zz_lost|NoStart|{Buoy}",
        ], plan.Notes.Select(Row));

        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");
        var unknown = MissionStandIns.Plan(session, UseOf(session, PointRefsTests.ScriptA), null,
            (kind, name) => kind == StandInKind.Solar && Known(kind, name));
        Assert.Equal([$"zz_buoy|Solar|{Buoy}|4,5,6"], unknown.StandIns.Select(Row));
        Assert.Equal([$"zz_escort|UnknownArchetype|{Fighter}", $"zz_pirate|UnknownArchetype|{Fighter}"],
            unknown.Notes.Select(Row));
    }

    /// <summary>
    /// An unsaved <c>Act_CallThorn</c> line of W gives the use and the stand-ins of its mission objects at once. Its undo
    /// removes them.
    /// </summary>
    [Fact]
    public void AnUnsavedLineGivesTheStandInsAtOnceAndItsUndoRemovesThem()
    {
        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");
        IReadOnlyList<string> StandIns() => session.SpaceScenes.Of(PointRefsTests.ScriptD) is [var use, ..]
            ? MissionStandIns.Plan(session, use, null, Known).StandIns.Select(Row).ToList()
            : [];

        Assert.Empty(StandIns());

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t2")), "Act_CallThorn",
            [@"missions\mx01\b.thn, zz_escort", @"missions\mx01\d.thn, zz_buoy"])));

        Assert.Equal(
            [$"zz_escort|Ship|{Fighter}|1,2,3", $"zz_buoy|Solar|{Buoy}|4,5,6", $"zz_pirate|Ship|{Fighter}|7,8,9"],
            StandIns());

        session.Undo();

        Assert.Empty(StandIns());
    }

    /// <summary>
    /// <see cref="MissionStandIns.Make"/> adds an object for each stand-in to a world without a renderer and without
    /// physics. The object has the pose of the stand-in, the model of its archetype and the nickname of its mission
    /// object, and it exists in the world. A stand-in whose model does not load gets a note. The other objects of the
    /// world do not change. <see cref="MissionStandIns.Dispose"/> removes and unregisters only the stand-ins, and a
    /// second call does nothing.
    /// </summary>
    [Fact]
    public void MakeAddsTheObjectsToAWorldAndDisposeRemovesThem()
    {
        using var ws = AgentSpaceContextTests.Install();
        var session = ws.Session("act");
        var (items, resources) = GameData(ws);
        using var world = new GameWorld(null, null, resources, null, initPhys: false);
        var systemObject = new GameObject();
        systemObject.SetTransform(new Transform3D(new Vector3(5, 6, 7), Quaternion.Identity));
        world.AddObject(systemObject);
        var plan = MissionStandIns.Plan(session, UseOf(session, PointRefsTests.ScriptA), null, MissionStandIns.KnownIn(items));
        plan = plan with
        {
            StandIns = [..plan.StandIns, new StandIn("zz_broken", StandInKind.Ship, "zz_broken", plan.StandIns[0].Pose)],
        };

        var standIns = MissionStandIns.Make(plan, world, items, resources);

        Assert.Equal(3, standIns.Objects.Count);
        Assert.Equal([systemObject, ..standIns.Objects], world.Objects.ToList());
        Assert.Equal(new Vector3(5, 6, 7), systemObject.Transform.Position);
        Assert.Equal([new Vector3(10, 20, 30), new Vector3(4, 5, 6), new Vector3(7, 8, 9)],
            standIns.Objects.Select(o => o.Transform.Position));
        // The mission orientation of the buoy has the length 2. The object has the unit rotation.
        Assert.Equal(1, standIns.Objects[1].Transform.Orientation.Length(), 5);
        Assert.Equal([GameObjectKind.Ship, GameObjectKind.Solar, GameObjectKind.Ship], standIns.Objects.Select(o => o.Kind));
        Assert.All(standIns.Objects, o => Assert.NotNull(o.Model));
        Assert.All(standIns.Objects, o => Assert.Null(o.PhysicsComponent));
        Assert.Equal(["zz_broken|NoModel|zz_broken"], standIns.Notes.Select(Row));
        Assert.Equal(plan.StandIns.Take(3).Select(s => s.Nickname), standIns.Objects.Select(o => o.Nickname));
        Assert.All(standIns.Objects, o => Assert.NotNull(o.Name));
        Assert.All(standIns.Objects, o => Assert.True(o.Flags.HasFlag(GameObjectFlags.Exists)));
        var made = standIns.Objects.ToList();

        standIns.Dispose();
        standIns.Dispose();

        Assert.Equal([systemObject], world.Objects.ToList());
        Assert.Empty(standIns.Objects);
        Assert.All(made, o => Assert.False(o.Flags.HasFlag(GameObjectFlags.Exists)));
    }

    /// <summary>A game data object with the ship <see cref="Fighter"/>, the solar <see cref="Buoy"/> and a ship without a
    /// model, and the resources of its folder. Each model has one triangle.</summary>
    internal static (GameItemDb Items, ResourceManager Resources) GameData(TestWorkspace ws)
    {
        var folder = Path.Combine(ws.Root, "standins");
        Directory.CreateDirectory(Path.Combine(folder, "EXE"));
        File.WriteAllText(Path.Combine(folder, "EXE", "freelancer.ini"), "[Freelancer]\ndata path = ..\\data\n");
        FieldCubeCounterTests.WriteTriangleModel(Path.Combine(folder, "DATA", "SHIPS", "zz_fighter.3db"));
        FieldCubeCounterTests.WriteTriangleModel(Path.Combine(folder, "DATA", "SOLAR", "zz_buoy.3db"));
        var files = FileSystem.FromPath(folder);
        var items = new GameItemDb(files);
        items.Ships.Add(new Ship
        {
            Nickname = Fighter,
            CRC = FLHash.CreateID(Fighter),
            ModelFile = Model(@"DATA\SHIPS\zz_fighter.3db"),
        });
        items.Ships.Add(new Ship { Nickname = "zz_broken", CRC = FLHash.CreateID("zz_broken") });
        items.Archetypes.Add(new Archetype
        {
            Nickname = Buoy,
            CRC = FLHash.CreateID(Buoy),
            ModelFile = Model(@"DATA\SOLAR\zz_buoy.3db"),
        });
        return (items, new ServerResourceManager(null, files));
    }

    private static ResolvedModel Model(string path) => new() { ModelFile = path, SourcePath = path };
}
