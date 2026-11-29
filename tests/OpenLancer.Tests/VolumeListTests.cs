using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The data lists of the nebula and asteroid field files (milestone C6, step 3): the shapes of the shape files of one
/// file (the scope panels), the shape files, the hole walls, and the nebula and field files of the folders of the mods.
/// </summary>
public sealed class VolumeListTests
{
    private const string CloudPath = @"DATA\SOLAR\NEBULA\cloud.ini";
    private const string ShapesPath = @"DATA\SOLAR\NEBULA\cloud_shapes.ini";
    private const string OtherShapesPath = @"DATA\SOLAR\NEBULA\other_shapes.ini";

    /// <summary>The nebula file names its shape file. The shape file has two textures: two shapes with a size, and one
    /// shape that uses a whole texture.</summary>
    private const string Cloud = """
        [TexturePanels]
        file = solar\nebula\cloud_shapes.ini
        [Fog]
        color = 10, 7, 30
        [Exterior]
        shape = puff1
        shape = puff_lost
        shape_weights = 1, 1
        [Clouds]
        puff_shape = ring1
        """;

    private const string Shapes = """
        [Texture]
        file = solar\nebula\cloud.txm
        texture_name = puffs
        shape_name = puff1
        dim = 0, 0, 0.5, 0.5
        shape_name = puff2
        dim = 0.5, 0, 0.5, 0.5
        texture_name = rings
        tex_shape = ring1
        """;

    private static TestWorkspace Create()
    {
        var ws = NebulaFiles.Create();
        ws.WriteBase(CloudPath, Cloud);
        ws.WriteBase(ShapesPath, Shapes);
        ws.WriteBase(OtherShapesPath, "[Texture]\nfile = solar\\nebula\\other.txm\ntexture_name = other\ntex_shape = other1\n");
        return ws;
    }

    private static SectionRef Section(EditSession session, string type) =>
        session.Sections(CloudPath).Single(s => s.Id.Type == type);

    /// <summary>
    /// The list texture_shape of a file holds the shapes of the shape files that its [TexturePanels] file lines name,
    /// each with the texture before it. A shape of the lower layer outside the list gives a warning, and a shape of the
    /// active mod outside the list gives an error. A file without [TexturePanels] has no such list.
    /// </summary>
    [Fact]
    public void TheShapesOfAFileComeFromItsShapeFiles()
    {
        using var ws = Create();
        var session = ws.Session("act");
        var shapes = session.Lists.PanelsList("texture_shape", CloudPath)!;

        Assert.Equal(["puff1", "puff2", "ring1"], shapes.Entries.Select(e => e.Value));
        Assert.Equal(["texture_name = puffs", "texture_name = puffs", "texture_name = rings"],
            shapes.Entries.Select(e => e.Detail));
        Assert.True(shapes.Closed);
        Assert.Null(session.Lists.PanelsList("texture_shape", @"DATA\SOLAR\ASTEROIDS\rocks.ini"));
        Assert.Null(session.Lists.PanelsList("nebula_file", CloudPath));

        var exterior = session.Lists.Problems(Section(session, "Exterior"));
        var lost = Assert.Single(exterior);
        Assert.Equal(("shape", "puff_lost", DiagnosticSeverity.Warning), (lost.Diagnostic.Key, lost.Value, lost.Diagnostic.Severity));
        Assert.Empty(session.Lists.Problems(Section(session, "Clouds")));

        session.Execute(EditCommand.SetLinesFromText(Section(session, "Clouds"), "puff_shape", ["ring_lost"]));
        var error = Assert.Single(session.Lists.Problems(Section(session, "Clouds")));
        Assert.Equal((ListProblemKind.Missing, DiagnosticSeverity.Error), (error.Kind, error.Diagnostic.Severity));
        Assert.Contains("no texture shape has the name 'ring_lost'", error.Diagnostic.Message);
    }

    private const string RockShapesPath = @"DATA\SOLAR\NEBULA\rock_shapes.ini";

