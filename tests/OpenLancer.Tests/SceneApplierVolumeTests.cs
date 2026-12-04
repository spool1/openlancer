using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using LibreLancer.Resources;
using LibreLancer.World;
using LibreLancer.World.Components;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Runtime.Scene;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The scene of Li01 of <see cref="VolumeSceneWorkspace"/> without a GPU and without physics: the system that a load
/// of the data gives, a world, and an applier with a fake host. The applier gets the changes of the session.
/// </summary>
internal sealed class VolumeScene : IDisposable
{
    private readonly EditSession session;

    /// <param name="before">Changes W after the system loads and before the applier starts, as an unsaved edit before
    /// the system opens.</param>
    public VolumeScene(TestWorkspace ws, EditSession session, Action? before = null)
    {
        this.session = session;
        Items = VolumeSceneWorkspace.Items(ws);
        System = VolumeSceneWorkspace.System(session, Items);
        before?.Invoke();
        var resources = new ServerResourceManager(null, FileSystem.FromPath(ws.Base));
        World = new GameWorld(null, null, resources, null, initPhys: false) { DefaultObjectType = EquipmentType.Editor };
        World.LoadSystem(System, resources, null);
        Applier = new SceneApplier(session, Items, resources, System, World, new Dictionary<SystemObject, GameObject>(),
            Host);
        session.Changed += Applier.Note;
    }

    public GameItemDb Items { get; }

    public StarSystem System { get; }

    public GameWorld World { get; }

    public VolumeSceneHost Host { get; } = new();

    public SceneApplier Applier { get; }

    public Nebula Cloud => System.Nebulae.Single(n => n.Zone!.Nickname == "Zone_Ol01_cloud");

    public AsteroidField Field(string zone) => System.AsteroidFields.Single(f => f.Zone!.Nickname == zone);

    /// <summary>The world objects of the fields.</summary>
    public List<GameObject> FieldWorldObjects() =>
        World.Objects.Where(o => o.TryGetComponent<AsteroidFieldComponent>(out _)).ToList();

    /// <summary>The field of each world object of a field.</summary>
    public List<AsteroidField> FieldObjects() =>
        FieldWorldObjects().Select(o => o.GetComponent<AsteroidFieldComponent>()!.Field).ToList();

    public void Dispose()
    {
        session.Changed -= Applier.Note;
        World.Dispose();
    }
}

/// <summary>The host of a <see cref="VolumeScene"/>: it records each call. A test sets whether an edit is
/// open.</summary>
internal sealed class VolumeSceneHost : ISceneHost
{
    public bool CanLoadModels { get; set; } = true;

    public bool EditOpen { get; set; }

    public List<SceneEffect> IndexChanges { get; } = [];

    public List<Diagnostic> Problems { get; } = [];

    public int VolumeLoads { get; private set; }

    public void LightsChanged(StarSystem system)
    {
    }

    public void ZonesMoved()
    {
    }

    public void VolumesChanged(StarSystem system) => VolumeLoads++;

    public void StarspheresChanged(StarSystem system)
    {
    }

    public void IndexChanged(SceneEffect effects) => IndexChanges.Add(effects);

    public void ProblemFound(Diagnostic problem) => Problems.Add(problem);
}

/// <summary>
/// The live scene of the nebulae and the asteroid fields (content phase C7, step 2): an edit of a volume file, of a
/// shared file, of the file line or of a hole zone builds the volume again from W, also a new volume and an unsaved
/// edit before the system opens. Each run builds each volume once and reloads the renderer once. The scene item stays
/// the same object, so the selection and the Inspector stay on it. The data is invented. The engine logs a hole zone
/// that does not exist, so the class runs in the collection of the tests that capture the engine log.
/// </summary>
[Collection(nameof(EngineLogCollection))]
public sealed class SceneApplierVolumeTests
{
    private static readonly SectionRef CloudFog = new(VolumeSceneWorkspace.CloudPath, new SectionIdentity("Fog", null));

    private static readonly SectionRef CloudHoles =
        new(VolumeSceneWorkspace.CloudPath, new SectionIdentity("Exclusion Zones", null));

    private static readonly SectionRef RocksField =
        new(VolumeSceneWorkspace.RocksPath, new SectionIdentity("Field", null));

