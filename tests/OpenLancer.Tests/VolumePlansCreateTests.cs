using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The scene workspace with a template nebula and a template field in Li02 (content phase C6, step 5). The nebula zone
/// has the keys of a retail nebula zone. The nebula file has a plain hole and a hole of a trade lane zone. The field
/// file has a hole, the loot of the hole zone and the loot of the whole field.
/// </summary>
internal static class VolumePlanWorkspace
{
    public const string MistPath = @"DATA\SOLAR\NEBULA\Li02_mist.ini";
    public const string StonesPath = @"DATA\SOLAR\ASTEROIDS\Li02_stones.ini";

    public const string Li02Text = SceneWorkspace.Li02Text + """

        [zone]
        nickname = Zone_Li02_mist
        ids_name = 261001
        ids_info = 261002
        comment = Mist of Li02
        pos = 5000, 0, 0
        rotate = 0, 30, 0
        shape = ELLIPSOID
        size = 4000, 2000, 3000
        property_flags = 32800
        property_fog_color = 40, 50, 60
        edge_fraction = 0.2
        music = zone_music
        spacedust = Dust
        damage = 5
        encounter = area_scout, 5, 0.4
        faction = li_n_grp, 1
        density_restriction = 4, police
        visit = 128
        sort = 99.5
        [zone]
        nickname = Zone_Li02_mist_hole_01
        pos = 5100, 0, 0
        shape = SPHERE
        size = 500
        property_flags = 65568
        edge_fraction = 0.2
        music = zone_music
        visit = 128
        sort = 99.5
        [zone]
        nickname = Zone_Li02_lane
        pos = 4000, 0, 0
        shape = BOX
        size = 100, 100, 1000
        lane_id = 1
        [zone]
        nickname = Zone_Li02_stones
        pos = -5000, 0, 0
        shape = BOX
        size = 3000, 1000, 3000
        property_flags = 64
        [Nebula]
        file = solar\nebula\Li02_mist.ini
        zone = Zone_Li02_mist
        [Asteroids]
        file = solar\asteroids\Li02_stones.ini
        zone = Zone_Li02_stones
        """;

    public const string Mist = """
        [Fog]
        fog_enabled = 1
        near = 100
        distance = 1500
        color = 40, 50, 60
        [Exclusion Zones]
        exclusion = Zone_Li02_mist_hole_01
        fog_far = 800
        exclusion = Zone_Li02_lane
        fog_far = 900
        [Exterior]
        bit_radius = 300
        """;

    public const string Stones = """
        [Field]
        cube_size = 600
        fill_dist = 1200
        [Exclusion Zones]
        exclusion = Zone_Li02_mist_hole_01
        [LootableZone]
        zone = Zone_Li02_mist_hole_01
        dynamic_loot_count = 1, 2
        [LootableZone]
        dynamic_loot_count = 3, 4
        """;

    public static readonly SectionRef MistNebula = SceneWorkspace.Li02("Nebula", "Zone_Li02_mist");
    public static readonly SectionRef StonesField = SceneWorkspace.Li02("Asteroids", "Zone_Li02_stones");
    public static readonly SectionRef CloudNebula = SceneWorkspace.Li01("Nebula", "Zone_cloud");
    public static readonly SectionRef CloudField = SceneWorkspace.Li01("Asteroids", "Zone_cloud");