    /// <summary>A shape file with [Shape] sections. Each [Shape] takes the texture of the [Texture] before it, which
    /// names it with a name line. The last [Texture] gives a shape with a shape_name line.</summary>
    private const string RockShapes = """
        [Texture]
        file = solar\nebula\rock.txm
        name = rock_sheet
        [Shape]
        x = 0
        y = 0
        w = 64
        h = 64
        name = rock_a
        [Shape]
        name = rock_b
        x = 64
        y = 0
        w = 64
        h = 64
        [Texture]
        file = solar\nebula\rock.txm
        texture_name = rock_wide
        shape_name = rock_c
        """;

    /// <summary>
    /// The name line of each [Shape] of a shape file gives a shape, as the game reads the file. Its detail is the name
    /// line of the [Texture] before it. So a line of the lower layer that names such a shape gives no warning, and a
    /// line of the active mod that names one gives no error.
    /// </summary>
    [Fact]
    public void TheShapeSectionsOfAShapeFileGiveShapes()
    {
        using var ws = NebulaFiles.Create();
        ws.WriteBase(CloudPath, """
            [TexturePanels]
            file = solar\nebula\rock_shapes.ini
            [Exterior]
            shape = rock_a
            [Clouds]
            puff_shape = rock_c
            """);
        ws.WriteBase(RockShapesPath, RockShapes);
        var session = ws.Session("act");
        var shapes = session.Lists.PanelsList("texture_shape", CloudPath)!;

        Assert.Equal(["rock_c", "rock_a", "rock_b"], shapes.Entries.Select(e => e.Value));
        Assert.Equal(["texture_name = rock_wide", "name = rock_sheet", "name = rock_sheet"],
            shapes.Entries.Select(e => e.Detail));
        Assert.Empty(session.Lists.Problems(Section(session, "Exterior")));
        Assert.Empty(session.Lists.Problems(Section(session, "Clouds")));

        session.Execute(EditCommand.SetLinesFromText(Section(session, "Exterior"), "shape", ["rock_b"]));

        Assert.Empty(session.Lists.Problems(Section(session, "Exterior")));
        Assert.Single(session.Lists.ReferencesTo("texture_shape", "rock_b", RockShapesPath));
        Assert.Empty(session.Lists.ReferencesTo("texture_shape", "rock_a", RockShapesPath));
    }

    /// <summary>
    /// A change of the [TexturePanels] file line changes the list of the file and the reverse index at once. The index
    /// builds the references of the shape keys again, also of the sections that the edit did not change.
    /// </summary>
    [Fact]
    public void TheShapesFollowAChangeOfThePanelsLine()
    {
        using var ws = Create();
        var session = ws.Session("act");
        var shapes = session.Lists.ScopeOf(session.Lists.Rules(Section(session, "Exterior"), "shape")[0], CloudPath, null,
            out var scope) ? scope : null;
        Assert.Equal(ShapesPath, shapes, ignoreCase: true);
        Assert.Single(session.Lists.ReferencesTo("texture_shape", "puff1", ShapesPath));

        session.Execute(EditCommand.SetLinesFromText(Section(session, "TexturePanels"), "file",
            [@"solar\nebula\cloud_shapes.ini", @"solar\nebula\other_shapes.ini"]));

        Assert.Equal(["puff1", "puff2", "ring1", "other1"],
            session.Lists.PanelsList("texture_shape", CloudPath)!.Entries.Select(e => e.Value));
        Assert.Single(session.Lists.ReferencesTo("texture_shape", "puff1", OtherShapesPath));

        session.Execute(EditCommand.SetLinesFromText(Section(session, "TexturePanels"), "file",
            [@"solar\nebula\other_shapes.ini"]));
        Assert.Empty(session.Lists.ReferencesTo("texture_shape", "puff1", ShapesPath));
        Assert.Single(session.Lists.ReferencesTo("texture_shape", "puff1", OtherShapesPath));
        Assert.Contains(session.Lists.Problems(Section(session, "Exterior")), p => p.Value == "puff1");
        session.Undo();
        Assert.Single(session.Lists.ReferencesTo("texture_shape", "puff1", ShapesPath));
    }

