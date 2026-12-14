using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using Xunit;
using static OpenLancer.Tests.LinkCheckData;

namespace OpenLancer.Tests;

/// <summary>
/// The link checks of the missions outside the story slots: the rules of the sections of the mission lists, also of a
/// section that the engine reader skips, and the rules of the scripts that a link of the active mod names.
/// </summary>
public sealed class MissionLinkChecksTests
{
    [Fact]
    public void AGoodLinkAndItsScriptGetNoProblem()
    {
        using var ws = Workspace(GoodLink);
        var session = ws.Session("act");

        Assert.Empty(session.Missions.LinkChecks());
        Assert.DoesNotContain(session.Missions.Model(Good).Problems, IsLinkProblem);
        Assert.DoesNotContain(session.Missions.Queries.GetProblems(new ScriptRef(Good)), p => IsLinkRule(p.Rule));
    }

    [Theory]
    [InlineData("L01", @"script = missions\act\nothing.ini")]
    [InlineData("L02", "base = li99_99_base")]
    [InlineData("L03", @"script = missions\act\a_script_with_a_very_long_name_that_the_game_cannot_open.ini")]
    [InlineData("L04", "after = act_nobody")]
    [InlineData("L05", "first_window = after_m05", "last_window = after_m02")]
    [InlineData("L07", "test = true")]
    [InlineData("L08", "worth_min = 15700")]
    [InlineData("L14", "start = boat")]
    [InlineData("L14", "delay = soon")]
    [InlineData("L14", "start = jobboard")]
    public void EachRuleOfASectionFiresOnItsCase(string rule, params string[] lines)
    {
        using var ws = Workspace(Link(lines));
        var checks = ws.Session("act").Missions.LinkChecks();

        Assert.Equal([rule], checks.Select(c => c.Problem.Rule).Distinct());
        Assert.All(checks, c =>
        {
            Assert.Equal(rule == "L08" ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error, c.Problem.Severity);
            Assert.Equal(new SectionRef(ActListPath, new SectionIdentity(MissionListSection.Type, "act_good")),
                c.Problem.Target);
            Assert.Equal(("act", MissionChecks.Source), (c.Problem.Origin!.ModId, c.Problem.Source));
            Assert.Contains("the game", c.Problem.Message, System.StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>A section rule does not fire on a good value next to its case: a mission done first with a link, one
    /// window, the line test = false and a worth below the worth of the next story mission.</summary>
    [Theory]
    [InlineData("after = act_plain")]
    [InlineData("first_window = after_m05", "last_window = after_m05")]
    [InlineData("test = false")]
    [InlineData("worth_min = 15699")]
    public void ASectionRuleDoesNotFireOnAGoodValue(params string[] lines)
    {
        using var ws = Workspace(Link(lines) + PlainLink());

        Assert.Empty(ws.Session("act").Missions.LinkChecks());
    }

    /// <summary>The worth warning takes the worth gaps of the earlier windows and of the first window: 3,500, 5,200 and
    /// 7,000 credits for the window after Mission 3. The window after the story has no gap.</summary>
    [Theory]
    [InlineData("after_m03", 15699L, false)]
    [InlineData("after_m03", 15700L, true)]
    [InlineData("after_m01", 3500L, true)]
    [InlineData("after_m01", 3499L, false)]
    [InlineData("after_story", 4000000000L, false)]
    public void TheWorthWarningComesAtTheWorthOfTheNextStoryMission(string window, long worth, bool warns)
    {
        using var ws = Workspace(Link($"first_window = {window}", $"worth_min = {worth}"));

        var checks = ws.Session("act").Missions.LinkChecks();

        Assert.Equal(warns, checks.Any(c => c.Problem.Rule == "L08"));
        Assert.Equal(warns ? 1 : 0, checks.Count);
    }

    [Fact]
    public void TwoLinksThatWaitForEachOtherMakeALoop()
    {
        using var ws = Workspace(Link("after = act_plain") + PlainLink("after = act_good"));

        var checks = ws.Session("act").Missions.LinkChecks();

        Assert.Equal(2, checks.Count);
        Assert.All(checks, c => Assert.Equal(("L04", DiagnosticSeverity.Error), (c.Problem.Rule, c.Problem.Severity)));
        Assert.Contains("loop: act_good, then act_plain, then act_good", checks[0].Problem.Message);
        Assert.Equal([Good, Plain], checks.Select(c => c.Script!), VfsPath.Comparer);
    }

    /// <summary>A link with the nickname of an earlier link gets the problem, also in another list. The lists come in
    /// the order of the mod folders, so the list of act comes first and wins. The first link of a nickname has no
    /// problem. The engine reader skips the later link, so its script has no link.</summary>
    [Fact]
    public void ADuplicateNicknameInTwoListsAndInOneListGivesAProblemToTheLaterLink()
    {
        using var ws = Workspace(GoodLink + PlainLink("nickname = low_rescue") + PlainLink("nickname = act_good"));
        var session = ws.Session("act");

        var checks = session.Missions.LinkChecks();

        Assert.Equal(2, checks.Count);
        Assert.All(checks, c => Assert.Equal("L06", c.Problem.Rule));
        Assert.Equal((DiagnosticSeverity.Error, "act"), (checks[0].Problem.Severity, checks[0].Problem.Origin!.ModId));
        Assert.Contains("earlier link in this list", checks[0].Problem.Message);
        Assert.Equal(new SectionIdentity(MissionListSection.Type, "act_good", null, 1), checks[0].Problem.Target!.Id);
        Assert.Equal(Plain, checks[0].Script, ignoreCase: true);
        Assert.Equal((DiagnosticSeverity.Warning, "low"), (checks[1].Problem.Severity, checks[1].Problem.Origin!.ModId));
        Assert.Contains("earlier link in the list of mod act", checks[1].Problem.Message);
        Assert.Equal(Rescue, checks[1].Script, ignoreCase: true);
        Assert.Null(session.Missions.Model(Rescue).Analysis.Script.Link);
        Assert.Equal("low_rescue", session.Missions.Model(Plain).Analysis.Script.Link?.Nickname);
    }

    /// <summary>The engine reader skips the link, so the script has no link. The problem of the section tells the
    /// reason, and it shows on the script too. The script rules apply, because a link names the script.</summary>
    [Fact]
    public void ASectionThatTheReaderSkipsGivesItsReasonAlsoOnTheScript()
    {
        using var ws = Workspace(GoodLink + PlainLink("start = boat"));
        var session = ws.Session("act");

        var problems = session.Missions.Queries.GetProblems(new ScriptRef(Plain));

        Assert.Null(session.Missions.Model(Plain).Analysis.Script.Link);
        var skip = Assert.Single(problems, p => p.Rule == "L14");
        Assert.Equal(DiagnosticSeverity.Error, skip.Severity);
        Assert.StartsWith("Start 'boat' is not 'launch' or 'jobboard'. The game skips the link", skip.Message);
        Assert.NotNull(skip.Ref);
        Assert.Equal(["L09", "L11", "L14"], problems.Select(p => p.Rule).Where(IsLinkRule).Order());
        Assert.DoesNotContain(session.Missions.Queries.GetProblems(new ScriptRef(Good)), p => IsLinkRule(p.Rule));
    }

    [Fact]
    public void AProblemOfTheListOfALowerModIsAWarning()
    {
        using var ws = Workspace(GoodLink, lowList: LowList.Replace("li01_01_base", "li99_99_base"));

        var check = Assert.Single(ws.Session("act").Missions.LinkChecks());

        Assert.Equal(("L02", DiagnosticSeverity.Warning, "low"),
            (check.Problem.Rule, check.Problem.Severity, check.Problem.Origin!.ModId));
        Assert.Equal(Rescue, check.Script, ignoreCase: true);
    }

    /// <summary>Rules L09 to L12 check only a linked script of the active mod. A script without a link and the linked
    /// script of a lower mod get no problem of these rules.</summary>
    [Fact]
    public void EachScriptRuleFiresOnALinkedScriptOfTheActiveMod()
    {
        using var ws = Workspace(GoodLink + PlainLink() + Section("act_save", @"missions\act\save.ini") +
                                 Section("act_open", @"missions\act\open.ini"));
        var missions = ws.Session("act").Missions;

        Assert.Equal(["L09", "L11"], Rules(missions.Model(Plain)));
        Assert.Equal(["L10", "L11"], Rules(missions.Model(SaveAtAccept)));
        Assert.Equal(["L12"], Rules(missions.Model(NoSuccess)));
        Assert.Empty(Rules(missions.Model(Good)));
        Assert.Empty(Rules(missions.Model(Unlinked)));
        Assert.Empty(Rules(missions.Model(Rescue)));

        var save = Assert.Single(missions.Model(SaveAtAccept).Problems, p => p.Rule == "L10");
        Assert.Equal((DiagnosticSeverity.Error, "Act_Save", "t_accept"), (save.Severity, save.Key, save.Target!.Id.Key));
        Assert.Contains("Save checkpoint", save.Message);
        Assert.All(missions.Model(Plain).Problems.Where(IsLinkProblem), p =>
            Assert.Equal((DiagnosticSeverity.Warning, "act"), (p.Severity, p.Origin!.ModId)));
    }

    [Fact]
    public void AConversationOfALinkedScriptThatAnotherScriptHasIsAnError()
    {
        using var ws = Workspace(Section("act_talk", @"missions\act\talk.ini"));
        var session = ws.Session("act");

        var check = Assert.Single(session.Missions.LinkChecks());

        Assert.Equal(("L13", DiagnosticSeverity.Error, "dx_shared", "nickname"),
            (check.Problem.Rule, check.Problem.Severity, check.Problem.Target!.Id.Key, check.Problem.Key));
        Assert.Equal(Talk, check.Script, ignoreCase: true);
        Assert.Contains(@"MISSIONS\LOW\rescue.ini", check.Problem.Message, System.StringComparison.OrdinalIgnoreCase);
        Assert.Single(session.Missions.Queries.GetProblems(new ScriptRef(Talk)), p => p.Rule == "L13");
        Assert.Empty(session.Missions.LinkChecks(Good));
    }

    /// <summary>Rule L13 compares only with the scripts that the game loads: the script of a story slot and the script of
    /// a link that the reader keeps. The game never loads a script of the base game without a slot or a draft of the mod
    /// without a link. The base script talk.ini also has the conversation dx_shared, and it gives no problem.</summary>
    [Theory]
    [InlineData(@"DATA\MISSIONS\M01A\m01a.ini", true)]
    [InlineData(@"DATA\MISSIONS\BASE\own.ini", false)]
    [InlineData(@"DATA\MISSIONS\ACT\talk_v2.ini", false)]
    public void RuleL13ComparesOnlyWithTheScriptsThatTheGameLoads(string other, bool clash)
    {
        using var ws = Workspace(Section("act_talk", @"missions\act\talk.ini"));
        var text = (other.Contains("M01A") ? MissionTestData.Story : "[Mission]") + "\n\n" + Dialog("dx_own");
        if (other.Contains(@"\ACT\"))
            System.IO.File.WriteAllText(System.IO.Path.Combine(ws.ModFolder("act"), "files", other), text);
        else
            ws.WriteBase(other, text);
        var session = ws.Session("act");

        var checks = session.Missions.LinkChecks();

        string[] keys = clash ? ["dx_own", "dx_shared"] : ["dx_shared"];
        Assert.Equal(keys, checks.Select(c => c.Problem.Target!.Id.Key).Order());
        Assert.All(checks, c =>
            Assert.DoesNotContain(@"\BASE\", c.Problem.Message, System.StringComparison.OrdinalIgnoreCase));
        Assert.Equal(clash ? 2 : 1, session.Missions.Queries.GetProblems(new ScriptRef(Talk)).Count(p => p.Rule == "L13"));
    }

    /// <summary>The link checks leave a changed script of a story slot out of their overlay, because they do not read
    /// its state. So a command on a large slot script does not compare that script two more times. The conversations of
    /// the slot script still count.</summary>
    [Fact]
    public void TheLinkChecksLeaveAChangedSlotScriptOutOfTheirOverlay()
    {
        using var ws = Workspace(Section("act_talk", @"missions\act\talk.ini"));
        var session = ws.Session("act");
        const string slot = @"DATA\MISSIONS\M01A\m01a.ini";
        var before = session.Missions.LinkChecks().Select(c => c.Problem).ToList();

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new SetTriggerSystem(new TriggerRef(slot, "t_end"))
        {
            System = "li01",
        }).Status);

        Assert.Contains(slot, session.MissionOverlay().Keys, VfsPath.Comparer);
        Assert.DoesNotContain(slot, session.MissionOverlay(withSlots: false).Keys, VfsPath.Comparer);
        Assert.Equal(before, session.Missions.LinkChecks().Select(c => c.Problem));
    }

    [Fact]
    public void EachLinkRuleHasItsSeverity()
    {
        Assert.Equal(14, MissionLinkChecks.Rules.Count);
        Assert.All(MissionLinkChecks.Rules, r => Assert.Contains(r, MissionChecks.Rules));
        Assert.Equal(["L08", "L09", "L11", "L12"],
            MissionLinkChecks.Rules.Where(r => MissionChecks.SeverityOf(r) == DiagnosticSeverity.Warning));
    }

    private static List<string> Rules(MissionModel model) =>
        model.Problems.Where(IsLinkProblem).Select(p => p.Rule!).Order().ToList();
}

/// <summary>The data of the tests of the link checks: a workspace with the mods low and act, the base of the links and
/// scripts for each script rule.</summary>
internal static class LinkCheckData
{
    public const string ActListPath = @"DATA\MODS\act\ol_missions.ini";
    public const string Good = @"DATA\MISSIONS\ACT\good.ini";
    public const string Plain = @"DATA\MISSIONS\ACT\plain.ini";
    public const string SaveAtAccept = @"DATA\MISSIONS\ACT\save.ini";
    public const string NoSuccess = @"DATA\MISSIONS\ACT\open.ini";
    public const string Unlinked = @"DATA\MISSIONS\ACT\test.ini";
    public const string Talk = @"DATA\MISSIONS\ACT\talk.ini";
    public const string Rescue = @"DATA\MISSIONS\LOW\rescue.ini";

    /// <summary>A link of the good script, with no problem.</summary>
    public static readonly string GoodLink = Link();

    public const string LowList = """
        [OLMission]
        nickname = low_rescue
        script = missions\low\rescue.ini
        first_window = after_m02
        start = launch
        base = li01_01_base

        """;

    // A script that obeys each script rule: a trigger that starts with the mission and waits for the accept, a save
    // after the accept and a success.
    private const string GoodScript = """
        [Mission]

        [Trigger]
        nickname = t_accept
        InitState = ACTIVE
        Cnd_MsnResponse = accept
        Act_ActTrig = t_save

        [Trigger]
        nickname = t_save
        Cnd_True = no_params
        Act_Save = t_save
        Act_ActTrig = t_end

        [Trigger]
        nickname = t_end
        Cnd_True = no_params
        Act_ChangeState = SUCCEED
        """;

    /// <summary>True for a problem of a rule of the link checks.</summary>
    public static bool IsLinkRule(string? rule) => rule != null && MissionLinkChecks.Rules.Contains(rule);

    public static bool IsLinkProblem(Diagnostic problem) => IsLinkRule(problem.Rule);

    /// <summary>The link act_good of the good script, with the lines in place of the lines of their keys.</summary>
    public static string Link(params string[] lines) => Section("act_good", @"missions\act\good.ini", lines);

    /// <summary>The link act_plain of a script without an accept trigger and a save.</summary>
    public static string PlainLink(params string[] lines) => Section("act_plain", @"missions\act\plain.ini", lines);

    /// <summary>A launch link from the base li01_01_base in the window after Mission 3, with the lines in place of the
    /// lines of their keys.</summary>
    public static string Section(string nickname, string script, params string[] lines)
    {
        var keys = new List<(string Key, string Line)>
        {
            ("nickname", $"nickname = {nickname}"), ("script", $"script = {script}"),
            ("first_window", "first_window = after_m03"), ("start", "start = launch"), ("base", "base = li01_01_base"),
        };
        foreach (var line in lines)
        {
            var key = line[..line.IndexOf('=')].Trim();
            var at = keys.FindIndex(k => k.Key == key && key != "after");
            if (at >= 0)
                keys[at] = (key, line);
            else
                keys.Add((key, line));
        }
        return "[OLMission]\n" + string.Join("\n", keys.Select(k => k.Line)) + "\n\n";
    }

    /// <summary>Gives the base game the base li01_01_base of the links and its system li01: <c>universe.ini</c> and the
    /// line of <c>freelancer.ini</c> that names it.</summary>
    public static void WriteLinkBase(TestWorkspace ws)
    {
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n\n" + TestWorkspace.ResourcesSection +
                                            "\n\n[Data]\nuniverse = universe\\universe.ini\n");
        ws.WriteBase(@"DATA\UNIVERSE\universe.ini", "[System]\nnickname = li01\n\n[Base]\nnickname = li01_01_base\n");
    }

    /// <summary>A conversation in the system li01.</summary>
    public static string Dialog(string nickname) => $"[Dialog]\nnickname = {nickname}\nsystem = li01\n\n";

    /// <summary>A workspace with the mods low and act. The base game has the story slot script, a script without a slot
    /// with the conversation dx_shared and the base li01_01_base. The low mod links its script rescue.ini, which also has
    /// the conversation dx_shared. The act mod has the list text and one script for each script rule.</summary>
    public static TestWorkspace Workspace(string actList, string lowList = LowList)
    {
        var ws = new TestWorkspace();
        ws.WriteBase(@"DATA\MISSIONS\M01A\m01a.ini", MissionTestData.Story);
        ws.WriteBase(@"DATA\MISSIONS\BASE\talk.ini", "[Mission]\n\n" + Dialog("dx_shared"));
        WriteLinkBase(ws);
        ws.Mod("low", new Dictionary<string, string>
        {
            [@"files\DATA\MODS\low\ol_missions.ini"] = lowList,
            [@"files\" + Rescue] = MissionTestData.Story + "\n\n" + Dialog("dx_shared"),
        });
        ws.Mod("act", new Dictionary<string, string>
        {
            [@"files\" + ActListPath] = actList,
            [@"files\" + Good] = GoodScript,
            [@"files\" + Plain] = MissionTestData.Story,
            [@"files\" + SaveAtAccept] = GoodScript.Replace("Act_ActTrig = t_save", "Act_Save = t_accept")
                .Replace("Act_Save = t_save", "Act_ActTrig = t_end"),
            [@"files\" + NoSuccess] = GoodScript.Replace("Act_ChangeState = SUCCEED", "Act_ChangeState = FAIL"),
            [@"files\" + Unlinked] = MissionTestData.Story,
            [@"files\" + Talk] = GoodScript + "\n\n" + Dialog("dx_shared") + Dialog("dx_own"),
        });
        ws.WriteProfile("low", "act");
        return ws;
    }
}
