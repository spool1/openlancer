using System;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;
using Links = OpenLancer.Tests.MissionLinkCommandsTests;

namespace OpenLancer.Tests;

/// <summary>
/// The tool <c>mission_set_link</c> (section 7 of the mission link design): a set, a change and a remove of a link in the
/// mission list of the active mod, the inverse, a preview, a step of <c>edit_batch</c>, the versions, the refusals with
/// their detail codes and fields, and the link checks of strict mode. The data is the synthetic data of
/// <see cref="MissionLinkCommandsTests"/>.
/// </summary>
public sealed partial class AgentMissionToolTests
{
    /// <summary>A job-board link of the escort script with each field, after the linked rescue script.</summary>
    private static readonly string EscortOnTheJobBoard = $$"""
        { "script": {{Json("msn:" + Links.Escort)}}, "first_window": "after_m03", "last_window": "after_m08",
          "start": "jobboard", "base": "li01_01_base", "worth_min": 20000, "after": [ {{Json("msn:" + Links.Rescue)}} ],
          "offer": { "title": "Escort the convoy", "text": "A convoy needs an escort.",
                     "briefing": "Meet the convoy.\nTake it to the station.", "icon": 2, "reward": 8000 } }
        """;

    /// <summary>The arguments of a launch link of a script at li01_01_base, with more arguments.</summary>
    private static string LaunchLink(string script, string more = "") =>
        $$"""
        { "script": {{Json("msn:" + script)}}, "first_window": "after_m03", "start": "launch",
          "base": "li01_01_base"{{(more.Length > 0 ? ", " + more : "")}} }
        """;

    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) OpenLinks(string? actList = Links.HandList)
    {
        var ws = Links.Workspace(actList);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>The code, the detail and the field of a tool error.</summary>
    private static (string? Code, string? Detail, string? Field) Refusal(TestAgentHost host, string arguments)
    {
        var result = Call(host, "mission_set_link", arguments);
        Assert.True(result.IsError, result.Text);
        return ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]);
    }

    /// <summary>
    /// The first set makes the list with each line of the link, and puts the offer texts into the text of the mod. The
    /// call is one Undo step of the agent, and the result gives the add, the inverse and the new version of the script.
    /// One undo puts back the list, the texts and the script.
    /// </summary>
    [Fact]
    public void ASetMakesTheLinkAndItsOfferTextsInOneUndoStep()
    {
        var (ws, session, host) = OpenLinks(actList: null);
        using var _ = ws;
        var before = Links.State(session);
        var version = session.Missions.Version(Links.Escort);

        var result = Ok(host, "mission_set_link", EscortOnTheJobBoard);

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Equal($"Agent: Link {MissionFiles.Display(Links.Escort)}", (string?)result["undo_label"]);
        Assert.Equal([$"sec:{Links.ActList}#OLMission/act_escort"], Texts(result["adds"]), StringComparer.OrdinalIgnoreCase);
        Assert.Equal([
            "nickname = act_escort", @"script = MISSIONS\ACT\escort.ini", "first_window = after_m03",
            "last_window = after_m08", "start = jobboard", "base = li01_01_base", "worth_min = 20000", "after = low_rescue",
            "offer_title = $str:act_escort.offer_title", "offer_text = $str:act_escort.offer_text",
            "offer_briefing = $ifc:act_escort.offer_briefing", "offer_icon = 2", "offer_reward = 8000",
        ], Links.Lines(session, 0));
        Assert.Equal("Escort the convoy", session.CurrentText.Get(StringKind.String, "act_escort.offer_title"));
        Assert.Equal(ItemEdits.ToInfocard("Meet the convoy.\nTake it to the station."),
            session.CurrentText.Get(StringKind.Infocard, "act_escort.offer_briefing"));
        Assert.True(session.Missions.Version(Links.Escort) > version);
        Assert.Equal(session.Missions.Version(Links.Escort), (long?)result["versions"]![Links.Escort]);
        Assert.Equal("command_group", (string?)result["inverse"]!["kind"]);
        Assert.Equal(EditOrigin.Agent, session.UndoOrigin);

        session.Undo();

        Assert.Equal(before, Links.State(session));
        Assert.False(session.CanUndo);
    }

    /// <summary>A change keeps the nickname, the script value and the place of the hand-made link, and replaces all its
    /// other lines. A remove takes the link away and gives the new version of the script. A second remove gives
    /// not_found with NoLink.</summary>
    [Fact]
    public void AChangeKeepsTheNicknameAndARemoveTakesTheLinkAway()
    {
        var (ws, session, host) = OpenLinks();
        using var _ = ws;

        Ok(host, "mission_set_link", LaunchLink(Links.Lone, "\"last_window\": \"after_m05\", \"delay\": 10"));

        Assert.Equal([
            "nickname = act_lone", @"script = missions\act\lone.ini", "first_window = after_m03", "last_window = after_m05",
            "start = launch", "base = li01_01_base", "delay = 10",
        ], Links.Lines(session, 0));

        var version = session.Missions.Version(Links.Lone);
        var removed = Ok(host, "mission_set_link", $$"""{ "script": {{Json("msn:" + Links.Lone)}}, "remove": true }""");

        Assert.Equal("applied", (string?)removed["status"]);
        Assert.True(session.Missions.Version(Links.Lone) > version);
        Assert.Equal(session.Missions.Version(Links.Lone), (long?)removed["versions"]![Links.Lone]);
        Assert.Equal("nickname = my_escort", Links.Lines(session, 0)[0]);
        Assert.Single(Links.List(session).Working);
        Assert.Equal(("not_found", MissionErrors.NoLink, "script"),
            Refusal(host, $$"""{ "script": {{Json("msn:" + Links.Lone)}}, "remove": true }"""));
    }

    /// <summary>The inverse of a set and the inverse of a remove, given to mission_edit, put back W of the list and the
    /// texts of the mod.</summary>
    [Fact]
    public void TheInverseOfASetAndOfARemoveRevertsTheCall()
    {
        var (ws, session, host) = OpenLinks();
        using var _ = ws;
        var before = Links.State(session);

        var set = Ok(host, "mission_set_link", EscortOnTheJobBoard);
        Assert.NotEqual(before, Links.State(session));
        Ok(host, "mission_edit", Edit(set["inverse"]!.ToJsonString()));
        Assert.Equal(before, Links.State(session));

        var removed = Ok(host, "mission_set_link", $$"""{ "script": {{Json("msn:" + Links.Escort)}}, "remove": true }""");
        Assert.NotEqual(before, Links.State(session));
        Ok(host, "mission_edit", Edit(removed["inverse"]!.ToJsonString()));
        Assert.Equal(before, Links.State(session));
    }

    /// <summary>A preview gives the add, the inverse and the patch of the list, and changes nothing: no list, no text, no
    /// new version and no history entry.</summary>
    [Fact]
    public void APreviewOfALinkChangesNothing()
    {
        var (ws, session, host) = OpenLinks(actList: null);
        using var _ = ws;
        var before = Links.State(session);
        var version = session.Missions.Version(Links.Escort);

        var preview = Ok(host, "mission_set_link", EscortOnTheJobBoard.TrimEnd()[..^1] + """, "preview": true, "with_patch": true }""");

        Assert.Equal("previewed", (string?)preview["status"]);
        Assert.Single(Texts(preview["adds"]));
        Assert.NotNull(preview["inverse"]);
        Assert.Contains(preview["patch"]!.AsObject(), p => p.Key.Equals(Links.ActList, StringComparison.OrdinalIgnoreCase) &&
                                                         ((string?)p.Value)!.Contains("nickname = act_escort"));
        Assert.Equal(before, Links.State(session));
        Assert.Equal(version, session.Missions.Version(Links.Escort));
        Assert.Equal((false, false), (session.IsDirty, session.CanUndo));
        Assert.Empty(host.Edits);
    }

    /// <summary>A link is a step of edit_batch. A batch makes a new script with mission_edit and links it with
    /// mission_set_link in one Undo step. Each step gives its inverse, and the step of the link gives the version of the
    /// new script.</summary>
    [Fact]
    public void ABatchMakesAScriptAndLinksItInOneUndoStep()
    {
        const string fresh = @"DATA\MISSIONS\ACT\fresh.ini";
        var (ws, session, host) = OpenLinks(actList: null);
        using var _ = ws;
        var create = $$"""{ "kind": "create_script", "path": {{Json(fresh)}} }""";

        var result = Ok(host, "edit_batch", $$"""
            { "steps": [ { "tool": "mission_edit", "arguments": { "commands": [ {{create}} ] } },
                         { "tool": "mission_set_link", "arguments": {{LaunchLink(fresh)}} } ] }
            """);

        Assert.Equal("applied", (string?)result["status"]);
        var steps = result["steps"]!.AsArray();
        Assert.All(steps, s => Assert.NotNull(s!["inverse"]));
        Assert.NotNull(steps[1]!["versions"]![fresh]);
        Assert.Equal("nickname = act_fresh", Links.Lines(session, 0)[0]);

        session.Undo();

        Assert.False(session.OpenDocument(Links.ActList) is { State.Exists: true });
        Assert.False(session.OpenDocument(fresh) is { State.Exists: true });
        Assert.False(session.CanUndo);
    }

    /// <summary>
    /// Each refusal gives its code, its detail code and the argument of the error. An error of a field of the link names
    /// its argument, also a member of <c>offer</c> and a row of <c>after</c>. Nothing changes.
    /// </summary>
    [Theory]
    [InlineData("missing", "not_found", MissionErrors.ScriptNotFound, "script")]
    [InlineData("prefab", "not_found", MissionErrors.ScriptNotFound, "script")]
    [InlineData("slot", "refused", MissionErrors.SlotScript, "script")]
    [InlineData("rescue", "refused", MissionErrors.NotWholeFile, "script")]
    [InlineData("shared", "refused", MissionErrors.LowerModLink, "script")]
    [InlineData("\"last_window\": \"after_m02\"", "invalid_value", MissionErrors.LinkValue, "last_window")]
    [InlineData("\"offer\": { \"title\": \"Escort\" }", "invalid_value", MissionErrors.LinkValue, "offer.title")]
    [InlineData("\"after\": [ \"msn:DATA\\\\MISSIONS\\\\LOW\\\\rescue.ini\", \"msn:DATA\\\\MISSIONS\\\\ACT\\\\patrol.ini\" ]",
        "invalid_value", MissionErrors.AfterNotLinked, "after[1]")]
    [InlineData("\"after\": [ \"msn:DATA\\\\MISSIONS\\\\M01A\\\\m01a.ini\" ]", "invalid_value",
        MissionErrors.AfterNotLinked, "after[0]")]
    [InlineData("\"after\": [ \"msn:DATA\\\\MISSIONS\\\\ACT\\\\escort.ini\" ]", "invalid_value", MissionErrors.LinkLoop,
        "after")]
    [InlineData("\"after\": [ \"obj:li01_01_base\" ]", "invalid_argument", null, "after[0]")]
    [InlineData("\"remove\": true", "invalid_argument", ToolInput.BadArgument, "first_window")]
    [InlineData("\"offer\": { \"icon\": 7 }", "invalid_argument", ToolInput.BadArgument, "offer.icon")]
    public void EachRefusalNamesItsArgument(string more, string code, string? detail, string field)
    {
        var (ws, session, host) = OpenLinks();
        using var _ = ws;
        var before = Links.State(session);
        var arguments = more switch
        {
            "missing" => LaunchLink(@"DATA\MISSIONS\ACT\nowhere.ini"),
            "prefab" => LaunchLink(Links.Escort).Replace(Json("msn:" + Links.Escort), "\"prefab:builtin:patrol\""),
            "slot" => LaunchLink(Links.SlotScript),
            "rescue" => LaunchLink(Links.Rescue),
            "shared" => LaunchLink(Links.Shared),
            _ => LaunchLink(Links.Escort, more),
        };

        var (gotCode, gotDetail, gotField) = Refusal(host, arguments);

        Assert.Equal((code, field), (gotCode, gotField));
        if (detail != null)
            Assert.Equal(detail, gotDetail);
        Assert.Equal(before, Links.State(session));
    }

    /// <summary>
    /// The target of a refusal of a script is the <c>msn:</c> reference of that script, so an agent can read it with
    /// <c>get_mission</c>. The message names the script by its path below the data folder.
    /// </summary>
    [Theory]
    [InlineData("slot", Links.SlotScript)]
    [InlineData("rescue", Links.Rescue)]
    [InlineData("shared", Links.Shared)]
    [InlineData("after", Links.Patrol)]
    [InlineData("remove", Links.Patrol)]
    public void TheTargetOfARefusalIsTheReferenceOfTheScript(string more, string script)
    {
        var (ws, _, host) = OpenLinks();
        using var __ = ws;
        var arguments = more switch
        {
            "after" => LaunchLink(Links.Escort, $"\"after\": [ {Json("msn:" + script)} ]"),
            "remove" => $$"""{ "script": {{Json("msn:" + script)}}, "remove": true }""",
            _ => LaunchLink(script),
        };

        var result = Call(host, "mission_set_link", arguments);

        Assert.True(result.IsError, result.Text);
        Assert.Equal("msn:" + script, (string?)result.Content["target"], ignoreCase: true);
        Assert.Contains($"script {MissionFiles.Display(script)} ", (string?)result.Content["message"],
            StringComparison.OrdinalIgnoreCase);
        var read = Call(host, "get_mission", $$"""{ "script": {{Json((string)result.Content["target"]!)}} }""");
        Assert.False(read.IsError, read.Text);
    }

    /// <summary>A job-board link without its briefing and its icon names <c>offer.briefing</c>, and a delay of a
    /// job-board link names <c>delay</c>.</summary>
    [Fact]
    public void AJobBoardLinkWithoutItsOfferOrWithADelayNamesTheArgument()
    {
        var (ws, _, host) = OpenLinks();
        using var __ = ws;
        var jobBoard = LaunchLink(Links.Escort, "\"offer\": { \"title\": \"Escort\", \"text\": \"A convoy.\" }")
            .Replace("\"launch\"", "\"jobboard\"");

        Assert.Equal(("invalid_value", MissionErrors.LinkValue, "offer.briefing"), Refusal(host, jobBoard));
        Assert.Equal(("invalid_value", MissionErrors.LinkValue, "delay"),
            Refusal(host, EscortOnTheJobBoard.TrimEnd()[..^1] + """, "delay": 5 }"""));
    }

    /// <summary>
    /// Strict mode also covers the link checks of the lists, as for mission_edit. A base that the game data does not
    /// have is a new error, so the call gives new_errors, and nothing changes. The commands of mission_edit get the same
    /// refusal.
    /// </summary>
    [Fact]
    public void ANewErrorOfTheLinkChecksRefusesTheCall()
    {
        var (ws, session, host) = OpenLinks(Links.HandList + "\nafter = act_lone\n");
        using var _ = ws;
        var before = Links.State(session);
        var nowhere = $$"""
            { "kind": "set_mission_link", "script": {{Json("msn:" + Links.Patrol)}}, "first_window": "after_m03",
              "start": "launch", "base": "zz_nowhere" }
            """;

        Assert.Equal(("new_errors", MissionErrors.NewErrors, null),
            Refusal(host, LaunchLink(Links.Patrol).Replace("li01_01_base", "zz_nowhere")));
        var error = Error(host, "mission_edit", $$"""{ "commands": [ {{nowhere}} ] }""");
        Assert.Equal(("new_errors", MissionErrors.NewErrors), (error.Code, error.Detail));
        Assert.Equal(before, Links.State(session));
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// A remove of a link that another link waits for is not a new error (issue #112). The "after" line of the other
    /// link stays and shows "Missing", so the call asks for confirm: true, as each delete that leaves "Missing" lines
    /// does (decision D712). With confirm: true it applies: missing names the line, new_problems gives L04, the check
    /// gives the error, and the link of the other script gives the nickname in after_missing. One Undo gives the link
    /// back. remove_mission_link and delete_script of mission_edit work in the same way.
    /// </summary>
    [Fact]
    public void ARemoveOfALinkThatAnotherLinkWaitsForAsksForAConfirmationAndLeavesAMissingLine()
    {
        var (ws, session, host) = OpenLinks(Links.HandList + "\nafter = act_lone\n");
        using var _ = ws;
        var before = Links.State(session);
        var removeLone = $$"""{ "script": {{Json("msn:" + Links.Lone)}}, "remove": true }""";

        var asked = Error(host, "mission_set_link", removeLone);
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asked.Code, asked.Detail));
        Assert.StartsWith("After this edit, 1 line names an item that is gone. The line shows \"Missing\"", asked.Message);
        Assert.Equal(before, Links.State(session));
        var preview = Ok(host, "mission_set_link", removeLone.TrimEnd('}') + """, "preview": true }""");
        Assert.Equal(("previewed", true), ((string?)preview["status"], (bool?)preview["needs_confirmation"]));

        var removed = Ok(host, "mission_set_link", removeLone.TrimEnd('}') + """, "confirm": true }""");

        Assert.Equal("applied", (string?)removed["status"]);
        var missing = Assert.Single(removed["missing"]!.AsArray())!;
        Assert.Equal($"sec:{Links.ActList}#OLMission/my_escort", (string?)missing["ref"], ignoreCase: true);
        Assert.Equal(("after", true), ((string?)missing["key"], (bool?)missing["blocks_save"]));
        Assert.Contains("L04", Rules(removed["new_problems"]));
        Assert.Contains("after = act_lone", Links.Lines(session, 0));
        var check = Ok(host, "check");
        Assert.True((bool)check["save_blocked"]!);
        Assert.Contains(check["problems"]!.AsArray(), p => ((string?)p!["message"])!.Contains("names 'act_lone'"));
        var link = Ok(host, "get_mission", $$"""{ "script": {{Json("msn:" + Links.Escort)}} }""")["summary"]!["link"]!;
        Assert.Equal(["act_lone"], Texts(link["after_missing"]));
        Assert.Empty(link["after"]!.AsArray());

        session.Undo();
        Assert.Equal(before, Links.State(session));
        foreach (var command in new[]
                 {
                     $$"""{ "kind": "remove_mission_link", "script": {{Json("msn:" + Links.Lone)}} }""",
                     $$"""{ "kind": "delete_script", "script": {{Json("msn:" + Links.Lone)}} }""",
                 })
        {
            var edit = Error(host, "mission_edit", $$"""{ "commands": [ {{command}} ] }""");
            Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (edit.Code, edit.Detail));
            var applied = Ok(host, "mission_edit", $$"""{ "commands": [ {{command}} ], "confirm": true }""");
            Assert.Single(applied["missing"]!.AsArray());
            session.Undo();
            Assert.Equal(before, Links.State(session));
        }
    }

    /// <summary>
    /// In edit_batch, strict mode reads the net result of all steps. A step with a base that does not exist and no later
    /// fix refuses the whole batch with new_errors, and nothing changes. A step that removes a link that another link
    /// waits for needs confirm: true in its arguments. A later step can take the wait away.
    /// </summary>
    [Fact]
    public void ABatchChecksTheLinksOfItsNetResult()
    {
        var (ws, session, host) = OpenLinks(Links.HandList + "\nafter = act_lone\n");
        using var _ = ws;
        var before = Links.State(session);
        var removeLone = $$"""{ "script": {{Json("msn:" + Links.Lone)}}, "remove": true }""";

        var bad = Error(host, "edit_batch", $$"""
            { "steps": [ { "tool": "mission_set_link", "arguments": {{LaunchLink(Links.Patrol).Replace("li01_01_base", "zz_nowhere")}} },
                         { "tool": "mission_set_link", "arguments": {{LaunchLink(Links.Lone)}} } ] }
            """);
        var asked = Error(host, "edit_batch", $$"""
            { "steps": [ { "tool": "mission_set_link", "arguments": {{removeLone}} } ] }
            """);

        Assert.Equal(("new_errors", MissionErrors.NewErrors), (bad.Code, bad.Detail));
        Assert.Equal(("step_failed", EditTools.ConfirmChanges), (asked.Code, asked.Detail));
        Assert.Equal(before, Links.State(session));

        var result = Ok(host, "edit_batch", $$"""
            { "steps": [ { "tool": "mission_set_link", "arguments": {{removeLone.TrimEnd('}') + """, "confirm": true }"""}} },
                         { "tool": "mission_set_link", "arguments": {{LaunchLink(Links.Escort)}} } ] }
            """);

        Assert.Equal("applied", (string?)result["status"]);
        Assert.Single(Links.List(session).Working);
        Assert.DoesNotContain("after = act_lone", Links.Lines(session, 0));
        Assert.DoesNotContain(Rules(result["new_problems"]), r => r is "L01" or "L02" or "L04");
    }

    /// <summary>A new warning of the link checks comes in new_problems with its rule, and the call applies. A link
    /// problem that the call fixes comes in fixed_problems. The script rules of a linked script come in new_problems
    /// too.</summary>
    [Fact]
    public void TheResultGivesTheNewAndTheFixedLinkProblems()
    {
        const string badBase = """
            [OLMission]
            nickname = act_lone
            script = missions\act\lone.ini
            first_window = after_m04
            start = launch
            base = zz_nowhere
            """;
        var (ws, _, host) = OpenLinks(badBase);
        using var __ = ws;

        var worth = Ok(host, "mission_set_link", LaunchLink(Links.Escort, "\"worth_min\": 2000000000"));
        var fixedBase = Ok(host, "mission_set_link", LaunchLink(Links.Lone));

        Assert.Equal("applied", (string?)worth["status"]);
        Assert.Contains("L08", Rules(worth["new_problems"]));
        Assert.Contains("L09", Rules(worth["new_problems"]));
        Assert.Contains("L02", Rules(fixedBase["fixed_problems"]));
    }

    /// <summary>A hidden group Missions and Pause refuse the tool, as they refuse the other mission tools. Nothing
    /// changes.</summary>
    [Fact]
    public void AHiddenGroupAndPauseRefuseTheLinkTool()
    {
        var (ws, session, host) = OpenLinks();
        using var _ = ws;

        host.Hidden.Add(ToolGroup.Missions);
        var hidden = Error(host, "mission_set_link", LaunchLink(Links.Escort));
        host.Hidden.Clear();
        host.TestPaused = true;
        var paused = Error(host, "mission_set_link", LaunchLink(Links.Escort));

        Assert.Equal(("not_available", "GroupHidden"), (hidden.Code, hidden.Detail));
        Assert.Equal(("paused", "Paused"), (paused.Code, paused.Detail));
        Assert.Equal(0, session.Revision);
    }
}