    /// <summary>
    /// The lists of the nebula and field files also hold the files of the volume folders below the folder of each mod:
    /// a whole file of a lower mod, and a new file of the active mod before its save. A file of another folder of a mod
    /// is not in the list.
    /// </summary>
    [Fact]
    public void TheVolumeFileListsHoldTheFilesOfTheModFolders()
    {
        using var ws = NebulaFiles.Create(lowerFiles: new()
        {
            [@"files\DATA\MODS\lower\SOLAR\NEBULA\low_cloud.ini"] = "[Fog]\nfog_enabled = 1\n",
            [@"files\DATA\MODS\lower\SOLAR\low_far.ini"] = "[Fog]\nfog_enabled = 1\n",
            [@"files\DATA\MODS\lower\SOLAR\ASTEROIDS\low_rocks.ini"] = "[Field]\nfill_dist = 1000\n",
        });
        var session = ws.Session("act");
        string[] Values(string list) => session.Lists.List(list)!.Entries.Select(e => e.Value).ToArray();

        // The files take the order of one find of the data folder, so the folder MODS comes before SOLAR.
        Assert.Equal([@"MODS\lower\SOLAR\NEBULA\low_cloud.ini", @"SOLAR\NEBULA\cloud.ini"], Values("nebula_file"));
        Assert.Equal([@"MODS\lower\SOLAR\ASTEROIDS\low_rocks.ini", @"SOLAR\ASTEROIDS\rocks.ini"], Values("asteroid_file"));
        Assert.Equal(("low_cloud", ValueOrigin.LowerMod),
            (session.Lists.List("nebula_file")!.Entries[0].Name, session.Lists.List("nebula_file")!.Entries[0].Origin));

        session.Execute(EditCommand.NewFile(@"DATA\MODS\act\SOLAR\NEBULA\new_cloud.ini",
            ContentPathsTests.Sections("[Fog]\nfog_enabled = 1\n")));
        session.Execute(EditCommand.NewFile(@"DATA\MODS\act\SOLAR\new_far.ini",
            ContentPathsTests.Sections("[Fog]\nfog_enabled = 1\n")));

        Assert.Equal([@"MODS\act\SOLAR\NEBULA\new_cloud.ini", @"MODS\lower\SOLAR\NEBULA\low_cloud.ini",
            @"SOLAR\NEBULA\cloud.ini"], Values("nebula_file"));
        Assert.True(session.Lists.List("nebula_file")!.Find(@"mods\act\solar\nebula\NEW_CLOUD.ini")!.Unsaved);
        session.Undo();
        session.Undo();
        Assert.Equal([@"MODS\lower\SOLAR\NEBULA\low_cloud.ini", @"SOLAR\NEBULA\cloud.ini"], Values("nebula_file"));
    }

    /// <summary>The shape files are the INI files below SOLAR with only [Texture] and [Shape] sections. The hole walls
    /// are the models of the nebula folder, the retail walls first.</summary>
    [Fact]
    public void TheShapeFilesAndTheWallsHaveTheirFiles()
    {
        using var ws = Create();
        ws.WriteBase(@"DATA\SOLAR\NEBULA\mixed.ini", "[Texture]\nfile = a.txm\n[Fog]\ncolor = 1, 2, 3\n");
        ws.WriteBase(@"DATA\SOLAR\NEBULA\a_wall.3db", "model");
        ws.WriteBase(@"DATA\SOLAR\NEBULA\walker_exclusion.3db", "model");
        ws.WriteBase(@"DATA\SOLAR\NEBULA\generic_exclusion.3db", "model");
        var session = ws.Session("act");

        Assert.Equal([@"SOLAR\NEBULA\cloud_shapes.ini", @"SOLAR\NEBULA\other_shapes.ini"],
            session.Lists.List("texture_panel_file")!.Entries.Select(e => e.Value));
        Assert.Equal([@"SOLAR\NEBULA\generic_exclusion.3db", @"SOLAR\NEBULA\walker_exclusion.3db", @"SOLAR\NEBULA\a_wall.3db"],
            session.Lists.List("zone_shell")!.Entries.Select(e => e.Value));
        // The [TexturePanels] line of the nebula names a listed shape file.
        Assert.Empty(session.Lists.Problems(Section(session, "TexturePanels")));
    }