    /// <summary>The scene workspace with the template nebula and field in Li02.</summary>
    /// <param name="li01">The text of Li01, or null for the text of the scene workspace.</param>
    public static TestWorkspace Create(string? li01 = null)
    {
        var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li02Path, Li02Text);
        ws.WriteBase(MistPath, Mist);
        ws.WriteBase(StonesPath, Stones);
        if (li01 != null)
            ws.WriteBase(SceneWorkspace.Li01Path, li01);
        return ws;
    }

    /// <summary>The section types of a file in W, in order.</summary>
    public static List<string> Types(EditSession session, string path) =>
        session.WorkingSections(path)!.Select(s => s.Name).ToList();

    /// <summary>The lines of a section in W as "key = values".</summary>
    public static List<string> Lines(EditSession session, SectionRef section) =>
        session.Get(section)!.Entries.Select(e => $"{e.Name} = {FieldEdit.FormatLine(e.Values)}").ToList();

    /// <summary>The lines of the first section of a type of a file in W as "key = values".</summary>
    public static List<string> FileLines(EditSession session, string path, string type) =>
        session.WorkingSections(path)!.First(s => s.Name == type)
            .Select(e => $"{e.Name} = {FieldEdit.FormatLine(e.ToArray())}").ToList();
}

/// <summary>
/// <see cref="VolumePlans.Create"/> (content phase C6, step 5): a new nebula or asteroid field from a template. It has
/// a new zone or a zone of the system, and a copy of the file or the file of the template. One Undo takes it all
/// back.
/// </summary>
public sealed class VolumePlansCreateTests
{
    private const string NewMist = @"DATA\MODS\act\SOLAR\NEBULA\li01_li02_mist_1.ini";

