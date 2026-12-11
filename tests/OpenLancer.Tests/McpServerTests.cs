using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Prefabs;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Thn;
using OpenLancer.Mcp;
using OpenLancer.Runtime.Missions;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The SDK binding and the server without a window in the test process (section 13.2, items 5 and 7 of the MCP1
/// design): an MCP client and the server talk through two pipes. The calls of the client run one after the other on
/// the session thread, a cancel removes a call that did not start, and the tools and the resources have the form of
/// the protocol.
/// </summary>
public sealed class McpServerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A server on a session thread and a client that talks to it through pipes.</summary>
    private sealed class Connection : IAsyncDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private readonly Task server;
        private readonly Pipe toServer = new();
        private readonly Pipe toClient = new();

        /// <param name="clock">The clock of the queue, or null for the clock of the system.</param>
        public Connection(AgentHost host, TimeProvider? clock = null)
        {
            Thread = SessionThread.Start(() => host, clock);
            server = McpServe.ServeAsync(Thread, toServer.Reader.AsStream(), toClient.Writer.AsStream(), stop.Token);
        }

        public SessionThread Thread { get; }

        /// <summary>A client of the SDK on the pipes.</summary>
        public Task<McpClient> Client() => McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: Token);

        /// <summary>The pipes as text, for a test that writes the JSON-RPC lines itself.</summary>
        public (StreamWriter Writer, StreamReader Reader) Raw() =>
            (new StreamWriter(toServer.Writer.AsStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" },
                new StreamReader(toClient.Reader.AsStream()));

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            try
            {
                await server.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (OperationCanceledException)
            {
                // The server stops with the token.
            }
            Thread.Dispose();
            stop.Dispose();
        }
    }

    [Fact]
    public async Task TheToolListHasTheTableWithSchemasAndHints()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var tools = await client.ListToolsAsync(cancellationToken: Token);

        Assert.Equal(AgentTools.All.Select(t => t.Name), tools.Select(t => t.Name));
        var status = tools[0].ProtocolTool;
        Assert.Equal("Get the status of the studio", status.Title);
        Assert.True(status.Annotations!.ReadOnlyHint);
        Assert.False(status.Annotations.DestructiveHint);
        Assert.False(status.Annotations.OpenWorldHint);
        Assert.Equal("object", status.OutputSchema!.Value.GetProperty("type").GetString());
        Assert.Equal(McpBinding.ServerName, client.ServerInfo.Name);
        Assert.StartsWith("Call studio_status first.", client.ServerInstructions);
    }

    [Fact]
    public async Task ACallGivesTheJsonAsStructuredContentAndAsText()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var status = await client.CallToolAsync("studio_status", cancellationToken: Token);
        var refused = await client.CallToolAsync("list_systems", new Dictionary<string, object?> { ["limit"] = 2 },
            cancellationToken: Token);

        Assert.NotEqual(true, status.IsError);
        Assert.Equal("headless", status.StructuredContent!.Value.GetProperty("host").GetString());
        var text = Assert.IsType<TextContentBlock>(Assert.Single(status.Content));
        Assert.Equal(status.StructuredContent.Value.GetRawText(), JsonDocument.Parse(text.Text).RootElement.GetRawText());
        Assert.True(refused.IsError);
        Assert.Equal("not_available", refused.StructuredContent!.Value.GetProperty("code").GetString());
        await Assert.ThrowsAsync<McpProtocolException>(() => client.CallToolAsync("launch_rocket", cancellationToken: Token).AsTask());
    }

    /// <summary>A host that only reads lists only the read-only tools and gets the instruction that the server only
    /// reads (section 6.2 of the MCP1 design). It lists no prompt of an edit workflow. A call of an edit tool is then a protocol error, as a call of an unknown
    /// tool is (review finding R10 of MCP1-2).</summary>
    [Fact]
    public async Task AHostThatOnlyReadsDoesNotListAnEditToolAndRefusesItsCall()
    {
        using var ws = SceneWorkspace.Create();
        await using var connection = new Connection(HeadlessHost.OpenReadOnly(ws.ProfilePath, "act"));
        var client = await connection.Client();

        var tools = await client.ListToolsAsync(cancellationToken: Token);

        Assert.DoesNotContain(tools, t => t.Name == "set_fields");
        Assert.Equal(AgentTools.ReadOnly.Select(t => t.Name), tools.Select(t => t.Name));
        Assert.EndsWith("This server only reads the data. It changes no file.", client.ServerInstructions);
        Assert.Empty(await client.ListPromptsAsync(cancellationToken: Token));
        await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("two_trigger_mission",
            new Dictionary<string, object?> { ["script"] = "msn:x.ini" }, cancellationToken: Token).AsTask());
        await Assert.ThrowsAsync<McpProtocolException>(() => client.CallToolAsync("set_fields",
            new Dictionary<string, object?> { ["ref"] = "obj:Li01_01", ["fields"] = new Dictionary<string, object?> { ["pos"] = 1 } },
            cancellationToken: Token).AsTask());
    }

    /// <summary>A host with edit tools lists them and gets the instructions of the edits. An edit call gives the result
    /// of the command layer as structured content.</summary>
    [Fact]
    public async Task AnEditCallGivesTheResultOfTheCommandLayer()
    {
        using var ws = SceneWorkspace.Create();
        var session = ws.Session("act");
        await using var connection = new Connection(new TestAgentHost(session));
        var client = await connection.Client();

        var tools = await client.ListToolsAsync(cancellationToken: Token);
        var result = await client.CallToolAsync("set_fields", new Dictionary<string, object?>
        {
            ["ref"] = "obj:Li01_01",
            ["fields"] = new Dictionary<string, object?> { ["pos"] = new[] { 1, 2, 3 } },
        }, cancellationToken: Token);

        Assert.Contains(tools, t => t.Name == "set_fields" && t.ProtocolTool.Annotations!.DestructiveHint == true);
        Assert.Contains("Use preview: true for a large edit or a delete.", client.ServerInstructions);
        Assert.DoesNotContain("only reads", client.ServerInstructions);
        Assert.NotEqual(true, result.IsError);
        Assert.Equal("applied", result.StructuredContent!.Value.GetProperty("status").GetString());
        Assert.Equal("Agent: Set pos", result.StructuredContent.Value.GetProperty("undo_label").GetString());
    }

    /// <summary>The tool list gives mission_edit with the definitions of the mission batch at the root of its input
    /// schema. A preview through the client gives the status previewed, the inverse and the same revision (step 1 of
    /// MCP1-3).</summary>
    [Fact]
    public async Task AMissionEditPreviewGivesItsResultAndKeepsTheRevision()
    {
        using var m = MissionEdits.Create();
        await using var connection = new Connection(new TestAgentHost(m.Session));
        var client = await connection.Client();

        var tools = await client.ListToolsAsync(cancellationToken: Token);
        var result = await client.CallToolAsync("mission_edit", new Dictionary<string, object?>
        {
            ["commands"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["kind"] = "set_condition_value",
                    ["trigger"] = $"trg:{MissionEdits.Script}#ol_wave",
                    ["name"] = "seconds",
                    ["value"] = 9,
                },
            },
            ["preview"] = true,
        }, cancellationToken: Token);

        var schema = tools.Single(t => t.Name == "mission_edit").ProtocolTool.InputSchema;
        Assert.True(schema.GetProperty("$defs").TryGetProperty("line.Cnd_Timer", out _));
        Assert.Equal("#/$defs/command", schema.GetProperty("properties").GetProperty("commands").GetProperty("items")
            .GetProperty("$ref").GetString());
        Assert.NotEqual(true, result.IsError);
        var content = result.StructuredContent!.Value;
        Assert.Equal("previewed", content.GetProperty("status").GetString());
        Assert.Equal("0", content.GetProperty("rev").GetString());
        Assert.Equal("command_group", content.GetProperty("inverse").GetProperty("kind").GetString());
        Assert.Equal(0, m.Session.Revision);
        Assert.False(m.Session.CanUndo);
    }

    [Fact]
    public async Task TheResourcesGiveTheListsAndTheGuides()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var resources = await client.ListResourcesAsync(cancellationToken: Token);
        var lists = await client.ReadResourceAsync("openlancer://catalog/lists", cancellationToken: Token);
        var refs = await client.ReadResourceAsync("openlancer://guide/refs", cancellationToken: Token);
        var rules = await client.ReadResourceAsync("openlancer://guide/rules", cancellationToken: Token);
        var volumes = await client.ReadResourceAsync("openlancer://catalog/volume-templates", cancellationToken: Token);

        Assert.Equal([
            "openlancer://schema/mission-names", "openlancer://schema/mission-sections",
            "openlancer://schema/objlist-directives", "openlancer://catalog/prefabs", "openlancer://catalog/base-templates",
            "openlancer://catalog/volume-templates", "openlancer://catalog/lists", "openlancer://catalog/thn-events",
            "openlancer://guide/rules", "openlancer://guide/refs", "openlancer://guide/volumes",
            "openlancer://guide/audio", "openlancer://guide/workflows",
        ], resources.Select(r => r.Uri));
        Assert.Equal(["application/json", "application/json", "application/json", "application/json", "application/json",
            "application/json", "application/json", "application/json", "text/plain", "text/plain", "text/plain",
            "text/plain", "text/plain"],
            resources.Select(r => r.MimeType));
        // Without a profile, the 12 template volumes of the retail rule data do not tell if the profile has them.
        var templates = JsonNode.Parse(Assert.IsType<TextResourceContents>(Assert.Single(volumes.Contents)).Text)!["templates"]!
            .AsArray();
        Assert.Equal(12, templates.Count);
        Assert.Equal(("crow_nebula", "nebula:Zone_Bw05_Crow_nebula", "nebula", "sphere", "[200000,200000,200000]", "[100000]"),
            ((string?)templates[0]!["id"], (string?)templates[0]!["ref"], (string?)templates[0]!["kind"],
                (string?)templates[0]!["shape"], templates[0]!["extent"]!.ToJsonString(), templates[0]!["size"]!.ToJsonString()));
        Assert.All(templates, t => Assert.Null(t!["exists"]));
        var catalog = JsonNode.Parse(Assert.IsType<TextResourceContents>(Assert.Single(lists.Contents)).Text)!;
        // The 72 lists of the rule data, and the characters of one base.
        Assert.Equal(73, catalog["lists"]!.AsArray().Count);
        // The rooms of a base file are the rooms of one base, not of one system or one script.
        Assert.Contains(catalog["lists"]!.AsArray(), l => (string?)l!["id"] == "room_of_base" && !(bool)l["one_system"]! &&
                                                          !(bool)l["one_script"]! && !(bool)l["one_file"]!);
        // The shapes of a nebula or field file are the shapes of one file, not of one system (milestone C6).
        Assert.Contains(catalog["lists"]!.AsArray(), l => (string?)l!["id"] == "texture_shape" && (bool)l["one_file"]! &&
                                                          !(bool)l["one_system"]!);
        Assert.Contains(catalog["lists"]!.AsArray(), l => (string?)l!["id"] == "mission_trigger" && (bool)l["one_script"]!);
        Assert.Contains(catalog["lists"]!.AsArray(), l => (string?)l!["id"] == "object_of_system" && (bool)l["one_system"]!);
        Assert.Contains(catalog["lists"]!.AsArray(), l => (string?)l!["id"] == "costume");
        // The lists of the templates and the clips of a cutscene (section 12.1 of the M8b design).
        foreach (var id in new[] { "petal_room", "petal_prop", "petal_cart", "asteroid_mine", "animation" })
            Assert.Contains(catalog["lists"]!.AsArray(), l => (string?)l!["id"] == id);
        var guide = Assert.IsType<TextResourceContents>(Assert.Single(refs.Contents)).Text;
        Assert.Contains("thn:<install path>#event/<index>", guide);
        // The catalog of the prefabs gives the references of both forms.
        Assert.Contains("prefab:builtin:<id>", guide);
        Assert.Contains("prefab:mod:<id>", guide);
        // The rules of the universe name the slot limit, the locked keys with their tools and a system with life.
        var rule = Assert.IsType<TextResourceContents>(Assert.Single(rules.Contents)).Text;
        Assert.Contains("1. A system has at most 10 jump objects", rule);
        Assert.Contains("Change a lane with trade_lane_insert_ring, trade_lane_repair and delete_items.", rule);
        Assert.Contains("A mission opens it with Act_LockDock and unlock.", rule);
        Assert.Contains("A system with life:", rule);
        Assert.Contains("prop_group_save", rule);
        Assert.Contains("An encounter spawns NPCs only when its faction has ships for the ship classes of the encounter.", rule);
        // The rules of the bases name the shared room files, the name rule and the save before Play.
        Assert.Contains("Rules of the bases:", rule);
        Assert.Contains("Other bases use the same room file, so do not change a shared room file.", rule);
        Assert.Contains("base_create gives both one name key.", rule);
        Assert.Contains("The game data gets a new base only after the save.", rule);
        // The rules of the space cutscenes (section E.10 of the space cutscene design) name the view of the MONITOR, the
        // main_object entity, the objects that the game does not make, the comm lines, the end of the view and the path
        // limit.
        Assert.Contains("Rules of the space cutscenes:", rule);
        Assert.Contains("1. In space, the game shows only the view of the MONITOR.", rule);
        Assert.Contains("The entity with the user property main_object follows the anchor of the mission line in each frame.",
            rule);
        Assert.Contains("In space, the game makes no ship, effect, character, light or sound of the script.", rule);
        Assert.Contains("A voice line of a space cutscene is a comm line of the mission.", rule);
        Assert.Contains("The view comes back to the player by itself at the end of the script.", rule);
        Assert.Contains("The player gets the controls back with the view. The ship takes no damage until Act_RevertCam.",
            rule);
        Assert.Contains("A mission line holds at most 47 characters of the INI value of a script", rule);
        await Assert.ThrowsAsync<McpProtocolException>(() => client.ReadResourceAsync("openlancer://none", cancellationToken: Token).AsTask());
    }

    /// <summary>The resources of the schema of the missions (section 9.3 of the MCP1 design): the 129 conditions and
    /// actions with the marks of the mission runtime, the 12 section types and the ship build, and the 23 orders. They
    /// need no profile.</summary>
    [Fact]
    public async Task TheMissionResourcesGiveTheSchemaOfTheMissions()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var names = await ReadJson(client, "openlancer://schema/mission-names");
        var sections = await ReadJson(client, "openlancer://schema/mission-sections");
        var directives = await ReadJson(client, "openlancer://schema/objlist-directives");

        var schema = MissionSchema.Retail;
        var rows = names["names"]!.AsArray();
        Assert.Equal(129, rows.Count);
        Assert.Equal(schema.Conditions.Concat(schema.Actions).Select(n => n.Name), rows.Select(r => (string?)r!["name"]));
        Assert.All(rows, r => Assert.Equal(Snake(EngineCoverage.Instance.Of((string)r!["name"]!)), (string?)r["mark"]));
        Assert.Contains(rows, r => (string?)r!["mark"] == "no_effect");
        var timer = rows.Single(r => (string?)r!["name"] == "Cnd_Timer")!;
        Assert.Equal(("condition", "seconds"), ((string?)timer["kind"], (string?)timer["values"]![0]!["name"]));
        Assert.Contains(names["events"]!.AsArray(), e => (string?)e!["id"] == (string?)timer["group"]);
        var spawn = rows.Single(r => (string?)r!["name"] == "Act_SpawnShip")!;
        Assert.Contains(names["groups"]!.AsArray(), g => (string?)g!["id"] == (string?)spawn["group"]);
        Assert.DoesNotContain("base_count", names.ToJsonString());

        var types = sections["sections"]!.AsArray();
        Assert.Equal(12, types.Count);
        Assert.Equal(schema.Sections.Select(t => t.Type), types.Select(t => (string?)t!["type"]));
        string? Kind(string type) => (string?)types.Single(t => (string?)t!["type"] == type)!["kind"];
        Assert.Equal(["ship", "formation", "npc", "loot", "order_list", "random_encounter", null, null],
            new[] { "MsnShip", "MsnFormation", "NPC", "MsnLoot", "ObjList", "MsnRandEnc", "Trigger", "Mission" }.Select(Kind));
        var ship = types.Single(t => (string?)t!["type"] == "MsnShip")!["keys"]!.AsArray();
        var label = ship.Single(k => (string?)k!["key"] == "label")!;
        Assert.True((bool)label["repeats"]!);
        var position = ship.Single(k => (string?)k!["key"] == "position")!;
        Assert.Equal((false, 3), ((bool)position["repeats"]!, (int)position["values"]![0]!["width"]!));
        Assert.True((bool)types.Single(t => (string?)t!["type"] == "ObjList")!["directives"]!);
        var build = sections["ship_build"]!;
        Assert.Equal(("NPCShipArch", "ship_build"), ((string?)build["type"], (string?)build["kind"]));
        Assert.Contains(build["keys"]!.AsArray(), k => (string?)k!["key"] == "npc_class");

        var orders = directives["directives"]!.AsArray();
        Assert.Equal(23, orders.Count);
        Assert.Equal(schema.Directives.Select(n => n.Name), orders.Select(r => (string?)r!["name"]));
        Assert.All(orders, r => Assert.Equal("directive", (string?)r!["kind"]));
    }

    /// <summary>The catalog of the prefabs (section 9.3 of the MCP1 design) gives the built-in prefabs, the prefab
    /// assets of the mods, the templates of Create, the builders and the prop groups of the profile. Without a profile,
    /// it gives the built-in prefabs and the rule data only.</summary>
    [Fact]
    public async Task TheCatalogOfThePrefabsGivesThePrefabsTheTemplatesTheBuildersAndThePropGroups()
    {
        using var m = MissionEdits.Create(modFiles: new Dictionary<string, string>
        {
            [@"prefabs\missions\ol_gate.ini"] = PrefabInstanceTests.Gate,
            [@"props\ol_props.ini"] = "[PropGroup]\nnickname = ol_props\nformat = 1\n[Object]\nmember = ol_member\narchetype = ol_arch\n",
        });
        await using (var connection = new Connection(new TestAgentHost(m.Session)))
        {
            var client = await connection.Client();
            var catalog = await ReadJson(client, "openlancer://catalog/prefabs");

            var prefabs = catalog["prefabs"]!.AsArray().Select(p => (string?)p!["ref"]).ToList();
            Assert.Equal(BuiltinPrefabs.Ids.Select(id => "prefab:builtin:" + id).Append("prefab:mod:ol_gate"), prefabs);
            var gate = catalog["prefabs"]!.AsArray().Single(p => (string?)p!["ref"] == "prefab:mod:ol_gate")!;
            Assert.Equal("act", (string?)gate["mod_id"]);
            Assert.Contains(gate["fields"]!.AsArray(), f => (string?)f!["id"] == "formation");
            Assert.Equal(["group:ol_props"], catalog["prop_groups"]!.AsArray().Select(g => (string?)g!["ref"]));
            AssertRuleData(catalog);
        }

        await using (var connection = new Connection(new TestAgentHost(null)))
        {
            var client = await connection.Client();
            var catalog = await ReadJson(client, "openlancer://catalog/prefabs");

            Assert.Equal(18, catalog["prefabs"]!.AsArray().Count);
            Assert.All(catalog["prefabs"]!.AsArray(), p => Assert.StartsWith("prefab:builtin:", (string?)p!["ref"]));
            Assert.Empty(catalog["prop_groups"]!.AsArray());
            AssertRuleData(catalog);
        }

        static void AssertRuleData(JsonNode catalog)
        {
            Assert.Equal(SceneEditTools.ObjectTemplates, catalog["scene_templates"]!.AsArray().Select(t => (string?)t!["id"]));
            var station = catalog["scene_templates"]![0]!;
            Assert.Equal(("docking_sphere", "station"), ((string?)station["needs"], (string?)station["types"]![0]));
            Assert.Equal(["scene_place_wreck", "scene_place_patrol_route", "system_create", "connection_create",
                "trade_lane_create"], catalog["builders"]!.AsArray().Select(b => (string?)b!["tool"]));
            Assert.Equal(AgentTexts.Tool("scene_place_wreck").Description, (string?)catalog["builders"]![0]!["description"]);
            // The builders of the universe give the defaults of the rule data. The other builders give none.
            var builders = catalog["builders"]!.AsArray();
            Assert.Null(builders[0]!["defaults"]);
            var rules = ListRules.Retail.Builders;
            var zone = builders[2]!["defaults"]!["sun_death_zone"]!;
            Assert.Equal(rules.SunZone!.Size, (float)zone["size"]!);
            Assert.Contains(zone["lines"]!.AsArray(), l => (string?)l!["key"] == "damage");
            var connection = builders[3]!["defaults"]!;
            Assert.Equal((rules.Connection!.Tunnel, rules.Connection.Spacing),
                ((string?)connection["tunnel"], (float)connection["spacing"]!));
            Assert.Equal(rules.Connection.Gate.TrafficSize, (float)connection["gate"]!["traffic_size"]!);
            Assert.Contains(connection["houses"]!.AsArray(), h => (string?)h!["house"] == "li");
            var lane = builders[4]!["defaults"]!;
            Assert.Equal((rules.Lane!.Spacing, rules.Lane.RetailMin, rules.Lane.RetailMax, rules.Lane.Clearance),
                ((float)lane["spacing"]!, (float)lane["retail_min"]!, (float)lane["retail_max"]!, (float)lane["clearance"]!));
            Assert.Equal((rules.Lane.ZoneMargin, rules.Lane.ZoneWidth), ((float)lane["zone_margin"]!, (float)lane["zone_width"]!));
            Assert.Contains(lane["zone"]!.AsArray(), l => (string?)l!["key"] == "pop_type");
        }
    }

    /// <summary>The catalog reads the session, so its read waits in the queue of the calls and runs on the session
    /// thread (section 5.5 of the MCP1 design). A read of the schema needs no session and does not wait.</summary>
    [Fact]
    public async Task AReadOfTheCatalogWaitsForTheSessionThread()
    {
        using var release = new ManualResetEventSlim();
        using var m = MissionEdits.Create();
        var runs = 0;
        var host = new TestAgentHost(m.Session)
        {
            Probe = () =>
            {
                Interlocked.Increment(ref runs);
                release.Wait(TimeSpan.FromSeconds(10));
            },
        };
        await using var connection = new Connection(host);
        var client = await connection.Client();

        var call = client.CallToolAsync("studio_status", cancellationToken: Token).AsTask();
        await WaitUntil(() => Volatile.Read(ref runs) == 1);
        var catalog = client.ReadResourceAsync("openlancer://catalog/prefabs", cancellationToken: Token).AsTask();
        await WaitUntil(() => connection.Thread.Queue.Waiting == 1);
        var names = await ReadJson(client, "openlancer://schema/mission-names");

        Assert.False(catalog.IsCompleted);
        Assert.Equal(129, names["names"]!.AsArray().Count);
        release.Set();
        Assert.NotEqual(true, (await call).IsError);
        var text = Assert.IsType<TextResourceContents>(Assert.Single((await catalog).Contents)).Text;
        Assert.NotEmpty(JsonNode.Parse(text)!["prefabs"]!.AsArray());
        Assert.Equal(0, connection.Thread.Queue.Waiting);
    }

    /// <summary>The protocol has no tool error for a read. So a read of the catalog that the queue refuses gives a
    /// protocol error with the text of the error. The clock of the queue does not move, so the second read is above the
    /// calls each second. A read of the schema does not go into the queue, so it does not count.</summary>
    [Fact]
    public async Task AReadOfTheCatalogAboveTheRateGivesAProtocolErrorWithTheReason()
    {
        var host = new TestAgentHost(null) { TestLimits = new AgentLimits { CallsPerSecond = 1 } };
        await using var connection = new Connection(host, new FakeClock());
        var client = await connection.Client();

        var first = await ReadJson(client, "openlancer://catalog/prefabs");
        var refused = await Assert.ThrowsAsync<McpProtocolException>(() =>
            client.ReadResourceAsync("openlancer://catalog/prefabs", cancellationToken: Token).AsTask());
        var names = await ReadJson(client, "openlancer://schema/mission-names");

        Assert.NotEmpty(first["prefabs"]!.AsArray());
        Assert.Equal(McpErrorCode.InternalError, refused.ErrorCode);
        Assert.Contains(AgentTexts.Error("limit_calls", ("max", 1)), refused.Message);
        Assert.Equal(129, names["names"]!.AsArray().Count);
        Assert.Equal(0, connection.Thread.Queue.Waiting);
    }

    private static async Task<JsonNode> ReadJson(McpClient client, string uri)
    {
        var result = await client.ReadResourceAsync(uri, cancellationToken: Token);
        var contents = Assert.IsType<TextResourceContents>(Assert.Single(result.Contents));
        Assert.Equal("application/json", contents.MimeType);
        return JsonNode.Parse(contents.Text)!;
    }

    private static string Snake(EngineMark mark) => JsonSerializer.Serialize(mark, EditJson.Options).Trim('"');

    /// <summary>The prompt two_trigger_mission (sections 9.4 and 9.5 of the MCP1 design) gives the steps of workflow 3
    /// with the script of its argument. A get without the argument, or of a prompt that the server does not have, is a
    /// protocol error.</summary>
    [Fact]
    public async Task ThePromptOfTheTwoTriggerMissionGivesItsStepsWithTheScript()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();
        const string script = @"msn:DATA\MISSIONS\my_mission.ini";

        var prompts = await client.ListPromptsAsync(cancellationToken: Token);
        var result = await client.GetPromptAsync("two_trigger_mission",
            new Dictionary<string, object?> { ["script"] = script }, cancellationToken: Token);

        Assert.Equal(["two_trigger_mission", "short_cutscene", "new_system", "build_outpost",
            "patrol_and_wreck", "nebula_with_holes", "voiced_conversation", "space_cutscene"],
            prompts.Select(p => p.Name));
        var prompt = prompts[0].ProtocolPrompt;
        Assert.Equal(("two_trigger_mission", AgentTexts.Prompts["two_trigger_mission"].Title), (prompt.Name, prompt.Title));
        var argument = Assert.Single(prompt.Arguments!);
        Assert.Equal(("script", true), (argument.Name, argument.Required));
        var message = Assert.Single(result.Messages);
        Assert.Equal(Role.User, message.Role);
        var text = Assert.IsType<TextContentBlock>(message.Content).Text;
        Assert.StartsWith($"Add a pirate ambush with two triggers to the mission script {script}.", text);
        Assert.DoesNotContain("{script}", text);
        Assert.Contains($"Give the script {script} to each mission tool and to each mission step of edit_batch.", text);
        Assert.Contains($"7. Call mission_dry_run with the script {script} and these four inputs:", text);
        Assert.Contains("6. Call edit_batch with the label \"Add the pirate ambush\" and these three steps:", text);
        // The scope mission does not give the errors of the other checks, so the prompt also asks for the scope all.
        Assert.Contains($"8. Call check with the scope mission and the ref {script}. Then call check with the scope all.", text);
        Assert.Equal(AgentTexts.Prompts["two_trigger_mission"].Description, result.Description);
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            client.GetPromptAsync("two_trigger_mission", cancellationToken: Token).AsTask());
        await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("two_trigger_mission",
            new Dictionary<string, object?> { ["script"] = " " }, cancellationToken: Token).AsTask());
        await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("build_rocket",
            new Dictionary<string, object?> { ["script"] = script }, cancellationToken: Token).AsTask());
    }

    /// <summary>The resource of the event types (section 9.3 of the MCP1 design) gives each role of the Add event menu
    /// with the entity types of its targets and its length, and each entity type that the editor adds with its place.
    /// It needs no profile, so its read does not wait for the session thread.</summary>
    [Fact]
    public async Task TheResourceOfTheEventTypesGivesEachRole()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var catalog = await ReadJson(client, "openlancer://catalog/thn-events");

        var events = catalog["events"]!.AsArray();
        Assert.Equal(ThnTemplates.Roles.Select(r => r.Type), events.Select(e => (string?)e!["type"]));
        foreach (var (role, row) in ThnTemplates.Roles.Zip(events))
        {
            Assert.Equal(role.First, row!["first"]!.AsArray().Select(t => (string?)t));
            Assert.Equal(role.Second, row["second"]!.AsArray().Select(t => (string?)t));
            Assert.Equal(role.SecondRequired, (bool)row["second_required"]!);
            Assert.Equal(ThnSchema.HasLength(role.Type), (bool)row["has_length"]!);
        }
        var camera = events.Single(e => (string?)e!["type"] == "SET_CAMERA")!;
        Assert.Equal("""{"type":"SET_CAMERA","first":["MONITOR"],"second":["CAMERA"],"second_required":true,"has_length":false}""",
            camera.ToJsonString());
        Assert.DoesNotContain("CAMERA", events.Single(e => (string?)e!["type"] == "START_MOTION")!["first"]!.AsArray()
            .Select(t => (string?)t));
        var entities = catalog["entities"]!.AsArray();
        Assert.Equal(ThnTemplates.EntityTypes, entities.Select(e => (string?)e!["type"]));
        Assert.Equal(["MONITOR", "SCENE"], entities.Where(e => !(bool)e!["has_place"]!).Select(e => (string?)e!["type"]));
        Assert.Equal(0, connection.Thread.Queue.Waiting);
    }

    /// <summary>The resource of the event types also gives the shot kinds of cutscene_add_shot (section E.10 of the space
    /// cutscene design). Each kind has the frames that it takes, each with its required input and its other inputs, as
    /// the shot builder checks them. Then come the two entities that the game binds in space.</summary>
    [Fact]
    public async Task TheResourceOfTheEventTypesGivesTheShotKindsAndTheSpaceBindings()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var catalog = await ReadJson(client, "openlancer://catalog/thn-events");

        var shots = catalog["shots"]!.AsArray();
        Assert.Equal(["fixed", "follow", "track", "path"], shots.Select(s => (string?)s!["kind"]));
        Assert.Equal("""{"kind":"follow","frames":[{"frame":"anchor","required":"offset","optional":[]}]}""",
            shots[1]!.ToJsonString());
        foreach (var (kind, row) in Enum.GetValues<ShotKind>().Zip(shots))
        {
            foreach (var frame in Enum.GetValues<ShotFrame>())
            {
                var inputs = row!["frames"]!.AsArray().SingleOrDefault(f => (string?)f!["frame"] == ShotSpec.Name(frame));
                Assert.Equal(ShotSpec.Inputs(kind, frame),
                    inputs == null
                        ? null
                        : [(string)inputs["required"]!, .. inputs["optional"]!.AsArray().Select(i => (string)i!)]);
            }
        }
        var bindings = catalog["space_bindings"]!.AsArray();
        Assert.Equal([("view", "MONITOR"), ("anchor", "userprops.main_object")],
            bindings.Select(b => ((string?)b!["binding"], (string?)b["entity"])));
        Assert.All(bindings, b => Assert.Empty(SteLint.Problems((string)b!["rule"]!)));
    }

    /// <summary>The prompt short_cutscene (sections 9.4 and 9.5 of the MCP1 design) gives the steps of workflow 4 with the
    /// name of its argument. The editor host, the host without a window and the host without the save list it. The
    /// steps of the images and of the save tell what to do without these tools.</summary>
    [Fact]
    public async Task ThePromptOfTheShortCutsceneGivesItsStepsInEachHostWithTheEditTools()
    {
        using var ws = SceneWorkspace.Create();
        using var other = SceneWorkspace.Create();
        var headless = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false });
        var noSave = HeadlessHost.Open(other.ProfilePath, "act",
            new HeadlessOptions { WritesRecovery = false, NoSave = true });
        await using (var connection = new Connection(new OpenLancer.Editor.Agent.EditorAgentHost(new FakeAgentEditor())))
        {
            var client = await connection.Client();

            var prompts = await client.ListPromptsAsync(cancellationToken: Token);
            var result = await client.GetPromptAsync("short_cutscene",
                new Dictionary<string, object?> { ["name"] = "my_intro" }, cancellationToken: Token);

            Assert.Equal(["two_trigger_mission", "short_cutscene", "new_system", "build_outpost",
                "patrol_and_wreck", "nebula_with_holes", "voiced_conversation", "space_cutscene"],
            prompts.Select(p => p.Name));
            var argument = Assert.Single(prompts[1].ProtocolPrompt.Arguments!);
            Assert.Equal(("name", true), (argument.Name, argument.Required));
            var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text;
            Assert.StartsWith("Make a short cutscene with the name my_intro.", text);
            Assert.Contains("2. Call cutscene_create with the name my_intro and the duration 8.", text);
            Assert.Contains("Call list_values with the list costume", text);
            Assert.Contains("the targets [Monitor, my_cam_2]", text);
            Assert.Contains("8. Call render_cutscene with the time 2, then with the time 6.", text);
            Assert.Contains("10. Call check with the scope cutscene", text);
            Assert.EndsWith("Do not call save until the user asks for it.", text);
            Assert.DoesNotContain("{name}", text);
            Assert.Equal(AgentTexts.Prompts["short_cutscene"].Description, result.Description);
        }
        Assert.DoesNotContain(noSave.Tools, t => t.Name == "save");
        // Each connection closes its host at its end.
        foreach (var host in new AgentHost[] { headless, noSave })
        {
            await using var connection = new Connection(host);
            var client = await connection.Client();
            Assert.Equal(["two_trigger_mission", "short_cutscene", "new_system", "build_outpost",
                "patrol_and_wreck", "nebula_with_holes", "voiced_conversation", "space_cutscene"],
                (await client.ListPromptsAsync(cancellationToken: Token)).Select(p => p.Name));
        }
    }

    /// <summary>The prompt new_system gives the steps of a new system with its two arguments: a gate pair to the
    /// neighbor, a lane from the new gate toward the sun, the encounters, a patrol and the checks. The steps of the save
    /// and of the image tell what to do without these tools, so the host without a window and the host without the save
    /// list it. A host that only reads does not list it (see <see cref="AHostThatOnlyReadsDoesNotListAnEditToolAndRefusesItsCall"/>).</summary>
    [Fact]
    public async Task ThePromptOfANewSystemGivesItsStepsWithTheNicknameAndTheNeighbor()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var prompts = await client.ListPromptsAsync(cancellationToken: Token);
        var result = await client.GetPromptAsync("new_system",
            new Dictionary<string, object?> { ["nickname"] = "my_sys01", ["neighbor"] = "Li01" }, cancellationToken: Token);

        var prompt = prompts.Single(p => p.Name == "new_system").ProtocolPrompt;
        Assert.Equal([("nickname", true), ("neighbor", true)], prompt.Arguments!.Select(a => (a.Name, a.Required)));
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text;
        Assert.StartsWith("Make a new star system with the nickname my_sys01 next to the system Li01.", text);
        Assert.Contains("3. Call system_create with the nickname my_sys01, a name, like Li01", text);
        Assert.Contains("4. Call connection_create with the kind jump_gate, from the system my_sys01 and to the system Li01.", text);
        Assert.Contains("5. Call trade_lane_create with the system my_sys01, start_near the new gate and end_near the sun.", text);
        Assert.Contains("6. Call list_values with the list zone_of_system and the system Li01.", text);
        Assert.Contains("Copy the encounter lines and the faction lines of each zone.", text);
        Assert.Contains("An encounter spawns NPCs only when its faction has ships for the ship classes of the encounter.", text);
        Assert.Contains("10. Tell the user what you added. Do not call save until the user asks for it.", text);
        Assert.Contains("11. After a save, wait until studio_status shows data_load ready.", text);
        Assert.DoesNotContain("{nickname}", text);
        Assert.DoesNotContain("{neighbor}", text);
        await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("new_system",
            new Dictionary<string, object?> { ["nickname"] = "my_sys01" }, cancellationToken: Token).AsTask());
    }

    /// <summary>The prompt build_outpost (#70) gives the steps of an outpost in the system of its argument: a template of
    /// list_bases, the base and its station with base_create, the market with base_set_market and the checks. The image
    /// of a new system comes after the save, and the agent asks before the save.</summary>
    [Fact]
    public async Task ThePromptOfAnOutpostGivesItsStepsWithTheSystem()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var prompts = await client.ListPromptsAsync(cancellationToken: Token);
        var result = await client.GetPromptAsync("build_outpost",
            new Dictionary<string, object?> { ["system"] = "Li01" }, cancellationToken: Token);

        var prompt = prompts.Single(p => p.Name == "build_outpost").ProtocolPrompt;
        Assert.Equal(AgentTexts.Prompts["build_outpost"].Title, prompt.Title);
        Assert.Equal([("system", true)], prompt.Arguments!.Select(a => (a.Name, a.Required)));
        Assert.Equal(AgentTexts.Prompts["build_outpost"].Description, result.Description);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text;
        Assert.StartsWith("Build an outpost in the system Li01: a new station with a base and a market.", text);
        Assert.Contains("2. Call get_system with the system Li01.", text);
        Assert.Contains("If the host has no system_create, or the user does not want a new system, stop.", text);
        Assert.Contains("call get_universe and find a free map_pos on the nav map.", text);
        Assert.Contains("call system_create with the nickname Li01", text);
        // No station has a room Trader, because a station shows the commodity trader inside its deck.
        Assert.Contains("Call list_bases with the kind station and has_rooms Bar and ShipDealer, or read the resource " +
                        "openlancer://catalog/base-templates.", text);
        Assert.Contains("Pick a template whose rooms have the dealers commodity_trader and ship_dealer.", text);
        Assert.DoesNotContain("the rooms Bar, Trader and ShipDealer", text);
        Assert.Contains("4. Call get_base with the template.", text);
        Assert.Contains("6. Call base_create with the nickname my_outpost_base, the system Li01, the template", text);
        // The base starts with no market lines, so the market of step 7 is the whole market of the outpost.
        Assert.Contains("Give market none, so that the base starts with no market lines.", text);
        Assert.Contains("Give preview true", text);
        Assert.Contains("Then call base_create again with the same values and without preview.", text);
        Assert.Contains("7. Call base_set_market with the base my_outpost_base and these rows in goods: three commodities " +
                        "and one ship package.", text);
        // Without an equipment good, the equipment dealer of the template shows an empty list, and the Market step of
        // the completeness is missing.
        Assert.Contains("When a room of the template has the dealer equipment_dealer, also give a row of one equipment good.",
            text);
        Assert.Contains("each row adds a new line. The base sells only the goods of the rows.", text);
        Assert.Contains("8. When the host has trade_lane_create, add a trade lane to the new station.", text);
        // A new system of step 2 has only its sun.
        Assert.Contains("end_near a planet, another station or the sun.", text);
        Assert.Contains("Then call check with the scope all.", text);
        Assert.Contains("10. Call render_scene with the system Li01 and the new station in frame.", text);
        Assert.Contains("render_scene gives refused with the detail NotLoaded.", text);
        Assert.Contains("ask the user to save. Wait until studio_status shows data_load ready. Then call render_scene again.",
            text);
        Assert.EndsWith("11. Tell the user what you added. Do not call save until the user asks for it.", text);
        Assert.DoesNotContain("{system}", text);
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            client.GetPromptAsync("build_outpost", cancellationToken: Token).AsTask());
    }

    /// <summary>The prompt patrol_and_wreck (#70) gives the steps of the patrol and wreck example of docs/MCP.md in the
    /// system of its argument.</summary>
    [Fact]
    public async Task ThePromptOfAPatrolAndAWreckGivesItsStepsWithTheSystem()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var prompts = await client.ListPromptsAsync(cancellationToken: Token);
        var result = await client.GetPromptAsync("patrol_and_wreck",
            new Dictionary<string, object?> { ["system"] = "Li01" }, cancellationToken: Token);

        var prompt = prompts.Single(p => p.Name == "patrol_and_wreck").ProtocolPrompt;
        Assert.Equal(AgentTexts.Prompts["patrol_and_wreck"].Title, prompt.Title);
        Assert.Equal([("system", true)], prompt.Arguments!.Select(a => (a.Name, a.Required)));
        Assert.Equal(AgentTexts.Prompts["patrol_and_wreck"].Description, result.Description);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text;
        Assert.StartsWith("Place a patrol of NPC ships and a wreck with cargo in the system Li01.", text);
        Assert.Contains("2. Call list_items with the system Li01 and the kinds object and zone.", text);
        Assert.Contains("4. Call list_values with the list encounter_of_system and the system Li01.", text);
        Assert.Contains("5. Call scene_place_patrol_route with the system Li01, the name my_patrol, the usage patrol and " +
                        "three points in the free area.", text);
        Assert.Contains("Give the radius 750 and one encounter group with the encounter and the faction.", text);
        Assert.Contains("6. Call list_values with the list solar_archetype and the text MISSION_SATELLITE.", text);
        Assert.Contains("8. Call scene_place_wreck with the system Li01", text);
        Assert.Contains("9. Call render_scene with the system Li01 and obj:my_wreck in frame.", text);
        Assert.Contains("11. If the loadout of the wreck has an error, call undo before the next edit.", text);
        Assert.Contains("13. Correct each other error with set_fields", text);
        Assert.EndsWith("Do not call save until the user asks for it.", text);
        Assert.DoesNotContain("{system}", text);
        await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("patrol_and_wreck",
            new Dictionary<string, object?> { ["system"] = " " }, cancellationToken: Token).AsTask());
    }

    /// <summary>
    /// The prompt nebula_with_holes (section E.13 of the fields design) gives the steps of a new nebula in the system of
    /// its argument. The nebula gets a hole around each object inside it. The resource openlancer://guide/volumes gives the
    /// rules that the steps name. Neither needs a profile.
    /// </summary>
    [Fact]
    public async Task ThePromptOfANebulaWithHolesGivesItsStepsAndTheGuideGivesTheRules()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var prompts = await client.ListPromptsAsync(cancellationToken: Token);
        var result = await client.GetPromptAsync("nebula_with_holes",
            new Dictionary<string, object?> { ["system"] = "Li01" }, cancellationToken: Token);
        var guide = await client.ReadResourceAsync("openlancer://guide/volumes", cancellationToken: Token);

        var prompt = prompts.Single(p => p.Name == "nebula_with_holes").ProtocolPrompt;
        Assert.Equal(AgentTexts.Prompts["nebula_with_holes"].Title, prompt.Title);
        Assert.Equal([("system", true)], prompt.Arguments!.Select(a => (a.Name, a.Required)));
        Assert.Equal(AgentTexts.Prompts["nebula_with_holes"].Description, result.Description);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text;
        Assert.StartsWith("Make a new nebula in the system Li01, with a hole around each object inside it.", text);
        Assert.Contains("3. Read the resource openlancer://catalog/volume-templates.", text);
        Assert.Contains("5. Call scene_create_volume with the system Li01, the kind nebula, the template", text);
        Assert.Contains("Give the nickname Zone_my_nebula", text);
        Assert.Contains("call list_items with the system Li01 and contains with the position of the object.", text);
        Assert.Contains("call scene_cut_hole with around and the obj: reference of the object.", text);
        Assert.Contains("Ask the user before you give confirm: true.", text);
        Assert.Contains("11. Call render_scene with the system Li01, zones true and nebula:Zone_my_nebula in frame.", text);
        Assert.EndsWith("13. Tell the user what you added. Do not call save until the user asks for it.", text);
        Assert.DoesNotContain("{system}", text);
        var rules = Assert.IsType<TextResourceContents>(Assert.Single(guide.Contents));
        Assert.Equal("text/plain", rules.MimeType);
        Assert.StartsWith(AgentTexts.Resources["openlancer://guide/volumes"].Text[0], rules.Text);
        // The guide gives each rule of the volumes that the agent needs (section E.13 of the fields design).
        string[] guideRules =
        [
            "The zone holds the place, the shape and the size",
            "A sphere has one size value, the radius. An ellipsoid has three half-widths. A box has three full widths. " +
            "A cylinder has the radius and the height.",
            "For a sphere or an ellipsoid, the size is half the extent.",
            "Use list_items with contains to find each nebula and field at a place.",
            "give both to scene_cut_hole.",
            "A hole of a nebula must be a sphere.",
            "So a file with users in two systems refuses a hole. Call scene_make_volume_unique first.",
            "The tools then give needs_confirmation, and shared_by names the other items.",
            "call the tool again with confirm: true. For a separate file, call scene_make_volume_unique first.",
            "So [TexturePanels] must come before each section that names a shape.",
            "So [Field] must come before [Band] and [AsteroidBillboards].",
            "Only the small moving asteroids of [DynamicAsteroids] drop mining loot",
            "OpenLancer Play drops no loot from asteroids. Check the loot in a retail game.",
            "Set them with map_look of scene_create_volume, or with scene_set_map_look.",
            "The look nebula shows the area in the nav map color of the zone",
        ];
        Assert.All(guideRules, rule => Assert.Contains(rule, rules.Text));
        Assert.Equal(0, connection.Thread.Queue.Waiting);
        await Assert.ThrowsAsync<McpProtocolException>(() =>
            client.GetPromptAsync("nebula_with_holes", cancellationToken: Token).AsTask());
    }

    /// <summary>
    /// The resource openlancer://guide/audio (section E.6 of the dialogue design) gives the rules of the audio files, the
    /// import, the voices, the lines of the player, the speech services and the steps of a base scene. It needs no
    /// profile, so its read does not wait for the session thread.
    /// </summary>
    [Fact]
    public async Task TheGuideOfTheAudioGivesTheRulesOfTheVoicesAndTheStepsOfABaseScene()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var resources = await client.ListResourcesAsync(cancellationToken: Token);
        var result = await client.ReadResourceAsync("openlancer://guide/audio", cancellationToken: Token);

        var resource = resources.Single(r => r.Uri == "openlancer://guide/audio");
        Assert.Equal(("audio", AgentTexts.Resources["openlancer://guide/audio"].Title), (resource.Name, resource.Title));
        var contents = Assert.IsType<TextResourceContents>(Assert.Single(result.Contents));
        Assert.Equal("text/plain", contents.MimeType);
        var text = contents.Text;
        Assert.Equal(string.Join("\n", AgentTexts.Resources["openlancer://guide/audio"].Text), text);
        string[] rules =
        [
            // The formats, the import folder and its path rules.
            "The tools read WAV, MP3, Ogg Vorbis and FLAC files of at most 50 MB. OpenLancer 1.0 does not read Opus files.",
            "studio_status gives the absolute path of the folder in import_folder.",
            "The default folder is import\\audio next to the profile file.",
            "It has no drive, no root, no ':', no '..' part and no device name",
            "The path goes through no junction and no symbolic link.",
            "No part has the characters \" < > | ? * or more than 255 characters.",
            "AudioPathNotAllowed",
            "A replay stops at a call whose file changed after the call.",
            // The conversion and the limits.
            "changes the sample rate to 22,050 Hz. The game gets a PCM WAV file with 16-bit samples.",
            "removes the silence below -50 dB at the start and at the end, and keeps 50 ms of it.",
            "normalize sets the RMS level to -11.1 dB, the median level of the retail lines.",
            "One file gives at most limits.line_seconds of audio after the trim.",
            "imports at most limits.audio_seconds",
            // The files of a voice, the names, the base-game rule and no subtitles.
            "DATA\\MODS\\<mod id>\\AUDIO\\voices.ini",
            "DATA\\AUDIO\\<voice>.utf",
            "DATA\\MODS\\<mod id>\\AUDIO\\sounds.ini",
            "audio/lines.json",
            "A voice name has a letter, then letters, digits and '_', at most 31 characters.",
            "A line name or a sound name has letters, digits, '_' and '-', at most 63 characters.",
            "A mod cannot add lines to its bank. Make a voice of the mod for new lines.",
            "The games show no subtitles.",
            // The speech service notes.
            "The agent server does not make audio.",
            "Give source speech_service",
            "Never imitate the voice of a real person without written consent.",
            "must allow the use and the shipping of the audio",
            "Ask the user to listen to each line.",
            // The rule for the lines of the player, with why the head is necessary and why no face shows.
            "Act_SendComm = Player, <receiver>, <line>, -1, <mod voice>, 0, pi_pirate5_head, pl_trent_body.",
            "The game uses the voice value only when the line also names a head of the body parts, other than NO_HEAD.",
            "Without a head, the line plays with the voice of the player.",
            "are the head and the body of the costume trent.",
            "The comm window shows no face for a line that the player sends",
        ];
        Assert.All(rules, rule => Assert.Contains(rule, text));
        // The steps of a base scene are a numbered list in order, with the length limits of the retail games. The spot
        // of get_base gives the places of the character entity and of the camera, before the cutscene steps.
        var steps = text[text.IndexOf("The steps of a base scene with a voice line:", StringComparison.Ordinal)..];
        string[] order =
        [
            "1. Call get_base", "The name of the base has at most 31 characters, and the name of the room at most 63 characters.",
            "2. Call sound_create", "3. Call cutscene_create", "4. Call cutscene_add_entity with the type DEFORMABLE",
            "Give it the position and the orientation of the spot of the character.",
            "5. Call set_fields on the camera of the cutscene", "camera_position", "camera_orientation",
            "6. Call cutscene_add_entity with the type SOUND", "7. Call cutscene_add_event with the type START_SOUND",
            "8. Call base_scene_create", "9. Give add_to", "10. The tool writes", "11. Call get_item",
            "12. The retail games cut a value",
        ];
        Assert.Equal(order.Select(s => steps.IndexOf(s, StringComparison.Ordinal)).Order(),
            order.Select(s => steps.IndexOf(s, StringComparison.Ordinal)));
        Assert.DoesNotContain(-1, order.Select(s => steps.IndexOf(s, StringComparison.Ordinal)));
        Assert.Contains("has at most 63 characters. So the mod id and the name have at most 43 characters.", steps);
        Assert.Contains("The actor has at most 31 characters.", steps);
        Assert.Contains("with at most 127 characters.", steps);
        // The guide of the rules sends the agent to the guide of the audio.
        Assert.Contains("openlancer://guide/audio", AgentResources.Find("openlancer://guide/rules")!.Read(new TestAgentHost(null)));
        Assert.Equal(0, connection.Thread.Queue.Waiting);
    }

    /// <summary>
    /// The prompt voiced_conversation (section E.6 of the dialogue design) gives the steps of a voiced conversation with
    /// its three arguments. mission_play and save are optional tools. So the editor host and the host without a window
    /// list it, also without save, and the host without mission_play lists it too.
    /// </summary>
    [Fact]
    public async Task ThePromptOfAVoicedConversationGivesItsStepsInBothHosts()
    {
        using var ws = SceneWorkspace.Create();
        using var other = SceneWorkspace.Create();
        const string script = @"msn:DATA\MISSIONS\my_mission.ini";
        const string trigger = @"trg:DATA\MISSIONS\my_mission.ini#my_trigger";
        var values = new Dictionary<string, object?> { ["script"] = script, ["system"] = "Li01", ["trigger"] = trigger };
        var hosts = new AgentHost[]
        {
            new OpenLancer.Editor.Agent.EditorAgentHost(new FakeAgentEditor()),
            HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false }),
            HeadlessHost.Open(other.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false, NoSave = true }),
            new TestAgentHost(null) { TestTools = [.. AgentTools.All.Where(t => t.Name is not ("mission_play" or "save"))] },
        };
        var texts = new List<string>();
        // Each connection closes its host at its end.
        foreach (var host in hosts)
        {
            await using var connection = new Connection(host);
            var client = await connection.Client();

            var prompts = await client.ListPromptsAsync(cancellationToken: Token);
            var result = await client.GetPromptAsync("voiced_conversation", values, cancellationToken: Token);

            var prompt = Assert.Single(prompts, p => p.Name == "voiced_conversation").ProtocolPrompt;
            Assert.Equal(AgentTexts.Prompts["voiced_conversation"].Title, prompt.Title);
            Assert.Equal([("script", true), ("system", true), ("trigger", true)],
                prompt.Arguments!.Select(a => (a.Name, a.Required)));
            Assert.Equal(AgentTexts.Prompts["voiced_conversation"].Description, result.Description);
            texts.Add(Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text);
            await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("voiced_conversation",
                new Dictionary<string, object?> { ["script"] = script, ["system"] = "Li01" },
                cancellationToken: Token).AsTask());
        }

        Assert.Single(texts.Distinct());
        var text = texts[0];
        Assert.StartsWith($"Make a voiced conversation in the mission script {script}.", text);
        Assert.Contains("The resource openlancer://guide/audio gives the rules", text);
        string[] steps =
        [
            "1. Call studio_status.", "2. Call list_audio_files.", "3. Call list_voices with the origin mod.",
            "4. Call voice_create for each new speaker", "Call voice_create for the player too",
            "5. Call voice_add_line with the voice mymod_vane, the first file as audio_file, its transcript and preview true.",
            "6. Call edit_batch with the label \"Add the comm lines\". Give one voice_add_line step for each other file.",
            "7. Call get_voice with each new voice. Make sure that each line has the audio state ok, or unsaved before the save.",
            "A line that is missing or unreadable needs a new file.",
            $"Call mission_start_plan with the script {script} and the start {trigger}. plan.place gives the position of the player.",
            "9. Call edit_batch with the label \"Add the voiced conversation\"",
            "- mission_add_item with the kind npc", "- set_text with the reference", "- mission_add_item with the kind ship",
            $"- mission_add_action with the trigger {trigger} and the action Act_SpawnShip",
            "- mission_add_item with the kind conversation",
            $"- mission_add_action with the trigger {trigger} and the action Act_StartDialog",
            $"- mission_add_trigger with the nickname my_answer and started_by {trigger}. Give the condition Cnd_CommComplete",
            "- mission_add_trigger with the nickname my_after_answer and started_by my_answer.",
            "For a speaker without a ship, use Act_EtherComm",
            $"10. Call mission_dry_run with the script {script}", $"11. Call check with the scope mission and the ref {script}.",
            $"12. Call mission_play with the script {script} and the start {trigger}.",
            "13. Tell the user what you added. Do not call save until the user asks for it.",
        ];
        var places = steps.Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, places);
        Assert.Equal(places.Order(), places);
        Assert.Contains("Give the action Act_SendComm with the sender Player, the receiver my_vane, the line of the player " +
            "and the delay -1.", text);
        Assert.Contains("the voice mymod_player, the name 0, the head pi_pirate5_head and the body pl_trent_body.", text);
        Assert.Contains("the nickname my_vane. Give the fields npc my_vane_npc, system Li01, position and label.", text);
        Assert.Contains("If mission_play gives not_available or refused", text);
        Assert.DoesNotContain("{script}", text);
        Assert.DoesNotContain("{system}", text);
        Assert.DoesNotContain("{trigger}", text);
    }

    /// <summary>
    /// The prompt space_cutscene (section E.10 of the space cutscene design) gives the steps of a space cutscene with its
    /// three arguments. The images, the save and the play in the game are optional tools. So the editor host, the host
    /// without a window and a host without these tools list it. A host without mission_add_space_cutscene does not list
    /// it. The steps name only tools of this build and their arguments.
    /// </summary>
    [Fact]
    public async Task ThePromptOfASpaceCutsceneGivesItsStepsInBothHosts()
    {
        using var ws = SceneWorkspace.Create();
        using var other = SceneWorkspace.Create();
        const string script = @"msn:DATA\MISSIONS\my_mission.ini";
        var values = new Dictionary<string, object?> { ["script"] = script, ["anchor"] = "my_escort", ["name"] = "flyby" };
        var hosts = new AgentHost[]
        {
            new OpenLancer.Editor.Agent.EditorAgentHost(new FakeAgentEditor()),
            HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false }),
            HeadlessHost.Open(other.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false, NoSave = true }),
            new TestAgentHost(null)
            {
                TestTools = [.. AgentTools.All.Where(t => t.Name is not ("render_cutscene" or "save" or "mission_play" or
                    "play_capture" or "play_stop"))],
            },
        };
        var texts = new List<string>();
        // Each connection closes its host at its end.
        foreach (var host in hosts)
        {
            await using var connection = new Connection(host);
            var client = await connection.Client();

            var prompts = await client.ListPromptsAsync(cancellationToken: Token);
            var result = await client.GetPromptAsync("space_cutscene", values, cancellationToken: Token);

            var prompt = Assert.Single(prompts, p => p.Name == "space_cutscene").ProtocolPrompt;
            Assert.Equal(AgentTexts.Prompts["space_cutscene"].Title, prompt.Title);
            Assert.Equal([("script", true), ("anchor", true), ("name", true)],
                prompt.Arguments!.Select(a => (a.Name, a.Required)));
            Assert.Equal(AgentTexts.Prompts["space_cutscene"].Description, result.Description);
            texts.Add(Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text);
            await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("space_cutscene",
                new Dictionary<string, object?> { ["script"] = script, ["anchor"] = "my_escort" },
                cancellationToken: Token).AsTask());
        }
        var noLink = new TestAgentHost(null)
        {
            TestTools = [.. AgentTools.All.Where(t => t.Name != "mission_add_space_cutscene")],
        };
        await using (var connection = new Connection(noLink))
        {
            var client = await connection.Client();
            Assert.DoesNotContain(await client.ListPromptsAsync(cancellationToken: Token), p => p.Name == "space_cutscene");
            await Assert.ThrowsAsync<McpProtocolException>(() =>
                client.GetPromptAsync("space_cutscene", values, cancellationToken: Token).AsTask());
        }

        Assert.Single(texts.Distinct());
        var text = texts[0];
        Assert.StartsWith($"Make a space cutscene with the name flyby that the mission script {script} plays.", text);
        string[] steps =
        [
            "The resource openlancer://guide/rules gives the rules of a space cutscene.", "1. Call studio_status.",
            @"The INI value MODS\<mod id>\CUTSCENES\flyby.thn can have at most 47 characters.",
            $"2. Call get_mission with the script {script}. Find my_escort in the cast and read its system.",
            $"3. Call get_space_context with the script {script}, the system and the anchor my_escort.",
            "4. Call edit_batch with the label \"Add the space cutscene\" and these two steps:",
            "- cutscene_create with the name flyby, the kind space and the duration 12.",
            @"- mission_add_space_cutscene with the cutscene thn:DATA\MODS\<mod id>\CUTSCENES\flyby.thn and the anchor my_escort.",
            "Give the id flyby, so that the first trigger of the cutscene is flyby_play.",
            "Each line must be in the voice of its speaker.", "give anchor_pose with position and look_at.",
            "One Undo removes both steps.", "5. Call cutscene_add_shot two or three times with the cutscene.",
            "Use the frame anchor for a shot of the anchor, so that the camera moves with it.",
            "6. Call render_cutscene with the cutscene and the context space at three times",
            "If render_cutscene gives an error, tell the user the reason. Then go to the next step.",
            "7. Call check with the scope cutscene and the ref of the cutscene.",
            $"Then call check with the scope mission and the ref {script}.",
            "8. Tell the user what you added. Do not call save until the user asks for it.",
            $"9. Call mission_play with the script {script}. Give the start with the trg: reference of the trigger flyby_play.",
            "If mission_play gives an error, tell the user the reason. Then go to step 11.",
            "10. Call play_capture with the delay 2.", "Then call play_stop.", "11. Tell the user what you saw.",
        ];
        var places = steps.Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, places);
        Assert.Equal(places.Order(), places);
        Assert.DoesNotContain("{script}", text);
        Assert.DoesNotContain("{anchor}", text);
        Assert.DoesNotContain("{name}", text);
        // The steps do not send the agent to a tool or an argument that this build does not have.
        AgentSpaceContextTests.AssertNamesOnlyTools(string.Join("\n", AgentTexts.Prompts["space_cutscene"].Text));
    }

    /// <summary>A host lists a prompt only when it has each tool that the steps need (#70). A host without
    /// base_set_market does not list build_outpost, and a get of it is a protocol error. A host without save,
    /// render_scene and trade_lane_create lists it, because the steps tell what to do without them.</summary>
    [Fact]
    public async Task AHostListsAPromptOnlyWithEachToolThatItsStepsNeed()
    {
        var noMarket = new TestAgentHost(null)
        {
            TestTools = [.. AgentTools.All.Where(t => t.Name != "base_set_market")],
        };
        var noOptional = new TestAgentHost(null)
        {
            TestTools = [.. AgentTools.All.Where(t => t.Name is not ("save" or "render_scene" or "trade_lane_create"))],
        };

        await using (var connection = new Connection(noMarket))
        {
            var client = await connection.Client();
            Assert.Equal(["two_trigger_mission", "short_cutscene", "new_system",
                "patrol_and_wreck", "nebula_with_holes", "voiced_conversation", "space_cutscene"],
                (await client.ListPromptsAsync(cancellationToken: Token)).Select(p => p.Name));
            await Assert.ThrowsAsync<McpProtocolException>(() => client.GetPromptAsync("build_outpost",
                new Dictionary<string, object?> { ["system"] = "Li01" }, cancellationToken: Token).AsTask());
        }
        await using (var connection = new Connection(noOptional))
        {
            var client = await connection.Client();
            Assert.Equal(["two_trigger_mission", "short_cutscene", "build_outpost",
                "patrol_and_wreck", "nebula_with_holes", "voiced_conversation", "space_cutscene"],
                (await client.ListPromptsAsync(cancellationToken: Token)).Select(p => p.Name));
            var result = await client.GetPromptAsync("build_outpost",
                new Dictionary<string, object?> { ["system"] = "Li01" }, cancellationToken: Token);
            Assert.Contains("When the host has trade_lane_create",
                Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text);
        }
    }

    /// <summary>The resource openlancer://guide/workflows (#70) gives the steps of each prompt, with its arguments and
    /// its tools. An agent program that does not show prompts reads the same steps. The guide needs no profile, so its
    /// read does not wait for the session thread.</summary>
    [Fact]
    public async Task TheGuideOfTheWorkflowsGivesTheStepsOfEachPrompt()
    {
        await using var connection = new Connection(new TestAgentHost(null));
        var client = await connection.Client();

        var result = await client.ReadResourceAsync("openlancer://guide/workflows", cancellationToken: Token);

        var contents = Assert.IsType<TextResourceContents>(Assert.Single(result.Contents));
        Assert.Equal("text/plain", contents.MimeType);
        var text = contents.Text;
        Assert.StartsWith(AgentTexts.Resources["openlancer://guide/workflows"].Text[0], text);
        var workflows = System.Text.RegularExpressions.Regex.Matches(text, @"^Workflow (\w+): ",
            System.Text.RegularExpressions.RegexOptions.Multiline).Select(m => m.Groups[1].Value);
        Assert.Equal(["two_trigger_mission", "short_cutscene", "new_system", "build_outpost",
            "patrol_and_wreck", "nebula_with_holes", "voiced_conversation", "space_cutscene"],
            workflows);
        foreach (var prompt in AgentPrompts.All)
        {
            Assert.Contains($"Workflow {prompt.Name}: {prompt.Title}.\n{prompt.Description}\n", text);
            Assert.Contains(string.Join("\n", prompt.Lines), text);
            Assert.Contains($"\nTools: {string.Join(", ", prompt.Tools)}.\n", text);
        }
        Assert.Contains("Argument {system}: " + AgentTexts.Prompts["build_outpost"].Arguments[0].Help, text);
        Assert.Contains("\nOptional tools: save, render_scene, trade_lane_create, system_create.\n", text);
        // The row of the voiced conversation (section E.6 of the dialogue design) gives its three arguments and its two
        // optional tools.
        Assert.Contains("\nWorkflow voiced_conversation: Make a voiced conversation.\n", text);
        Assert.Contains("Argument {trigger}: " + AgentTexts.Prompts["voiced_conversation"].Arguments[2].Help, text);
        Assert.Contains("\nOptional tools: mission_play, save.\n", text);
        // The row of the space cutscene (section E.10 of the space cutscene design) gives its three arguments and its five
        // optional tools.
        Assert.Contains("\nWorkflow space_cutscene: Make a space cutscene.\n", text);
        Assert.Contains("Argument {anchor}: " + AgentTexts.Prompts["space_cutscene"].Arguments[1].Help, text);
        Assert.Contains("\nOptional tools: render_cutscene, save, mission_play, play_capture, play_stop.\n", text);
        // The prompt of the mission has no optional tool, so its workflow has no such line.
        var mission = text[text.IndexOf("Workflow two_trigger_mission:", StringComparison.Ordinal)..
            text.IndexOf("Workflow short_cutscene:", StringComparison.Ordinal)];
        Assert.DoesNotContain("Optional tools:", mission);
        Assert.Equal(0, connection.Thread.Queue.Waiting);
    }

    [Fact]
    public async Task CallsAtTheSameTimeRunOneAfterTheOtherOnTheSessionThread()
    {
        var threads = new ConcurrentBag<int>();
        var inside = 0;
        var overlap = false;
        var host = new TestAgentHost(null)
        {
            Probe = () =>
            {
                if (Interlocked.Increment(ref inside) > 1)
                    overlap = true;
                threads.Add(Environment.CurrentManagedThreadId);
                Thread.Sleep(20);
                Interlocked.Decrement(ref inside);
            },
        };
        await using var connection = new Connection(host);
        var client = await connection.Client();

        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => client.CallToolAsync("studio_status", cancellationToken: Token).AsTask()));

        Assert.All(results, r => Assert.NotEqual(true, r.IsError));
        Assert.False(overlap);
        Assert.Equal(10, threads.Count);
        Assert.Single(threads.Distinct());
        Assert.NotEqual(Environment.CurrentManagedThreadId, threads.First());
    }

    /// <summary>The client of the SDK sends no cancel notification, so the test writes the JSON-RPC lines of a client
    /// that does, as Claude Code does (section 4, item 4 of the MCP1 design).</summary>
    [Fact]
    public async Task ACancelNotificationRemovesACallThatDidNotStart()
    {
        using var release = new ManualResetEventSlim();
        var runs = 0;
        var host = new TestAgentHost(null)
        {
            Probe = () =>
            {
                Interlocked.Increment(ref runs);
                release.Wait(TimeSpan.FromSeconds(10));
            },
        };
        await using var connection = new Connection(host);
        var (writer, reader) = connection.Raw();

        await writer.WriteLineAsync(Request(1, "initialize",
            """{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"test","version":"1"}}"""));
        Assert.Equal(1, (int)JsonNode.Parse((await reader.ReadLineAsync(Token))!)!["id"]!);
        await writer.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        await writer.WriteLineAsync(Request(2, "tools/call", """{"name":"studio_status"}"""));
        await WaitUntil(() => Volatile.Read(ref runs) == 1);
        await writer.WriteLineAsync(Request(3, "tools/call", """{"name":"studio_status"}"""));
        await WaitUntil(() => connection.Thread.Queue.Waiting == 1);
        await writer.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":3}}""");

        await WaitUntil(() => connection.Thread.Queue.Waiting == 0);
        release.Set();
        var answer = JsonNode.Parse((await reader.ReadLineAsync(Token))!)!;
        Assert.Equal(2, (int)answer["id"]!);
        Assert.Equal("headless", (string?)answer["result"]!["structuredContent"]!["host"]);
        await Task.Delay(100, Token);
        Assert.Equal(1, Volatile.Read(ref runs));
    }

    /// <summary>The client starts ten edit calls at the same time (section 13.2, item 5 of the MCP1 design). They run
    /// one after the other on the session thread of the host without a window. Each call is one Undo step, and each new
    /// zone gets its own nickname.</summary>
    [Fact]
    public async Task TenEditCallsAtTheSameTimeRunOneAfterTheOtherInTheHostWithoutAWindow()
    {
        using var ws = SceneWorkspace.Create();
        await using var connection = new Connection(HeadlessHost.Open(ws.ProfilePath, "act",
            new HeadlessOptions { WritesRecovery = false }));
        var client = await connection.Client();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => client.CallToolAsync("scene_create_zone",
            new Dictionary<string, object?> { ["system"] = "Li01", ["position"] = new[] { i * 1000, 0, 0 } },
            cancellationToken: Token).AsTask()));
        // The ten calls take the calls of one second (the rate limit of section 8.4 of the MCP1 design).
        await Task.Delay(TimeSpan.FromSeconds(1.1), Token);
        var status = await client.CallToolAsync("studio_status", cancellationToken: Token);

        Assert.All(results, r => Assert.NotEqual(true, r.IsError));
        Assert.Equal(10, results.Select(r => r.StructuredContent!.Value.GetProperty("adds")[0].GetString()).Distinct().Count());
        Assert.Equal("10", status.StructuredContent!.Value.GetProperty("rev").GetString());
        Assert.True(status.StructuredContent.Value.GetProperty("can_edit").GetBoolean());
    }

    /// <summary>A host with <c>--no-save</c> does not list <c>save</c> and <c>export_mod</c>, and a call of them is a
    /// protocol error. The server instructions then have no step of the save.</summary>
    [Fact]
    public async Task AHostWithoutSaveDoesNotListSaveAndExport()
    {
        using var ws = SceneWorkspace.Create();
        await using var connection = new Connection(HeadlessHost.Open(ws.ProfilePath, "act",
            new HeadlessOptions { NoSave = true, WritesRecovery = false }));
        var client = await connection.Client();

        var tools = await client.ListToolsAsync(cancellationToken: Token);

        Assert.DoesNotContain(tools, t => t.Name is "save" or "export_mod");
        Assert.Contains(tools, t => t.Name == "set_fields");
        Assert.DoesNotContain("save", client.ServerInstructions);
        await Assert.ThrowsAsync<McpProtocolException>(() => client.CallToolAsync("save", cancellationToken: Token).AsTask());
    }

    /// <summary>A call whose request has a progress token gets <c>notifications/progress</c> of its tail (section 5.3 of
    /// the MCP1 design), for example of an export. Each notification tells the step of the export. A notification
    /// refers to a call that still runs, so the server sends each one in its order and before the response. The test
    /// reads the lines of the server itself, because the client of the SDK can give the notifications to its progress
    /// in another order.</summary>
    [Fact]
    public async Task AnExportSendsItsProgressNotificationsInOrderBeforeItsResponse()
    {
        using var game = new ExportGame();
        var (_, session) = AgentPublishToolTests.Ready(game);
        using var _ = session;
        await using var connection = new Connection(new TestAgentHost(session));
        var (writer, reader) = connection.Raw();
        await writer.WriteLineAsync(Request(1, "initialize",
            """{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"test","version":"1"}}"""));
        Assert.Equal(1, (int)JsonNode.Parse((await reader.ReadLineAsync(Token))!)!["id"]!);
        await writer.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

        await writer.WriteLineAsync(Request(2, "tools/call",
            """{"name":"export_mod","arguments":{"formats":["drop_in"]},"_meta":{"progressToken":"export"}}"""));
        var before = new List<JsonNode>();
        JsonNode answer;
        while (true)
        {
            var line = JsonNode.Parse((await reader.ReadLineAsync(Token).AsTask().WaitAsync(TimeSpan.FromSeconds(60), Token))!)!;
            if (line["id"] != null)
            {
                answer = line;
                break;
            }
            before.Add(line);
        }

        Assert.Equal(2, (int)answer["id"]!);
        Assert.True((bool)answer["result"]!["structuredContent"]!["succeeded"]!, answer.ToJsonString());
        Assert.All(before, n => Assert.Equal(("notifications/progress", "export"),
            ((string?)n["method"], (string?)n["params"]!["progressToken"])));
        var reports = before.Select(n => n["params"]!).ToList();
        Assert.Equal([0, 1, 2, 3], reports.Select(r => (int)r["progress"]!));
        Assert.All(reports, r => Assert.Equal(3, (int)r["total"]!));
        Assert.Equal(["The export checks the mod.", "The export writes the packages.",
            "The export records the packages in the publish history.", null], reports.Select(r => (string?)r["message"]));
    }

    private static string Request(int id, string method, string parameters) =>
        $$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}","params":{{parameters}}}""";

    [Fact]
    public void TheHeadlessHostOpensTheProfileOnlyToReadAndWritesNoFile()
    {
        using var ws = SceneWorkspace.Create();
        var before = TestWorkspace.Files(ws.ModFolder("act"));

        using (var host = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act"))
        using (var editor = ws.Session("act"))
        {
            var status = AgentCalls.Ok(host, "studio_status");
            Assert.False((bool)status["can_edit"]!);
            Assert.Equal("The server without a window opened the mod act only to read (--read-only). It takes no edits.",
                (string?)status["reason"]);
            Assert.True(editor.CanEdit);
            Assert.Null(host.RepoReason);
        }

        Assert.Equal(before, TestWorkspace.Files(ws.ModFolder("act")));
        Assert.False(Directory.Exists(Path.Combine(ws.ModFolder("act"), SaveTransaction.FolderName)));
    }

    [Fact]
    public void TheHeadlessHostRunsATargetCheckInItsProcess()
    {
        using var ws = SceneWorkspace.Create();
        using var host = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");

        var check = AgentCalls.Ok(host, "check", """{ "target": "vanilla-1.1" }""");

        Assert.Equal("target", (string?)check["scope"]);
        // The synthetic base folder holds no game, so the check refuses the target with a problem.
        Assert.Equal(1, (int)check["errors"]!);
        Assert.StartsWith("The target check reads the saved files of the mods.", (string?)check["note"]);
    }

    [Fact]
    public void ATextDllThatDoesNotLoadGivesNoNames()
    {
        using var ws = SceneWorkspace.Create();
        using var host = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");

        // The synthetic base folder holds text that is not a DLL.
        Assert.Equal("", host.NameText(65537));
        Assert.Equal("", host.InfoText(65537));
        Assert.Equal(2, (int)AgentCalls.Ok(host, "list_systems")["total"]!);
    }

    [Fact]
    public async Task AClosedQueueCancelsEachNewCall()
    {
        var queue = new ToolQueue(new TestAgentHost(null));
        var waiting = queue.CallAsync("studio_status", null, null, Token);

        queue.Dispose();
        var late = queue.CallAsync("studio_status", null, null, Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late);
    }

    [Fact]
    public void TheHeadlessHostNeverEditsAModOfTheRepo()
    {
        using var ws = SceneWorkspace.Create();
        File.WriteAllText(Path.Combine(ws.Root, RepoCheck.MarkerFile), "");

        using var host = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");

        Assert.Equal("The mod 'act' is part of the OpenLancer repo, so its files are tracked files. The server without a " +
                     "window never changes this mod. Use the agent server of the editor.", host.RepoReason);
        Assert.NotNull(host.NoEditReason);
    }

    [Fact]
    public void AReadOnlySessionTakesNoLockAndFindsNoRecovery()
    {
        using var ws = SceneWorkspace.Create();
        Directory.CreateDirectory(Path.GetDirectoryName(RecoveryFile.PathOf(ws.ModFolder("act")))!);
        File.WriteAllText(RecoveryFile.PathOf(ws.ModFolder("act")), "x");

        using var session = EditSession.OpenReadOnly(ModProfile.Load(ws.ProfilePath), "act", TestWorkspace.FakeDllWriter.Instance,
            ThnScripts.Evaluator, "Only to read.");
        using var editor = ws.Session("act");

        Assert.Equal("Only to read.", session.ReadOnlyReason);
        Assert.Equal("act", session.ActiveMod!.Id);
        Assert.False(session.HasRecovery);
        Assert.False(session.HoldsLock);
        Assert.True(editor.HoldsLock);
        Assert.Equal("x", File.ReadAllText(RecoveryFile.PathOf(ws.ModFolder("act"))));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "The condition did not come true in 10 seconds.");
            await Task.Delay(10, Token);
        }
    }
}