    /// <summary>
    /// get_item and set_fields take a section of a nebula file with its sec: reference. A shape outside the list of the
    /// file gives its new problem. A key of a hole refuses, because the lines of a hole belong together.
    /// </summary>
    [Fact]
    public void TheAgentToolsReadAndEditASectionOfANebulaFile()
    {
        using var ws = Create();
        ws.WriteBase(CloudPath, Cloud + "\n[Exclusion Zones]\nexclusion = Zone_cloud\nfog_far = 500\n");
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        var exterior = Json(ItemRefs.Canonical(session, Section(session, "Exterior")));
        var holes = Json(ItemRefs.Canonical(session, Section(session, "Exclusion Zones")));

        var item = Ok(host, "get_item", $$"""{ "ref": {{exterior}} }""");
        var set = Ok(host, "set_fields", $$"""{ "ref": {{exterior}}, "fields": { "fill_shape": "no_shape" } }""");
        var hole = Error(host, "set_fields", $$"""{ "ref": {{holes}}, "fields": { "fog_far": 900 } }""");

        Assert.Equal("Exterior", (string?)item["section"]!["type"]);
        Assert.Null(item["section"]!["read_only_reason"]);
        Assert.Equal("applied", (string?)set["status"]);
        var problem = Assert.Single(set["new_problems"]!.AsArray())!;
        Assert.Contains("no texture shape has the name 'no_shape'", (string?)problem["message"]);
        Assert.Equal(("refused", MissionErrors.FieldNotWritable), (hole.Code, hole.Detail));
    }

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    /// <summary>
    /// list_values gives the shapes of one nebula or field file with the argument file. The list texture_shape without
    /// the argument, and another list with it, give invalid_argument. A file that the edit view does not have gives
    /// not_found. The catalog of the lists marks the list of one file.
    /// </summary>
    [Fact]
    public void ListValuesGivesTheShapesOfOneFile()
    {
        using var ws = Create();
        var host = new TestAgentHost(ws.Session("act"));
        string[] Values(JsonObject page) => page["rows"]!.AsArray().Select(r => (string)r!["value"]!).ToArray();

        var shapes = Ok(host, "list_values", """{ "list": "texture_shape", "file": "DATA\\SOLAR\\NEBULA\\cloud.ini" }""");
        var filtered = Ok(host, "list_values", """{ "list": "texture_shape", "file": "data/solar/nebula/cloud.ini", "text": "rings" }""");
        var noFile = Error(host, "list_values", """{ "list": "texture_shape" }""");
        var other = Error(host, "list_values", """{ "list": "faction", "file": "DATA\\SOLAR\\NEBULA\\cloud.ini" }""");
        var withSystem = Error(host, "list_values",
            """{ "list": "texture_shape", "file": "DATA\\SOLAR\\NEBULA\\cloud.ini", "system": "Li01" }""");
        var missing = Error(host, "list_values", """{ "list": "texture_shape", "file": "DATA\\SOLAR\\NEBULA\\none.ini" }""");
        var catalog = JsonNode.Parse(AgentResources.Find("openlancer://catalog/lists")!.Read(host))!["lists"]!.AsArray();

        Assert.Equal(["puff1", "puff2", "ring1"], Values(shapes));
        Assert.Equal(["ring1"], Values(filtered));
        Assert.Equal(("invalid_argument", "BadArgument",
            "The list texture_shape holds the shapes of one nebula or field file. Give the argument 'file'."), noFile);
        Assert.Equal(("invalid_argument", "BadArgument",
            "The list faction is not a list of the shapes of one file. Remove the argument 'file'."), other);
        Assert.Equal(("invalid_argument", "BadArgument"), (withSystem.Code, withSystem.Detail));
        Assert.Equal(("not_found", ItemRefs.NotFound), (missing.Code, missing.Detail));
        Assert.Equal(["texture_shape"], catalog.Where(l => (bool)l!["one_file"]!).Select(l => (string)l!["id"]!));
        // The shapes come from the lines of the [Texture] sections and from the [Shape] sections.
        Assert.Equal(["Texture", "Shape"], catalog.Single(l => (string)l!["id"]! == "texture_shape")!["sections"]!.AsArray()
            .Select(s => (string)s!));
    }
}
