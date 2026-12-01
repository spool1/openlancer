using System.Linq;
using System.Numerics;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// <see cref="VolumePlans.SetMapLook"/> (content phase C7, step 4): the nav map look and the nav map color of a zone,
/// also through its nebula or its field. The hole look sets the hole bits of the holes that name the zone. Each other
/// look removes the hole bits, because the nav map draws a zone with a hole bit black.
/// </summary>
public sealed class VolumeMapLookTests
{
    private static int FlagsOf(EditSession session, SectionRef zone) =>
        session.Get(zone)!.Lines("property_flags").LastOrDefault()?.Values[0].ToInt32() ?? 0;

    /// <summary>Each look of a zone that is no hole replaces the look bits and keeps the danger bit. The same look
    /// again changes nothing.</summary>
    [Fact]
    public void EachLookReplacesTheLookBitsAndKeepsTheOtherBits()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var zone = SceneWorkspace.Zone("Zone_plain");

        foreach (var look in MapLook.Names)
        {
            var plan = VolumePlans.SetMapLook(session, zone, look.ToUpperInvariant(), null);
            session.Execute(plan.Command!);
            Assert.Equal(look, MapLook.Of(FlagsOf(session, zone)));
            Assert.Equal(8, FlagsOf(session, zone) & 8);
        }
        var revision = session.Revision;
        session.Execute(VolumePlans.SetMapLook(session, zone, "none", null).Command!);

