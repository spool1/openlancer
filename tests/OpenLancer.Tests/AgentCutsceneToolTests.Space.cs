using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The space read parts of <c>get_cutscene</c> and <c>list_cutscenes</c> (section E.5 of the space cutscene design):
/// <c>plays_in</c> and <c>space_problems</c>, the input <c>system</c> and the output <c>space</c>. The headless host
/// has no loaded game data, so the tools read the INI lines of W. The install is the install of
/// <see cref="PointRefsTests"/>: the trigger t1 plays a.thn, t2 plays b.thn and t3 plays c.thn in Zz02.
/// </summary>
public sealed partial class AgentCutsceneToolTests
{
    internal const string BarFile = @"DATA\UNIVERSE\SYSTEMS\ZZ02\BASES\ROOMS\zz02_01_bar.ini";

    /// <summary>The install of <see cref="PointRefsTests"/> with a room Bar of Zz02_01_Base whose start script is d.thn,
    /// a fixture of the bar whose fidget is d.thn, a fidget of the generic scripts that is c.thn, and the room script
    /// e.thn.</summary>
    internal static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) OpenPlays()
    {
        var ws = PointRefsTests.Install();
        ws.WriteBase(@"DATA\UNIVERSE\SYSTEMS\ZZ02\BASES\zz02_01_base.ini",
            "[Room]\nnickname = Bar\nfile = Universe\\Systems\\Zz02\\Bases\\Rooms\\zz02_01_bar.ini\n");
        ws.WriteBase(BarFile, "[CharacterPlacement]\nname = Zg/PC/Player/01/A/Stand\nstart_script = missions\\mx01\\d.thn\n");
        ws.WriteBase(@"DATA\MISSIONS\mbases.ini", "[MBase]\nnickname = zz02_01_base\n[MRoom]\nnickname = bar\n" +
                                                 "fixture = zz_bartender, Zs/NPC/Bartender/01/A/Stand, missions\\mx01\\d.thn, bartender\n");
        ws.WriteBase(@"DATA\SCRIPTS\GenericScripts.ini",
            "[GenericScripts]\nset_segment = fidget\nscript = missions\\mx01\\c.thn\n");
        ws.WriteBase(@"DATA\MISSIONS\MX01\e.thn", ThnSessions.Script);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    /// <summary>An unsaved edit that adds a line of d.thn with the anchor zz_escort to the trigger t2.</summary>
    internal static EditCommand AddLineOfD() => MissionTestData.Raw(EditCommand.SetLinesFromText(
        new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t2")), "Act_CallThorn",
        [@"missions\mx01\b.thn, zz_escort", @"missions\mx01\d.thn, zz_escort"]));

    private static JsonArray PlaysIn(TestAgentHost host, string path) =>
        Ok(host, "get_cutscene", $$"""{ "ref": {{Json("thn:" + path)}}, "limit": 1 }""")["plays_in"]!.AsArray();

    private static string Context(JsonNode? context) =>
        string.Join("|", new[] { "kind", "base", "room", "role", "spot", "system", "trigger", "main_object" }
            .Select(k => (string?)context![k] ?? "-"));

    /// <summary>
    /// <c>plays_in</c> gives the room, the fidget and the space contexts of a script on the headless host, the rooms in
    /// the order of the INI files. A room line gives its base, its room and its role. A fixture gives the fidget with its spot. An unsaved mission line gives a
    /// space context with its system, its trigger and its anchor at once, and its undo removes it. A fidget of the
    /// generic scripts has no room.
    /// </summary>
    [Fact]
    public void PlaysInGivesTheRoomTheFidgetAndTheUnsavedSpaceContexts()
    {
        var (ws, session, host) = OpenPlays();
        using var _ = ws;
        string[] rooms =
        [
            "fidget|zz02_01_base|bar|-|Zs/NPC/Bartender/01/A/Stand|-|-|-",
            "room|Zz02_01_Base|Bar|start|-|-|-|-",
        ];

        Assert.Equal(rooms, PlaysIn(host, PointRefsTests.ScriptD).Select(Context));

        session.Execute(AddLineOfD());

        Assert.Equal([.. rooms, $"space|-|-|-|-|Zz02|trg:{SpaceScenesTests.MissionPath}#t2|zz_escort"],
            PlaysIn(host, PointRefsTests.ScriptD).Select(Context));
        Assert.Equal(["fidget|-|-|-|-|-|-|-", $"space|-|-|-|-|Zz02|trg:{SpaceScenesTests.MissionPath}#t3|zz02_ring_1"],
            PlaysIn(host, PointRefsTests.ScriptC).Select(Context));

        session.Undo();

        Assert.Equal(rooms, PlaysIn(host, PointRefsTests.ScriptD).Select(Context));
        Assert.Empty(PlaysIn(host, @"DATA\MISSIONS\MX01\e.thn"));
    }

    /// <summary>
    /// <c>space_problems</c> gives the problems of the space checks of a space script, each with the reference of the
    /// script and no note. A SOUND in a script that plays only in space gives a warning. The same SOUND in a script that
    /// a room also plays gives none. A room script has no space problems, also without a cut.
    /// </summary>
    [Fact]
    public void SpaceProblemsGiveTheChecksOfASpaceScript()
    {
        var (ws, _, host) = OpenPlays();
        using var _ = ws;
        JsonArray Problems(string path) =>
            Ok(host, "get_cutscene", $$"""{ "ref": {{Json("thn:" + path)}}, "limit": 1 }""")["space_problems"]!.AsArray();
        string AddSound(string path) => $$"""
            { "cutscene": {{Json("thn:" + path)}}, "type": "SOUND", "name": "Boom" }
            """;

        Assert.Empty(Problems(PointRefsTests.ScriptA));
        Ok(host, "cutscene_add_entity", AddSound(PointRefsTests.ScriptA));
        Ok(host, "cutscene_add_entity", AddSound(PointRefsTests.ScriptD));

        var warning = Assert.Single(Problems(PointRefsTests.ScriptA))!;
        Assert.Equal(("warning", SpaceCutsceneChecks.StandInsRule, "thn:" + PointRefsTests.ScriptA),
            ((string?)warning["severity"], (string?)warning["rule"], (string?)warning["ref"]));
        Assert.StartsWith("Cutscene 'a' plays only in space and has SOUND entities.", (string?)warning["message"]);
        Assert.Null(warning["note"]);
        Assert.Empty(Problems(PointRefsTests.ScriptD));
        Assert.Empty(Problems(@"DATA\MISSIONS\MX01\e.thn"));
    }

    /// <summary>
    /// <c>list_cutscenes</c> with <c>system</c> gives only the scripts that a mission line of W plays in that system,
    /// with any letter case and also by its <c>system:</c> reference. An unsaved line counts at once. A system that the
    /// data does not have gives <c>not_found</c>. The output <c>space</c> is true for a space script.
    /// </summary>
    [Fact]
    public void ListCutscenesFiltersBySystemAndGivesTheKind()
    {
        var (ws, session, host) = OpenPlays();
        using var _ = ws;
        string[] Paths(string arguments) =>
            Ok(host, "list_cutscenes", arguments)["rows"]!.AsArray().Select(r => (string)r!["path"]!).ToArray();
        const string folder = @"DATA\MISSIONS\MX01\";

        Assert.Equal([PointRefsTests.ScriptA, PointRefsTests.ScriptB, PointRefsTests.ScriptC],
            Paths("""{ "system": "zz02" }"""));
        Assert.Empty(Paths("""{ "system": "system:Zz01" }"""));
        Assert.Equal("not_found", Error(host, "list_cutscenes", """{ "system": "Qq99" }""").Code);

        session.Execute(AddLineOfD());

        Assert.Equal([PointRefsTests.ScriptA, PointRefsTests.ScriptB, PointRefsTests.ScriptC, PointRefsTests.ScriptD],
            Paths("""{ "system": "Zz02" }"""));
        var rows = Ok(host, "list_cutscenes", """{ "text": "missions\\mx01" }""")["rows"]!.AsArray();
        Assert.Equal([("a", true), ("b", true), ("c", true), ("d", true), ("e", false)],
            rows.Select(r => (((string)r!["path"]!)[folder.Length..^4], (bool)r["space"]!)));
    }

    /// <summary>
    /// <c>used_by</c> gives each INI line of W that names the script, with its file, its section, its key and the
    /// reference of its section. A mission line gives the <c>trg:</c> reference of its trigger. An unsaved line shows at
    /// once, and its undo removes it. A script that no line names gives no row. <c>used_by</c> gives at most the default
    /// number of rows of a list, and <c>used_by_total</c> gives the number of all lines.
    /// </summary>
    [Fact]
    public void UsedByGivesTheLinesThatNameTheScriptWithTheUnsavedLines()
    {
        var (ws, session, host) = OpenPlays();
        using var _ = ws;
        string[] UsedBy(string path) =>
        [
            .. Ok(host, "get_cutscene", $$"""{ "ref": {{Json("thn:" + path)}}, "limit": 1 }""")["used_by"]!.AsArray()
                .Select(r => string.Join("|", new[] { "file", "section", "key", "ref" }.Select(k => (string?)r![k]))),
        ];
        string[] lines =
        [
            @"DATA\MISSIONS\mbases.ini|MRoom|fixture|sec:DATA\MISSIONS\mbases.ini#MBase/zz02_01_base>MRoom/bar",
            $@"{BarFile}|CharacterPlacement|start_script|sec:{BarFile}#CharacterPlacement",
        ];

        Assert.Equal(lines, UsedBy(PointRefsTests.ScriptD));

        session.Execute(AddLineOfD());

        // The lines come in the order of the INI files.
        Assert.Equal([lines[0], $"{SpaceScenesTests.MissionPath}|Trigger|Act_CallThorn|trg:{SpaceScenesTests.MissionPath}#t2",
            lines[1]], UsedBy(PointRefsTests.ScriptD));

        session.Undo();

        Assert.Equal(lines, UsedBy(PointRefsTests.ScriptD));
        Assert.Empty(UsedBy(@"DATA\MISSIONS\MX01\e.thn"));

        host.TestLimits = new AgentLimits { ListRows = 1 };
        var first = Ok(host, "get_cutscene", $$"""{ "ref": {{Json("thn:" + PointRefsTests.ScriptD)}}, "limit": 1 }""");
        Assert.Equal(@"DATA\MISSIONS\mbases.ini", (string?)Assert.Single(first["used_by"]!.AsArray())!["file"]);
        Assert.Equal(2, (int)first["used_by_total"]!);
    }
}
