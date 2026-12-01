using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Runtime.Scene;
using OpenLancer.Studio.Agent;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The template volumes of the rule data and the volume view of the agent tools on the retail data (content phase C7,
/// step 6). Each template row names a nebula or an asteroid field of the retail data with the kind, the shape and the
/// extent of the row. A new item of <c>scene_create_volume</c> from each row shows in the scene of the system at once.
/// The scene builds it from W (see <see cref="VolumeBuilder"/>). The
/// copy of each retail file is in <see cref="VolumeCreateRetailTests"/>, so these tests do not check it again. The tests
/// write their files in a <see cref="RetailWorkspace"/> and only read the game data.
/// </summary>
public sealed class VolumeTemplateRetailTests(ITestOutputHelper output)
{
    private const string Li01 = "Li01";

    /// <summary>Each template of vanilla 1.1 exists with its kind, its shape and its extent, and the resource of the
    /// templates tells that it exists. A new item from it in Li01 builds.</summary>
    [Fact]
    public void EachTemplateIsAVanillaVolumeAndANewItemFromItBuilds()
    {
        var baseFolder = GameDataPaths.RequireBase();
        AssertTemplates(baseFolder, RetailGame.Instance, "c7templates");
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    [Fact]
    public void EachTemplateIsAnHdEditionVolumeAndANewItemFromItBuilds() =>
        AssertTemplates(GameDataPaths.RequireHde(), RetailGame.HdEdition, "c7templateshd");

    /// <summary>get_item gives the volume view of each nebula and asteroid field of vanilla 1.1, with the counter of the
    /// cubes of the hosts. The view fits the output schema of the tool.</summary>
    /// <remarks>Result: 259 views, and 201 fields give their cube places. A field without [Field], cube asteroids with
    /// models or a zone gives none.</remarks>
    [Fact]
    public void GetItemGivesTheViewOfEachVanillaVolume()
    {
        var baseFolder = GameDataPaths.RequireBase();
        AssertViews(baseFolder, "c7views", "vanilla 1.1");
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    /// <summary>The same for HD Edition 0.7.1.</summary>
    /// <remarks>Result: 258 views, and 200 fields give their cube places.</remarks>
    [Fact]
    public void GetItemGivesTheViewOfEachHdEditionVolume() =>
        AssertViews(GameDataPaths.RequireHde(), "c7viewshd", "HD Edition 0.7.1");

    /// <summary>
    /// The holes of the Badlands nebula of Li01 in the view. Each hole zone is in the system, and its center is in the
    /// nebula zone. list_items with contains at the center of the nebula finds the nebula. Each hole zone in the rows of
    /// list_items names the nebula as an item whose hole it is.
    /// </summary>
    /// <remarks>Result: the nebula has 3 holes, around two stations and a jump gate. The center of each is inside the
    /// nebula zone.</remarks>
    [Fact]
    public void TheBadlandsViewGivesItsHolesAndListItemsFindsItAtItsCenter()
    {
        var baseFolder = GameDataPaths.RequireBase();
        using var workspace = new RetailWorkspace(baseFolder, "c7badlands");
        var session = workspace.Open();
        var host = new OpenLancer.Tests.TestAgentHost(session);

        var view = OpenLancer.Tests.AgentCalls.Ok(host, "get_item", """{ "ref": "nebula:Zone_Li01_Badlands_Nebula" }""")["volume"]!;
        var position = view["zone"]!["position"]!.AsArray().Select(v => (float)v!).ToArray();
        var rows = OpenLancer.Tests.AgentCalls.Ok(host, "list_items", $$"""
            { "system": "Li01", "contains": [{{position[0]}}, {{position[1]}}, {{position[2]}}], "limit": 100 }
            """)["rows"]!.AsArray();

        var holes = view["holes"]!.AsArray();
        output.WriteLine($"Holes: {string.Join(", ", holes.Select(h => $"{h!["zone"]} {h["inside"]}"))}");
        Assert.NotEmpty(holes);
        Assert.All(holes, h => Assert.NotNull((string?)h!["ref"]));
        Assert.All(holes, h => Assert.Equal("inside", (string?)h!["inside"]));
        Assert.Contains(rows, r => (string?)r!["ref"] == "nebula:Zone_Li01_Badlands_Nebula");
        foreach (var hole in holes)
        {
            var row = OpenLancer.Tests.AgentCalls.Ok(host, "list_items", $$"""
                { "system": "Li01", "kinds": ["zone"], "text": {{JsonSerializer.Serialize((string?)hole!["zone"])}} }
                """)["rows"]!.AsArray().Single(r => (string?)r!["ref"] == (string?)hole["ref"])!;
            Assert.Contains("nebula:Zone_Li01_Badlands_Nebula", row["hole_of"]!.AsArray().Select(o => (string?)o));
        }
        Assert.Equal("nebula", (string?)view["zone"]!["map_look"]);
        Assert.Contains(view["sections"]!.AsArray(), s => (string?)s!["id"] == "fog");
        RetailChecks.AssertBaseIsUnchanged(baseFolder);
    }

    private void AssertTemplates(string folder, RetailGame game, string modId)
    {
        using var workspace = new RetailWorkspace(folder, modId);
        var session = workspace.Open();
        var host = new OpenLancer.Tests.TestAgentHost(session);
        // The scene of Li01 builds each new item from W, as the Scene of the editor does.
        using var scene = new HeadlessScene(session, Li01, game.Data, game.Resources);
        var templates = ListRules.Retail.VolumeTemplates;
        Assert.Equal(12, templates.Count);
        // The resource tells that the profile has each template.
        var rows = JsonNode.Parse(AgentResources.Find("openlancer://catalog/volume-templates")!.Read(host))!["templates"]!
            .AsArray();
        Assert.Equal(templates.Select(r => r.Id), rows.Select(r => (string?)r!["id"]));
        Assert.All(rows, r => Assert.True((bool?)r!["exists"], (string?)r["id"]));
        var x = 0;
        foreach (var template in templates)
        {
            var section = ItemRefs.ResolveSection(session, ItemRefs.Parse(template.Ref));
            Assert.Equal(template.Kind == VolumeKind.Nebula, VolumeChecks.KindOf(section.Id.Type));
            var zone = ZoneShapes.Read(session, ScenePlans.ZoneOf(session, section)!)!;
            Assert.Equal(template.Shape, zone.Shape ?? LibreLancer.Data.Schema.Universe.ZoneShape.SPHERE);
            var extent = ZoneShapes.Extent(zone);
            Assert.True(Vector3.Distance(template.Extent, extent) < 1, $"{template.Id}: {extent}");

            // A new item from the template at its own place of Li01, through the agent tool.
            x += 400000;
            var kind = template.Kind == VolumeKind.Nebula ? "nebula" : "asteroid_field";
            var result = OpenLancer.Tests.AgentCalls.Ok(host, "scene_create_volume", $$"""
                { "system": "Li01", "kind": "{{kind}}", "template": {{JsonSerializer.Serialize(template.Ref)}},
                  "position": [{{x}}, 0, -600000] }
                """);
            var volume = ItemRefs.ResolveSection(session, ItemRefs.Parse((string)result["volume"]!));
            scene.Applier.Run();
            var problems = scene.Applier.Problems(volume).Select(p => p.Message).ToList();
            object? built = template.Kind == VolumeKind.Nebula
                ? scene.System.Nebulae.SingleOrDefault(n => n.Zone!.Nickname == volume.Id.Key)
                : scene.System.AsteroidFields.SingleOrDefault(f => f.Zone!.Nickname == volume.Id.Key);
            output.WriteLine($"{template.Id}: {result["volume"]} with {result["file"]}: " +
                             (problems.Count == 0 ? "built" : string.Join(" ", problems)));
            Assert.True(built != null && problems.Count == 0, $"{template.Id}: {string.Join(" ", problems)}");
            Assert.Equal(volume, scene.Applier.SectionOf(built!));
            Assert.DoesNotContain(result["new_problems"]!.AsArray(), p => (string?)p!["severity"] == "error");
        }
    }

    private void AssertViews(string folder, string modId, string name)
    {
        using var workspace = new RetailWorkspace(folder, modId);
        var session = workspace.Open();
        session.CubeCounter = FieldCubeCounter.Instance;
        var host = new OpenLancer.Tests.TestAgentHost(session);
        var views = 0;
        var counted = 0;
        foreach (var path in session.Systems.Files)
        {
            foreach (var section in session.Sections(path).Where(s => VolumeChecks.KindOf(s.Id.Type) != null))
            {
                var reference = ItemRefs.Of(section);
                var view = OpenLancer.Tests.AgentCalls.Ok(host, "get_item",
                    $$"""{ "ref": {{JsonSerializer.Serialize(reference)}} }""")["volume"]!;
                views++;
                if ((int?)view["render"]!["cube_places"] is > 0)
                    counted++;
            }
        }
        output.WriteLine($"{name}: {views} views, {counted} fields with cube places.");
        Assert.True(views > 250, $"{views} views");
        Assert.True(counted > 50, $"{counted} counts");
    }
}