        Assert.Equal(revision, session.Revision);
        Assert.Equal("property_flags = 8", HoleWorkspace.Zone(session, "Zone_plain").Last());
    }

    /// <summary>
    /// The hole look sets the bit of each kind of file whose holes name the zone: a nebula hole, a field hole, or both.
    /// A zone that no hole names gets both bits. The hole look removes the texture bits and the nebula bit, and keeps
    /// the other bits.
    /// </summary>
    [Theory]
    [InlineData("Zone_ring", 65536)]
    [InlineData("Zone_fieldhole", 131072)]
    [InlineData("Zone_hole", 196608)]
    [InlineData("Zone_bare", 196608)]
    [InlineData("Zone_rock", 196608 | 8)]
    public void TheHoleLookSetsTheBitsOfTheHolesThatNameTheZone(string nickname, int flags)
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var zone = SceneWorkspace.Zone(nickname);

        var plan = VolumePlans.SetMapLook(session, zone, "hole", null);
        session.Execute(plan.Command!);

        Assert.Equal(flags, FlagsOf(session, zone));
        Assert.Equal(MapLook.Hole, MapLook.Of(flags));
        Assert.Equal([zone], plan.Changes);
        Assert.Equal((zone, zone), (plan.Zone, plan.SelectAfter));
        Assert.Equal($"Set the map look of {nickname}", plan.Label);
        Assert.False(plan.NeedsConfirmation);
    }

    /// <summary>The look none and each texture look remove both hole bits, so the nav map shows the look. A zone with
    /// no other bit loses its property_flags line.</summary>
    [Fact]
    public void AnotherLookRemovesTheHoleBits()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var mistHole = SceneWorkspace.Li02("zone", "Zone_Li02_mist_hole_01");
        session.Execute(VolumePlans.SetMapLook(session, SceneWorkspace.Zone("Zone_bare"), "hole", null).Command!);

        session.Execute(VolumePlans.SetMapLook(session, mistHole, "none", null).Command!);
        Assert.Equal(32, FlagsOf(session, mistHole));
        session.Execute(VolumePlans.SetMapLook(session, mistHole, "ice", null).Command!);
        Assert.Equal(32 | 0x100, FlagsOf(session, mistHole));
        session.Execute(VolumePlans.SetMapLook(session, SceneWorkspace.Zone("Zone_bare"), "none", null).Command!);

        Assert.DoesNotContain(HoleWorkspace.Zone(session, "Zone_bare"), l => l.StartsWith("property_flags"));
    }

    /// <summary>A nebula and a field give their zone. A color sets the nav map color with the nebula look, also when
    /// the zone has the look already. A color without the nebula look refuses.</summary>
    [Fact]
    public void AColorNeedsTheNebulaLookAndAVolumeGivesItsZone()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var cloud = SceneWorkspace.Zone("Zone_cloud");

        var ice = VolumePlans.SetMapLook(session, HoleWorkspace.CloudField, "ice", null);
        session.Execute(ice.Command!);
        var iceFlags = FlagsOf(session, cloud);
        var nebula = VolumePlans.SetMapLook(session, HoleWorkspace.CloudNebula, "nebula", new Vector3(1, 2, 3));
        session.Execute(nebula.Command!);
        var colorOnly = VolumePlans.SetMapLook(session, SceneWorkspace.Li02("zone", "Zone_Li02_mist"), null,
            new Vector3(70, 80, 90));
        session.Execute(colorOnly.Command!);
        var noNebula = VolumePlans.SetMapLook(session, SceneWorkspace.Zone("Zone_rock"), null, new Vector3(1, 1, 1));
        var hole = VolumePlans.SetMapLook(session, SceneWorkspace.Zone("Zone_plain"), "hole", new Vector3(1, 1, 1));

        Assert.Equal(cloud, ice.Zone);
        Assert.Equal(0x100, iceFlags);
        Assert.Contains("property_fog_color = 1, 2, 3", HoleWorkspace.Zone(session, "Zone_cloud"));
        Assert.Contains("property_flags = 32768", HoleWorkspace.Zone(session, "Zone_cloud"));
        var mist = VolumePlanWorkspace.Lines(session, SceneWorkspace.Li02("zone", "Zone_Li02_mist"));
        Assert.Contains("property_fog_color = 70, 80, 90", mist);
        Assert.Contains("property_flags = 32800", mist);
        const string colorText = "Only the nebula look uses a color. Set look to nebula, or remove color.";
        Assert.Equal((VolumePlans.ColorNeedsNebula, colorText), (noNebula.Refusals[0].Rule, noNebula.Refusals[0].Message));
        Assert.Equal(VolumePlans.ColorNeedsNebula, hole.Refusals[0].Rule);
        Assert.Equal(3, session.Revision);
    }

    /// <summary>A look that the nav map does not have, a request without a look and a color, and an object refuse. The
    /// create plan of a nebula does not take the hole look.</summary>
    [Fact]
    public void TheRefusalsHaveTheirTexts()
    {
        using var ws = HoleWorkspace.Create();
        var session = ws.Session("act");
        var zone = SceneWorkspace.Zone("Zone_plain");

        var gold = VolumePlans.SetMapLook(session, zone, "gold", null);
        var nothing = VolumePlans.SetMapLook(session, zone, null, null);
        var buoy = VolumePlans.SetMapLook(session, SceneWorkspace.Object("Li01_buoy"), "ice", null);
        var create = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Share, null, new VolumeZone(Position: Vector3.Zero), "hole");

        Assert.Equal((MissionErrors.FieldValue, "The nav map has no look 'gold'. Use one of: rock, debris, ice, lava, " +
                                                "nomad, crystal, mines, badlands, nebula, none, hole."),
            (gold.Refusals[0].Rule, gold.Refusals[0].Message));
        Assert.Equal((MissionErrors.ValueMissing, "Give a look, a color or both."),
            (nothing.Refusals[0].Rule, nothing.Refusals[0].Message));
        Assert.Equal((VolumePlans.NotAVolume, "Li01_buoy is not a zone, a nebula or an asteroid field. Give one of them."),
            (buoy.Refusals[0].Rule, buoy.Refusals[0].Message));
        Assert.Equal("The nav map has no look 'hole'. Use one of: rock, debris, ice, lava, nomad, crystal, mines, " +
                     "badlands, nebula, none.", create.Refusals[0].Message);
        Assert.False(session.CanUndo);
    }
}
