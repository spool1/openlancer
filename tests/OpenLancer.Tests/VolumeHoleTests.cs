using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The scene workspace for the plans of the holes and the nav map look (content phase C7, step 4). Li01 has the cloud
/// nebula and the rocks field on one zone with a nav map color, an object with a position, and zones without a hole:
/// one with a danger bit, one without bits, and one with the rock look. The rocks field has one more hole, a box zone
/// that is a hole of the field only. Li02 has the mist nebula and the stones field of
/// <see cref="VolumePlanWorkspace"/>.
/// </summary>
internal static class HoleWorkspace
{
    public static readonly string Li01Text = SceneWorkspace.Li01Text.ReplaceLineEndings("\n")
        .Replace("nickname = Zone_cloud\npos = 0, 0, 0\n",
            "nickname = Zone_cloud\npos = 0, 0, 0\nproperty_flags = 32768\nproperty_fog_color = 10, 20, 30\n") + """

        [Object]
        nickname = Li01_buoy
        pos = 1500, 0, 0
        archetype = buoy
        [zone]
        nickname = Zone_plain
        pos = 200, 0, 0
        shape = SPHERE
        size = 400
        property_flags = 8
        [zone]
        nickname = Zone_bare
        pos = 300, 0, 0
        shape = SPHERE
        size = 400
        [zone]
        nickname = Zone_rock
        pos = 400, 0, 0
        shape = SPHERE
        size = 400
        property_flags = 72
        [zone]
        nickname = Zone_fieldhole
        pos = 500, 0, 0
        shape = BOX
        size = 100, 100, 100
        """;

    public const string Rocks = """
        [Field]
        fill_dist = 1250
        [Exclusion Zones]
        exclusion = Zone_hole
        exclusion = Zone_fieldhole
        exclude_billboards = 1
        [LootableZone]
        zone = Zone_hole
        dynamic_loot_count = 1, 2
        [LootableZone]
        dynamic_loot_count = 3, 4
        """;

    public static readonly SectionRef CloudNebula = SceneWorkspace.Li01("Nebula", "Zone_cloud");
    public static readonly SectionRef CloudField = SceneWorkspace.Li01("Asteroids", "Zone_cloud");

    public static TestWorkspace Create()
    {
        var ws = VolumePlanWorkspace.Create(Li01Text);
        ws.WriteBase(SceneWorkspace.RocksPath, Rocks);
        return ws;
    }

    /// <summary>The lines of the first <c>[Exclusion Zones]</c> of a file in W as "key = values".</summary>
    public static List<string> Holes(EditSession session, string path) =>
        VolumePlanWorkspace.FileLines(session, path, "Exclusion Zones");

    /// <summary>The lines of a zone of Li01 in W as "key = values".</summary>
    public static List<string> Zone(EditSession session, string nickname) =>
        VolumePlanWorkspace.Lines(session, SceneWorkspace.Zone(nickname));
}

/// <summary>
/// <see cref="VolumePlans.CutHole"/>, <see cref="VolumePlans.SetHole"/> and <see cref="VolumePlans.RemoveHole"/>
/// (content phase C7, step 4). A cut makes the hole zone, or uses a zone of the system, and adds one hole to each file in
/// one Undo step. A set changes the lines of a hole, and a remove takes the hole out and keeps the zone.
/// </summary>
public sealed class VolumeHoleTests
{
    private static readonly SectionRef CloudNebula = HoleWorkspace.CloudNebula;
    private static readonly SectionRef CloudField = HoleWorkspace.CloudField;
    private const string CloudPath = SceneWorkspace.CloudPath;
    private const string RocksPath = SceneWorkspace.RocksPath;

    private static readonly string[] CloudHoles =
    [
        "exclusion = Zone_hole", "fog_far = 100", @"zone_shell = solar\x.cmp", "exclusion = Zone_ring", "fog_far = 200",
        "exclusion = Zone_hole", "max_alpha = 0.5",
    ];

    private static readonly string[] RockHoles =
        ["exclusion = Zone_hole", "exclusion = Zone_fieldhole", "exclude_billboards = 1"];

    /// <summary>The refusal of a hole edit of the cloud file when a nebula of Li02 also uses it.</summary>
    private const string TwoSystems = @"The file DATA\SOLAR\NEBULA\cloud.ini has owners in the systems Li01, Li02. A " +
                                      "hole names a zone of one system. Call scene_make_volume_unique first.";

