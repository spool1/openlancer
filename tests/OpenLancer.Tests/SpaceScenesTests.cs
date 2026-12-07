using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer;
using LibreLancer.Data.IO;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Thn;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The space lines of <see cref="SpaceScenes"/> on small text INI files (test 5.2 item 3 of the cutscene fixes plan):
/// the system rules of decision D641, the order of D642, the start rules of D644 and the values of D650. The names are
/// synthetic.
/// </summary>
public sealed class SpaceScenesTests : IDisposable
{
    private readonly List<TestWorkspace> workspaces = [];

    private const string Script = @"DATA\MISSIONS\MX01\a.thn";
    private const string Value = @"missions\mx01\a.thn";

    private static readonly SpaceFacts Facts = new(
        ["Zz01", "Zz02"],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Zz02_01_Base"] = "zz02" },
        new Dictionary<string, SpaceObjectFact>(StringComparer.OrdinalIgnoreCase)
        {
            ["zz02_ring_1"] = new("zz02_ring_1", "Zz02", new Vector3(100, 200, 300),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1)),
        });

    /// <summary>The space lines of the script with one mission file in the folder of the script.</summary>
    private IReadOnlyList<SpaceUse> Uses(string ini, string script = Script) =>
        Scenes((@"DATA\MISSIONS\MX01\mx01.ini", ini)).Of(script);

    private SpaceScenes Scenes(params (string Path, string Text)[] files)
    {
        var ws = new TestWorkspace();
        workspaces.Add(ws);
        foreach (var (path, text) in files)
        {
            ws.WriteBase(path, text);
        }

        var view = FileSystem.FromPath(ws.Base);
        return new SpaceScenes(view, ThnReferences.Scan(view), Facts);
    }

    [Fact]
    public void TheSystemKeyOfTheTriggerGivesTheSystem()
    {
        var use = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = zz01\nAct_CallThorn = {Value}\n"));

        Assert.Equal("Zz01", use.System);
        Assert.Equal(SpaceSystemRule.TriggerKey, use.SystemRule);
        Assert.Equal("t1", use.Trigger);
        Assert.Equal(SpaceUse.Player, use.MainObject);
        Assert.Null(use.Problem);
    }

    /// <summary>A condition names a system, a base or a system object. <c>no_params</c> and <c>ANY</c> name
    /// nothing.</summary>
    [Theory]
    [InlineData("Cnd_SpaceEnter = zz02", "Zz02", "the system Zz02")]
    [InlineData("Cnd_JumpInComplete = Zz02", "Zz02", "the system Zz02")]
    [InlineData("Cnd_LocEnter = bar, Zz02_01_Base", "Zz02", "the base Zz02_01_Base")]
    [InlineData("Cnd_BaseEnter = zz02_01_base", "Zz02", "the base zz02_01_base")]
    [InlineData("Cnd_LaunchComplete = Zz02_01_Base", "Zz02", "the base Zz02_01_Base")]
    [InlineData("Cnd_DistShip = inside, Player, zz02_ring_1, 3000", "Zz02", "the object zz02_ring_1")]
    [InlineData("Cnd_DistCircle = inside, Player, ZZ02_RING_1, 3000", "Zz02", "the object zz02_ring_1")]
    [InlineData("Cnd_SpaceEnter = no_params", null, null)]
    [InlineData("Cnd_SystemEnter = ANY", null, null)]
    public void AConditionGivesTheSystemThatItNames(string condition, string? system, string? source)
    {
        var use = Assert.Single(Uses($"[Trigger]\nnickname = t1\n{condition}\nAct_CallThorn = {Value}\n"));

        Assert.Equal(system, use.System);
        Assert.Equal(system == null ? null : SpaceSystemRule.Condition, use.SystemRule);
        Assert.Equal(source, use.SystemSource);
    }

    /// <summary>A condition with two systems gives both, in the order of the values (rule S-9).</summary>
    [Fact]
    public void AConditionWithTwoSystemsGivesBothInValueOrder()
    {
        var uses = Uses($"[Trigger]\nnickname = t1\nCnd_SystemEnter = Zz02, Zz01\nAct_CallThorn = {Value}\n");

        Assert.Equal(["Zz02", "Zz01"], uses.Select(u => u.System));
    }

    /// <summary>The triggers that start the trigger give the system, level by level. The walk stops at the first level
    /// that gives a system.</summary>
    [Fact]
    public void TheActivatingTriggersGiveTheSystemLevelByLevel()
    {
        var uses = Uses(
            "[Trigger]\nnickname = c\nsystem = Zz01\nAct_ActTrig = b\n" +
            "[Trigger]\nnickname = b\nAct_ActTrig = a\n" +
            $"[Trigger]\nnickname = a\nAct_CallThorn = {Value}\n");

        var use = Assert.Single(uses);
        Assert.Equal("Zz01", use.System);
        Assert.Equal(SpaceSystemRule.ActivatingTrigger, use.SystemRule);
        Assert.Equal("c", use.SystemSource);

        var nearest = Uses(
            "[Trigger]\nnickname = far\nsystem = Zz01\nAct_ActTrig = near\n" +
            "[Trigger]\nnickname = near\nCnd_SpaceEnter = Zz02\nAct_ActTrig = a\n" +
            $"[Trigger]\nnickname = a\nAct_CallThorn = {Value}\n");
        Assert.Equal("Zz02", Assert.Single(nearest).System);
        Assert.Equal("near", nearest[0].SystemSource);
    }

    [Fact]
    public void ACycleOfActivatingTriggersEnds()
    {
        var use = Assert.Single(Uses(
            "[Trigger]\nnickname = b\nAct_ActTrig = a\n" +
            $"[Trigger]\nnickname = a\nAct_ActTrig = b\nAct_CallThorn = {Value}\n"));

        Assert.Null(use.System);
        Assert.Null(use.SystemRule);
    }

    /// <summary>Two parents at one level with two systems give two uses, in file order.</summary>
    [Fact]
    public void TwoParentsAtOneLevelGiveTwoUsesInFileOrder()
    {
        var uses = Uses(
            "[Trigger]\nnickname = p2\nsystem = Zz02\nAct_ActTrig = a\n" +
            "[Trigger]\nnickname = p1\nsystem = Zz01\nAct_ActTrig = a\n" +
            $"[Trigger]\nnickname = a\nAct_CallThorn = {Value}\n");

        Assert.Equal(["Zz02", "Zz01"], uses.Select(u => u.System));
        Assert.Equal(["p2", "p1"], uses.Select(u => u.SystemSource));
    }

    /// <summary>A system key that names no system of the data gives no system, and the problem tells why (decision
    /// D641).</summary>
    [Fact]
    public void ALineWithoutASystemGivesAUseWithoutASystem()
    {
        var use = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = Qq99\nAct_CallThorn = {Value}\n"));

        Assert.Null(use.System);
        Assert.Equal("t1", use.Trigger);
        Assert.Equal("The system key of the trigger names Qq99, but the game data has no such system. So the game " +
                     "never runs the trigger.", use.Problem);
        Assert.Equal($"No rule finds the system of the mission line of the trigger t1. {use.Problem}", use.NoSystemText);
    }

    /// <summary>A condition still gives the system when the system key names no system. The problem stays, for the
    /// tooltip of the row.</summary>
    [Fact]
    public void AnUnknownSystemKeyKeepsItsProblemWhenAConditionGivesTheSystem()
    {
        var use = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = Qq99\nCnd_SpaceEnter = Zz02\nAct_CallThorn = {Value}\n"));

        Assert.Equal("Zz02", use.System);
        Assert.Equal(SpaceSystemRule.Condition, use.SystemRule);
        Assert.Contains("Qq99", use.Problem);
    }

    /// <summary>The lines of a file in the folder of the script come first (decision D642), also when the scan reads
    /// another file first.</summary>
    [Fact]
    public void TheLinesOfTheFolderOfTheScriptComeFirst()
    {
        const string script = @"DATA\MISSIONS\MX02\b.thn";
        var scenes = Scenes(
            (@"DATA\MISSIONS\MX01\mx01.ini", "[Trigger]\nnickname = early\nsystem = Zz01\nAct_CallThorn = missions\\mx02\\b.thn\n"),
            (@"DATA\MISSIONS\MX02\mx02.ini", "[Trigger]\nnickname = own\nsystem = Zz02\nAct_CallThorn = missions\\mx02\\b.thn\n"));

        Assert.Equal(["Zz02", "Zz01"], scenes.Of(script).Select(u => u.System));
    }

    /// <summary>The start rules of decision D644, one case for each rule, and a main object without a start.</summary>
    [Theory]
    [InlineData("Act_SetInitialPlayerPos = 1, 2, 3, 1, 0, 0, 0", "", SpaceStartRule.PlayerPosition, 1f, 2f, 3f)]
    [InlineData("Act_MovePlayer = 4, 5, 6, 1", "", SpaceStartRule.PlayerPosition, 4f, 5f, 6f)]
    [InlineData("Act_RelocateShip = Player, 7, 8, 9", "", SpaceStartRule.Relocate, 7f, 8f, 9f)]
    [InlineData("Act_RelocateShip = zz_ship, 7, 8, 9", ", zz_ship", SpaceStartRule.Relocate, 7f, 8f, 9f)]
    [InlineData("Act_SpawnShip = zz_ship, zz_orders, 10, 11, 12", ", zz_ship", SpaceStartRule.Spawn, 10f, 11f, 12f)]
    public void AnActionOfTheTriggerGivesTheStart(string action, string main, SpaceStartRule rule, float x, float y,
        float z)
    {
        var use = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = Zz01\n{action}\nAct_CallThorn = {Value}{main}\n"));

        Assert.Equal(rule, use.StartRule);
        Assert.Equal(new SpacePose(new Vector3(x, y, z), Quaternion.Identity), use.Start);
        Assert.Equal("t1", use.StartSource);
    }

    [Fact]
    public void TheMissionShipTheFormationAndTheSystemObjectGiveTheStart()
    {
        var ship = Assert.Single(Uses(
            "[MsnShip]\nnickname = zz_ship\nposition = 1, 2, 3\norientation = 0, 1, 0, 0\n" +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_ship\n"));
        Assert.Equal(SpaceStartRule.MissionObject, ship.StartRule);
        Assert.Equal(new SpacePose(new Vector3(1, 2, 3), new Quaternion(1, 0, 0, 0)), ship.Start);

        var solar = Assert.Single(Uses(
            "[MsnSolar]\nnickname = zz_solar\nposition = 4, 5, 6\n" +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_solar\n"));
        Assert.Equal(SpaceStartRule.MissionObject, solar.StartRule);
        Assert.Equal(new Vector3(4, 5, 6), solar.Start!.Position);

        var formation = Assert.Single(Uses(
            "[MsnFormation]\nnickname = zz_group\nposition = 7, 8, 9\nship = zz_lead\nship = zz_wing\n" +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_wing\n"));
        Assert.Equal(SpaceStartRule.Formation, formation.StartRule);
        Assert.Equal(new Vector3(7, 8, 9), formation.Start!.Position);
        Assert.Equal("zz_group", formation.StartSource);

        var ring = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = Zz02\nAct_CallThorn = {Value}, ZZ02_RING_1\n"));
        Assert.Equal(SpaceStartRule.SystemObject, ring.StartRule);
        Assert.Equal(Facts.Objects["zz02_ring_1"].Position, ring.Start!.Position);

        // The system object is in another system than the line.
        var elsewhere = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz02_ring_1\n"));
        Assert.Null(elsewhere.Start);
        Assert.Null(elsewhere.StartRule);

        var none = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_nobody\n"));
        Assert.Equal("zz_nobody", none.MainObject);
        Assert.Null(none.Start);
    }

    // A formation of two ships. The mission ship of the wing has a position, and the formation has its own.
    private const string Group =
        "[MsnShip]\nnickname = zz_wing\nposition = 1, 1, 1\n" +
        "[MsnFormation]\nnickname = zz_group\nposition = 7, 8, 9\norientation = 0, 1, 0, 0\nship = zz_lead\nship = zz_wing\n";

    /// <summary>
    /// The game puts a ship that its formation spawns at the position of the spawn line, else at the position of the
    /// formation. The orientation of the formation applies when the line has none. The spawn wins over the position of
    /// the mission ship.
    /// </summary>
    [Fact]
    public void TheSpawnOfTheFormationGivesTheStart()
    {
        var placed = Assert.Single(Uses(Group +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_SpawnFormation = zz_group, 10, 11, 12\nAct_CallThorn = {Value}, zz_wing\n"));
        Assert.Equal(SpaceStartRule.Spawn, placed.StartRule);
        Assert.Equal(new SpacePose(new Vector3(10, 11, 12), new Quaternion(1, 0, 0, 0)), placed.Start);
        Assert.Equal("t1", placed.StartSource);

        var turned = Assert.Single(Uses(Group +
            "[Trigger]\nnickname = t1\nsystem = Zz01\nAct_SpawnFormation = zz_group, 10, 11, 12, 0.6, 0, 0.8, 0\n" +
            $"Act_CallThorn = {Value}, zz_wing\n"));
        Assert.Equal(new Quaternion(0, 0.8f, 0, 0.6f), turned.Start!.Orientation);

        var grouped = Assert.Single(Uses(Group +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_SpawnFormation = zz_group\nAct_CallThorn = {Value}, zz_wing\n"));
        Assert.Equal(SpaceStartRule.Formation, grouped.StartRule);
        Assert.Equal(new Vector3(7, 8, 9), grouped.Start!.Position);
        Assert.Equal("zz_group", grouped.StartSource);
    }

    /// <summary>A trigger outside the chain of the line can spawn the main object before the line runs. Then the first
    /// spawn line of the file gives the start. A spawn in the chain wins.</summary>
    [Fact]
    public void TheFirstSpawnLineOfTheFileGivesTheStart()
    {
        const string spawns =
            "[Trigger]\nnickname = early\nsystem = Zz01\nAct_SpawnFormation = zz_group, 20, 21, 22\n" +
            "[Trigger]\nnickname = again\nsystem = Zz01\nAct_SpawnFormation = zz_group, 30, 31, 32\n";

        var early = Assert.Single(Uses(Group + spawns +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_wing\n"));
        Assert.Equal(SpaceStartRule.Spawn, early.StartRule);
        Assert.Equal(new Vector3(20, 21, 22), early.Start!.Position);
        Assert.Equal("early", early.StartSource);

        var chain = Assert.Single(Uses(Group + spawns +
            "[Trigger]\nnickname = parent\nsystem = Zz01\nAct_SpawnFormation = zz_group, 40, 41, 42\nAct_ActTrig = t1\n" +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_wing\n"));
        Assert.Equal(new Vector3(40, 41, 42), chain.Start!.Position);
        Assert.Equal("parent", chain.StartSource);

        // A ship spawn without a position puts the ship at its mission ship. The ship spawn with a position takes the
        // orientation of the mission ship.
        var ship = Assert.Single(Uses(
            "[MsnShip]\nnickname = zz_ship\nposition = 1, 2, 3\norientation = 0, 1, 0, 0\n" +
            "[Trigger]\nnickname = early\nsystem = Zz01\nAct_SpawnShip = zz_ship, zz_orders\n" +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_ship\n"));
        Assert.Equal(SpaceStartRule.MissionObject, ship.StartRule);
        Assert.Equal("zz_ship", ship.StartSource);
        var moved = Assert.Single(Uses(
            "[MsnShip]\nnickname = zz_ship\nposition = 1, 2, 3\norientation = 0, 1, 0, 0\n" +
            "[Trigger]\nnickname = early\nsystem = Zz01\nAct_SpawnShip = zz_ship, zz_orders, 4, 5, 6\n" +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_ship\n"));
        Assert.Equal(new SpacePose(new Vector3(4, 5, 6), new Quaternion(1, 0, 0, 0)), moved.Start);
    }

    /// <summary>A rule on the trigger wins over the same rule on a trigger that starts it. An orientation reads with w
    /// first.</summary>
    [Fact]
    public void TheTriggerWinsOverItsParentAndAnOrientationReadsWFirst()
    {
        var use = Assert.Single(Uses(
            "[Trigger]\nnickname = parent\nsystem = Zz01\nAct_RelocateShip = zz_ship, 2, 2, 2\nAct_ActTrig = t1\n" +
            "[Trigger]\nnickname = t1\nAct_RelocateShip = zz_ship, 1, 1, 1, 0.5, 0.5, 0.5, 0.5\n" +
            $"Act_CallThorn = {Value}, zz_ship\n"));

        Assert.Equal(new Vector3(1, 1, 1), use.Start!.Position);
        Assert.Equal(new Quaternion(0.5f, 0.5f, 0.5f, 0.5f), use.Start.Orientation);
        Assert.Equal("t1", use.StartSource);

        var turned = Assert.Single(Uses(
            "[Trigger]\nnickname = t1\nsystem = Zz01\nAct_SetInitialPlayerPos = 0, 0, 0, 0.6, 0, 0.8, 0\n" +
            $"Act_CallThorn = {Value}\n"));
        Assert.Equal(new Quaternion(0, 0.8f, 0, 0.6f), turned.Start!.Orientation);

        var parent = Assert.Single(Uses(
            "[Trigger]\nnickname = parent\nAct_RelocateShip = zz_ship, 2, 2, 2\nAct_ActTrig = t1\n" +
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, zz_ship\n"));
        Assert.Equal(new Vector3(2, 2, 2), parent.Start!.Position);
        Assert.Equal("parent", parent.StartSource);
    }

    /// <summary>A doubled backslash names the script. A line without value 2 has the main object Player. Three numbers
    /// after the script give the position of decision D650, and the main object is the player.</summary>
    [Fact]
    public void TheValuesOfTheLineGiveTheScriptTheMainObjectAndThePosition()
    {
        var doubled = Assert.Single(Uses("[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = missions\\\\mx01\\\\a.thn\n"));
        Assert.Equal(SpaceUse.Player, doubled.MainObject);
        Assert.Null(doubled.Position);

        var placed = Assert.Single(Uses($"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}, 1, -2, 3\n"));
        Assert.Equal(new Vector3(1, -2, 3), placed.Position);
        Assert.Equal(SpaceUse.Player, placed.MainObject);
    }

    /// <summary>A bad line never throws: it gives a use without a system, and the problem tells why.</summary>
    [Fact]
    public void ABadLineDoesNotThrow()
    {
        var outside = Assert.Single(Uses($"[Mission]\nAct_CallThorn = {Value}\n"));
        Assert.Null(outside.System);
        Assert.Contains("[Trigger]", outside.Problem);

        var noName = Assert.Single(Uses($"[Trigger]\nsystem = Zz01\nAct_CallThorn = {Value}, zz_ship\n" +
                                        "Act_RelocateShip = zz_ship, x, y, z\n"));
        Assert.Equal("", noName.Trigger);
        Assert.Null(noName.Start);
    }

    /// <summary>The class reads each mission file once, also for two scripts of that file and for a second
    /// call.</summary>
    [Fact]
    public void EachMissionFileIsReadOnce()
    {
        using var ws = new TestWorkspace();
        ws.WriteBase(@"DATA\MISSIONS\MX01\mx01.ini",
            $"[Trigger]\nnickname = t1\nsystem = Zz01\nAct_CallThorn = {Value}\n" +
            "[Trigger]\nnickname = t2\nsystem = Zz02\nAct_CallThorn = missions\\mx01\\b.thn\n");
        var view = FileSystem.FromPath(ws.Base);
        var reads = new List<string>();
        var scenes = new SpaceScenes(path =>
        {
            reads.Add(path);
            return view.ReadAllBytes(path);
        }, ThnReferences.Scan(view), Facts);

        Assert.Equal("Zz01", Assert.Single(scenes.Of(Script)).System);
        Assert.Equal("Zz02", Assert.Single(scenes.Of(@"DATA\MISSIONS\MX01\b.thn")).System);
        Assert.Same(scenes.Of(Script), scenes.Of(Script.ToLowerInvariant()));
        Assert.Single(reads);
    }

    public void Dispose()
    {
        foreach (var ws in workspaces)
        {
            ws.Dispose();
        }
    }

    [Fact]
    public void AScriptWithoutALineHasNoUse()
    {
        Assert.Empty(Uses("[Trigger]\nnickname = t1\nsystem = Zz01\n"));
    }

    /// <summary>
    /// The start member gives the start pose of each kind of mission object by the rules of the space lines: a mission
    /// ship, a mission solar, a formation by its nickname, a ship of a formation, a system object and the player. The
    /// relocate and player rules need the trigger. A spawn line of the file wins over the position of the formation.
    /// </summary>
    [Fact]
    public void TheStartMemberGivesThePoseOfEachMissionObjectKind()
    {
        const string Mx01 = @"DATA\MISSIONS\MX01\mx01.ini";
        const string Mx02 = @"DATA\MISSIONS\MX02\mx02.ini";
        const string Formation = "[MsnFormation]\nnickname = zz_group\nposition = 7, 8, 9\nship = zz_pirate\n";
        var scenes = Scenes(
            (Mx01, "[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
                   "[MsnSolar]\nnickname = zz_buoy\nposition = 4, 5, 6\norientation = 0, 1, 0, 0\n" +
                   Formation + "[MsnShip]\nnickname = zz_pirate\n" +
                   "[Trigger]\nnickname = t1\nAct_RelocateShip = zz_escort, 10, 20, 30\n" +
                   "Act_SetInitialPlayerPos = 40, 50, 60, 1, 0, 0, 0\n"),
            (Mx02, Formation + "[Trigger]\nnickname = t2\nAct_SpawnFormation = zz_group, 11, 12, 13\n"));

        Assert.Equal(Start(1, 2, 3, SpaceStartRule.MissionObject, "zz_escort"), scenes.StartOf(Mx01, "zz_escort"));
        Assert.Equal(Start(10, 20, 30, SpaceStartRule.Relocate, "t1") with { Exact = true },
            scenes.StartOf(Mx01, "ZZ_ESCORT", trigger: "T1"));
        Assert.Equal(new SpaceStart(new SpacePose(new Vector3(4, 5, 6), new Quaternion(1, 0, 0, 0)),
            SpaceStartRule.MissionObject, "zz_buoy") { Exact = true }, scenes.StartOf(Mx01, "zz_buoy"));
        Assert.Equal(Start(7, 8, 9, SpaceStartRule.Formation, "zz_group"), scenes.StartOf(Mx01, "zz_group"));
        Assert.Equal(Start(7, 8, 9, SpaceStartRule.Formation, "zz_group"), scenes.StartOf(Mx01, "zz_pirate"));
        Assert.Equal(Start(11, 12, 13, SpaceStartRule.Spawn, "t2"), scenes.StartOf(Mx02, "zz_group"));
        Assert.Equal(Start(11, 12, 13, SpaceStartRule.Spawn, "t2"), scenes.StartOf(Mx02, "zz_pirate"));

        var ring = Facts.Objects["zz02_ring_1"];
        var atRing = new SpaceStart(new SpacePose(ring.Position, ring.Orientation), SpaceStartRule.SystemObject, ring.Nickname)
        {
            Exact = true,
        };
        Assert.Equal(atRing, scenes.StartOf(Mx01, "zz02_ring_1"));
        Assert.Equal(atRing, scenes.StartOf(Mx01, "zz02_ring_1", "Zz02"));
        Assert.Null(scenes.StartOf(Mx01, "zz02_ring_1", "Zz01"));

        Assert.Null(scenes.StartOf(Mx01, SpaceUse.Player));
        Assert.Equal(Start(40, 50, 60, SpaceStartRule.PlayerPosition, "t1"),
            scenes.StartOf(Mx01, SpaceUse.Player, trigger: "t1"));
        Assert.Null(scenes.StartOf(Mx01, "zz_nobody"));
        Assert.Null(scenes.StartOf(@"DATA\MISSIONS\MX09\mx09.ini", "zz_escort"));

        static SpaceStart Start(float x, float y, float z, SpaceStartRule rule, string source) =>
            new(new SpacePose(new Vector3(x, y, z), Quaternion.Identity), rule, source);
    }

    /// <summary>
    /// The start is exact for a line that relocates or spawns the main object in the play trigger or in a trigger that
    /// activates it, also a spawn without a position. An Act_MovePlayer line of that chain is exact for the player. A
    /// solar and a system object do not move, so they are exact too. A spawn in another trigger, a mission ship and the
    /// initial player position are not exact.
    /// </summary>
    [Fact]
    public void TheStartIsExactForALineOfThePlayChainAndForAnObjectThatDoesNotMove()
    {
        var scenes = Scenes((@"DATA\MISSIONS\MX01\mx01.ini", """
            [MsnShip]
            nickname = zz_escort
            position = 1, 2, 3
            [MsnFormation]
            nickname = zz_group
            position = 7, 8, 9
            ship = zz_pirate
            [MsnShip]
            nickname = zz_pirate
            [MsnShip]
            nickname = zz_far
            position = 4, 5, 6
            [MsnShip]
            nickname = zz_lone
            [MsnShip]
            nickname = zz_spawned
            position = 5, 5, 5
            [MsnSolar]
            nickname = zz_buoy
            position = 3, 3, 3
            [Trigger]
            nickname = t0
            Act_SpawnFormation = zz_group, 11, 12, 13
            Act_ActTrig = t1
            [Trigger]
            nickname = t1
            system = Zz02
            Act_RelocateShip = zz_escort, 4, 5, 6
            Act_SetInitialPlayerPos = 1, 1, 1, 1, 0, 0, 0
            Act_SpawnShip = zz_spawned, zz_orders
            Act_CallThorn = missions\mx01\a.thn, zz_escort
            Act_CallThorn = missions\mx01\b.thn, zz_pirate
            Act_CallThorn = missions\mx01\c.thn, zz_far
            Act_CallThorn = missions\mx01\d.thn, zz_lone
            Act_CallThorn = missions\mx01\e.thn
            Act_CallThorn = missions\mx01\f.thn, zz_spawned
            Act_CallThorn = missions\mx01\g.thn, zz_buoy
            Act_CallThorn = missions\mx01\h.thn, zz02_ring_1
            [Trigger]
            nickname = t2
            system = Zz02
            Act_MovePlayer = 5, 6, 7, 0
            Act_CallThorn = missions\mx01\i.thn
            [Trigger]
            nickname = t9
            Act_SpawnShip = zz_lone, zz_orders, 2, 2, 2
            """));

        var uses = new[] { "a", "b", "c", "d", "e", "f", "g", "h", "i" }
            .Select(s => Assert.Single(scenes.Of($@"DATA\MISSIONS\MX01\{s}.thn"))).ToList();

        Assert.Equal([SpaceStartRule.Relocate, SpaceStartRule.Spawn, SpaceStartRule.MissionObject, SpaceStartRule.Spawn,
            SpaceStartRule.PlayerPosition, SpaceStartRule.MissionObject, SpaceStartRule.MissionObject,
            SpaceStartRule.SystemObject, SpaceStartRule.PlayerPosition], uses.Select(u => u.StartRule!.Value));
        Assert.Equal([true, true, false, false, false, true, true, true, true], uses.Select(u => u.StartExact));
    }

    /// <summary>
    /// The game cannot find a formation as the main object of a line, so a line whose main object is the nickname of a
    /// formation gets no start, also when a trigger of its chain spawns the formation. The start member still gives the
    /// pose of that formation, because the point form of a <c>[MsnFormation]</c> names it. Without the trigger, the spawn
    /// is not exact.
    /// </summary>
    [Fact]
    public void AFormationNicknameIsNoMainObjectButTheStartMemberFindsIt()
    {
        const string Mx01 = @"DATA\MISSIONS\MX01\mx01.ini";
        var scenes = Scenes((Mx01, """
            [MsnFormation]
            nickname = zz_group
            position = 7, 8, 9
            ship = zz_pirate
            [MsnShip]
            nickname = zz_pirate
            [Trigger]
            nickname = t1
            system = Zz02
            Act_SpawnFormation = zz_group, 11, 12, 13
            Act_CallThorn = missions\mx01\a.thn, zz_group
            """));

        var use = Assert.Single(scenes.Of(@"DATA\MISSIONS\MX01\a.thn"));

        Assert.Equal(("zz_group", null, null), (use.MainObject, use.Start, use.StartRule));
        Assert.Equal(Start(11, 12, 13, SpaceStartRule.Spawn, "t1") with { Exact = true },
            scenes.StartOf(Mx01, "zz_group", trigger: "t1"));
        Assert.Equal(Start(11, 12, 13, SpaceStartRule.Spawn, "t1"), scenes.StartOf(Mx01, "zz_group"));

        static SpaceStart Start(float x, float y, float z, SpaceStartRule rule, string source) =>
            new(new SpacePose(new Vector3(x, y, z), Quaternion.Identity), rule, source);
    }

    internal const string MissionPath = @"DATA\MISSIONS\MX01\mx01.ini";
    internal const string UniversePath = @"DATA\UNIVERSE\universe.ini";

    /// <summary>A session on the small install of <see cref="Install"/>.</summary>
    private (TestWorkspace Workspace, EditSession Session) Session(string mission)
    {
        var ws = Install(mission);
        workspaces.Add(ws);
        return (ws, ws.Session("act"));
    }

    /// <summary>
    /// A small install: the systems Zz01 and Zz02, the base Zz02_01_Base in Zz02, the docking ring zz02_ring_1 of Zz02
    /// with a turn, and the mission file <see cref="MissionPath"/>. The profile "act" has the empty active mod "act".
    /// </summary>
    internal static TestWorkspace Install(string mission)
    {
        var ws = new TestWorkspace();
        ws.WriteBase(@"EXE\freelancer.ini", $"""
            [Freelancer]
            data path = ..\data

            {TestWorkspace.ResourcesSection}

            [Data]
            universe = universe\universe.ini
            """);
        ws.WriteBase(UniversePath, """
            [Base]
            nickname = Zz02_01_Base
            system = Zz02
            file = Universe\Systems\Zz02\Bases\zz02_01_base.ini
            [system]
            nickname = Zz01
            file = systems\Zz01\zz01.ini
            [system]
            nickname = Zz02
            file = systems\Zz02\zz02.ini
            """);
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\ZZ01\zz01.ini", "[Object]\nnickname = zz01_sun\npos = 0, 0, 0\n");
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\ZZ02\zz02.ini",
            "[Object]\nnickname = zz02_ring_1\npos = 100, 200, 300\nrotate = 0, 90, 0\n");
        ws.WriteBase(MissionPath, mission);
        ws.Mod("act", new Dictionary<string, string>());
        ws.WriteProfile("act");
        return ws;
    }

    /// <summary>
    /// The space lines of W give the same uses as the space lines of the files when the session has no edit, for each
    /// system rule and each start rule. The facts of W turn an object as the engine does. A mission file that the
    /// section reader does not have gives a problem.
    /// </summary>
    [Fact]
    public void TheSpaceLinesOfWGiveTheSameUsesAsTheSpaceLinesOfTheFiles()
    {
        var (ws, session) = Session(Group +
            "[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
            "[Trigger]\nnickname = t0\nCnd_BaseEnter = Zz02_01_Base\nAct_ActTrig = t1\n" +
            "[Trigger]\nnickname = t1\nAct_RelocateShip = zz_escort, 7, 8, 9\nAct_CallThorn = missions\\\\mx01\\\\a.thn, zz_escort\n" +
            "[Trigger]\nnickname = t2\nsystem = Zz01\nAct_SpawnFormation = zz_group, 10, 11, 12\n" +
            "Act_CallThorn = missions\\mx01\\b.thn, zz_wing\n" +
            "[Trigger]\nnickname = t3\nCnd_DistShip = inside, Player, zz02_ring_1, 3000\n" +
            "Act_CallThorn = missions\\mx01\\c.thn, zz02_ring_1\n" +
            "[Trigger]\nnickname = t4\nCnd_SpaceEnter = Zz01\nAct_SetInitialPlayerPos = 4, 5, 6, 1, 0, 0, 0\n" +
            "Act_CallThorn = missions\\mx01\\d.thn\n");
        var view = FileSystem.FromPath(ws.Base);
        var facts = SpaceFacts.From(session);
        var files = new SpaceScenes(view, ThnReferences.Scan(view), facts);
        string[] scripts = ["a", "b", "c", "d"];

        var uses = scripts.Select(s => session.SpaceScenes.Of($@"DATA\MISSIONS\MX01\{s}.thn")).ToList();

        Assert.All(scripts.Zip(uses), p => Assert.Equal(files.Of($@"DATA\MISSIONS\MX01\{p.First}.thn"), p.Second));
        var all = uses.Select(Assert.Single).ToList();
        Assert.Equal([SpaceSystemRule.ActivatingTrigger, SpaceSystemRule.TriggerKey, SpaceSystemRule.Condition,
            SpaceSystemRule.Condition], all.Select(u => u.SystemRule));
        Assert.Equal([SpaceStartRule.Relocate, SpaceStartRule.Spawn, SpaceStartRule.SystemObject,
            SpaceStartRule.PlayerPosition], all.Select(u => u.StartRule));
        Assert.Equal(["Zz02", "Zz01", "Zz02", "Zz01"], all.Select(u => u.System));
        var turn = MathHelper.MatrixFromEulerDegrees(new Vector3(0, 90, 0)).ExtractRotation();
        Assert.Equal(new SpacePose(new Vector3(100, 200, 300), turn), all[2].Start);
        Assert.Equal(["Zz01", "Zz02"], facts.Systems);
        Assert.Equal("Zz02", facts.SystemOfBase("zz02_01_base"));

        var missing = Assert.Single(new SpaceScenes(_ => (IReadOnlyList<LibreLancer.Data.Ini.Section>?)null, ThnReferences.Scan(view), facts).Of(Script));
        Assert.Equal($"The file {MissionPath} does not exist.", missing.Problem);
    }

    /// <summary>An unsaved <c>Act_CallThorn</c> line gives a space use at once, and its undo removes the use.</summary>
    [Fact]
    public void AnUnsavedSpaceLineCountsAndItsUndoRemovesIt()
    {
        var (_, session) = Session("[MsnShip]\nnickname = zz_escort\nposition = 1, 2, 3\n" +
                                   "[Trigger]\nnickname = t1\nsystem = Zz01\n");
        Assert.False(session.PlaysInSpace(Script));
        Assert.Empty(session.SpaceScenes.Of(Script));

        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(
            new SectionRef(MissionPath, new SectionIdentity("Trigger", "t1")), "Act_CallThorn",
            [@"missions\\mx01\\a.thn, zz_escort"])));

        Assert.True(session.PlaysInSpace(Script));
        Assert.True(session.PlaysOnlyInSpace(Script));
        var use = Assert.Single(session.SpaceScenes.Of(Script));
        Assert.Equal(("t1", "Zz01", SpaceSystemRule.TriggerKey, "zz_escort", SpaceStartRule.MissionObject),
            (use.Trigger, use.System, use.SystemRule, use.MainObject, use.StartRule));
        Assert.Equal(MissionPath, Assert.Single(session.CutsceneReferences.UsedBy(Script)).File);

        session.Undo();

        Assert.False(session.PlaysInSpace(Script));
        Assert.False(session.PlaysOnlyInSpace(Script));
        Assert.Empty(session.SpaceScenes.Of(Script));
    }

    /// <summary>
    /// A new system, a new base and an unsaved object of a new system file count at once: the conditions of the saved
    /// mission lines name them, and the facts of W have them. The undo removes them again (test H.1 item 6 of the space
    /// cutscene design).
    /// </summary>
    [Fact]
    public void ANewSystemANewBaseAndAnUnsavedObjectOfANewSystemFileCountAtOnce()
    {
        var (_, session) = Session(
            "[Trigger]\nnickname = t1\nCnd_SpaceEnter = Zz03\nAct_CallThorn = missions\\mx01\\a.thn, zz03_buoy\n" +
            "[Trigger]\nnickname = t2\nCnd_BaseEnter = Zz03_01_Base\nAct_CallThorn = missions\\mx01\\b.thn\n" +
            "[Trigger]\nnickname = t3\nCnd_DistShip = inside, Player, zz03_buoy, 3000\n" +
            "Act_CallThorn = missions\\mx01\\c.thn\n");
        string[] scripts = [@"DATA\MISSIONS\MX01\a.thn", @"DATA\MISSIONS\MX01\b.thn", @"DATA\MISSIONS\MX01\c.thn"];
        Assert.All(scripts, s => Assert.Null(Assert.Single(session.SpaceScenes.Of(s)).System));

        AddSystemZz03(session);

        var uses = scripts.Select(s => Assert.Single(session.SpaceScenes.Of(s))).ToList();
        Assert.All(uses, u => Assert.Equal(("Zz03", SpaceSystemRule.Condition), (u.System, u.SystemRule)));
        Assert.Equal(["the system Zz03", "the base Zz03_01_Base", "the object zz03_buoy"], uses.Select(u => u.SystemSource));
        var turn = MathHelper.MatrixFromEulerDegrees(new Vector3(90, 0, 0)).ExtractRotation();
        Assert.Equal(new SpaceStart(new SpacePose(new Vector3(5, 6, 7), turn), SpaceStartRule.SystemObject, "zz03_buoy"),
            new SpaceStart(uses[0].Start!, uses[0].StartRule!.Value, uses[0].StartSource!));
        var facts = SpaceFacts.From(session);
        Assert.Equal(["Zz01", "Zz02", "Zz03"], facts.Systems);
        Assert.Equal("Zz03", facts.SystemOfBase("Zz03_01_Base"));
        Assert.Equal(new SpaceObjectFact("zz03_buoy", "Zz03", new Vector3(5, 6, 7), turn), facts.Objects["ZZ03_BUOY"]);

        session.Undo();

        Assert.All(scripts, s => Assert.Null(Assert.Single(session.SpaceScenes.Of(s)).System));
        Assert.Equal(["Zz01", "Zz02"], SpaceFacts.From(session).Systems);
    }

    /// <summary>Adds the new system Zz03 with the buoy zz03_buoy and the base Zz03_01_Base to W, in one edit, without a
    /// save.</summary>
    internal static void AddSystemZz03(EditSession session)
    {
        const string file = @"DATA\MODS\act\SYSTEMS\Zz03\Zz03.ini";
        session.Execute(EditCommand.Group("New system",
        [
            EditCommand.NewFile(file,
                ContentPathsTests.Sections("[Object]\nnickname = zz03_buoy\npos = 5, 6, 7\nrotate = 90, 0, 0\n")),
            EditCommand.AddSection(UniversePath, "system",
                [ListWorkspace.Line("nickname", "Zz03"), ListWorkspace.Line("file", ContentPaths.UniverseValue(session, file)!)]),
            EditCommand.AddSection(UniversePath, "Base",
                [ListWorkspace.Line("nickname", "Zz03_01_Base"), ListWorkspace.Line("system", "Zz03")]),
        ]));
    }
}
