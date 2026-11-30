using System.Linq;
using System.Numerics;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// <see cref="VolumePlans.MakeUnique"/> (content phase C6, step 5): one nebula or field gets its own file in the active
/// mod. This is the Unity step "make the material unique". The other users keep the old file. One Undo takes it back.
/// </summary>
public sealed class VolumePlansUniqueTests
{
    /// <summary>Li02 shares the cloud file of Li01. The holes of the file name zones of Li01.</summary>
    internal static readonly string SharedLi02 = VolumePlanWorkspace.Li02Text +
                                                 "\n[Nebula]\nfile = solar\\nebula\\cloud.ini\nzone = Zone_li02\n";

    /// <summary>The cloud file with a hole of a zone of Li01 and a hole of a zone that no system has.</summary>
    internal const string CloudWithLostHole = """
        [Fog]
        fog_enabled = 1
        [Exclusion Zones]
        exclusion = Zone_hole
        fog_far = 100
        exclusion = Zone_lost
        fog_far = 300
        """;

    private static readonly SectionRef Li02Cloud = SceneWorkspace.Li02("Nebula", "Zone_li02");

    private static TestWorkspace Shared()
    {
        var ws = VolumePlanWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li02Path, SharedLi02);
        return ws;
    }

    /// <summary>
    /// A user of a file with owners in two systems gets a copy without the holes of the other system, and a warning
    /// names them. Its file line names the copy. The other users keep the old file. One Undo takes the copy and the line
    /// back.
    /// </summary>
    [Fact]
    public void AUserOfASharedFileGetsACopyWithoutTheHolesOfTheOtherSystem()
    {
        using var ws = Shared();
        var session = ws.Session("act");
        Assert.Equal(2, session.FieldFiles.UsersOf(SceneWorkspace.CloudPath).Count);

        var plan = VolumePlans.MakeUnique(session, Li02Cloud);
        session.Execute(plan.Command!);

        const string file = @"DATA\MODS\act\SOLAR\NEBULA\li02_cloud_1.ini";
        Assert.Equal("Give the nebula of Zone_li02 its own file", plan.Label);
        Assert.Equal((file, Li02Cloud), (plan.File, plan.Volume));
        Assert.Equal([file], plan.NewFiles);
        Assert.Equal([Li02Cloud], plan.Changes);
        Assert.False(plan.NeedsConfirmation);
        Assert.Equal(@"file = MODS\act\SOLAR\NEBULA\li02_cloud_1.ini", VolumePlanWorkspace.Lines(session, Li02Cloud)[0]);
        Assert.Empty(VolumePlanWorkspace.FileLines(session, file, "Exclusion Zones"));
        Assert.Equal(["Fog", "Exclusion Zones"], VolumePlanWorkspace.Types(session, file));
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal("The copy leaves out the holes Zone_hole, Zone_ring of the system Li01, because this system does not " +
                     "have these zones.", warning.Message);
        Assert.Equal([VolumePlanWorkspace.CloudNebula], session.FieldFiles.UsersOf(SceneWorkspace.CloudPath));
        Assert.Equal(7, VolumePlanWorkspace.FileLines(session, SceneWorkspace.CloudPath, "Exclusion Zones").Count);

        session.Undo();
        Assert.Null(session.WorkingSections(file));
        Assert.Equal(2, session.FieldFiles.UsersOf(SceneWorkspace.CloudPath).Count);
        Assert.False(session.CanUndo);
    }

    /// <summary>The user in the system of the holes keeps each hole, so the copy gives no warning.</summary>
    [Fact]
    public void TheUserInTheSystemOfTheHolesKeepsTheHoles()
    {
        using var ws = Shared();
        var session = ws.Session("act");

        var plan = VolumePlans.MakeUnique(session, VolumePlanWorkspace.CloudNebula, "my_cloud");
        session.Execute(plan.Command!);

        Assert.Equal(@"DATA\MODS\act\SOLAR\NEBULA\my_cloud.ini", plan.File);
        Assert.Empty(plan.Warnings);
        Assert.Equal(VolumePlanWorkspace.FileLines(session, SceneWorkspace.CloudPath, "Exclusion Zones"),
            VolumePlanWorkspace.FileLines(session, plan.File!, "Exclusion Zones"));
    }

    /// <summary>The copy keeps a hole whose zone no system has, so the checks still show it. Only the hole of the zone
    /// of the other system leaves the copy, and the warning names only that zone.</summary>
    [Fact]
    public void TheCopyKeepsAHoleWhoseZoneNoSystemHas()
    {
        using var ws = Shared();
        ws.WriteBase(SceneWorkspace.CloudPath, CloudWithLostHole);
        var session = ws.Session("act");

        var plan = VolumePlans.MakeUnique(session, Li02Cloud);
        session.Execute(plan.Command!);

        Assert.Equal(["exclusion = Zone_lost", "fog_far = 300"],
            VolumePlanWorkspace.FileLines(session, plan.File!, "Exclusion Zones"));
        Assert.Equal("The copy leaves out the holes Zone_hole of the system Li01, because this system does not have these " +
                     "zones.", Assert.Single(plan.Warnings).Message);
    }

    /// <summary>An own file of the active mod with two users is shared, so each user can get its own copy. After the
    /// copy, the old file has one user, and a second plan for that user gives no change.</summary>
    [Fact]
    public void AnOwnFileOfTwoItemsGivesACopy()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var first = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Copy, null, new VolumeZone(Position: Vector3.Zero));
        session.Execute(first.Command!);
        var second = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, first.Volume!, VolumeFileMode.Share, null,
            new VolumeZone(Position: new Vector3(0, 0, 9000)));
        session.Execute(second.Command!);
        Assert.Equal([first.Volume!, second.Volume!], session.FieldFiles.UsersOf(first.File!).OrderBy(u => u.Id.Key));

        var plan = VolumePlans.MakeUnique(session, second.Volume!);
        session.Execute(plan.Command!);

        Assert.Equal(@"DATA\MODS\act\SOLAR\NEBULA\li01_li02_mist_2.ini", plan.File);
        Assert.Equal([second.Volume!], session.FieldFiles.UsersOf(plan.File!));
        Assert.Equal([first.Volume!], session.FieldFiles.UsersOf(first.File!));
        Assert.Equal(MarketPlans.NoChange, VolumePlans.MakeUnique(session, first.Volume!).Refusals[0].Rule);
    }

    /// <summary>A lower file without other users also gets a copy, so a mod can stop patching a retail file. The loot
    /// of a zone of the system stays. The lower file does not change.</summary>
    [Fact]
    public void ALowerFileWithoutOtherUsersAlsoGetsACopy()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.MakeUnique(session, VolumePlanWorkspace.CloudField);
        session.Execute(plan.Command!);

        const string file = @"DATA\MODS\act\SOLAR\ASTEROIDS\li01_rocks_1.ini";
        Assert.Equal(file, plan.File);
        Assert.Equal(["Field", "Exclusion Zones", "LootableZone", "LootableZone"], VolumePlanWorkspace.Types(session, file));
        Assert.Equal(["zone = Zone_hole", "dynamic_loot_count = 1, 2"], VolumePlanWorkspace.FileLines(session, file, "LootableZone"));
        Assert.False(session.Get(session.Sections(SceneWorkspace.RocksPath)[0])!.IsChanged);
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>A file of the active mod that only the item uses gives no change, with a note. An item of a system that
    /// is not a nebula or a field refuses.</summary>
    [Fact]
    public void AnOwnFileWithoutOtherUsersGivesNoChange()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var create = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Copy, null, new VolumeZone(Position: Vector3.Zero));
        session.Execute(create.Command!);

        var plan = VolumePlans.MakeUnique(session, create.Volume!);
        var zone = VolumePlans.MakeUnique(session, SceneWorkspace.Zone("Zone_hole"));

        Assert.Equal((MarketPlans.NoChange, $"The file {create.File} is already a separate file of the active mod."),
            (plan.Refusals[0].Rule, plan.Refusals[0].Message));
        Assert.Equal(VolumePlans.NotAVolume, zone.Refusals[0].Rule);
        var taken = VolumePlans.MakeUnique(session, VolumePlanWorkspace.CloudNebula, "li01_li02_mist_1");
        Assert.Equal(MissionErrors.NameTaken, taken.Refusals[0].Rule);
    }
}

