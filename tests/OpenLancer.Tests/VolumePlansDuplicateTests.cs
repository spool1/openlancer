using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Runtime.Scene;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.AgentEditToolTests;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// Duplicate of a nebula, an asteroid field and the zone that holds them (content phase C6, step 5). The zone is the
/// Transform of a nebula or a field, and the key of its section is the zone. So a copy of a nebula or a field takes a
/// copy of its zone. A copy of a zone takes a copy of each nebula and field of the zone. A copy shares the file of its
/// original, as Unity shares a material, unless the plan copies the file.
/// </summary>
public sealed class VolumePlansDuplicateTests
{
    private static readonly SectionRef MistZone = SceneWorkspace.Li02("zone", "Zone_Li02_mist");

    /// <summary>A copy of a nebula takes a copy of its zone, and the new [Nebula] names the zone copy and the file of
    /// the original. The field of another zone does not go. A warning tells that the copy shares the file. The copy of
    /// the nebula is selected after the run, and one Undo takes both copies back.</summary>
    [Fact]
    public void ANebulaCopyTakesItsZoneAndSharesItsFile()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = ScenePlans.Duplicate(session, [VolumePlanWorkspace.MistNebula]);
        session.Execute(plan.Command!);

        var zone = SceneWorkspace.Li02("zone", "Zone_Li02_mist_1");
        var nebula = SceneWorkspace.Li02("Nebula", "Zone_Li02_mist_1");
        Assert.Equal([zone, nebula], plan.Adds);
        Assert.Equal(nebula, plan.SelectAfter);
        Assert.Empty(plan.NewFiles);
        Assert.Equal([@"file = solar\nebula\Li02_mist.ini", "zone = Zone_Li02_mist_1"],
            VolumePlanWorkspace.Lines(session, nebula));
        Assert.Equal(VolumePlanWorkspace.Lines(session, MistZone).Skip(1),
            VolumePlanWorkspace.Lines(session, zone).Skip(1));
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal(@"The copy of the nebula of Zone_Li02_mist uses the file DATA\SOLAR\NEBULA\Li02_mist.ini of the " +
                     "original. A change of the file changes both.", warning.Message);
        Assert.Equal(nebula, warning.Target);
        Assert.Equal("Duplicate Zone_Li02_mist and 1 more", plan.Label);
        Assert.Null(session.Get(SceneWorkspace.Li02("Asteroids", "Zone_Li02_mist_1")));

