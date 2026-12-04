using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using LibreLancer;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.FieldBindingTests;

namespace OpenLancer.Tests;

/// <summary>
/// The schema of the nebula and asteroid field files (milestone C6, step 3). A file that a <c>[Nebula]</c> or an
/// <c>[Asteroids]</c> section names gets the sections of the engine class of its kind. The checks read each hole of an
/// <c>[Exclusion Zones]</c> section on its own, and the Inspector rows and <c>set_fields</c> edit the other sections.
/// </summary>
public sealed class VolumeSchemaTests
{
    private const string CloudPath = @"DATA\SOLAR\NEBULA\cloud.ini";
    private const string RocksPath = @"DATA\SOLAR\ASTEROIDS\rocks.ini";
    private const string NewCloudPath = @"DATA\MODS\act\SOLAR\NEBULA\li01_new_cloud.ini";

    /// <summary>A nebula file with three holes. The second hole names a zone that Li01 does not have.</summary>
    private const string Cloud = """
        [Fog]
        fog_enabled = 1
        near = 0
        distance = 1600
        color = 10, 7, 30
        [Exterior]
        bit_radius = 300
        bit_radius_random_variation = 0
        [Exclusion Zones]
        exclusion = Zone_cloud
        fog_far = 500
        zone_shell = solar\nebula\wall.3db
        exclusion = Zone_missing
        fog_far = 600
        exclusion = Zone_cloud
        fog_far = 700
        max_alpha = 0.5
        """;

    private static SectionRef Section(EditSession session, string path, string type) =>
        session.Sections(path).Single(s => s.Id.Type.Equals(type, System.StringComparison.OrdinalIgnoreCase));

    private static TestWorkspace Create(string? cloud = null, string? rocks = null)
    {
        var ws = NebulaFiles.Create();
        ws.WriteBase(CloudPath, cloud ?? Cloud);
        if (rocks != null)
            ws.WriteBase(RocksPath, rocks);
        return ws;
    }

    /// <summary>A nebula file gets the sections of the class Nebula, and a field file the sections of the class
    /// AsteroidField. A file that no section names, and a shape file, keep no schema.</summary>
    [Fact]
    public void AFileThatAVolumeSectionNamesHasTheSchemaOfItsKind()
    {
        using var ws = Create();
        var session = ws.Session("act");
        var fog = Section(session, CloudPath, "Fog");
        var field = Section(session, RocksPath, "Field");

        Assert.True(session.KnowsSchema(CloudPath));
        Assert.Equal(typeof(Color4), session.Schema(fog, "color")!.ClrType);
        Assert.True(session.KnowsSchema(RocksPath));
        Assert.Equal(typeof(int), session.Schema(field, "fill_dist")!.ClrType);
        // A field file has no [Fog], and a nebula file has no [Field].
        Assert.Empty(session.Schema(new SectionRef(RocksPath, fog.Id)));
        Assert.Empty(session.Schema(new SectionRef(CloudPath, field.Id)));
        // The decimal value of OL-0085 reads as a float.
        Assert.Equal(typeof(float), session.Schema(Section(session, CloudPath, "Exterior"), "bit_radius_random_variation")!
            .ClrType);

        Assert.False(session.KnowsSchema(@"DATA\SOLAR\ASTEROIDS\lost_cloud.ini"));
        Assert.Empty(session.Schema(Section(session, @"DATA\SOLAR\ASTEROIDS\lost_cloud.ini", "Fog")));
        Assert.False(session.KnowsSchema(@"DATA\SOLAR\NEBULA\cloud_shapes.ini"));
        Assert.Equal(["exclusion zones"], SchemaCatalog.All.Where(s => s.Schema.Delimiters.Count > 0)
            .Select(s => s.Section.ToLowerInvariant()).Distinct());
    }

    /// <summary>
    /// A new [Nebula] of W that names a new file of the mod gives that file its schema before the save. An undo of the
    /// [Nebula] takes the schema away, because no section names the file then.
    /// </summary>
    [Fact]
    public void ANewNebulaGivesANewFileOfTheModItsSchemaBeforeTheSave()
    {
        using var ws = Create();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewFile(NewCloudPath, ContentPathsTests.Sections("[Fog]\ncolor = 1, 2, 3\n")));
        Assert.False(session.KnowsSchema(NewCloudPath));