/// <summary>
/// <see cref="VolumePlans.DeleteFile"/> (content phase C6, step 5): the delete of a nebula or field file of the active
/// mod that no item uses. A file that an item uses, a lower file and a shape file refuse. One Undo gives the file back.
/// </summary>
public sealed class VolumeDeleteFileTests
{
    private const string Unused = @"DATA\MODS\act\SOLAR\NEBULA\unused.ini";

    [Fact]
    public void AnUnusedFileOfTheActiveModGoesAndOneUndoGivesItBack()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewFile(Unused, ContentPathsTests.Sections("[Fog]\nfog_enabled = 1\n")));
        Assert.True(session.Save().Saved);
        Assert.Contains(VolumeChecks.UnusedFiles(session), d => d.Source == Unused);

        var plan = VolumePlans.DeleteFile(session, Unused);
        session.Execute(plan.Command!);

        Assert.Equal("Delete file unused.ini", plan.Label);
        Assert.Equal([Unused], plan.RemovedFiles);
        Assert.Null(session.WorkingSections(Unused));
        Assert.Empty(VolumeChecks.UnusedFiles(session));
        session.Undo();
        Assert.NotNull(session.WorkingSections(Unused));
        session.Redo();
        Assert.True(session.Save().Saved);
        Assert.False(session.ActiveMod!.Files.ContainsKey(Unused));
    }

    [Fact]
    public void AUsedFileALowerFileAndAShapeFileRefuse()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var create = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Copy, null, new VolumeZone(Position: Vector3.Zero));
        session.Execute(create.Command!);
        const string shapes = @"DATA\MODS\act\SOLAR\NEBULA\my_shapes.ini";
        session.Execute(EditCommand.NewFile(shapes, ContentPathsTests.Sections("[Texture]\nfile = a.txm\n")));

        var used = VolumePlans.DeleteFile(session, create.File!);
        var lower = VolumePlans.DeleteFile(session, SceneWorkspace.CloudPath);
        var shape = VolumePlans.DeleteFile(session, shapes);

        Assert.Equal((VolumePlans.FileInUse, $"The file {create.File} is the file of the nebula of Zone_Li01_nebula_1. " +
                                             "Delete these items first, or give them another file."),
            (used.Refusals[0].Rule, used.Refusals[0].Message));
        Assert.Equal(create.Volume, used.Refusals[0].Target);
        Assert.Equal((VolumePlans.NotOwnFile, $"The file {SceneWorkspace.CloudPath} is not a nebula file or an asteroid " +
                                              "field file of the active mod. The editor deletes only the nebula and field " +
                                              "files that the active mod makes."),
            (lower.Refusals[0].Rule, lower.Refusals[0].Message));
        Assert.Equal(VolumePlans.NotOwnFile, shape.Refusals[0].Rule);
        Assert.All([used, lower, shape], p => Assert.Null(p.Command));
    }
}