        session.Undo();
        Assert.Null(session.Get(zone));
        Assert.Null(session.Get(nebula));
        Assert.False(session.CanUndo);
    }

    /// <summary>A copy of a zone that holds a nebula and a field takes a copy of both, and each warns about its shared
    /// file. The menu item of Duplicate gives no reason for a nebula, a field or such a zone.</summary>
    [Fact]
    public void AZoneWithANebulaAndAFieldCopiesBoth()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var cloud = SceneWorkspace.Zone("Zone_cloud");

        Assert.Null(ScenePlans.Unavailable(session, SceneAction.Duplicate, cloud));
        Assert.Null(ScenePlans.Unavailable(session, SceneAction.Duplicate, VolumePlanWorkspace.CloudNebula));
        Assert.Null(ScenePlans.Unavailable(session, SceneAction.Duplicate, VolumePlanWorkspace.CloudField));
        var plan = ScenePlans.Duplicate(session, [cloud]);
        session.Execute(plan.Command!);

        Assert.Equal(
        [
            SceneWorkspace.Zone("Zone_cloud_1"), SceneWorkspace.Li01("Nebula", "Zone_cloud_1"),
            SceneWorkspace.Li01("Asteroids", "Zone_cloud_1"),
        ], plan.Adds);
        Assert.Equal(SceneWorkspace.Zone("Zone_cloud_1"), plan.SelectAfter);
        Assert.Equal(2, plan.Warnings.Count(w => w.Message.Contains("of the original. A change of the file changes both.")));
        Assert.Equal([@"file = solar\asteroids\rocks.ini", "zone = Zone_cloud_1"],
            VolumePlanWorkspace.Lines(session, SceneWorkspace.Li01("Asteroids", "Zone_cloud_1")));
    }

    /// <summary>A nebula whose zone is not in the system file has nothing to copy. The plan and the menu item give one
    /// reason.</summary>
    [Fact]
    public void ANebulaWithoutItsZoneRefuses()
    {
        using var ws = VolumePlanWorkspace.Create(SceneWorkspace.Li01Text +
                                                  "\n[Nebula]\nfile = solar\\nebula\\cloud.ini\nzone = Zone_gone\n");
        var session = ws.Session("act");
        var lost = SceneWorkspace.Li01("Nebula", "Zone_gone");

        var plan = ScenePlans.Duplicate(session, [lost]);

        const string reason = "the nebula of Zone_gone: the system file has no zone Zone_gone. The game drops a nebula or " +
                              "an asteroid field without its zone, so the editor does not copy it. Add the zone first.";
        Assert.Equal(reason, Assert.Single(plan.Refusals).Message);
        Assert.Equal(reason, ScenePlans.Unavailable(session, SceneAction.Duplicate, lost));
    }

    /// <summary>
    /// With a copy of the file, a plain hole zone gets a copy with the keys of a hole. These are its place, its shape,
    /// its size, its edge fraction, its hole bits, its sort and its visit value. The hole line of the new file names the copy. A
    /// hole zone of a trade lane gets no copy, its hole leaves the new file, and a warning names it. The original file
    /// does not change.
    /// </summary>
    [Fact]
    public void ACopyOfTheFileCopiesThePlainHoleZones()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = ScenePlans.Duplicate(session, [VolumePlanWorkspace.MistNebula], VolumeFileMode.Copy);
        session.Execute(plan.Command!);

        const string file = @"DATA\MODS\act\SOLAR\NEBULA\li02_mist_1.ini";
        var hole = SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_02");
        var nebula = SceneWorkspace.Li02("Nebula", "Zone_Li02_mist_1");
        Assert.Equal([file], plan.NewFiles);
        Assert.Equal([SceneWorkspace.Li02("zone", "Zone_Li02_mist_1"), nebula, hole], plan.Adds);
        Assert.Equal([@"file = MODS\act\SOLAR\NEBULA\li02_mist_1.ini", "zone = Zone_Li02_mist_1"],
            VolumePlanWorkspace.Lines(session, nebula));
        Assert.Equal(
        [
            "nickname = Zone_Li02_mist_hole_02", "pos = 5100, 0, 0", "shape = SPHERE", "size = 500",
            "property_flags = 65536", "edge_fraction = 0.2", "visit = 128", "sort = 99.5",
        ], VolumePlanWorkspace.Lines(session, hole));
        Assert.Equal(["exclusion = Zone_Li02_mist_hole_02", "fog_far = 800"],
            VolumePlanWorkspace.FileLines(session, file, "Exclusion Zones"));
        Assert.Equal(["Fog", "Exclusion Zones", "Exterior"], VolumePlanWorkspace.Types(session, file));
        Assert.Equal(4, VolumePlanWorkspace.FileLines(session, VolumePlanWorkspace.MistPath, "Exclusion Zones").Count);
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal("The copy of the nebula of Zone_Li02_mist leaves out the holes Zone_Li02_lane. Their zones also have " +
                     "another role: a trade lane, a nebula or an asteroid field, encounters or damage.",
            warning.Message);

        session.Undo();
        Assert.Null(session.WorkingSections(file));
        Assert.Null(session.Get(hole));
        Assert.False(session.CanUndo);
    }

    /// <summary>
    /// With a copy of the file, a hole zone with another role gets no copy, and its hole leaves the new file with its
    /// lines. The other roles are a trade lane, encounters, damage, and a nebula or a field of the zone. The warning
    /// names each such zone one time, also a zone with two holes. Only the plain hole zone gets a copy.
    /// </summary>
    [Fact]
    public void AHoleZoneWithAnotherRoleGetsNoCopy()
    {
        using var ws = VolumePlanWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li02Path, VolumePlanWorkspace.Li02Text + """

            [zone]
            nickname = Zone_Li02_raid
            pos = 5200, 0, 0
            shape = SPHERE
            size = 300
            encounter = area_scout, 5, 0.4
            [zone]
            nickname = Zone_Li02_burn
            pos = 5300, 0, 0
            shape = SPHERE
            size = 300
            damage = 10
            """);
        ws.WriteBase(VolumePlanWorkspace.MistPath, """
            [Fog]
            fog_enabled = 1
            [Exclusion Zones]
            exclusion = Zone_Li02_mist_hole_01
            fog_far = 800
            exclusion = Zone_Li02_lane
            fog_far = 900
            exclusion = Zone_Li02_raid
            fog_far = 910
            exclusion = Zone_Li02_burn
            fog_far = 920
            exclusion = Zone_Li02_stones
            fog_far = 930
            exclusion = Zone_Li02_lane
            fog_far = 940
            """);
        var session = ws.Session("act");
        var zones = Zones(session);

        var plan = ScenePlans.Duplicate(session, [VolumePlanWorkspace.MistNebula], VolumeFileMode.Copy);
        session.Execute(plan.Command!);

        const string file = @"DATA\MODS\act\SOLAR\NEBULA\li02_mist_1.ini";
        var nebula = SceneWorkspace.Li02("Nebula", "Zone_Li02_mist_1");
        Assert.Equal(
            [SceneWorkspace.Li02("zone", "Zone_Li02_mist_1"), nebula, SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_02")],
            plan.Adds);
        Assert.Equal(["exclusion = Zone_Li02_mist_hole_02", "fog_far = 800"],
            VolumePlanWorkspace.FileLines(session, file, "Exclusion Zones"));
        Assert.Equal(zones + 2, Zones(session));
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal("The copy of the nebula of Zone_Li02_mist leaves out the holes Zone_Li02_lane, Zone_Li02_raid, " +
                     "Zone_Li02_burn, Zone_Li02_stones. Their zones also have another role: a trade lane, a nebula or an " +
                     "asteroid field, encounters or damage.", warning.Message);
        Assert.Equal(nebula, warning.Target);
    }

    /// <summary>A copy of a nebula with the zone of its hole, with a copy of the file. The hole of the new file names the
    /// copy of the hole zone that the Duplicate makes. That copy keeps each line of its zone, and the plan makes no second
    /// copy.</summary>
    [Fact]
    public void AHoleZoneOfTheDuplicateGetsNoSecondCopy()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var hole = SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_01");

        var plan = ScenePlans.Duplicate(session, [VolumePlanWorkspace.MistNebula, hole], VolumeFileMode.Copy);
        session.Execute(plan.Command!);

        const string file = @"DATA\MODS\act\SOLAR\NEBULA\li02_mist_1.ini";
        var copy = SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_02");
        Assert.Equal(
        [
            SceneWorkspace.Li02("zone", "Zone_Li02_mist_1"), SceneWorkspace.Li02("Nebula", "Zone_Li02_mist_1"), copy,
        ], plan.Adds);
        Assert.Equal(["exclusion = Zone_Li02_mist_hole_02", "fog_far = 800"],
            VolumePlanWorkspace.FileLines(session, file, "Exclusion Zones"));
        Assert.Equal(VolumePlanWorkspace.Lines(session, hole).Skip(1), VolumePlanWorkspace.Lines(session, copy).Skip(1));
        Assert.Null(session.Get(SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_03")));
    }

    /// <summary>The copy of a plain hole zone is in the adds of the plan with its position. So the relative move of the
    /// adds that <c>duplicate_items</c> makes with an offset moves the hole copy with the zone copy of its
    /// nebula.</summary>
    [Fact]
    public void AnOffsetMovesTheCopyOfAHoleZone()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var plan = ScenePlans.Duplicate(session, [VolumePlanWorkspace.MistNebula], VolumeFileMode.Copy);
        session.Execute(plan.Command!);

        var moves = plan.Adds.Where(s => session.Get(s)!.Lines("pos").Count > 0)
            .Select(s => new TransformMove(s, new TransformChange(Position: new Vector3(100, 0, 0)))).ToList();
        var result = FakeCommandHost.Runner(session).Run(SceneCommands.Transform(session, moves, TransformMode.Relative));

        Assert.Equal(EditStatus.Applied, result.Status);
        Assert.Equal("5100, 0, 0", Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_mist_1"), "pos"));
        Assert.Equal("5200, 0, 0", Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_02"), "pos"));
        Assert.Equal("5100, 0, 0", Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_01"), "pos"));
    }

    /// <summary>A copy of the file keeps a hole whose zone no system has, so the checks still show it. A hole of a zone
    /// of the system gets a copy of its zone.</summary>
    [Fact]
    public void ACopyOfTheFileKeepsAHoleWhoseZoneNoSystemHas()
    {
        using var ws = VolumePlanWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li02Path, VolumePlansUniqueTests.SharedLi02);
        ws.WriteBase(SceneWorkspace.CloudPath, VolumePlansUniqueTests.CloudWithLostHole);
        var session = ws.Session("act");

        var plan = ScenePlans.Duplicate(session, [VolumePlanWorkspace.CloudNebula], VolumeFileMode.Copy);
        session.Execute(plan.Command!);

        Assert.Equal(["exclusion = Zone_hole_1", "fog_far = 100", "exclusion = Zone_lost", "fog_far = 300"],
            VolumePlanWorkspace.FileLines(session, @"DATA\MODS\act\SOLAR\NEBULA\li01_cloud_1.ini", "Exclusion Zones"));
        Assert.Empty(plan.Warnings);
    }

    /// <summary>A copy of a zone with a nebula and a field, with copies of their files. A hole zone that both files name
    /// gets one copy, and both new files name it. The loot of the hole zone names the copy, and the loot of the
    /// whole field stays.</summary>
    [Fact]
    public void AHoleZoneOfTwoFilesGetsOneCopy()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = ScenePlans.Duplicate(session, [SceneWorkspace.Zone("Zone_cloud")], VolumeFileMode.Copy);
        session.Execute(plan.Command!);

        const string cloud = @"DATA\MODS\act\SOLAR\NEBULA\li01_cloud_1.ini";
        const string rocks = @"DATA\MODS\act\SOLAR\ASTEROIDS\li01_rocks_1.ini";
        Assert.Equal([cloud, rocks], plan.NewFiles);
        Assert.Equal(
        [
            SceneWorkspace.Zone("Zone_cloud_1"), SceneWorkspace.Li01("Nebula", "Zone_cloud_1"),
            SceneWorkspace.Li01("Asteroids", "Zone_cloud_1"), SceneWorkspace.Zone("Zone_hole_1"),
            SceneWorkspace.Zone("Zone_ring_1"),
        ], plan.Adds);
        Assert.Equal(
        [
            "exclusion = Zone_hole_1", "fog_far = 100", @"zone_shell = solar\x.cmp", "exclusion = Zone_ring_1",
            "fog_far = 200", "exclusion = Zone_hole_1", "max_alpha = 0.5",
        ], VolumePlanWorkspace.FileLines(session, cloud, "Exclusion Zones"));
        Assert.Equal(["exclusion = Zone_hole_1"], VolumePlanWorkspace.FileLines(session, rocks, "Exclusion Zones"));
        var loot = session.WorkingSections(rocks)!.Where(s => s.Name == "LootableZone")
            .Select(s => string.Join("; ", s.Select(e => $"{e.Name} = {OpenLancer.Studio.Commands.FieldEdit.FormatLine(e.ToArray())}")));
        Assert.Equal(["zone = Zone_hole_1; dynamic_loot_count = 1, 2", "dynamic_loot_count = 3, 4"], loot);
        Assert.Empty(plan.Warnings);
    }

    /// <summary>A copy of a field with a copy of its file: the loot of a hole zone names the copy of the hole
    /// zone.</summary>
    [Fact]
    public void TheLootOfAHoleZoneNamesTheCopyOfTheHoleZone()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = ScenePlans.Duplicate(session, [VolumePlanWorkspace.StonesField], VolumeFileMode.Copy);
        session.Execute(plan.Command!);

        const string file = @"DATA\MODS\act\SOLAR\ASTEROIDS\li02_stones_1.ini";
        Assert.Equal(["exclusion = Zone_Li02_mist_hole_02"], VolumePlanWorkspace.FileLines(session, file, "Exclusion Zones"));
        Assert.Equal(["zone = Zone_Li02_mist_hole_02", "dynamic_loot_count = 1, 2"],
            VolumePlanWorkspace.FileLines(session, file, "LootableZone"));
    }

    /// <summary>
    /// duplicate_items with an offset moves the copy of the zone of a nebula. The copy of the nebula has no position,
    /// but it moves with its zone, so the result gives no warning that it did not move. The result warns that the copy
    /// shares the file. One call is one Undo step.
    /// </summary>
    [Fact]
    public void DuplicateItemsWithAnOffsetMovesTheZoneOfANebula()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var host = new TestAgentHost(session);

        var result = Ok(host, "duplicate_items", """{ "refs": ["nebula:Zone_Li02_mist"], "offset": [100, 0, 0] }""");

        Assert.Equal(["zone:Zone_Li02_mist_1", "nebula:Zone_Li02_mist_1"], Texts(result["adds"]));
        Assert.Equal("5100, 0, 0", Line(session, SceneWorkspace.Li02("zone", "Zone_Li02_mist_1"), "pos"));
        var warning = Assert.Single(result["warnings"]!.AsArray())!;
        Assert.Equal("nebula:Zone_Li02_mist_1", (string?)warning["ref"]);
        Assert.Contains("uses the file", (string?)warning["message"]);
        Assert.Equal(1, session.Revision);
        session.Undo();
        Assert.False(session.CanUndo);
        Assert.Null(session.Get(SceneWorkspace.Li02("Nebula", "Zone_Li02_mist_1")));
    }

    /// <summary>The count of the zones of Li02 in W.</summary>
    private static int Zones(EditSession session) =>
        session.Sections(SceneWorkspace.Li02Path).Count(s => SceneSections.Is(s.Id.Type, SceneSections.ZoneType));
}
