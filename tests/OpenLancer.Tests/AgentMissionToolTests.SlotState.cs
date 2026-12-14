using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Missions;
using Xunit;
using static OpenLancer.Tests.AgentCalls;
using Links = OpenLancer.Tests.MissionLinkCommandsTests;

namespace OpenLancer.Tests;

/// <summary>
/// The slot state of the scripts in the agent tools (section 7 of the mission link design, box 7 of the issue):
/// <c>list_missions</c> gives the slot state and the link of each script, and with <c>order: true</c> the story order.
/// <c>get_mission</c> gives them in its summary, with the problems of the link. The result of <c>create_script</c> tells
/// how to play each new script. The data is the synthetic data of <see cref="MissionLinkCommandsTests"/>.
/// </summary>
public sealed partial class AgentMissionToolTests
{
    private const string Fresh = @"DATA\MISSIONS\ACT\fresh.ini";

    /// <summary>The play text of a script without a story slot and without a link.</summary>
    private const string NotLinkedPlay =
        "This script has no story slot and no link. mission_play and F5 play it at its mission start at stage 42, " +
        "after the story. Link it with mission_set_link to start it in the story.";

    /// <summary>The play text of the fresh script with the launch link of <see cref="LaunchLink"/>.</summary>
    private static string LinkedPlay(string baseText) =>
        "The link act_fresh starts this script in the story. Windows: After Mission 3 or later. " +
        $"Start: At a launch from {baseText}, after 3 s. mission_play and F5 play it at its mission start at stage 12, " +
        "the stage of the first window.";

    private static string CreateFresh => $$"""{ "kind": "create_script", "path": {{Json(Fresh)}} }""";

    /// <summary>The rows of list_missions by their reference.</summary>
    private static JsonObject Row(JsonObject result, string script) =>
        result["scripts"]!.AsArray().Single(r => (string?)r!["ref"] == "msn:" + script)!.AsObject();

    /// <summary>
    /// Each row of list_missions gives its slot state. A slot row keeps its slot and has no link. A linked row gives its
    /// link in the form of the arguments of mission_set_link: the scripts of after as msn: references, and the offer
    /// texts as plain text. A link of a lower mod names its mod. A script that no list links is not_linked.
    /// </summary>
    [Fact]
    public void EachRowOfTheListGivesItsSlotStateAndItsLink()
    {
        var (ws, _, host) = OpenLinks(Links.HandList + "\nafter = act_lone\nafter = gone_mission\n");
        using var _ = ws;
        host.Names[1234] = "Escort the convoy";

        var result = Ok(host, "list_missions");

        var slot = Row(result, Links.SlotScript);
        Assert.Equal(("story_slot", "M01a"), ((string?)slot["slot_state"], (string?)slot["slot"]));
        Assert.Null(slot["link"]);
        Assert.Equal("not_linked", (string?)Row(result, Links.Patrol)["slot_state"]);
        Assert.Null(Row(result, Links.Patrol)["link"]);
        var lone = Row(result, Links.Lone)["link"]!;
        Assert.Equal(("act_lone", "act", "after_m04", "after_story", "launch", "li01_01_base"),
            ((string?)lone["nickname"], (string?)lone["mod"], (string?)lone["first_window"], (string?)lone["last_window"],
                (string?)lone["start"], (string?)lone["base"]));
        Assert.Equal(3, (double)lone["delay"]!);
        Assert.Null(lone["offer"]);
        Assert.Null(lone["after_missing"]);
        var escort = Row(result, Links.Escort);
        Assert.Equal("linked", (string?)escort["slot_state"]);
        var link = escort["link"]!;
        Assert.Equal(("my_escort", "jobboard"), ((string?)link["nickname"], (string?)link["start"]));
        Assert.Null(link["delay"]);
        Assert.Equal(["msn:" + Links.Lone], Texts(link["after"]));
        Assert.Equal(["gone_mission"], Texts(link["after_missing"]));
        // The title has a text id of the game data. The saved texts of the mod have text ids that the test host does not
        // know.
        Assert.Equal(("Escort the convoy", 2, 0),
            ((string?)link["offer"]!["title"], (int)link["offer"]!["icon"]!, (int)link["offer"]!["reward"]!));
        Assert.Equal(("linked", "low"), ((string?)Row(result, Links.Shared)["slot_state"],
            (string?)Row(result, Links.Shared)["link"]!["mod"]));
    }