    /// <summary>
    /// A copy makes a new zone with the keys of the template zone except the place, the texts, the comment, the encounters
    /// and the factions. It makes a new file with the sections of the template file and an empty [Exclusion Zones]. The
    /// [Nebula] goes at the end of the system file. A warning names the holes that the copy leaves out. One Undo takes the
    /// zone, the file and the section back.
    /// </summary>
    [Fact]
    public void ACopyMakesAZoneAFileAndASectionInOneUndoStep()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula, VolumeFileMode.Copy,
            null, new VolumeZone(Position: new Vector3(1000, 0, 2000)));
        session.Execute(plan.Command!);

        var zone = SceneWorkspace.Zone("Zone_Li01_nebula_1");
        var nebula = SceneWorkspace.Li01("Nebula", "Zone_Li01_nebula_1");
        Assert.Equal("Create nebula Zone_Li01_nebula_1", plan.Label);
        Assert.Equal([zone, nebula], plan.Adds);
        Assert.Equal((nebula, zone, NewMist), (plan.Volume, plan.Zone, plan.File));
        Assert.Equal([NewMist], plan.NewFiles);
        Assert.Equal(nebula, plan.SelectAfter);
        Assert.False(plan.NeedsConfirmation);
        Assert.Equal(
        [
            "nickname = Zone_Li01_nebula_1", "pos = 1000, 0, 2000", "shape = ELLIPSOID", "size = 4000, 2000, 3000",
            "property_flags = 32800", "property_fog_color = 40, 50, 60", "edge_fraction = 0.2", "music = zone_music",
            "spacedust = Dust", "damage = 5", "visit = 128", "sort = 99.5",
        ], VolumePlanWorkspace.Lines(session, zone));
        Assert.Equal([@"file = MODS\act\SOLAR\NEBULA\li01_li02_mist_1.ini", "zone = Zone_Li01_nebula_1"],
            VolumePlanWorkspace.Lines(session, nebula));
        Assert.Equal(["Fog", "Exclusion Zones", "Exterior"], VolumePlanWorkspace.Types(session, NewMist));
        Assert.Empty(VolumePlanWorkspace.FileLines(session, NewMist, "Exclusion Zones"));
        Assert.Equal(VolumePlanWorkspace.FileLines(session, VolumePlanWorkspace.MistPath, "Fog"),
            VolumePlanWorkspace.FileLines(session, NewMist, "Fog"));
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal("The new nebula starts without holes. The template has 2 holes, and each hole names a zone at the " +
                     "place of the template. Use scene_cut_hole to cut holes in the new item.", warning.Message);
        Assert.Equal(nebula, warning.Target);
        Assert.Equal([nebula], session.FieldFiles.UsersOf(NewMist));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);

        session.Undo();
        Assert.Null(session.Get(zone));
        Assert.Null(session.Get(nebula));
        Assert.Null(session.WorkingSections(NewMist));
        Assert.False(session.CanUndo);
    }

    /// <summary>A share names the file of the template, so the file then has two users. The plan makes no file and
    /// gives no warning about holes. The save writes only the new sections of Li01.</summary>
    [Fact]
    public void AShareNamesTheFileOfTheTemplate()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula, VolumeFileMode.Share,
            null, new VolumeZone(Position: new Vector3(0, 0, 9000)));
        session.Execute(plan.Command!);

        var nebula = SceneWorkspace.Li01("Nebula", "Zone_Li01_nebula_1");
        Assert.Equal(VolumePlanWorkspace.MistPath, plan.File, ignoreCase: true);
        Assert.Empty(plan.NewFiles);
        Assert.Empty(plan.Warnings);
        Assert.Equal([@"file = solar\nebula\Li02_mist.ini", "zone = Zone_Li01_nebula_1"],
            VolumePlanWorkspace.Lines(session, nebula));
        Assert.Equal([nebula, VolumePlanWorkspace.MistNebula], session.FieldFiles.UsersOf(VolumePlanWorkspace.MistPath));
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        var patch = ws.ReadModPatch(SceneWorkspace.Li01Path);
        Assert.Equal(2, patch.Split("ol.new = true").Length - 1);
        Assert.DoesNotContain("Zone_cloud", patch);
    }

    /// <summary>A field copy leaves out the holes and the loot of the hole zones, and keeps the loot of the whole field.
    /// A box zone works for a field.</summary>
    [Fact]
    public void AFieldCopyKeepsOnlyTheLootOfTheWholeField()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.Create(session, "Li01", VolumeKind.AsteroidField, VolumePlanWorkspace.StonesField,
            VolumeFileMode.Copy, null, new VolumeZone(Position: new Vector3(-100, 0, 0)));
        session.Execute(plan.Command!);

        const string path = @"DATA\MODS\act\SOLAR\ASTEROIDS\li01_li02_stones_1.ini";
        Assert.Equal(path, plan.File);
        Assert.Equal(["Field", "Exclusion Zones", "LootableZone"], VolumePlanWorkspace.Types(session, path));
        Assert.Equal(["dynamic_loot_count = 3, 4"], VolumePlanWorkspace.FileLines(session, path, "LootableZone"));
        Assert.Equal("shape = BOX", VolumePlanWorkspace.Lines(session, SceneWorkspace.Zone("Zone_Li01_field_1"))[2]);
        Assert.Equal(
        [
            "The new asteroid field starts without holes. The template has 1 hole, and each hole names a zone at the " +
            "place of the template. Use scene_cut_hole to cut holes in the new item.",
            "The new asteroid field keeps only the loot of the whole field. The template also has loot for 1 zone at the " +
            "place of the template.",
        ], plan.Warnings.Select(w => w.Message));
    }

    /// <summary>A map look replaces the look bits of the new zone and keeps the danger bit of the template zone. Another
    /// shape gets the size that holds the extent of the template zone. A rotation, a nickname, a name and an infocard
    /// go into the new zone, and the texts go into the text of the active mod.</summary>
    [Fact]
    public void TheRequestGivesTheLookTheShapeAndTheTextsOfTheNewZone()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");

        var plan = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula, VolumeFileMode.Share,
            null, new VolumeZone(Position: Vector3.Zero, Shape: ZoneShape.SPHERE, Rotation: new Vector3(0, 90, 0),
                Nickname: "Zone_Li01_blue", Name: "Blue Cloud", Info: "A cold cloud.\nIt hides ships."), "ice");
        session.Execute(plan.Command!);

        var lines = VolumePlanWorkspace.Lines(session, SceneWorkspace.Zone("Zone_Li01_blue"));
        Assert.Equal(["nickname = Zone_Li01_blue", "ids_name = $str:zone_li01_blue", "pos = 0, 0, 0", "rotate = 0, 90, 0",
            "shape = SPHERE", "size = 4000", "ids_info = $ifc:zone_li01_blue.info"], lines.Take(7));
        Assert.Contains("property_flags = 288", lines);
        Assert.Equal("Blue Cloud", session.Text(new StringPlaceholder(StringKind.String, "zone_li01_blue")));
        Assert.Contains("It hides ships.", session.Text(new StringPlaceholder(StringKind.Infocard, "zone_li01_blue.info")));
        Assert.Equal(SceneWorkspace.Li01("Nebula", "Zone_Li01_blue"), plan.Volume);
    }

    /// <summary>
    /// A new zone is not a hole, so it does not get the hole bits of the template zone. The nav map draws a zone with a
    /// hole bit black. The other bits stay, and a map look replaces the look bit. A template zone with only a hole bit
    /// gives a new zone without a <c>property_flags</c> line.
    /// </summary>
    [Theory]
    [InlineData(131136, null, "property_flags = 64")]
    [InlineData(196672, "debris", "property_flags = 128")]
    [InlineData(65536, null, null)]
    [InlineData(131072, "none", null)]
    public void ANewZoneDoesNotGetTheHoleBitsOfTheTemplateZone(int templateFlags, string? look, string? expected)
    {
        using var ws = VolumePlanWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li02Path,
            VolumePlanWorkspace.Li02Text.Replace("property_flags = 64", $"property_flags = {templateFlags}"));
        var session = ws.Session("act");
        Assert.Contains($"property_flags = {templateFlags}",
            VolumePlanWorkspace.Lines(session, SceneWorkspace.Li02("zone", "Zone_Li02_stones")));

        var plan = VolumePlans.Create(session, "Li01", VolumeKind.AsteroidField, VolumePlanWorkspace.StonesField,
            VolumeFileMode.Share, null, new VolumeZone(Position: Vector3.Zero), look);
        session.Execute(plan.Command!);

        var flags = VolumePlanWorkspace.Lines(session, SceneWorkspace.Zone("Zone_Li01_field_1"))
            .Where(l => l.StartsWith("property_flags")).ToList();
        List<string> want = expected == null ? [] : [expected];
        Assert.Equal(want, flags);
    }

    /// <summary>
    /// A new item in a zone of the system adds only its section. The zone gets the look and the name of the request.
    /// The zone shows in the changes. Without a look, a zone of the system keeps its bits.
    /// </summary>
    [Fact]
    public void ACreateInAZoneOfTheSystemAddsOnlyTheSection()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var hole = SceneWorkspace.Zone("Zone_hole");

        var plan = VolumePlans.Create(session, "Li01", VolumeKind.AsteroidField, VolumePlanWorkspace.CloudField,
            VolumeFileMode.Share, null, new VolumeZone(Existing: hole, Name: "Rock Hole"), "debris");
        session.Execute(plan.Command!);

        var field = SceneWorkspace.Li01("Asteroids", "Zone_hole");
        Assert.Equal([field], plan.Adds);
        Assert.Equal([hole], plan.Changes);
        Assert.Equal(hole, plan.Zone);
        Assert.Contains("property_flags = 128", VolumePlanWorkspace.Lines(session, hole));
        Assert.Equal("Rock Hole", session.Text(new StringPlaceholder(StringKind.String, "zone_hole")));
        Assert.Equal([@"file = solar\asteroids\rocks.ini", "zone = Zone_hole"], VolumePlanWorkspace.Lines(session, field));
        session.Undo();
        Assert.Null(session.Get(field));
        Assert.DoesNotContain(VolumePlanWorkspace.Lines(session, hole), l => l.StartsWith("property_flags"));

        var plain = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Share, null, new VolumeZone(Existing: hole));
        Assert.Empty(plain.Changes);
        Assert.Equal([SceneWorkspace.Li01("Nebula", "Zone_hole")], plain.Adds);
    }

    /// <summary>A file name of the request names the new file. A second file with the same name refuses, also in
    /// another letter case.</summary>
    [Fact]
    public void AFileNameOfTheRequestNamesTheFile()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        VolumePlan Copy(string name) => VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Copy, name, new VolumeZone(Position: Vector3.Zero));

        var first = Copy("my_cloud");
        session.Execute(first.Command!);
        var second = Copy("MY_CLOUD");

        Assert.Equal(@"DATA\MODS\act\SOLAR\NEBULA\my_cloud.ini", first.File);
        Assert.False(second.CanRun);
        Assert.Equal((MissionErrors.NameTaken, @"The active mod has a file DATA\MODS\act\SOLAR\NEBULA\MY_CLOUD.ini " +
                                               "already. Give another file name."),
            (second.Refusals[0].Rule, second.Refusals[0].Message));
        Assert.Equal(@"DATA\MODS\act\SOLAR\NEBULA\li01_li02_mist_1.ini",
            VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula, VolumeFileMode.Copy,
                null, new VolumeZone(Position: Vector3.Zero)).File);
    }

    /// <summary>Each refusal of the plan has its detail code and a plain reason. A refused plan has no command.</summary>
    [Fact]
    public void EachRefusalHasItsDetailAndItsReason()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        var at = new VolumeZone(Position: Vector3.Zero);
        (string? Rule, string Message) Refusal(VolumePlan plan)
        {
            Assert.False(plan.CanRun);
            Assert.Null(plan.Command);
            return (plan.Refusals[0].Rule, plan.Refusals[0].Message);
        }
        VolumePlan Nebula(SectionRef template, VolumeZone zone, VolumeFileMode mode = VolumeFileMode.Share,
            string? file = null, string system = "Li01") =>
            VolumePlans.Create(session, system, VolumeKind.Nebula, template, mode, file, zone);

        Assert.Equal((VolumePlans.NotAVolume, "The template Zone_hole is not a nebula or an asteroid field. Give the " +
                                              "[Nebula] or the [Asteroids] section of a system as the template."),
            Refusal(Nebula(SceneWorkspace.Zone("Zone_hole"), at)));
        Assert.Equal((VolumePlans.KindMismatch, "The template is the asteroid field of Zone_Li02_stones, but the new item " +
                                                "is a nebula. Give a template of the same kind."),
            Refusal(Nebula(VolumePlanWorkspace.StonesField, at)));
        Assert.Equal((VolumePlans.ZoneHolds, "The zone Zone_cloud already holds a nebula. A zone holds one nebula and one " +
                                             "asteroid field at most. Give another zone."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, new VolumeZone(Existing: SceneWorkspace.Zone("Zone_cloud")))));
        Assert.Equal((VolumePlans.ShapeNotAllowed, "A nebula takes a sphere or an ellipsoid zone. No retail nebula has " +
                                                   "another shape, and OpenLancer Play draws no cloud for it. Give a " +
                                                   "sphere or an ellipsoid."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, at with { Shape = ZoneShape.BOX })));
        Assert.Equal(VolumePlans.ShapeNotAllowed,
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, new VolumeZone(Existing: SceneWorkspace.Zone("Zone_ring")))).Rule);
        Assert.Equal((VolumePlans.ShapeNotAllowed, "An asteroid field takes a sphere, an ellipsoid, a box or a cylinder " +
                                                   "zone. No retail field has a ring zone. Give another shape."),
            Refusal(VolumePlans.Create(session, "Li01", VolumeKind.AsteroidField, VolumePlanWorkspace.StonesField,
                VolumeFileMode.Share, null, at with { Shape = ZoneShape.RING })));
        Assert.Equal((VolumePlans.NoFileName, "A file name works only when the new item gets a copy of the file of the " +
                                              "template. A shared file keeps its name. Give no file name, or copy the file."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, at, file: "x")));
        Assert.Equal((VolumePlans.SystemNoFile, "The system 'Xx99' has no file in the edit view."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, at, system: "Xx99")));
        Assert.Equal((VolumePlans.NeedsPosition, "Give the position of the new zone, or give a zone of the system."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, new VolumeZone())));
        Assert.Equal((MissionErrors.NameTaken, "The zone Zone_hole in Li01 has the nickname Zone_hole. Give the item " +
                                               "another nickname."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, at with { Nickname = "Zone_hole" })));
        Assert.Equal(MissionErrors.NameInvalid,
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, at with { Nickname = "Zone_" + new string('a', 60) })).Rule);
        Assert.Equal((MissionErrors.NameInvalid, "The file name 'my cloud' is not valid. Use 1 to 48 letters, digits or " +
                                                 "'_', without '.ini'."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, at, VolumeFileMode.Copy, "my cloud")));
        Assert.Equal((MissionErrors.FieldValue, "An ellipsoid zone takes 3 size values: the three half-widths. The " +
                                                "request gives 1. Give the three half-widths in meters."),
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, at with { Size = [100] })));
        Assert.Equal(MissionErrors.FieldValue, Refusal(Nebula(VolumePlanWorkspace.MistNebula, at with { Size = [0, 1, 1] })).Rule);
        Assert.Equal(MissionErrors.FieldValue,
            Refusal(VolumePlans.Create(session, "Li01", VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
                VolumeFileMode.Share, null, at, "sparkles")).Rule);
        Assert.Equal(MissionErrors.ItemNotFound,
            Refusal(Nebula(VolumePlanWorkspace.MistNebula, new VolumeZone(Existing: SceneWorkspace.Li02("zone", "Zone_li02")))).Rule);
        Assert.False(session.CanUndo);
    }

    /// <summary>A template whose zone or file is missing has nothing to copy, so the plan refuses.</summary>
    [Fact]
    public void ATemplateWithoutAFileOrAZoneRefuses()
    {
        using var ws = VolumePlanWorkspace.Create(SceneWorkspace.Li01Text +
                                              "\n[Nebula]\nfile = solar\\nebula\\gone.ini\nzone = Zone_hole\n" +
                                              "[Nebula]\nfile = solar\\nebula\\cloud.ini\nzone = Zone_gone\n");
        var session = ws.Session("act");

        var noFile = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, SceneWorkspace.Li01("Nebula", "Zone_hole"),
            VolumeFileMode.Share, null, new VolumeZone(Position: Vector3.Zero));
        var noZone = VolumePlans.Create(session, "Li01", VolumeKind.Nebula, SceneWorkspace.Li01("Nebula", "Zone_gone"),
            VolumeFileMode.Share, null, new VolumeZone(Position: Vector3.Zero));

        Assert.Equal((VolumePlans.TemplateIncomplete, "The nebula of Zone_hole names no file that exists, so it has no " +
                                                      "look to copy. Give another template."),
            (noFile.Refusals[0].Rule, noFile.Refusals[0].Message));
        Assert.Equal((VolumePlans.TemplateIncomplete, "The nebula of Zone_gone has no zone in its system file, so it has " +
                                                      "no zone to copy. Give another template, or give a zone of the system."),
            (noZone.Refusals[0].Rule, noZone.Refusals[0].Message));
    }

    /// <summary>The next new file of the same template takes the next number. A template of the same system loses the
    /// name of its system in the stem.</summary>
    [Fact]
    public void ANewFileNameTakesTheNextNumber()
    {
        using var ws = VolumePlanWorkspace.Create();
        var session = ws.Session("act");
        VolumePlan Copy(string system) => VolumePlans.Create(session, system, VolumeKind.Nebula, VolumePlanWorkspace.MistNebula,
            VolumeFileMode.Copy, null, new VolumeZone(Position: Vector3.Zero));

        session.Execute(Copy("Li01").Command!);

        Assert.Equal(@"DATA\MODS\act\SOLAR\NEBULA\li01_li02_mist_2.ini", Copy("Li01").File);
        Assert.Equal(@"DATA\MODS\act\SOLAR\NEBULA\li02_mist_1.ini", Copy("Li02").File);
    }
}