    /// <summary>The hole workspace with a nebula of Li02 that uses the cloud file, so the file has owners in two
    /// systems.</summary>
    private static TestWorkspace CloudInTwoSystems()
    {
        var ws = HoleWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li02Path, VolumePlanWorkspace.Li02Text + """

            [zone]
            nickname = Zone_Li02_cloud
            pos = 0, 0, 9000
            shape = SPHERE
            size = 1000
            [Nebula]
            file = solar\nebula\cloud.ini
            zone = Zone_Li02_cloud
            """);
        return ws;
    }

    /// <summary>
    /// A cut in a nebula and a field at once makes one sphere zone with the template of a hole of both: the hole bits
    /// 196608, the nav map color of the nebula zone, the edge, the visit and the sort values. Each file gets one hole at
    /// its end. One Undo takes the zone and both holes back.
    /// </summary>
    [Fact]
    public void ACutInANebulaAndAFieldMakesOneZoneAndAHoleInEachFile()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.CutHole(session, [CloudNebula, CloudField],
            new HoleZone(Position: new Vector3(100, 0, 200), Size: [300]), HoleValues.None);
        session.Execute(plan.Command!);

        var zone = SceneWorkspace.Zone("Zone_Li01_hole_1");
        Assert.Equal("Cut hole Zone_Li01_hole_1", plan.Label);
        Assert.Equal([zone], plan.Adds);
        Assert.Equal([CloudNebula, CloudField], plan.Changes);
        Assert.Equal([CloudPath, RocksPath], plan.ChangedFiles);
        Assert.Equal((zone, zone), (plan.Zone, plan.SelectAfter));
        Assert.False(plan.NeedsConfirmation);
        Assert.Empty(plan.Notes);
        Assert.Equal(
        [
            "nickname = Zone_Li01_hole_1", "pos = 100, 0, 200", "shape = SPHERE", "size = 300", "property_flags = 196608",
            "property_fog_color = 10, 20, 30", "edge_fraction = 0.2", "visit = 128", "sort = 99.5",
        ], HoleWorkspace.Zone(session, "Zone_Li01_hole_1"));
        Assert.Equal([.. CloudHoles, "exclusion = Zone_Li01_hole_1"], HoleWorkspace.Holes(session, CloudPath));
        Assert.Equal([.. RockHoles, "exclusion = Zone_Li01_hole_1"], HoleWorkspace.Holes(session, RocksPath));

        session.Undo();
        Assert.Null(session.Get(zone));
        Assert.Equal(CloudHoles, HoleWorkspace.Holes(session, CloudPath));
        Assert.Equal(RockHoles, HoleWorkspace.Holes(session, RocksPath));
        Assert.False(session.CanUndo);
    }

    /// <summary>
    /// A hole around an object has its center at the object. Without a size, it is a sphere of 3000 m. A field hole can
    /// have another shape, and then the default size holds the same sphere. A given size replaces the default.
    /// </summary>
    [Fact]
    public void AHoleAroundAnObjectIsASphereOf3000AtTheObject()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var buoy = SceneWorkspace.Object("Li01_buoy");

        var sphere = VolumePlans.CutHole(session, [CloudNebula], new HoleZone(Around: buoy), HoleValues.None);
        session.Execute(sphere.Command!);
        var box = VolumePlans.CutHole(session, [CloudField], new HoleZone(Around: buoy, Shape: ZoneShape.BOX),
            HoleValues.None);
        session.Execute(box.Command!);
        var sized = VolumePlans.CutHole(session, [CloudField],
            new HoleZone(Around: buoy, Shape: ZoneShape.CYLINDER, Size: [100, 400], Rotation: new Vector3(90, 0, 0),
                Nickname: "Zone_buoy_hole"), HoleValues.None);
        session.Execute(sized.Command!);

        Assert.Equal(
        [
            "nickname = Zone_Li01_hole_1", "pos = 1500, 0, 0", "shape = SPHERE", "size = 3000", "property_flags = 65536",
            "property_fog_color = 10, 20, 30", "edge_fraction = 0.2", "visit = 128", "sort = 99.5",
        ], HoleWorkspace.Zone(session, "Zone_Li01_hole_1"));
        Assert.Equal(
        [
            "nickname = Zone_Li01_hole_2", "pos = 1500, 0, 0", "shape = BOX", "size = 6000, 6000, 6000",
            "property_flags = 131072", "visit = 128", "sort = 99.5",
        ], HoleWorkspace.Zone(session, "Zone_Li01_hole_2"));
        Assert.Equal(
        [
            "nickname = Zone_buoy_hole", "pos = 1500, 0, 0", "rotate = 90, 0, 0", "shape = CYLINDER", "size = 100, 400",
            "property_flags = 131072", "visit = 128", "sort = 99.5",
        ], HoleWorkspace.Zone(session, "Zone_buoy_hole"));
        Assert.Equal([.. RockHoles, "exclusion = Zone_Li01_hole_2", "exclusion = Zone_buoy_hole"],
            HoleWorkspace.Holes(session, RocksPath));
    }

    /// <summary>The lines of a new hole come in the retail order, also when the request gives the values in another
    /// order. A nebula hole copies the nav map color of the nebula zone. A field hole has no color and no edge.</summary>
    [Fact]
    public void TheLinesOfANewHoleComeInTheRetailOrder()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");

        var nebula = VolumePlans.CutHole(session, [VolumePlanWorkspace.MistNebula],
            new HoleZone(Position: new Vector3(5000, 0, 500), Size: [400]),
            new HoleValues(WallTint: new Vector3(255, 128, 0), WallOpacity: 0.5f, WallScale: 1.5f, Wall: @"solar\x.cmp",
                FogFar: 3000));
        session.Execute(nebula.Command!);
        var field = VolumePlans.CutHole(session, [VolumePlanWorkspace.StonesField],
            new HoleZone(Position: new Vector3(-5000, 0, 0), Shape: ZoneShape.CYLINDER, Size: [200, 500]),
            new HoleValues(BillboardCount: 5, EmptyCubes: 0.25f, RemoveDynamicAsteroids: false, RemoveBillboards: true));
        session.Execute(field.Command!);

        Assert.Equal(
        [
            "exclusion = Zone_Li02_mist_hole_01", "fog_far = 800", "exclusion = Zone_Li02_lane", "fog_far = 900",
            "exclusion = Zone_Li02_hole_1", "fog_far = 3000", @"zone_shell = solar\x.cmp", "shell_scalar = 1.5",
            "max_alpha = 0.5", "exclusion_tint = 255, 128, 0",
        ], HoleWorkspace.Holes(session, VolumePlanWorkspace.MistPath));
        Assert.Equal(
        [
            "exclusion = Zone_Li02_mist_hole_01", "exclusion = Zone_Li02_hole_2", "exclude_billboards = 1",
            "exclude_dynamic_asteroids = 0", "empty_cube_frequency = 0.25", "billboard_count = 5",
        ], HoleWorkspace.Holes(session, VolumePlanWorkspace.StonesPath));
        Assert.Contains("property_fog_color = 40, 50, 60",
            VolumePlanWorkspace.Lines(session, SceneWorkspace.Li02("zone", "Zone_Li02_hole_1")));
        Assert.Equal(
        [
            "nickname = Zone_Li02_hole_2", "pos = -5000, 0, 0", "shape = CYLINDER", "size = 200, 500",
            "property_flags = 131072", "visit = 128", "sort = 99.5",
        ], VolumePlanWorkspace.Lines(session, SceneWorkspace.Li02("zone", "Zone_Li02_hole_2")));
    }

    /// <summary>
    /// A zone of the system without a nav map look gets the hole bit of each kind that gets the hole, and keeps its
    /// other bits. A zone without a property_flags line gets one. A zone with a look keeps its bits, so the nav map still
    /// shows the look, and a note names scene_set_map_look.
    /// </summary>
    [Fact]
    public void AZoneOfTheSystemGetsTheHoleBitsOnlyWithoutALook()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");

        var plain = VolumePlans.CutHole(session, [CloudNebula, CloudField],
            new HoleZone(Existing: SceneWorkspace.Zone("Zone_plain")), HoleValues.None);
        session.Execute(plain.Command!);
        var bare = VolumePlans.CutHole(session, [CloudNebula], new HoleZone(Existing: SceneWorkspace.Zone("Zone_bare")),
            HoleValues.None);
        session.Execute(bare.Command!);
        var rock = VolumePlans.CutHole(session, [CloudField], new HoleZone(Existing: SceneWorkspace.Zone("Zone_rock")),
            new HoleValues(RemoveBillboards: true));
        session.Execute(rock.Command!);

        Assert.Contains("property_flags = 196616", HoleWorkspace.Zone(session, "Zone_plain"));
        Assert.Equal([SceneWorkspace.Zone("Zone_plain"), CloudNebula, CloudField], plain.Changes);
        Assert.Empty(plain.Adds);
        Assert.Equal("property_flags = 65536", HoleWorkspace.Zone(session, "Zone_bare").Last());
        Assert.Contains("property_flags = 72", HoleWorkspace.Zone(session, "Zone_rock"));
        Assert.Equal([CloudField], rock.Changes);
        Assert.Equal("The zone Zone_rock keeps its nav map look rock, so the nav map does not show the hole in black. Use " +
                     "scene_set_map_look with the look hole to show it in black.", Assert.Single(rock.Notes));
        Assert.Equal([.. RockHoles, "exclusion = Zone_plain", "exclusion = Zone_rock", "exclude_billboards = 1"],
            HoleWorkspace.Holes(session, RocksPath));
        Assert.Equal([.. CloudHoles, "exclusion = Zone_plain", "exclusion = Zone_bare"],
            HoleWorkspace.Holes(session, CloudPath));
    }

    /// <summary>
    /// An item whose file names the zone as a hole already does not change, and a note tells it. The other items get the
    /// hole. The ring zone is a hole of the nebula, so a cut with it changes only the field, and the shape rule of a
    /// nebula hole does not apply. When each item has the hole, the plan changes nothing.
    /// </summary>
    [Fact]
    public void AnItemWithTheHoleAlreadyIsSkippedWithANote()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");

        var none = VolumePlans.CutHole(session, [CloudNebula, CloudField],
            new HoleZone(Existing: SceneWorkspace.Zone("Zone_hole")), HoleValues.None);
        session.Execute(none.Command!);
        Assert.False(session.CanUndo);
        var ring = VolumePlans.CutHole(session, [CloudNebula, CloudField],
            new HoleZone(Existing: SceneWorkspace.Zone("Zone_ring")), HoleValues.None);
        session.Execute(ring.Command!);

        Assert.Equal(
        [
            "The zone Zone_hole is a hole of the nebula of Zone_cloud already. The edit did not change the nebula of " +
            "Zone_cloud. Use scene_set_hole to change the hole.",
            "The zone Zone_hole is a hole of the asteroid field of Zone_cloud already. The edit did not change the asteroid " +
            "field of Zone_cloud. Use scene_set_hole to change the hole.",
        ], none.Notes);
        Assert.Empty(none.Changes);
        Assert.Empty(none.ChangedFiles);
        Assert.Single(ring.Notes);
        Assert.Equal([RocksPath], ring.ChangedFiles);
        Assert.Equal([SceneWorkspace.Zone("Zone_ring"), CloudField], ring.Changes);
        Assert.Equal("property_flags = 131072", HoleWorkspace.Zone(session, "Zone_ring").Last());
        Assert.Equal(CloudHoles, HoleWorkspace.Holes(session, CloudPath));
        Assert.Equal([.. RockHoles, "exclusion = Zone_ring"], HoleWorkspace.Holes(session, RocksPath));
    }

    /// <summary>
    /// A set replaces a value, adds a value at its retail place, and keeps the other lines. Each hole of the zone in the
    /// file gets the change. A value in clear removes its line, so a hole loses its wall. The second hole of Zone_hole
    /// has a wall value without a wall before the change. It keeps the value, because the change does not cause it.
    /// </summary>
    [Fact]
    public void ASetChangesEachHoleOfTheZoneAndClearRemovesALine()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var ring = SceneWorkspace.Zone("Zone_ring");
        var hole = SceneWorkspace.Zone("Zone_hole");

        var set = VolumePlans.SetHole(session, CloudNebula, ring, new HoleValues(Wall: @"solar\x.cmp", FogFar: 900));
        session.Execute(set.Command!);
        var scale = VolumePlans.SetHole(session, CloudNebula, ring, new HoleValues(WallScale: 2));
        session.Execute(scale.Command!);
        var fog = VolumePlans.SetHole(session, CloudNebula, hole, new HoleValues(FogFar: 150));
        session.Execute(fog.Command!);
        var clear = VolumePlans.SetHole(session, CloudNebula, hole, HoleValues.None, [HoleValue.Wall]);
        session.Execute(clear.Command!);

        Assert.Equal("Set hole Zone_ring", set.Label);
        Assert.Equal((CloudNebula, CloudPath), (set.Volume, set.File));
        Assert.Equal([CloudNebula], set.Changes);
        Assert.Equal(
        [
            "exclusion = Zone_hole", "fog_far = 150", "exclusion = Zone_ring", "fog_far = 900", @"zone_shell = solar\x.cmp",
            "shell_scalar = 2", "exclusion = Zone_hole", "fog_far = 150", "max_alpha = 0.5",
        ], HoleWorkspace.Holes(session, CloudPath));
        Assert.Equal(4, session.Revision);
        session.Undo();
        Assert.Equal(
        [
            "exclusion = Zone_hole", "fog_far = 150", @"zone_shell = solar\x.cmp", "exclusion = Zone_ring", "fog_far = 900",
            @"zone_shell = solar\x.cmp", "shell_scalar = 2", "exclusion = Zone_hole", "fog_far = 150", "max_alpha = 0.5",
        ], HoleWorkspace.Holes(session, CloudPath));
    }

    /// <summary>
    /// A wall value needs a wall in its hole. The retail games give a wall value without a wall to the wall of an earlier
    /// hole, so a cut and a set refuse it. A clear of the wall of a hole with wall values refuses unless the clear also
    /// names them, as Unity refuses to remove a component that another component requires. A set of the wall puts the
    /// wall before the old wall value.
    /// </summary>
    [Fact]
    public void AWallValueNeedsAWallInItsHole()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var at = new HoleZone(Position: Vector3.Zero, Size: [100]);
        var ring = SceneWorkspace.Zone("Zone_ring");
        var hole = SceneWorkspace.Zone("Zone_hole");
        const string retailOne = "Without a wall, the retail games give the value to the wall of an earlier hole in the " +
                                 "file, or ignore it.";
        void Refused(VolumePlan plan, string message)
        {
            Assert.Null(plan.Command);
            var refusal = Assert.Single(plan.Refusals);
            Assert.Equal((VolumePlans.WallValueNeedsWall, message), (refusal.Rule, refusal.Message));
        }

        Refused(VolumePlans.CutHole(session, [CloudNebula], at, new HoleValues(WallOpacity: 0.2f)),
            $"wall_opacity needs a wall in the hole. {retailOne} Give wall, or remove wall_opacity.");
        Refused(VolumePlans.CutHole(session, [CloudNebula], at, new HoleValues(WallTint: Vector3.One, WallScale: 2)),
            "wall_scale, wall_tint need a wall in the hole. Without a wall, the retail games give the values to the wall " +
            "of an earlier hole in the file, or ignore them. Give wall, or remove wall_scale, wall_tint.");
        Refused(VolumePlans.SetHole(session, CloudNebula, ring, new HoleValues(WallOpacity: 0.2f)),
            $"wall_opacity needs a wall, and the hole Zone_ring of the nebula of Zone_cloud has no wall. {retailOne} " +
            "Give wall, or remove wall_opacity.");
        Refused(VolumePlans.SetHole(session, CloudNebula, hole, new HoleValues(WallScale: 2)),
            $"wall_scale needs a wall, and a hole Zone_hole of the nebula of Zone_cloud has no wall. {retailOne} Give " +
            "wall, or remove wall_scale.");
        Refused(VolumePlans.SetHole(session, CloudNebula, hole, new HoleValues(WallScale: 2), [HoleValue.Wall]),
            $"wall_scale needs a wall, and a hole Zone_hole of the nebula of Zone_cloud has no wall. {retailOne} Remove " +
            "wall from clear, or remove wall_scale.");
        Assert.False(session.CanUndo);

        session.Execute(VolumePlans.SetHole(session, CloudNebula, ring, new HoleValues(Wall: @"solar\x.cmp", WallScale: 2))
            .Command!);
        Refused(VolumePlans.SetHole(session, CloudNebula, ring, HoleValues.None, [HoleValue.Wall]),
            "wall_scale needs a wall, and the change removes the wall of the hole Zone_ring of the nebula of Zone_cloud. " +
            $"{retailOne} Add wall_scale to clear, or keep the wall.");
        session.Execute(VolumePlans.SetHole(session, CloudNebula, ring, HoleValues.None,
            [HoleValue.Wall, HoleValue.WallScale]).Command!);
        session.Execute(VolumePlans.SetHole(session, CloudNebula, hole, new HoleValues(Wall: @"solar\y.cmp")).Command!);
        var cut = VolumePlans.CutHole(session, [CloudNebula], at, new HoleValues(Wall: @"solar\x.cmp", WallOpacity: 0.2f));
        session.Execute(cut.Command!);

        Assert.Equal(
        [
            "exclusion = Zone_hole", "fog_far = 100", @"zone_shell = solar\y.cmp", "exclusion = Zone_ring", "fog_far = 200",
            "exclusion = Zone_hole", @"zone_shell = solar\y.cmp", "max_alpha = 0.5", "exclusion = Zone_Li01_hole_1",
            @"zone_shell = solar\x.cmp", "max_alpha = 0.2",
        ], HoleWorkspace.Holes(session, CloudPath));
    }

    /// <summary>A set without a change changes nothing.</summary>
    [Fact]
    public void ASetWithoutAChangeChangesNothing()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.SetHole(session, CloudNebula, SceneWorkspace.Zone("Zone_ring"), new HoleValues(FogFar: 200));
        session.Execute(plan.Command!);

        Assert.False(session.CanUndo);
        Assert.Empty(plan.Changes);
        Assert.Empty(plan.ChangedFiles);
    }

    /// <summary>
    /// A remove takes each hole of the zone out of the file and keeps the zone, as Remove Component keeps the GameObject.
    /// A zone with a hole bit keeps it. The other file that names the zone keeps its hole, so the hole look stays right
    /// and no note comes. The remove of the last hole of the zone gives a note that names scene_set_map_look.
    /// </summary>
    [Fact]
    public void ARemoveKeepsTheZoneAndNotesItsHoleBits()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var mistHole = SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_01");

        var hole = VolumePlans.RemoveHole(session, CloudNebula, SceneWorkspace.Zone("Zone_hole"));
        session.Execute(hole.Command!);
        var mist = VolumePlans.RemoveHole(session, VolumePlanWorkspace.MistNebula, mistHole);
        session.Execute(mist.Command!);

        Assert.Equal("Remove hole Zone_hole", hole.Label);
        Assert.Equal(["exclusion = Zone_ring", "fog_far = 200"], HoleWorkspace.Holes(session, CloudPath));
        Assert.Equal(RockHoles, HoleWorkspace.Holes(session, RocksPath));
        Assert.NotNull(session.Get(SceneWorkspace.Zone("Zone_hole")));
        Assert.Empty(hole.Notes);
        Assert.Equal(["exclusion = Zone_Li02_lane", "fog_far = 900"],
            HoleWorkspace.Holes(session, VolumePlanWorkspace.MistPath));
        Assert.Equal(["exclusion = Zone_Li02_mist_hole_01"], HoleWorkspace.Holes(session, VolumePlanWorkspace.StonesPath));
        Assert.NotNull(session.Get(mistHole));
        Assert.Empty(mist.Notes);

        var last = VolumePlans.RemoveHole(session, VolumePlanWorkspace.StonesField, mistHole);
        session.Execute(last.Command!);
        Assert.Empty(HoleWorkspace.Holes(session, VolumePlanWorkspace.StonesPath));
        Assert.Equal("The zone Zone_Li02_mist_hole_01 keeps the hole look on the nav map. Use scene_set_map_look to " +
                     "change it.", Assert.Single(last.Notes));
    }

    /// <summary>A delete of the hole zone of a cut takes its holes with it, as each delete of a zone does. One Undo of
    /// the delete gives them back.</summary>
    [Fact]
    public void ADeleteOfTheHoleZoneTakesItsHoles()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var cut = VolumePlans.CutHole(session, [CloudNebula, CloudField],
            new HoleZone(Position: Vector3.Zero, Size: [100]), HoleValues.None);
        session.Execute(cut.Command!);

        session.Execute(ScenePlans.Delete(session, [cut.Zone!]).Command!);

        Assert.Equal(CloudHoles, HoleWorkspace.Holes(session, CloudPath));
        Assert.Equal(RockHoles, HoleWorkspace.Holes(session, RocksPath));
        session.Undo();
        Assert.Equal("exclusion = Zone_Li01_hole_1", HoleWorkspace.Holes(session, RocksPath).Last());
    }

    /// <summary>A cut, a set and a remove of a hole of a file that other items use ask first, and the question names the
    /// other users. The other users change too. A cut through each user of the file does not ask.</summary>
    [Fact]
    public void ACutOfASharedFileAsks()
    {
        using var ws = HoleWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li01Path, HoleWorkspace.Li01Text + """

            [zone]
            nickname = Zone_more
            pos = 9000, 0, 0
            shape = SPHERE
            size = 1000
            [Nebula]
            file = solar\nebula\cloud.ini
            zone = Zone_more
            """);
        var session = ws.Session("act");
        var more = SceneWorkspace.Li01("Nebula", "Zone_more");

        var plan = VolumePlans.CutHole(session, [CloudNebula], new HoleZone(Position: Vector3.Zero, Size: [100]),
            HoleValues.None);
        var both = VolumePlans.CutHole(session, [CloudNebula, more], new HoleZone(Position: Vector3.Zero, Size: [100]),
            HoleValues.None);
        var set = VolumePlans.SetHole(session, CloudNebula, SceneWorkspace.Zone("Zone_ring"), new HoleValues(FogFar: 1));
        var remove = VolumePlans.RemoveHole(session, more, SceneWorkspace.Zone("Zone_ring"));

        Assert.True(plan.NeedsConfirmation);
        Assert.Equal(@"The file DATA\SOLAR\NEBULA\cloud.ini is also the file of nebula:Zone_more. This change changes them " +
                     "too. Show this to the user and ask first. Or call scene_make_volume_unique first.",
            plan.Question);
        Assert.Equal([CloudNebula, more], plan.Changes);
        Assert.False(both.NeedsConfirmation);
        Assert.Equal([SceneWorkspace.CloudPath], both.ChangedFiles);
        Assert.Equal(plan.Question, set.Question);
        Assert.Equal([CloudNebula, more], set.Changes);
        Assert.True(remove.NeedsConfirmation);
        Assert.Contains("nebula:Zone_cloud", remove.Question);
    }

    /// <summary>Each refusal of a cut gives its detail code and its text, and the plan cannot run.</summary>
    [Fact]
    public void EachRefusalOfACutHasItsText()
    {
        using var ws = CloudInTwoSystems();
        var session = ws.Session("act");
        var at = new HoleZone(Position: Vector3.Zero, Size: [100]);
        var mist = VolumePlanWorkspace.MistNebula;

        var boxNew = VolumePlans.CutHole(session, [mist], at with { Shape = ZoneShape.BOX, Size = [1, 2, 3] }, HoleValues.None);
        var boxZone = VolumePlans.CutHole(session, [CloudField],
            new HoleZone(Existing: SceneWorkspace.Zone("Zone_Tradelane_a")), HoleValues.None);
        var stones = VolumePlanWorkspace.StonesField;
        var boxForNebula = VolumePlans.CutHole(session, [mist],
            new HoleZone(Existing: SceneWorkspace.Li02("zone", "Zone_Li02_stones")), HoleValues.None);
        var otherSystem = VolumePlans.CutHole(session, [stones, CloudField], at, HoleValues.None);
        var otherZone = VolumePlans.CutHole(session, [CloudField], new HoleZone(Existing: SceneWorkspace.Li02("zone",
            "Zone_li02")), HoleValues.None);
        var wrongKind = VolumePlans.CutHole(session, [stones], at, new HoleValues(FogFar: 100));
        var wrongField = VolumePlans.CutHole(session, [mist, stones], at, new HoleValues(EmptyCubes: 0.5f));
        var noPlace = VolumePlans.CutHole(session, [stones], new HoleZone(), HoleValues.None);
        var noSize = VolumePlans.CutHole(session, [stones], new HoleZone(Position: Vector3.Zero), HoleValues.None);
        var twoPlaces = VolumePlans.CutHole(session, [stones],
            new HoleZone(Existing: SceneWorkspace.Li02("zone", "Zone_li02"), Size: [5]), HoleValues.None);
        var shared = VolumePlans.CutHole(session, [CloudNebula], at, HoleValues.None);
        var notVolume = VolumePlans.CutHole(session, [SceneWorkspace.Zone("Zone_cloud")], at, HoleValues.None);
        var noZone = VolumePlans.CutHole(session, [stones], new HoleZone(Existing: SceneWorkspace.Li02("zone", "Zone_x")),
            HoleValues.None);
        var noObject = VolumePlans.CutHole(session, [stones], new HoleZone(Around: SceneWorkspace.Li02("zone", "Zone_li02")),
            HoleValues.None);
        var badSize = VolumePlans.CutHole(session, [stones], at with { Size = [1, 2] }, HoleValues.None);
        var taken = VolumePlans.CutHole(session, [stones], at with { Nickname = "Zone_li02" }, HoleValues.None);
        var ownZone = VolumePlans.CutHole(session, [CloudField], new HoleZone(Existing: SceneWorkspace.Zone("Zone_cloud")),
            HoleValues.None);

        void Refused(VolumePlan plan, string detail, string message)
        {
            Assert.Null(plan.Command);
            var refusal = Assert.Single(plan.Refusals);
            Assert.Equal((detail, message), (refusal.Rule, refusal.Message));
        }
        Refused(boxNew, VolumePlans.NebulaHoleShape,
            "A hole of a nebula must be a sphere. The retail games log a data error for another shape.");
        Assert.True(boxZone.CanRun);
        Refused(boxForNebula, VolumePlans.NebulaHoleShape, "The zone Zone_Li02_stones is a box. A hole of a nebula must " +
                                                           "be a sphere. The retail games log a data error for another " +
                                                           "shape.");
        Refused(otherSystem, VolumePlans.OtherSystem, "The asteroid field of Zone_cloud is in the system Li01, but the new " +
                                                      "zone is in Li02. A hole and its item must be in one system.");
        Refused(otherZone, VolumePlans.OtherSystem, "The asteroid field of Zone_cloud is in the system Li01, but the zone " +
                                                    "Zone_li02 is in Li02. A hole and its item must be in one system.");
        Refused(wrongKind, VolumePlans.WrongKindValue, "fog_far works only for a nebula. Remove it, or remove the asteroid " +
                                                       "field of Zone_Li02_stones from the request.");
        Refused(wrongField, VolumePlans.WrongKindValue, "empty_cubes works only for an asteroid field. Remove it, or remove " +
                                                        "the nebula of Zone_Li02_mist from the request.");
        const string place = "Give one place for the hole: a zone alone, around with an optional size, or a position and " +
                             "a size.";
        Refused(noPlace, VolumePlans.NeedsPlace, place);
        Refused(noSize, VolumePlans.NeedsPlace, place);
        Refused(twoPlaces, VolumePlans.NeedsPlace, place);
        Refused(shared, VolumePlans.SharedAcrossSystems, TwoSystems);
        Refused(notVolume, VolumePlans.NotAVolume, "Zone_cloud is not a nebula or an asteroid field. Give the [Nebula] or " +
                                                   "the [Asteroids] section of a system.");
        Refused(noZone, MissionErrors.ItemNotFound, "The zone Zone_x does not exist. Give a zone of the system, or give " +
                                                    "the place of a new zone.");
        Refused(noObject, MissionErrors.ItemNotFound, "Zone_li02 is not an object of a system with a position. Give an " +
                                                      "object of the system.");
        Refused(badSize, MissionErrors.FieldValue, "A sphere zone takes 1 size value: the radius. The request gives 2. " +
                                                   "Give the radius in meters.");
        Assert.Equal(MissionErrors.NameTaken, Assert.Single(taken.Refusals).Rule);
        Refused(ownZone, VolumePlans.OwnZone, "The zone Zone_cloud is the zone of the asteroid field of Zone_cloud. A hole " +
                                              "in the zone of its item covers the whole item. Give another zone, around or " +
                                              "a position and a size.");
        Assert.False(session.CanUndo);
    }

    /// <summary>A set and a remove of a hole of a file with owners in two systems refuse with their text, because a hole
    /// names a zone of one system. The refusal comes before the check of the zone.</summary>
    [Fact]
    public void ASetAndARemoveOfAFileOfTwoSystemsRefuse()
    {
        using var ws = CloudInTwoSystems();
        var session = ws.Session("act");
        var ring = SceneWorkspace.Zone("Zone_ring");

        var set = VolumePlans.SetHole(session, CloudNebula, ring, new HoleValues(FogFar: 5));
        var remove = VolumePlans.RemoveHole(session, CloudNebula, ring);
        var notAHole = VolumePlans.SetHole(session, CloudNebula, SceneWorkspace.Zone("Zone_plain"), new HoleValues(FogFar: 5));

        foreach (var plan in new[] { set, remove, notAHole })
        {
            Assert.Null(plan.Command);
            var refusal = Assert.Single(plan.Refusals);
            Assert.Equal((VolumePlans.SharedAcrossSystems, TwoSystems), (refusal.Rule, refusal.Message));
        }
        Assert.Equal(CloudHoles, HoleWorkspace.Holes(session, CloudPath));
        Assert.False(session.CanUndo);
    }

    /// <summary>Each refusal of a set and a remove gives its detail code and its text.</summary>
    [Fact]
    public void EachRefusalOfASetHasItsText()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var ring = SceneWorkspace.Zone("Zone_ring");
        var hole = SceneWorkspace.Zone("Zone_hole");

        var notAHole = VolumePlans.SetHole(session, CloudField, ring, new HoleValues(BillboardCount: 1));
        var removeNotAHole = VolumePlans.RemoveHole(session, CloudField, ring);
        var setAndClear = VolumePlans.SetHole(session, CloudNebula, hole, new HoleValues(FogFar: 5), [HoleValue.FogFar]);
        var wrongKind = VolumePlans.SetHole(session, CloudField, hole, new HoleValues(FogFar: 5));
        var wrongClear = VolumePlans.SetHole(session, CloudNebula, hole, HoleValues.None, [HoleValue.BillboardCount]);

        Assert.All([notAHole, removeNotAHole, setAndClear, wrongKind, wrongClear], p => Assert.Null(p.Command));
        Assert.Equal((VolumePlans.NotAHole, "The zone Zone_ring is not a hole of the asteroid field of Zone_cloud. Use " +
                                            "scene_cut_hole to make it a hole."),
            (notAHole.Refusals[0].Rule, notAHole.Refusals[0].Message));
        Assert.Equal(VolumePlans.NotAHole, removeNotAHole.Refusals[0].Rule);
        Assert.Equal((VolumePlans.SetAndClear, "fog_far is in clear and has a value. Give one of them."),
            (setAndClear.Refusals[0].Rule, setAndClear.Refusals[0].Message));
        Assert.Equal((VolumePlans.WrongKindValue, "fog_far works only for a nebula. Remove fog_far."),
            (wrongKind.Refusals[0].Rule, wrongKind.Refusals[0].Message));
        Assert.Equal((VolumePlans.WrongKindValue, "billboard_count works only for an asteroid field. Remove billboard_count."),
            (wrongClear.Refusals[0].Rule, wrongClear.Refusals[0].Message));
    }

    /// <summary>The values of a hole have the names of the agent tools and the keys of the retail lines, in the retail
    /// order of the lines.</summary>
    [Fact]
    public void TheHoleValuesHaveTheirNamesAndKeysInTheRetailOrder()
    {
        var values = Enum.GetValues<HoleValue>();

        Assert.Equal(["fog_far", "wall", "wall_scale", "wall_opacity", "wall_tint", "remove_billboards",
            "remove_dynamic_asteroids", "empty_cubes", "billboard_count"], values.Select(VolumePlans.NameOf));
        Assert.Equal(["fog_far", "zone_shell", "shell_scalar", "max_alpha", "exclusion_tint", "exclude_billboards",
            "exclude_dynamic_asteroids", "empty_cube_frequency", "billboard_count"], values.Select(VolumePlans.KeyOf));
    }

    /// <summary>
    /// The hole lines of <see cref="ExclusionHoles"/>: the lines of the first hole of a zone, a change of each hole of a
    /// zone, and a new hole at the end. The other lines stay in their order. Lines of a hole must start with one start
    /// line.
    /// </summary>
    [Fact]
    public void TheHoleLinesFindChangeAndAppendHoles()
    {
        var lines = SectionRuns.Lines(PatchWriterTests.Text("""
            [Exclusion Zones]
            fog_far = 1
            exclusion = a
            fog_far = 2
            exclude = b
            exclusion = A
            max_alpha = 0.5
            """).Sections[0]);
        string Text(IEnumerable<EntryView> views) => string.Join(" | ", views.Select(v => $"{v.Name} {v.Values[0]}"));
        EntryView Start(string zone) => new("exclusion", [new StringValue(zone)]);

        Assert.Equal(["exclusion", "fog_far"], ExclusionHoles.Lines(lines, "A")!.Select(l => l.Name));
        Assert.Null(ExclusionHoles.Lines(lines, "c"));
        Assert.Equal("fog_far 1 | exclude b",
            Text(ExclusionHoles.Replace(lines, "a", _ => [])));
        Assert.Equal("fog_far 1 | exclusion a | exclude b | exclusion A",
            Text(ExclusionHoles.Replace(lines, "a", h => [Start(h[0][0].ToString()!)])));
        Assert.Equal("fog_far 1 | exclusion a | fog_far 2 | exclude b | exclusion A | max_alpha 0.5 | exclusion c",
            Text(ExclusionHoles.Append(lines, [Start("c")])));
        var notStart = new EntryView("fog_far", [new StringValue("1")]);
        Assert.Throws<ArgumentException>(() => ExclusionHoles.Append(lines, [notStart]));
        Assert.Throws<ArgumentException>(() => ExclusionHoles.Append(lines, [Start("c"), Start("d")]));
        Assert.Throws<ArgumentException>(() => ExclusionHoles.Replace(lines, "b", _ => [notStart]));
    }

    /// <summary>A wall value is loose when no wall model line with a value comes before it in its hole. A wall model line
    /// without a value clears the wall, as it clears the current wall model of the retail games.</summary>
    [Fact]
    public void AWallValueWithoutAWallBeforeItIsLoose()
    {
        Assert.Equal([1, 4], ExclusionHoles.LooseWallValues(
        [
            ("exclusion", true), ("MAX_ALPHA", true), ("fog_far", true), ("zone_shell", false), ("shell_scalar", true),
        ]));
        Assert.Equal([3], ExclusionHoles.LooseWallValues(
        [
            ("exclusion", true), ("zone_shell", true), ("zone_shell", false), ("exclusion_tint", true),
        ]));
        Assert.Empty(ExclusionHoles.LooseWallValues(
        [
            ("exclusion", true), ("fog_far", true), ("zone_shell", true), ("max_alpha", true), ("exclusion_tint", true),
        ]));
    }
}