    /// <summary>
    /// With order: true, list_missions gives the rows in story order, and story_order gives the parts of the story
    /// order of the Missions tab: each story mission, each story window with the new missions whose first window it is,
    /// also a window without new missions, and the scripts without a link last.
    /// </summary>
    [Fact]
    public void TheStoryOrderGivesTheMissionsTheWindowsAndTheScriptsWithoutALink()
    {
        var (ws, _, host) = OpenLinks();
        using var _ = ws;

        var result = Ok(host, "list_missions", """{ "order": true }""");

        var parts = result["story_order"]!.AsArray().Select(p => p!.AsObject()).ToList();
        Assert.Equal([
            ("mission", null), ("window", "after_m01"), ("window", "after_m02"), ("window", "after_m03"),
            ("window", "after_m04"), ("window", "after_m05"), ("window", "after_m07"), ("window", "after_m08"),
            ("window", "after_story"), ("not_linked", null),
        ], parts.Select(p => ((string?)p["kind"], (string?)p["window"])));
        Assert.Equal(("Mission 1", MissionStoryOrder.NotLinked), ((string?)parts[0]["title"], (string?)parts[^1]["title"]));
        Assert.Equal("Free time after Mission 1 (stage 5)", (string?)parts[1]["title"]);
        Assert.Empty(parts[1]["scripts"]!.AsArray());
        Assert.Equal(["msn:" + Links.Rescue, "msn:" + Links.Shared], Texts(parts[2]["scripts"]));
        Assert.Equal(["msn:" + Links.Escort], Texts(parts[3]["scripts"]));
        Assert.Equal(["msn:" + Links.Patrol], Texts(parts[^1]["scripts"]));
        Assert.All(parts, p => Assert.False(string.IsNullOrEmpty((string?)p["text"])));
        // The rows come in the order of the parts.
        Assert.Equal(parts.SelectMany(p => Texts(p["scripts"])),
            result["scripts"]!.AsArray().Select(r => (string?)r!["ref"]));
        Assert.Null(Ok(host, "list_missions")["story_order"]);
    }

    /// <summary>get_mission gives the slot state and the link of a script in its summary. Its problems include the
    /// problems of the link, for example a base that does not exist. get_item on the script gives the same
    /// summary.</summary>
    [Fact]
    public void TheSummaryOfAScriptGivesItsSlotStateItsLinkAndTheProblemsOfTheLink()
    {
        var (ws, _, host) = OpenLinks(Links.HandList.Replace("""
            first_window = after_m04
            start = launch
            base = li01_01_base
            """, """
            first_window = after_m04
            start = launch
            base = no_such_base
            """, System.StringComparison.Ordinal));
        using var _ = ws;
        string Script(string path) => $$"""{ "script": {{Json("msn:" + path)}} }""";

        var lone = Ok(host, "get_mission", Script(Links.Lone))["summary"]!;
        var patrol = Ok(host, "get_mission", Script(Links.Patrol))["summary"]!;
        var slot = Ok(host, "get_mission", Script(Links.SlotScript))["summary"]!;
        var item = Ok(host, "get_item", $$"""{ "ref": {{Json("msn:" + Links.Lone)}} }""")["mission_script"]!;

        Assert.Equal(("linked", "act_lone", "no_such_base"),
            ((string?)lone["slot_state"], (string?)lone["link"]!["nickname"], (string?)lone["link"]!["base"]));
        Assert.Contains(lone["problems"]!.AsArray(), p => (string?)p!["rule"] == "L02");
        Assert.Equal(("not_linked", null), ((string?)patrol["slot_state"], patrol["link"]));
        Assert.Equal(("story_slot", "M01a"), ((string?)slot["slot_state"], (string?)slot["slot"]));
        Assert.True(JsonNode.DeepEquals(lone["link"], item["link"]));
    }

    /// <summary>A link that mission_set_link wrote reads back in the form of its arguments: get_mission gives the
    /// offer texts as plain text, also the briefing with one paragraph on each line.</summary>
    [Fact]
    public void TheLinkOfASetReadsBackInTheFormOfTheArguments()
    {
        var (ws, _, host) = OpenLinks(actList: null);
        using var _ = ws;
        Ok(host, "mission_set_link", EscortOnTheJobBoard);

        var link = Ok(host, "get_mission", $$"""{ "script": {{Json("msn:" + Links.Escort)}} }""")["summary"]!["link"]!;

        Assert.Equal(("act_escort", "after_m03", "after_m08", "jobboard", 20000),
            ((string?)link["nickname"], (string?)link["first_window"], (string?)link["last_window"],
                (string?)link["start"], (int)link["worth_min"]!));
        Assert.Equal(["msn:" + Links.Rescue], Texts(link["after"]));
        Assert.Equal(("Escort the convoy", "A convoy needs an escort.", "Meet the convoy.\nTake it to the station.", 2, 8000),
            ((string?)link["offer"]!["title"], (string?)link["offer"]!["text"], (string?)link["offer"]!["briefing"],
                (int)link["offer"]!["icon"]!, (int)link["offer"]!["reward"]!));
    }

