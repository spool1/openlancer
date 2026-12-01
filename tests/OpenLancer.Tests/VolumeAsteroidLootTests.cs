using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// <see cref="VolumePlans.SetAsteroids"/> and <see cref="VolumePlans.SetLoot"/> (content phase C7, step 5). The cube rows
/// replace the asteroids of each cube, and the moving rows replace the moving asteroids. The loot rows replace the
/// mining loot and keep the loot lines of the cube asteroids. One Undo takes each change back. The workspace is
/// <see cref="SectionWorkspace"/>.
/// </summary>
public sealed class VolumeAsteroidLootTests
{
    private const string RocksPath = SectionWorkspace.RocksPath;
    private const string OwnRocksPath = SectionWorkspace.OwnRocksPath;
    private static readonly SectionRef RocksField = SectionWorkspace.CloudField;
    private static readonly SectionRef OwnField = SectionWorkspace.OwnField;
    private static readonly SectionRef Hole = SceneWorkspace.Zone("Zone_hole");

    private static readonly string[] HoleLoot =
    [
        "zone = Zone_hole", "asteroid_loot_container = crate_a", "asteroid_loot_commodity = ore_a",
        "dynamic_loot_container = crate_a", "dynamic_loot_commodity = ore_a", "asteroid_loot_count = 0, 0",
        "dynamic_loot_count = 1, 2", "asteroid_loot_difficulty = 20", "dynamic_loot_difficulty = 4",
    ];

    /// <summary>The lines of each section of a type of a file in W, in file order.</summary>
    private static List<List<string>> All(EditSession session, string path, string type) =>
        session.WorkingSections(path)!.Where(s => s.Name == type)
            .Select((_, i) => SectionWorkspace.Lines(session, path, type, i)).ToList();

    /// <summary>
    /// The cube rows replace the asteroid lines of the cube and keep its rotation lines. A position is a share of half
    /// the cube size, and the kind of a mine or of an asteroid that destroys the ship is the last value. A mine with the
    /// kind rock gives a warning. One Undo takes the old asteroids back.
    /// </summary>
    [Fact]
    public void TheCubeRowsReplaceTheAsteroidsAndKeepTheRotations()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.SetAsteroids(session, OwnField,
        [
            new CubeRow("rock_b", new Vector3(-1, 0.25f, 1), new Vector3(10, 20, 30)),
            new CubeRow("mine_a", new Vector3(0.5f, 0, 0), Vector3.Zero, CubeAsteroidKind.Mine),
            new CubeRow("mine_a", new Vector3(0, 0.5f, 0), Vector3.Zero),
            new CubeRow("rock_a", Vector3.Zero, Vector3.Zero, CubeAsteroidKind.InstantKill),
        ], null);
        session.Execute(plan.Command!);

        Assert.Equal("Set the asteroids of the asteroid field of Zone_own_rocks", plan.Label);
        Assert.Equal(
        [
            "xaxis_rotation = 0, 90, 180, 270", "asteroid = rock_b, -1, 0.25, 1, 10, 20, 30",
            "asteroid = mine_a, 0.5, 0, 0, 0, 0, 0, mine", "asteroid = mine_a, 0, 0.5, 0, 0, 0, 0",
            "asteroid = rock_a, 0, 0, 0, 0, 0, 0, instant_kill",
        ], SectionWorkspace.Lines(session, OwnRocksPath, "Cube"));
        Assert.Equal("cube[2]: mine_a is a mine, but its kind is rock. Each retail line of a mine has the kind mine. Give " +
                     "the kind mine.", Assert.Single(plan.Warnings).Message);
        Assert.Equal([OwnField], plan.Changes);
        Assert.Equal([OwnRocksPath], plan.ChangedFiles);
        Assert.False(plan.NeedsConfirmation);

        session.Undo();
        Assert.Equal(["xaxis_rotation = 0, 90, 180, 270", "asteroid = rock_a, 0.5, 0.5, 0.5, 0, 0, 0"],
            SectionWorkspace.Lines(session, OwnRocksPath, "Cube"));
        Assert.False(session.CanUndo);