        session.Execute(EditCommand.AddSection(ListWorkspace.Li01Path, "Nebula",
        [
            ListWorkspace.Line("file", ContentPaths.DataValue(NewCloudPath)!), ListWorkspace.Line("zone", "Zone_cloud"),
        ]));

        Assert.True(session.KnowsSchema(NewCloudPath));
        var fog = Section(session, NewCloudPath, "Fog");
        Assert.Equal(typeof(Color4), session.Schema(fog, "color")!.ClrType);
        Assert.Null(Bind(session, fog, "color").ReadOnlyReason);
        session.Undo();
        Assert.False(session.KnowsSchema(NewCloudPath));
    }

    /// <summary>
    /// The engine does not read a [Lightning] section of a nebula file, which retail reads. Its schema has the types
    /// that the retail games read, so a valid section gives no problem, also not in the save gate. In a file of the mod,
    /// a value that the retail games cannot read is an error with its reason. The checks, the save gate and the
    /// Inspector row of the key give it (UI rules 2 and 11).
    /// </summary>
    [Fact]
    public void ALightningSectionHasTheTypesThatTheRetailGamesRead()
    {
        using var ws = Create(Cloud + "\n[Lightning]\nduration = 1\n");
        var session = ws.Session("act");
        var lightning = Section(session, CloudPath, "Lightning");

        Assert.True(session.KnowsSchema(CloudPath));
        Assert.Equal(["color", "duration", "gap", "size"], session.Schema(lightning).Select(k => k.Name).Order());
        Assert.Equal(typeof(float), session.Schema(lightning, "GAP")!.ClrType);
        Assert.Empty(session.Check(lightning));
        session.Execute(EditCommand.SetLinesFromText(Section(session, CloudPath, "Fog"), "distance", ["2000"]));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Message.Contains("Lightning"));

        session.Execute(EditCommand.NewFile(NewCloudPath, ContentPathsTests.Sections(Cloud + "\n[Lightning]\ngap = 1\n")));
        session.Execute(EditCommand.AddSection(ListWorkspace.Li01Path, "Nebula",
        [
            ListWorkspace.Line("file", ContentPaths.DataValue(NewCloudPath)!), ListWorkspace.Line("zone", "Zone_cloud"),
        ]));
        var own = Section(session, NewCloudPath, "Lightning");
        Assert.Null(Bind(session, own, "gap").ReadOnlyReason);
        session.Execute(EditCommand.SetLinesFromText(own, "gap", ["soon"]));
        var problem = Assert.Single(session.Check(own));
        Assert.Equal((DiagnosticSeverity.Error, "gap"), (problem.Severity, problem.Key));
        Assert.Contains(session.SaveProblems(), p => p.Target == own && p.Key == "gap");
        var binding = FieldBinding.Create(session, own, session.Get(own)!, "gap");
        Assert.Equal(typeof(float), binding.Key!.ClrType);
        Assert.NotNull(FieldEdit.Parse(binding.Key, "soon").Error);
        Assert.Null(FieldEdit.Parse(binding.Key, "2.5").Error);
        Assert.NotNull(FieldEdit.Parse(FieldBinding.Create(session, own, session.Get(own)!, "color").Key, "1, 2").Error);
    }

    /// <summary>The keys that the retail games do not read are not checked: the fog switch of a nebula, the four loot
    /// keys of the cube asteroids and the flags of [properties].</summary>
    [Fact]
    public void TheKeysThatRetailDoesNotReadAreNotChecked()
    {
        Assert.False(SchemaCatalog.Section(typeof(Nebula), "Fog")!.Key("fog_enabled")!.RetailReads);
        foreach (var key in new[]
                 {
                     "asteroid_loot_container", "asteroid_loot_commodity", "asteroid_loot_count", "asteroid_loot_difficulty",
                 })
            Assert.False(SchemaCatalog.Section(typeof(AsteroidField), "LootableZone")!.Key(key)!.RetailReads);
        Assert.True(SchemaCatalog.Section(typeof(AsteroidField), "LootableZone")!.Key("dynamic_loot_count")!.RetailReads);
        Assert.False(SchemaCatalog.Section(typeof(Nebula), "properties")!.Key("flag")!.RetailReads);
        Assert.False(SchemaCatalog.Section(typeof(AsteroidField), "properties")!.Key("flag")!.RetailReads);

        using var ws = Create(Cloud.Replace("fog_enabled = 1", "fog_enabled = on\nfog_enabled = 1"));
        var session = ws.Session("act");
        Assert.DoesNotContain(session.Check(Section(session, CloudPath, "Fog")), p => p.Key == "fog_enabled");
    }

    /// <summary>
    /// Each hole of an [Exclusion Zones] section is a run of its own. So three holes give no warning that a key has
    /// three lines. Two fog_far lines in one hole give a warning that names the hole, and a line before the first hole
    /// gives a warning, because the engine ignores it.
    /// </summary>
    [Fact]
    public void TheChecksReadEachHoleOnItsOwn()
    {
        using var ws = Create();
        var session = ws.Session("act");
        var holes = Section(session, CloudPath, "Exclusion Zones");
        Assert.Empty(session.Check(holes));

        var doubled = IniDocument.Parse("cloud.ini", Encoding.ASCII.GetBytes("""
            [Exclusion Zones]
            fog_far = 100
            exclusion = Zone_a
            fog_far = 200
            fog_far = 300
            exclusion = Zone_b
            fog_far = 400
            """)).Sections[0];
        var schema = SchemaCatalog.Section(typeof(Nebula), "Exclusion Zones")!;
        var problems = SectionChecks.Check(schema, doubled, holes, binary: false);

        Assert.Equal(["fog_far", "fog_far"], problems.Select(p => p.Key));
        Assert.All(problems, p => Assert.Equal(DiagnosticSeverity.Warning, p.Severity));
        Assert.Contains("the 'fog_far' line comes before the first 'exclude' or 'exclusion' line. The game ignores " +
                        "the line.", problems[0].Message);
        Assert.Contains("'fog_far' has 2 lines after 'exclusion = Zone_a'. The game reads only the last line.",
            problems[1].Message);
        // The holes keep the same runs.
        Assert.Equal([(1, 3)], ExclusionHoles.Runs(doubled, "zone_a"));
        Assert.Equal([(4, 2)], ExclusionHoles.Runs(doubled, "Zone_b"));
    }

    /// <summary>The list checks read the exclusion line of each hole, not only the last one. So the hole of the second
    /// run that names no zone gives its problem.</summary>
    [Fact]
    public void TheListChecksReadTheZoneOfEachHole()
    {
        using var ws = Create();
        var session = ws.Session("act");

        var problems = session.Lists.Problems(Section(session, CloudPath, "Exclusion Zones"));

        Assert.Equal(["Zone_missing"], problems.Where(p => p.Diagnostic.Key == "exclusion").Select(p => p.Value));
        Assert.Equal(1, problems.Single(p => p.Diagnostic.Key == "exclusion").Line);
    }

    /// <summary>
    /// In each hole, the engine reads only the last line of a key. So an earlier wall line of a hole that names a
    /// missing model gives no list problem. A missing model in the last wall line gives one. A line before the first
    /// exclusion line is in no hole, so the list checks do not read it.
    /// </summary>
    [Fact]
    public void TheListChecksReadOnlyTheLastLineOfAKeyInEachHole()
    {
        const string missing = @"zone_shell = solar\nebula\missing.3db";
        const string wall = @"zone_shell = solar\nebula\wall.3db";

        Assert.Empty(WallProblems(VolumeWorkspace.Cloud + $"\n{missing}\n{wall}\n"));
        Assert.Equal([@"solar\nebula\missing.3db"],
            WallProblems(VolumeWorkspace.Cloud + $"\n{wall}\n{missing}\n").Select(p => p.Value));
        Assert.Empty(WallProblems(VolumeWorkspace.Cloud.Replace("[Exclusion Zones]", $"[Exclusion Zones]\n{missing}")));
    }

    /// <summary>The list problems of the wall lines of the holes of a nebula file of Li01. The wall model
    /// <c>wall.3db</c> exists.</summary>
    private static List<ListProblem> WallProblems(string cloud)
    {
        using var ws = VolumeWorkspace.Create(cloud);
        ws.WriteBase(@"DATA\SOLAR\NEBULA\wall.3db", "model");
        var session = ws.Session("act");
        return session.Lists.Problems(VolumeWorkspace.File(VolumeWorkspace.CloudPath, "Exclusion Zones"))
            .Where(p => p.Diagnostic.Key == "zone_shell").ToList();
    }

    /// <summary>set_fields edits the keys of a file section, also a decimal value of OL-0085 and OL-0087. A key of
    /// the hole lines refuses, because the lines of a hole belong together.</summary>
    [Fact]
    public void SetFieldsEditsAFileSectionAndRefusesAHoleKey()
    {
        using var ws = Create(rocks: "[Field]\nfill_dist = 1250\n[DynamicAsteroids]\nasteroid = rock_a\ncount = 5\n");
        var session = ws.Session("act");
        var runner = FakeCommandHost.Runner(session);
        var exterior = Section(session, CloudPath, "Exterior");
        var moving = Section(session, RocksPath, "DynamicAsteroids");

        var fog = runner.Run(FieldCommands.SetFields(session, Section(session, CloudPath, "Fog"),
            Fields("""{ "color": [40, 50, 60], "distance": 2000 }""")));
        var variation = runner.Run(FieldCommands.SetFields(session, exterior,
            Fields("""{ "bit_radius_random_variation": 0.2 }""")));
        var velocity = runner.Run(FieldCommands.SetFields(session, moving, Fields("""{ "max_velocity": 0.2 }""")));

        Assert.Equal((EditStatus.Applied, EditStatus.Applied, EditStatus.Applied), (fog.Status, variation.Status, velocity.Status));
        Assert.Equal("40, 50, 60", FieldEdit.FormatLine(session.Get(Section(session, CloudPath, "Fog"))!.Lines("color")[0].Values));
        Assert.Equal("0.2", FieldEdit.FormatLine(session.Get(exterior)!.Lines("bit_radius_random_variation")[0].Values));
        Assert.Equal("0.2", FieldEdit.FormatLine(session.Get(moving)!.Lines("max_velocity")[0].Values));

        var hole = FieldCommands.SetFields(session, Section(session, CloudPath, "Exclusion Zones"),
            Fields("""{ "fog_far": 900 }"""));
        Assert.False(hole.CanRun);
        Assert.Equal(MissionErrors.FieldNotWritable, hole.Refusals[0].Rule);
        Assert.Equal("'fog_far': This key belongs to a group of lines that belong together. set_fields cannot change " +
                     "the group.", hole.Refusals[0].Message);
    }

    /// <summary>The Inspector keeps the rows of the hole lines read-only, because the lines of a hole belong together
    /// (owner decision of #30). The other rows of the file take edits.</summary>
    [Fact]
    public void TheInspectorRowsOfTheHolesStayReadOnly()
    {
        using var ws = Create();
        var session = ws.Session("act");
        var holes = Section(session, CloudPath, "Exclusion Zones");

        foreach (var key in new[] { "exclusion", "fog_far", "zone_shell", "max_alpha" })
            Assert.Equal("This key belongs to a group of lines that belong together. The Inspector cannot edit the group.",
                Bind(session, holes, key).ReadOnlyReason);
        Assert.Null(Bind(session, Section(session, CloudPath, "Exterior"), "bit_radius").ReadOnlyReason);
    }

    /// <summary>A lower nebula file with two [NebulaLight] sections keeps them read-only, because a patch cannot find
    /// one of them. set_fields gives the same reason.</summary>
    [Fact]
    public void TwoNebulaLightSectionsOfALowerFileStayPatchLocked()
    {
        using var ws = Create(Cloud + "\n[NebulaLight]\nambient = 1, 2, 3\n[NebulaLight]\nambient = 4, 5, 6\n");
        var session = ws.Session("act");
        var light = session.Sections(CloudPath).First(s => s.Id.Type == "NebulaLight");
        var view = session.Get(light)!;

        var plan = FieldCommands.SetFields(session, light, Fields("""{ "ambient": [7, 8, 9] }"""));

        Assert.NotNull(view.PatchLock);
        Assert.False(plan.CanRun);
        Assert.Equal((MissionErrors.ReadOnlySection, view.ReadOnlyReason), (plan.Refusals[0].Rule, plan.Refusals[0].Message));
        Assert.Equal(FieldBinding.PatchLockStart + view.PatchLock, FieldBinding.SectionLockText(session, light, view));
    }

    private static IReadOnlyList<KeyValuePair<string, JsonNode?>> Fields(string json) =>
        JsonNode.Parse(json)!.AsObject().ToList();
}