    /// <summary>The result of create_script gives in play how to play the new script. A script without a link plays
    /// after the story, and the text tells how to link it. A preview gives the text too, and a call without a new script
    /// gives no play.</summary>
    [Fact]
    public void ANewScriptWithoutALinkTellsHowToPlayAndLinkIt()
    {
        var (ws, session, host) = OpenLinks(actList: null);
        using var _ = ws;

        var preview = Ok(host, "mission_edit", $$"""{ "commands": [ {{CreateFresh}} ], "preview": true }""");
        var result = Ok(host, "mission_edit", $$"""{ "commands": [ {{CreateFresh}} ] }""");
        var other = Ok(host, "mission_set_link", LaunchLink(Fresh));

        Assert.Equal(NotLinkedPlay, (string?)preview["play"]![Fresh]);
        Assert.Equal(NotLinkedPlay, (string?)result["play"]![Fresh]);
        Assert.Single(result["play"]!.AsObject());
        Assert.Null(other["play"]);
        Assert.True(session.CanUndo);
    }

    /// <summary>A new script that the same call links gets the windows and the start of its link, with the name of the
    /// base. In edit_batch, the batch gives the text after the last step, and the steps give none.</summary>
    [Fact]
    public void ANewScriptWithALinkTellsItsWindowsAndItsStart()
    {
        var (ws, _, host) = OpenLinks(actList: null);
        using var _ = ws;
        var link = $$"""
            { "kind": "set_mission_link", "script": {{Json("msn:" + Fresh)}}, "first_window": "after_m03",
              "start": "launch", "base": "li01_01_base" }
            """;

        var edit = Ok(host, "mission_edit", $$"""{ "commands": [ {{CreateFresh}}, {{link}} ], "preview": true }""");
        var batch = Ok(host, "edit_batch", $$"""
            { "steps": [ { "tool": "mission_edit", "arguments": { "commands": [ {{CreateFresh}} ] } },
                         { "tool": "mission_set_link", "arguments": {{LaunchLink(Fresh)}} } ] }
            """);

        Assert.Equal(LinkedPlay("li01_01_base"), (string?)edit["play"]![Fresh]);
        Assert.Equal(LinkedPlay("li01_01_base"), (string?)batch["play"]![Fresh]);
        Assert.All(batch["steps"]!.AsArray(), s => Assert.Null(s!["play"]));
    }

    /// <summary>The start of the play text names a base by its name in the game data.</summary>
    [Fact]
    public void ThePlayTextNamesTheBaseByItsName()
    {
        using var ws = Links.Workspace(actList: null);
        ws.WriteBase(@"DATA\UNIVERSE\universe.ini",
            "[System]\nnickname = li01\n\n[Base]\nnickname = li01_01_base\nstrid_name = 5001\n");
        var host = new TestAgentHost(ws.Session("act"));
        host.Names[5001] = "Planet Manhattan";

        var result = Ok(host, "edit_batch", $$"""
            { "steps": [ { "tool": "mission_edit", "arguments": { "commands": [ {{CreateFresh}} ] } },
                         { "tool": "mission_set_link", "arguments": {{LaunchLink(Fresh)}} } ] }
            """);

        Assert.Equal(LinkedPlay("Planet Manhattan"), (string?)result["play"]![Fresh]);
    }

    /// <summary>A new script at the path of a story slot that the game data does not have gives the text of the story
    /// slot: the game code starts it in the story.</summary>
    [Fact]
    public void ANewScriptOfAStorySlotTellsItsSlot()
    {
        const string slotPath = @"DATA\MISSIONS\M02\m02.ini";
        var (ws, _, host) = OpenLinks(actList: null);
        using var _ = ws;

        var result = Ok(host, "mission_edit",
            $$"""{ "commands": [ { "kind": "create_script", "path": {{Json(slotPath)}} } ], "preview": true }""");

        Assert.Matches(@"^The game starts this script as the story mission of slot M02\. mission_play and F5 play it at " +
                       @"its mission start at stage \d+\.$", (string?)result["play"]![slotPath]);
    }

    /// <summary>A list that names the path of a new script with a link that the game skips gives the text of a skipped
    /// link: the game never starts the script, and get_mission gives the problems.</summary>
    [Fact]
    public void ANewScriptWhoseLinkTheGameSkipsTellsIt()
    {
        var (ws, _, host) = OpenLinks(Links.HandList + """


            [OLMission]
            nickname = act_fresh
            script = missions\act\fresh.ini
            first_window = after_m03
            start = nowhere
            base = li01_01_base
            """);
        using var _ = ws;

        var result = Ok(host, "mission_edit", $$"""{ "commands": [ {{CreateFresh}} ], "preview": true }""");

        Assert.Equal(
            "A mission list names this script, but the game skips the link. get_mission gives the problems of the link. " +
            "mission_play and F5 play the script at its mission start at stage 42, after the story.",
            (string?)result["play"]![Fresh]);
    }
}