        var far = VolumePlans.SetAsteroids(session, OwnField,
            [new CubeRow("rock_a", new Vector3(0, 1.5f, 0), Vector3.Zero)], null);
        Assert.Equal((MissionErrors.FieldValue, "cube[0]: each position value must be from -1 to 1, a share of half the " +
                                                "cube size. Each rotation value must be a number."),
            (far.Refusals[0].Rule, far.Refusals[0].Message));
        var none = VolumePlans.SetAsteroids(session, OwnField, [], null);
        session.Execute(none.Command!);
        Assert.Equal(["xaxis_rotation = 0, 90, 180, 270"], SectionWorkspace.Lines(session, OwnRocksPath, "Cube"));
    }

    /// <summary>
    /// A patch finds a cube section only when the file has one. So the cube rows of a lower file with two cube sections
    /// refuse. In a whole file of the active mod, the same rows change the first cube section.
    /// </summary>
    [Fact]
    public void TheCubeRowsOfAFileWithTwoCubesNeedAWholeFile()
    {
        using var ws = SectionWorkspace.Create();
        ws.WriteBase(RocksPath, SectionWorkspace.Rocks + "\n[Cube]\nasteroid = rock_b, 0, 0, 0, 0, 0, 0\n");
        var session = ws.Session("act");
        CubeRow[] rows = [new CubeRow("rock_b", new Vector3(0.1f, 0, 0), Vector3.Zero)];

        var patch = VolumePlans.SetAsteroids(session, RocksField, rows, null);

        Assert.Equal((VolumePlans.NotPatchable, @"The file DATA\SOLAR\ASTEROIDS\rocks.ini has 2 [Cube] sections, so a " +
                                                "patch cannot change one. Call scene_make_volume_unique first."),
            (patch.Refusals[0].Rule, patch.Refusals[0].Message));

        session.Execute(EditCommand.AddSection(OwnRocksPath, "Cube",
            ScenePlans.Entries([("asteroid", "rock_b, 0, 0, 0, 0, 0, 0")], false, out _)!));
        var whole = VolumePlans.SetAsteroids(session, OwnField, rows, null);
        Assert.True(whole.CanRun, string.Join(", ", whole.Refusals.Select(r => r.Message)));
        session.Execute(whole.Command!);
        Assert.Equal(["xaxis_rotation = 0, 90, 180, 270", "asteroid = rock_b, 0.1, 0, 0, 0, 0, 0"],
            SectionWorkspace.Lines(session, OwnRocksPath, "Cube"));
        Assert.Equal(["asteroid = rock_b, 0, 0, 0, 0, 0, 0"], SectionWorkspace.Lines(session, OwnRocksPath, "Cube", 1));
    }

    /// <summary>
    /// The moving rows replace the moving asteroids. A row of an asteroid that the file has changes that section in
    /// place, so a patch writes only the changed lines. A new asteroid is a new section at the end of the patch. Each key
    /// of the row that the row does not give goes. One Undo takes the old sections back.
    /// </summary>
    [Fact]
    public void TheMovingRowsReplaceTheMovingAsteroids()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.SetAsteroids(session, RocksField, null,
        [
            new MovingRow("MOVER", 8) { PlacementRadius = 120, MaxVelocity = 2.5f, ColorShift = new Vector3(1, 0.5f, 1) },
            new MovingRow("mover_b", 3) { PlacementOffset = 90, MaxAngularVelocity = 0.5f },
        ]);
        session.Execute(plan.Command!);

        Assert.Equal(
        [
            ["asteroid = mover", "count = 8", "placement_radius = 120", "max_velocity = 2.5", "color_shift = 1, 0.5, 1"],
            ["asteroid = mover_b", "count = 3", "placement_offset = 90", "max_angular_velocity = 0.5"],
        ], All(session, RocksPath, "DynamicAsteroids"));
        Assert.Equal("DynamicAsteroids", SectionWorkspace.Types(session, RocksPath).Last());
        Assert.Empty(plan.Warnings);
        Assert.Equal([RocksField], plan.Changes);

        var fewer = VolumePlans.SetAsteroids(session, RocksField, null, [new MovingRow("mover_b", 3)]);
        session.Execute(fewer.Command!);
        Assert.Equal([["asteroid = mover_b", "count = 3"]], All(session, RocksPath, "DynamicAsteroids"));

        session.Undo();
        session.Undo();
        Assert.Equal([["asteroid = mover", "count = 5"]], All(session, RocksPath, "DynamicAsteroids"));
        Assert.False(session.CanUndo);

        var twice = VolumePlans.SetAsteroids(session, RocksField, null, [new MovingRow("mover", 1), new MovingRow("Mover", 2)]);
        Assert.Equal((MissionErrors.RepeatedNickname, "dynamic[1]: two rows name the moving asteroid Mover. Give one row " +
                                                      "for each moving asteroid."),
            (twice.Refusals[0].Rule, twice.Refusals[0].Message));
        var negative = VolumePlans.SetAsteroids(session, RocksField, null, [new MovingRow("mover", -1)]);
        Assert.Equal(MissionErrors.FieldValue, negative.Refusals[0].Rule);
    }

    /// <summary>
    /// Only the moving asteroids drop mining loot. A field with loot whose moving rows add no moving asteroid gives a
    /// warning: no rows, a count of 0, or an asteroid that is not a moving asteroid. The warning starts as the save
    /// check does, and it names the agent tool that adds moving asteroids.
    /// </summary>
    [Fact]
    public void LootWithoutMovingAsteroidsGivesAWarning()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var none = VolumePlans.SetAsteroids(session, RocksField, null, []);
        var still = VolumePlans.SetAsteroids(session, RocksField, null, [new MovingRow("mover", 0)]);
        var rock = VolumePlans.SetAsteroids(session, RocksField, null, [new MovingRow("rock_a", 5)]);
        var loot = VolumePlans.SetLoot(session, OwnField, [new LootRow(null, "ore_a", "crate_a")]);
        var mined = VolumePlans.SetLoot(session, RocksField, [new LootRow(null, "ore_a", "crate_a")]);

        foreach (var plan in new[] { none, still, rock, loot })
        {
            Assert.Equal("This field has loot but no moving asteroids. Only the small moving asteroids drop loot, so the " +
                         "retail games drop nothing in this field. Add moving asteroids with the dynamic rows of " +
                         "scene_set_field_asteroids.", Assert.Single(plan.Warnings).Message);
        }
        Assert.Empty(mined.Warnings);
        Assert.Empty(VolumePlans.SetAsteroids(session, OwnField, null, []).Warnings);
        Assert.StartsWith(VolumeChecks.LootWithoutRocksStart, VolumeChecks.LootWithoutRocksText);
    }

    /// <summary>
    /// The loot rows replace the mining loot. A row of a zone that the file has changes the four keys of the moving
    /// asteroid loot and keeps the loot lines of the cube asteroids, which no retail game reads. The row of the whole
    /// field writes the four keys too, with one unit and the difficulty 1 when it gives no count. Each result has the
    /// note that OpenLancer Play drops no loot. One Undo takes the old loot back.
    /// </summary>
    [Fact]
    public void TheLootRowsReplaceTheLootAndKeepTheCubeAsteroidLoot()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.SetLoot(session, RocksField,
        [
            new LootRow(Hole, "ore_b", "crate_b", (3, 6), 10),
            new LootRow(null, "ore_a", "crate_a"),
        ]);
        session.Execute(plan.Command!);

        Assert.Equal("Set the loot of the asteroid field of Zone_cloud", plan.Label);
        Assert.Equal(
        [
            [
                "zone = Zone_hole", "asteroid_loot_container = crate_a", "asteroid_loot_commodity = ore_a",
                "dynamic_loot_container = crate_b", "dynamic_loot_commodity = ore_b", "asteroid_loot_count = 0, 0",
                "dynamic_loot_count = 3, 6", "asteroid_loot_difficulty = 20", "dynamic_loot_difficulty = 10",
            ],
            [
                "dynamic_loot_count = 1, 1", "dynamic_loot_container = crate_a", "dynamic_loot_commodity = ore_a",
                "dynamic_loot_difficulty = 1",
            ],
        ], All(session, RocksPath, "LootableZone"));
        Assert.Equal(["OpenLancer Play drops no loot from asteroids yet. Check the loot in a retail game."], plan.Notes);
        Assert.Equal([RocksField], plan.Changes);

        session.Undo();
        Assert.Equal([[.. HoleLoot], ["dynamic_loot_count = 3, 4"]], All(session, RocksPath, "LootableZone"));

        var zoneOnly = VolumePlans.SetLoot(session, RocksField, [new LootRow(Hole, "ore_a", "crate_a", (1, 2), 4)]);
        session.Execute(zoneOnly.Command!);
        Assert.Equal([[.. HoleLoot]], All(session, RocksPath, "LootableZone"));
        var empty = VolumePlans.SetLoot(session, RocksField, []);
        session.Execute(empty.Command!);
        Assert.Empty(All(session, RocksPath, "LootableZone"));
        Assert.Single(empty.Notes);

        var added = VolumePlans.SetLoot(session, OwnField, [new LootRow(null, "ore_b", "crate_b", (2, 2))]);
        session.Execute(added.Command!);
        Assert.Equal(["TexturePanels", "Field", "Cube", "AsteroidBillboards", "LootableZone", "Exclusion Zones"],
            SectionWorkspace.Types(session, OwnRocksPath));
        Assert.Equal(["dynamic_loot_container = crate_b", "dynamic_loot_commodity = ore_b", "dynamic_loot_count = 2, 2",
            "dynamic_loot_difficulty = 1"], SectionWorkspace.Lines(session, OwnRocksPath, "LootableZone"));
    }

    /// <summary>
    /// The retail games pick the loot of the first zone in file order that holds the player. So the zone loot follows
    /// the order of the rows. A new zone before an existing zone moves the existing section after it, with its loot
    /// lines of the cube asteroids. Two rows in a new order move the section that is out of order. The merge of the
    /// patch gives the same order.
    /// </summary>
    [Fact]
    public void TheZoneLootFollowsTheOrderOfTheRows()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");
        var twin = SceneWorkspace.Zone("Zone_twin");
        List<string?> Zones(EditSession s, string path) => s.WorkingSections(path)!
            .Where(x => x.Name == "LootableZone").Select(x => x["zone"]?[0].ToString()).ToList();

        var first = VolumePlans.SetLoot(session, RocksField,
            [new LootRow(twin, "ore_b", "crate_b"), new LootRow(Hole, "ore_a", "crate_a", (1, 2), 4)]);
        session.Execute(first.Command!);

        Assert.Equal(["Zone_twin", "Zone_hole"], Zones(session, RocksPath));
        Assert.Equal(HoleLoot, All(session, RocksPath, "LootableZone")[1]);

        var swapped = VolumePlans.SetLoot(session, RocksField,
            [new LootRow(Hole, "ore_a", "crate_a", (1, 2), 4), new LootRow(twin, "ore_b", "crate_b")]);
        session.Execute(swapped.Command!);
        Assert.Equal(["Zone_hole", "Zone_twin"], Zones(session, RocksPath));
        Assert.Equal(HoleLoot, All(session, RocksPath, "LootableZone")[0]);
        session.Undo();
        Assert.Equal(["Zone_twin", "Zone_hole"], Zones(session, RocksPath));

        // A row of the whole field does not count for the order.
        var field = VolumePlans.SetLoot(session, RocksField,
        [
            new LootRow(null, "ore_a", "crate_a"), new LootRow(twin, "ore_b", "crate_b"),
            new LootRow(Hole, "ore_a", "crate_a", (1, 2), 4),
        ]);
        session.Execute(field.Command!);
        Assert.Equal(["Zone_twin", "Zone_hole", null], Zones(session, RocksPath));
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join(", ", saved.Problems));
        Assert.Equal(["Zone_twin", "Zone_hole", null], Zones(ws.SecondSession("act"), RocksPath));
    }

    /// <summary>One loot row at most is for the whole field. A zone of another system, two rows of one zone, a count
    /// below 1 and a difficulty above 100 refuse. A nebula refuses both plans, and so does an asteroid plan without
    /// rows.</summary>
    [Fact]
    public void EachRefusalOfTheAsteroidsAndTheLootHasItsText()
    {
        using var ws = SectionWorkspace.Create();
        var session = ws.Session("act");

        var two = VolumePlans.SetLoot(session, RocksField,
            [new LootRow(null, "ore_a", "crate_a"), new LootRow(null, "ore_b", "crate_b")]);
        Assert.Equal((VolumePlans.TwoFieldRows, "Only one loot row can be for the whole field. Give a zone to the other " +
                                                "rows."), (two.Refusals[0].Rule, two.Refusals[0].Message));
        var other = VolumePlans.SetLoot(session, RocksField,
            [new LootRow(SceneWorkspace.Li02("zone", "Zone_li02"), "ore_a", "crate_a")]);
        Assert.Equal((MissionErrors.ItemNotFound, "loot[0]: Zone_li02 is not a zone of the system Li01. Give a zone of " +
                                                  "the system of the field, or no zone for the whole field."),
            (other.Refusals[0].Rule, other.Refusals[0].Message));
        var same = VolumePlans.SetLoot(session, RocksField,
            [new LootRow(Hole, "ore_a", "crate_a"), new LootRow(Hole, "ore_b", "crate_b")]);
        Assert.Equal(MissionErrors.RepeatedNickname, same.Refusals[0].Rule);
        Assert.Equal(MissionErrors.FieldValue,
            VolumePlans.SetLoot(session, RocksField, [new LootRow(null, "ore_a", "crate_a", (0, 2))]).Refusals[0].Rule);
        Assert.Equal(MissionErrors.FieldValue,
            VolumePlans.SetLoot(session, RocksField, [new LootRow(null, "ore_a", "crate_a", Difficulty: 101)]).Refusals[0].Rule);
        Assert.Equal(MissionErrors.FieldValue,
            VolumePlans.SetLoot(session, RocksField, [new LootRow(null, "ore_a", " ")]).Refusals[0].Rule);

        var nebula = VolumePlans.SetLoot(session, SectionWorkspace.CloudNebula, []);
        Assert.Equal((VolumePlans.KindMismatch, "The nebula of Zone_cloud is a nebula. Give an asteroid field."),
            (nebula.Refusals[0].Rule, nebula.Refusals[0].Message));
        Assert.Equal(VolumePlans.KindMismatch,
            VolumePlans.SetAsteroids(session, SectionWorkspace.CloudNebula, [], null).Refusals[0].Rule);
        var nothing = VolumePlans.SetAsteroids(session, RocksField, null, null);
        Assert.Equal((MissionErrors.ValueMissing, "Give cube asteroids, moving asteroids or both."),
            (nothing.Refusals[0].Rule, nothing.Refusals[0].Message));
    }

    /// <summary>A change of a file that other items use asks first. A loot zone names a zone of one system, so a loot
    /// zone in a file with owners in two systems refuses. Loot rows without a zone ask, also when they remove the zone
    /// loot of the file.</summary>
    [Fact]
    public void ASharedFileAsksFirstAndAFileOfTwoSystemsRefusesALootZone()
    {
        using var ws = SectionWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li02Path, SceneWorkspace.Li02Text + """

            [zone]
            nickname = Zone_li02_rocks
            pos = 0, 0, 0
            shape = SPHERE
            size = 3000
            [Asteroids]
            file = solar\asteroids\rocks.ini
            zone = Zone_li02_rocks
            """);
        var session = ws.Session("act");

        var moving = VolumePlans.SetAsteroids(session, RocksField, null, [new MovingRow("mover", 9)]);
        var zone = VolumePlans.SetLoot(session, RocksField, [new LootRow(Hole, "ore_a", "crate_a")]);

        Assert.True(moving.NeedsConfirmation);
        Assert.Equal([RocksField, SceneWorkspace.Li02("Asteroids", "Zone_li02_rocks")], moving.Changes);
        Assert.Equal(VolumePlans.SharedAcrossSystems, zone.Refusals[0].Rule);
        Assert.Equal(@"The file DATA\SOLAR\ASTEROIDS\rocks.ini has owners in the systems Li01, Li02. A loot zone " +
                     "names a zone of one system. Call scene_make_volume_unique first.", zone.Refusals[0].Message);

        // Rows without a zone only remove the zone loot, so they ask and can run.
        var field = VolumePlans.SetLoot(session, RocksField, [new LootRow(null, "ore_b", "crate_b")]);
        var none = VolumePlans.SetLoot(session, RocksField, []);
        foreach (var plan in new[] { field, none })
        {
            Assert.True(plan.CanRun, string.Join(", ", plan.Refusals.Select(r => r.Message)));
            Assert.True(plan.NeedsConfirmation);
        }
        session.Execute(field.Command!);
        Assert.Equal([["dynamic_loot_count = 1, 1", "dynamic_loot_container = crate_b", "dynamic_loot_commodity = ore_b",
            "dynamic_loot_difficulty = 1"]], All(session, RocksPath, "LootableZone"));
    }
}