    [Fact]
    public void TheCatchUpWithoutEditsBuildsNoVolume()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);

        Assert.Equal(0, scene.Applier.CatchUp());

        Assert.False(scene.Applier.HasPending);
        Assert.Equal(0, scene.Host.VolumeLoads);
        Assert.Equal(VolumeSceneWorkspace.CloudNebula, scene.Applier.SectionOf(scene.Cloud));
        Assert.Empty(scene.Host.Problems);
    }

    /// <summary>An unsaved edit of a volume file before the system opens shows at the catch-up. The other volumes do not
    /// build again, so the fields keep their world objects.</summary>
    [Fact]
    public void TheCatchUpShowsAnUnsavedEditOfAVolumeFile()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session,
            () => session.Execute(EditCommand.SetLinesFromText(CloudFog, "color", ["200, 40, 10"])));
        var fieldObjects = scene.FieldWorldObjects();

        Assert.Equal(1, scene.Applier.CatchUp());

        Assert.Equal(200 / 255f, scene.Cloud.FogColor.R);
        Assert.Equal(1, scene.Host.VolumeLoads);
        Assert.Equal(fieldObjects, scene.FieldWorldObjects());
        Assert.False(scene.Applier.HasPending);
    }

    /// <summary>The catch-up builds a volume of the loaded data again only when its file has an unsaved edit. An undo
    /// back to the saved state and a save leave nothing to build, because the loaded data then has the state of
    /// W.</summary>
    [Fact]
    public void TheCatchUpBuildsAVolumeOnlyForAnUnsavedEditOfItsFile()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.SetLinesFromText(CloudFog, "color", ["200, 40, 10"]));
        Assert.True(session.HasUnsavedEdits(VolumeSceneWorkspace.CloudPath));
        Assert.False(session.HasUnsavedEdits(VolumeSceneWorkspace.RocksPath));
        session.Undo();
        Assert.False(session.HasUnsavedEdits(VolumeSceneWorkspace.CloudPath));
        using (var scene = new VolumeScene(ws, session))
        {
            Assert.Equal(0, scene.Applier.CatchUp());
            Assert.Equal(0, scene.Host.VolumeLoads);
        }

        session.Redo();
        Assert.True(session.HasUnsavedEdits(VolumeSceneWorkspace.CloudPath));
        Assert.True(session.Save().Saved);
        Assert.False(session.HasUnsavedEdits(VolumeSceneWorkspace.CloudPath));
        using (var scene = new VolumeScene(ws, session))
        {
            Assert.Equal(0, scene.Applier.CatchUp());
            Assert.Equal(200 / 255f, scene.Cloud.FogColor.R);
            Assert.Equal(0, scene.Host.VolumeLoads);
        }
    }

    /// <summary>An undo of a restore of unsaved edits lists no section, so the run catches up. W of the file then has
    /// the saved state again. The applier built the nebula from the restored state, so the catch-up builds it
    /// again.</summary>
    [Fact]
    public void AnUndoOfARestoreShowsTheSavedStateOfTheFileAgain()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var first = ws.Session("act");
        first.Execute(EditCommand.SetLinesFromText(CloudFog, "color", ["200, 40, 10"]));
        Assert.Empty(first.WriteRecovery());
        first.Dispose();
        var session = ws.Session("act");
        Assert.True(session.HasRecovery);
        using var scene = new VolumeScene(ws, session);
        Assert.Equal(0, scene.Applier.CatchUp());
        Assert.Equal(30 / 255f, scene.Cloud.FogColor.R);

        Assert.Empty(session.RestoreRecovery());
        scene.Applier.Run();
        Assert.Equal(200 / 255f, scene.Cloud.FogColor.R);
        Assert.Equal(1, scene.Host.VolumeLoads);

        session.Undo();
        Assert.False(session.HasUnsavedEdits(VolumeSceneWorkspace.CloudPath));
        scene.Applier.Run();
        Assert.Equal(30 / 255f, scene.Cloud.FogColor.R);
        Assert.Equal(2, scene.Host.VolumeLoads);

        session.Redo();
        scene.Applier.Run();
        Assert.Equal(200 / 255f, scene.Cloud.FogColor.R);
        Assert.Equal(3, scene.Host.VolumeLoads);
    }

    /// <summary>A change that lists no section, for example an edit of a graph file of the mod, makes the run catch up.
    /// A volume whose W source did not change after its last build does not build again, also when its file has an
    /// unsaved edit. So the renderer does not build the volumes again, and the fields keep their world objects. The
    /// render of an agent catches up at each call, and it builds nothing too.</summary>
    [Fact]
    public void AChangeWithoutSectionsBuildsNoVolumeAgain()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        session.Execute(EditCommand.SetLinesFromText(RocksField, "fill_dist", ["2500"]));
        scene.Applier.Run();
        Assert.Equal(1, scene.Host.VolumeLoads);
        var fieldObjects = scene.FieldWorldObjects();
        const string graph = @"graphs\DATA\MISSIONS\M02\m02.ini";

        session.Execute(MissionTestData.Raw(EditCommand.SetModFile(graph, "[Graph]")));
        scene.Applier.Run();
        session.Undo();
        scene.Applier.Run();
        Assert.Equal(0, scene.Applier.CatchUp());

        Assert.True(session.HasUnsavedEdits(VolumeSceneWorkspace.RocksPath));
        Assert.Equal(1, scene.Host.VolumeLoads);
        Assert.Equal(fieldObjects, scene.FieldWorldObjects());
        Assert.Equal(2500f, scene.Field("Zone_Ol01_rocks").FillDist);
        Assert.False(scene.Applier.HasPending);
    }

    /// <summary>A change of a section of the file builds the nebula again into the same object, so the selection keeps
    /// it. The renderer builds the volumes again once, and the index reads the items again.</summary>
    [Fact]
    public void AChangeOfAFileSectionBuildsTheNebulaAgainInTheSameObject()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        Assert.Equal(0, scene.Applier.CatchUp());
        var cloud = scene.Cloud;

        session.Execute(EditCommand.SetLinesFromText(CloudFog, "color", ["200, 40, 10"]));
        Assert.True(scene.Applier.HasPending);
        scene.Applier.Run();

        Assert.Same(cloud, scene.Cloud);
        Assert.Equal((200 / 255f, 40 / 255f, 10 / 255f), (cloud.FogColor.R, cloud.FogColor.G, cloud.FogColor.B));
        Assert.Equal(VolumeSceneWorkspace.CloudNebula, scene.Applier.SectionOf(cloud));
        Assert.Same(cloud, scene.Applier.ItemOf(VolumeSceneWorkspace.CloudNebula));
        Assert.Equal(1, scene.Host.VolumeLoads);
        Assert.True((Assert.Single(scene.Host.IndexChanges) & SceneEffect.Roles) != 0);

        session.Undo();
        scene.Applier.Run();
        Assert.Same(cloud, scene.Cloud);
        Assert.Equal(30 / 255f, cloud.FogColor.R);
        Assert.Equal(2, scene.Host.VolumeLoads);
    }

    /// <summary>A change of a shared file builds each user in the system again, in one run with one reload of the
    /// renderer. Each field keeps its scene item and gets one new world object, because the world object reads the
    /// asteroids when it starts.</summary>
    [Fact]
    public void AChangeOfASharedFileBuildsEachUserOnce()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var rocks = scene.Field("Zone_Ol01_rocks");
        var stones = scene.Field("Zone_Ol01_stones");
        var cloud = scene.Cloud;
        var cloudExterior = cloud.ExteriorCloudShapes;
        var oldObjects = scene.FieldWorldObjects();

        session.Execute(EditCommand.SetLinesFromText(RocksField, "fill_dist", ["2500"]));
        scene.Applier.Run();

        Assert.Equal((2500f, 2500f), (rocks.FillDist, stones.FillDist));
        Assert.Equal(1, scene.Host.VolumeLoads);
        Assert.Equal([rocks, stones], scene.FieldObjects().OrderBy(f => f.Zone!.Nickname == "Zone_Ol01_stones"));
        Assert.Equal(2, oldObjects.Count);
        Assert.Equal(2, scene.FieldWorldObjects().Count);
        Assert.Empty(scene.FieldWorldObjects().Intersect(oldObjects));
        // The nebula uses another file, so it keeps its values.
        Assert.Same(cloudExterior, cloud.ExteriorCloudShapes);
    }

    [Fact]
    public void AChangeOfTheFileLineBuildsTheNebulaFromTheOtherFile()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var cloud = scene.Cloud;

        session.Execute(EditCommand.SetLinesFromText(VolumeSceneWorkspace.CloudNebula, "file", [@"solar\nebula\ol01_mist.ini"]));
        scene.Applier.Run();

        Assert.Same(cloud, scene.Cloud);
        Assert.Equal(@"solar\nebula\ol01_mist.ini", cloud.SourceFile);
        Assert.Equal((120 / 255f, new Vector2(50, 800)), (cloud.FogColor.R, cloud.FogRange));
        Assert.Empty(cloud.ExclusionZones!);
        Assert.Equal(1, scene.Host.VolumeLoads);

        // A change of the new file builds the nebula again. A change of the old file does not.
        session.Execute(EditCommand.SetLinesFromText(CloudFog, "color", ["1, 2, 3"]));
        scene.Applier.Run();
        Assert.Equal(1, scene.Host.VolumeLoads);
        session.Execute(EditCommand.SetLinesFromText(new SectionRef(VolumeSceneWorkspace.MistPath,
            new SectionIdentity("Fog", null)), "distance", ["900"]));
        scene.Applier.Run();
        Assert.Equal(new Vector2(50, 900), cloud.FogRange);
        Assert.Equal(2, scene.Host.VolumeLoads);
    }

    /// <summary>A new hole zone and its hole lines in one step show the hole: the zones of a run apply before the
    /// volumes build. So the engine never logs the new zone as missing. An undo takes both away.</summary>
    [Fact]
    public void ANewZoneAndItsHoleLinesInOneStepShowTheHole()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var cloud = scene.Cloud;
        var holes = session.Get(CloudHoles)!.Entries.Select(e => new EntryView(e.Name, e.Values)).ToList();

        session.Execute(EditCommand.Group("Cut hole",
        [
            EditCommand.AddSection(ListWorkspace.Li01Path, "zone",
            [
                new("nickname", [new StringValue("Zone_Ol01_hole_d")]),
                new("pos", [new Int32Value(0), new Int32Value(0), new Int32Value(-1000)]),
                new("shape", [new StringValue("SPHERE")]),
                new("size", [new Int32Value(600)]),
            ]),
            EditCommand.DeleteSection(CloudHoles),
            EditCommand.AddSection(VolumeSceneWorkspace.CloudPath, "Exclusion Zones",
            [
                .. holes,
                new("exclusion", [new StringValue("Zone_Ol01_hole_d")]),
                new("fog_far", [new Int32Value(700)]),
            ]),
        ]));
        IReadOnlyList<string> log;
        using (var capture = EngineLogCapture.Start())
        {
            scene.Applier.Run();
            log = capture.Stop();
        }

        Assert.DoesNotContain(log, l => l.Contains("Zone_Ol01_hole_d", StringComparison.OrdinalIgnoreCase));
        var hole = cloud.ExclusionZones!.Last();
        Assert.Equal(4, cloud.ExclusionZones!.Count);
        Assert.Same(scene.System.ZoneDict["Zone_Ol01_hole_d"], hole.Zone);
        Assert.Contains(hole.Zone, scene.System.Zones);
        Assert.Equal(700, hole.FogFar);
        Assert.Equal(1, scene.Host.VolumeLoads);

        session.Undo();
        scene.Applier.Run();
        Assert.Equal(["Zone_Ol01_hole_a", "Zone_Ol01_hole_b", "Zone_Ol01_hole_c"],
            cloud.ExclusionZones!.Select(e => e.Zone!.Nickname));
        Assert.DoesNotContain(scene.System.Zones, z => z.Nickname == "Zone_Ol01_hole_d");
    }

    /// <summary>A hole line can name a zone that the system does not have yet. The engine then drops the hole. A later
    /// new zone with that nickname builds the nebula again without an edit of its file, so the hole shows.</summary>
    [Fact]
    public void ANewZoneShowsTheHoleThatALineOfTheFileNamesAlready()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var cloud = scene.Cloud;
        var holes = session.Get(CloudHoles)!.Entries.Select(e => new EntryView(e.Name, e.Values)).ToList();
        session.Execute(EditCommand.Group("Hole lines",
        [
            EditCommand.DeleteSection(CloudHoles),
            EditCommand.AddSection(VolumeSceneWorkspace.CloudPath, "Exclusion Zones",
                [.. holes, new("exclusion", [new StringValue("Zone_Ol01_hole_d")])]),
        ]));
        IReadOnlyList<string> log;
        using (var capture = EngineLogCapture.Start())
        {
            scene.Applier.Run();
            log = capture.Stop();
        }
        Assert.Contains(log, l => l.Contains("Zone_Ol01_hole_d", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(3, cloud.ExclusionZones!.Count);
        Assert.Equal(1, scene.Host.VolumeLoads);

        session.Execute(EditCommand.AddSection(ListWorkspace.Li01Path, "zone",
        [
            new("nickname", [new StringValue("Zone_Ol01_hole_d")]),
            new("pos", [new Int32Value(0), new Int32Value(0), new Int32Value(-1000)]),
            new("shape", [new StringValue("SPHERE")]),
            new("size", [new Int32Value(600)]),
        ]));
        scene.Applier.Run();

        Assert.Equal(4, cloud.ExclusionZones!.Count);
        Assert.Same(scene.System.ZoneDict["Zone_Ol01_hole_d"], cloud.ExclusionZones![3].Zone);
        Assert.Equal(2, scene.Host.VolumeLoads);
    }

    /// <summary>A delete of a hole zone takes the hole out of the volumes that name it. Its undo gives the same zone
    /// back, and the holes find it again.</summary>
    [Fact]
    public void ADeleteOfAHoleZoneTakesTheHoleOutAndItsUndoPutsItBack()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var holeA = scene.System.ZoneDict["Zone_Ol01_hole_a"];
        var rocks = scene.Field("Zone_Ol01_rocks");

        session.Execute(EditCommand.DeleteSection(VolumeSceneWorkspace.Li01("zone", "Zone_Ol01_hole_a")));
        scene.Applier.Run();
        Assert.DoesNotContain(scene.Cloud.ExclusionZones!, e => ReferenceEquals(e.Zone, holeA));
        Assert.DoesNotContain(rocks.ExclusionZones, e => ReferenceEquals(e.Zone, holeA));
        Assert.Equal(1, scene.Host.VolumeLoads);

        session.Undo();
        scene.Applier.Run();
        Assert.Same(holeA, scene.Cloud.ExclusionZones![0].Zone);
        Assert.Same(holeA, rocks.ExclusionZones[0].Zone);
    }

    /// <summary>A new nebula with a copy of the file builds from W at once and gets its section. Its undo removes it,
    /// and the redo gives the same item back.</summary>
    [Fact]
    public void ANewNebulaShowsAtOnceAndItsUndoRemovesIt()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var plan = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumeSceneWorkspace.CloudNebula,
            VolumeFileMode.Copy, "ol01_copy", new VolumeZone(Position: new Vector3(40000, 0, 0)));
        Assert.True(plan.Command != null, string.Join(" ", plan.Refusals.Select(r => r.Message)));

        session.Execute(plan.Command!);
        scene.Applier.Run();

        var added = Assert.Single(scene.System.Nebulae, n => n.Zone!.Nickname != "Zone_Ol01_cloud");
        var section = scene.Applier.SectionOf(added)!;
        Assert.Equal("Nebula", section.Id.Type);
        Assert.Equal(added.Zone!.Nickname, section.Id.Key);
        Assert.Same(scene.System.ZoneDict[added.Zone.Nickname], added.Zone);
        Assert.Equal(scene.Cloud.FogColor, added.FogColor);
        Assert.Empty(added.ExclusionZones!);
        Assert.Equal(1, scene.Host.VolumeLoads);
        Assert.Empty(scene.Applier.Problems(section));

        session.Undo();
        scene.Applier.Run();
        Assert.DoesNotContain(added, scene.System.Nebulae);
        Assert.Null(scene.Applier.SectionOf(added));
        Assert.Equal(2, scene.Host.VolumeLoads);

        session.Redo();
        scene.Applier.Run();
        Assert.Contains(added, scene.System.Nebulae);
        Assert.Equal(section, scene.Applier.SectionOf(added));
    }

    /// <summary>A new nebula whose file has a check error does not show, and the problem says that the Scene does not
    /// show it yet. A new volume has no last valid state. The fix of the line shows it.</summary>
    [Fact]
    public void ANewNebulaWithAnErrorWaitsForTheFix()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var plan = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumeSceneWorkspace.CloudNebula,
            VolumeFileMode.Copy, "ol01_copy", new VolumeZone(Position: new Vector3(40000, 0, 0)));
        session.Execute(plan.Command!);
        var fog = session.Sections(plan.NewFiles.Single()).Single(s => s.Id.Type == "Fog");

        session.Execute(EditCommand.SetLinesFromText(fog, "color", ["abc"]));
        scene.Applier.Run();

        Assert.Single(scene.System.Nebulae);
        var problem = Assert.Single(scene.Applier.Problems(plan.Volume!));
        Assert.Contains("The Scene does not show this new nebula yet. Correct the error of 'color' of [Fog]",
            problem.Message);
        Assert.DoesNotContain("last valid state", problem.Message);

        session.Undo();
        scene.Applier.Run();
        Assert.Equal(2, scene.System.Nebulae.Count);
        Assert.Empty(scene.Applier.Problems(plan.Volume!));
    }

    /// <summary>A new field gets its world object, and the undo removes it.</summary>
    [Fact]
    public void ANewFieldGetsItsWorldObject()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var plan = VolumePlans.Create(session, "Li01", VolumeKind.AsteroidField, VolumeSceneWorkspace.RocksField,
            VolumeFileMode.Copy, "ol01_rocks_copy", new VolumeZone(Position: new Vector3(-40000, 0, 0)));

        session.Execute(plan.Command!);
        scene.Applier.Run();

        Assert.Equal(3, scene.System.AsteroidFields.Count);
        var added = scene.System.AsteroidFields[2];
        Assert.Contains(added, scene.FieldObjects());
        Assert.Equal(3, scene.FieldObjects().Count);
        session.Undo();
        scene.Applier.Run();
        Assert.Equal(2, scene.FieldObjects().Count);
        Assert.DoesNotContain(added, scene.FieldObjects());
    }

    /// <summary>The build waits while a field edit or a drag is open, as the reload of a model does.</summary>
    [Fact]
    public void TheBuildWaitsWhileAnEditIsOpen()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();

        scene.Host.EditOpen = true;
        session.Execute(EditCommand.SetLinesFromText(CloudFog, "color", ["200, 40, 10"]));
        scene.Applier.Run();
        Assert.Equal(30 / 255f, scene.Cloud.FogColor.R);
        Assert.True(scene.Applier.HasPending);

        scene.Host.EditOpen = false;
        scene.Applier.Run();
        Assert.Equal(200 / 255f, scene.Cloud.FogColor.R);
        Assert.False(scene.Applier.HasPending);
        Assert.Equal(1, scene.Host.VolumeLoads);
    }

    /// <summary>A volume that does not build keeps its last state, and the problem names the key of its section. The
    /// fix of the line clears the problem.</summary>
    [Fact]
    public void AVolumeThatDoesNotBuildKeepsItsLastState()
    {
        using var ws = VolumeSceneWorkspace.Create();
        var session = ws.Session("act");
        using var scene = new VolumeScene(ws, session);
        scene.Applier.CatchUp();
        var cloud = scene.Cloud;
        var fog = cloud.FogColor;

        session.Execute(EditCommand.SetLinesFromText(VolumeSceneWorkspace.CloudNebula, "file", [@"solar\nebula\ol01_none.ini"]));
        scene.Applier.Run();

        Assert.Equal(fog, cloud.FogColor);
        Assert.Equal(@"solar\nebula\ol01_cloud.ini", cloud.SourceFile);
        var problem = Assert.Single(scene.Applier.Problems(VolumeSceneWorkspace.CloudNebula));
        Assert.Equal("file", problem.Key);
        Assert.Contains(problem, scene.Host.Problems);
        Assert.Equal(0, scene.Host.VolumeLoads);
        Assert.False(scene.Applier.WaitsForReload);

        session.Undo();
        scene.Applier.Run();
        Assert.Empty(scene.Applier.Problems(VolumeSceneWorkspace.CloudNebula));
    }
}
