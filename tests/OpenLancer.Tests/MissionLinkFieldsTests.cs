using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Missions;
using Xunit;
using static OpenLancer.Data.Missions.MissionLinkProblemKind;
using ListLink = LibreLancer.Data.Schema.MissionLists.MissionLink;

namespace OpenLancer.Tests;

/// <summary>
/// The fields of one link of a mission list: the read of a section with the rules of the engine reader, the write in
/// the key order of the lists, and the problems. Each skip reason of the read also skips the link in the engine reader.
/// </summary>
public sealed class MissionLinkFieldsTests
{
    private const string ScriptFile = @"DATA\MISSIONS\MYMOD\rescue.ini";
    private const string Script = @"missions\mymod\rescue.ini";

    private const string LaunchText = """
        nickname = mymod_rescue
        script = missions\mymod\rescue.ini
        first_window = after_m03
        last_window = after_story
        start = launch
        base = li01_01_base
        delay = 3
        """;

    private const string JobBoardText = """
        nickname = mymod_escort
        script = missions\mymod\rescue.ini
        first_window = after_m03
        start = jobboard
        base = li01_01_base
        offer_title = $str:mymod_escort_title
        offer_text = 458752
        offer_briefing = $ifc:mymod_escort_briefing
        offer_icon = 2
        offer_reward = 8000
        """;

    private static readonly MissionLinkFields Launch = new()
    {
        Nickname = "mymod_rescue",
        Script = Script,
        FirstWindow = MissionWindow.Find("after_m03"),
        LastWindow = MissionWindow.Find("after_m08"),
        Start = MissionStart.Launch,
        Base = "li01_01_base",
        Delay = 2.5,
        WorthMin = 20000,
        After = ["mymod_intro", "mymod_patrol"],
    };

    private static readonly MissionLinkFields JobBoard = new()
    {
        Nickname = "mymod_escort",
        Script = Script,
        FirstWindow = MissionWindow.Find("after_m03"),
        LastWindow = MissionWindow.Find("after_story"),
        Start = MissionStart.JobBoard,
        Base = "li01_01_base",
        After = ["mymod_rescue"],
        OfferTitle = new MissionText(0, "$str:mymod_escort_title"),
        OfferText = new MissionText(458752),
        OfferBriefing = new MissionText(0, "$ifc:mymod_escort_briefing"),
        OfferIcon = 2,
        OfferReward = 8000,
    };

    [Fact]
    public void TheFieldsComeBackFromTheTextThatTheyWrite()
    {
        foreach (var fields in new[] { Launch, JobBoard })
        {
            var read = ReadOne(fields.Write().Text);

            Assert.Equal(fields, read.Fields);
            Assert.Empty(read.Problems);
            Assert.False(read.Skipped);
        }
    }

    [Fact]
    public void TheWriteHasTheKeyOrderOfTheListsOneAfterLineForEachMissionAndNoTestLine()
    {
        var section = (JobBoard with { Delay = 3, WorthMin = 100, After = ["a", "b"], Test = true }).Write();

        Assert.Equal(
            ["nickname", "script", "first_window", "last_window", "start", "base", "delay", "worth_min", "after", "after",
             "offer_title", "offer_text", "offer_briefing", "offer_icon", "offer_reward"],
            section.Lines.Select(l => l.Key));
        Assert.Equal(["a", "b"], section.Values("after"));
        Assert.Equal(
            "[OLMission]\r\nnickname = mymod_escort\r\nscript = missions\\mymod\\rescue.ini\r\nfirst_window = after_m03\r\n" +
            "last_window = after_story\r\nstart = jobboard\r\nbase = li01_01_base\r\ndelay = 3\r\nworth_min = 100\r\n" +
            "after = a\r\nafter = b\r\noffer_title = $str:mymod_escort_title\r\noffer_text = 458752\r\n" +
            "offer_briefing = $ifc:mymod_escort_briefing\r\noffer_icon = 2\r\noffer_reward = 8000\r\n",
            section.Text);
    }

    [Fact]
    public void AFieldWithoutAValueHasNoLineAndADelayHasNoExponent()
    {
        var section = new MissionLinkFields { Nickname = "a", Delay = 0.0000001 }.Write();

        Assert.Equal([("nickname", "a"), ("delay", "0")], section.Lines.Select(l => (l.Key, l.Value)));
        Assert.Equal("12.125", new MissionLinkFields { Delay = 12.125 }.Write().Value("delay"));
    }

    /// <summary>Each reason of the engine reader to skip a link: the section text and the problem of the read.</summary>
    public static TheoryData<string, MissionLinkProblemKind> SkipReasons => new()
    {
        { Without(LaunchText, "nickname"), NoNickname },
        { With(LaunchText, "nickname", ""), NoNickname },
        { With(LaunchText, "nickname", new string('n', MissionList.MaxNickname + 1)), NicknameTooLong },
        { With(LaunchText, "nickname", "mymod,rescue"), NicknameMarks },
        { With(LaunchText, "nickname", "mymod;rescue"), NicknameMarks },
        { Without(LaunchText, "script"), NoScript },
        { With(LaunchText, "script", @"missions\" + new string('s', MissionList.MaxScriptPath - 12) + ".ini"), ScriptTooLong },
        { With(LaunchText, "script", @"missions\mymod\a,b.ini"), ScriptMarks },
        { With(LaunchText, "script", @"missions\mymod\a;b.ini"), ScriptMarks },
        { With(LaunchText, "script", @"missions\mymod\missing.ini"), ScriptNotFound },
        { Without(LaunchText, "start"), NoStart },
        { With(LaunchText, "start", "dock"), UnknownStart },
        { Without(LaunchText, "base"), NoBase },
        { Without(LaunchText, "first_window"), NoFirstWindow },
        { With(LaunchText, "first_window", "after_m06"), UnknownWindow },
        { With(LaunchText, "last_window", "after_m13"), UnknownWindow },
        { With(LaunchText, "last_window", "after_m01"), LastWindowFirst },
        { With(LaunchText, "delay", "3 s"), NotANumber },
        { With(LaunchText, "delay", "1e2"), NotANumber },
        // The reader takes a value to the end of its line, so a comment after a value is part of the value.
        { With(LaunchText, "delay", "3 ; three seconds"), NotANumber },
        { With(LaunchText, "worth_min", "-5"), NotAWholeNumber },
        { With(LaunchText, "worth_min", "4294967296"), NotAWholeNumber },
        { With(LaunchText, "offer_icon", "two"), NotAWholeNumber },
        { With(LaunchText, "offer_reward", "1.5"), NotAWholeNumber },
        { With(LaunchText, "offer_title", "Rescue"), NotAText },
        { With(LaunchText, "offer_text", "$str:"), NotAText },
        { With(LaunchText, "test", "yes"), NotTrueOrFalse },
        { Without(JobBoardText, "offer_title"), NoOfferText },
        { Without(JobBoardText, "offer_text"), NoOfferText },
        { Without(JobBoardText, "offer_briefing"), NoOfferText },
        { Without(JobBoardText, "offer_icon"), NoOfferIcon },
        { With(JobBoardText, "offer_icon", "0"), NoOfferIcon },
        { With(JobBoardText, "offer_icon", "7"), NoOfferIcon },
    };

    [Theory]
    [MemberData(nameof(SkipReasons))]
    public void EachSkipReasonOfTheReadAlsoSkipsTheLinkInTheEngineReader(string text, MissionLinkProblemKind kind)
    {
        using var folder = Folder(("mymod", "[OLMission]\n" + text));

        var engine = MissionList.Read(folder.Files(), @"DATA\", textPlaceholders: true);
        var read = MissionListLinks.Read(folder.Files(), folder.FreelancerIni()).Lists.Single().Sections.Single();

        Assert.Empty(engine.Links);
        Assert.True(read.Skipped);
        Assert.Equal(kind, Assert.Single(read.Problems).Kind);
    }

    [Theory]
    [InlineData(LaunchText)]
    [InlineData(JobBoardText)]
    public void AGoodLinkHasNoProblemAndTheFieldsOfTheEngineLink(string text)
    {
        using var folder = Folder(("mymod", "[OLMission]\n" + text));

        var engine = MissionList.Read(folder.Files(), @"DATA\", textPlaceholders: true);
        var read = MissionListLinks.Read(folder.Files(), folder.FreelancerIni()).Lists.Single().Sections.Single();

        Assert.Empty(read.Problems);
        AssertSameLink(Assert.Single(engine.Links), read.Fields, "mymod");
    }

    /// <summary>Values that the engine reader keeps, although typed fields cannot have them: a CR inside a value of a
    /// file with LF line ends, also at the start of the value.</summary>
    public static TheoryData<string> KeptValues => new()
    {
        With(LaunchText, "base", "li01\rx"),
        With(LaunchText, "nickname", "\rmymod_rescue"),
        With(JobBoardText, "offer_title", "$str:mymod\rtitle"),
    };

    [Theory]
    [MemberData(nameof(KeptValues))]
    public void AValueThatTheEngineReaderKeepsIsNoProblemOfTheRead(string text)
    {
        // The folder writes a text with CR LF line ends, so the list gets its bytes here.
        using var folder = Folder(("mymod", ""));
        File.WriteAllBytes(Path.Combine(folder.Root, "DATA", "MODS", "mymod", MissionList.FileName),
            Encoding.UTF8.GetBytes("[OLMission]\n" + text));

        var engine = MissionList.Read(folder.Files(), @"DATA\", textPlaceholders: true);
        var read = MissionListLinks.Read(folder.Files(), folder.FreelancerIni()).Lists.Single().Sections.Single();

        Assert.Contains('\r', string.Concat(read.Section.Lines.Select(l => l.Value)));
        Assert.Empty(read.Problems);
        AssertSameLink(Assert.Single(engine.Links), read.Fields, "mymod");
    }

    /// <summary>A delay outside the range and the delay that the engine reader uses. A number with more digits than a
    /// double can hold is infinite for the reader.</summary>
    public static TheoryData<string, float> FarDelays => new()
    {
        { "75", 60f },
        { "-2", 0f },
        { "1" + new string('0', 400), 60f },
        { "-1" + new string('0', 400), 0f },
    };

    [Theory]
    [MemberData(nameof(FarDelays))]
    public void ADelayOutsideTheRangeIsAProblemButTheReaderKeepsTheLink(string delay, float used)
    {
        using var folder = Folder(("mymod", "[OLMission]\n" + With(LaunchText, "delay", delay)));

        var engine = MissionList.Read(folder.Files(), @"DATA\", textPlaceholders: true);
        var read = MissionListLinks.Read(folder.Files(), folder.FreelancerIni()).Lists.Single().Sections.Single();

        Assert.Equal(used, Assert.Single(engine.Links).Delay);
        Assert.False(read.Skipped);
        var problem = Assert.Single(read.Problems);
        Assert.Equal((DelayRange, "delay"), (problem.Kind, problem.Key));
        Assert.False(problem.Skips);
        // The fields give the same problem, and their write gives a delay that the reader reads again.
        Assert.Equal([DelayRange], read.Fields.Problems(_ => true).Select(p => p.Kind));
        Assert.Equal([DelayRange], ReadOne(read.Fields.Write().Text).Problems.Select(p => p.Kind));
    }

    [Fact]
    public void TheEngineReaderKeepsExactlyTheLinksThatTheReadKeepsInAllLists()
    {
        // The folder "Alpha" comes before "beta", also with its upper-case letter. A later link with the nickname of an
        // earlier good link is skipped, also in another list. A skipped link does not take its nickname.
        using var folder = Folder(
            ("beta", $"""
                ; The list of beta.
                [OLMission]
                {With(LaunchText, "nickname", "beta_one")}
                [OLMission]
                {With(LaunchText, "nickname", "ALPHA_ONE")}
                [OLMission]
                {With(With(LaunchText, "nickname", "beta_bad"), "start", "dock")}
                [OLMission]
                {With(With(LaunchText, "nickname", "beta_late"), "first_window", "after_m07")}
                [Other]
                nickname = beta_other
                """),
            ("Alpha", $"""
                [OLMission]
                {With(JobBoardText, "nickname", "alpha_one")}
                after = beta_one
                after = beta_bad
                [OLMission]
                {With(With(LaunchText, "nickname", "alpha_two"), "delay", "90")}
                test = TRUE
                [OLMission]
                {Without(LaunchText, "nickname")}
                [OLMission]
                {With(With(LaunchText, "nickname", "beta_late"), "base", "")}
                [OLMission]
                {With(LaunchText, "nickname", "alpha_one")}
                """));

        var engine = MissionList.Read(folder.Files(), @"DATA\", textPlaceholders: true);
        var lists = MissionListLinks.Read(folder.Files(), folder.FreelancerIni()).Lists;

        Assert.Equal([("Alpha", @"DATA\MODS\Alpha\ol_missions.ini"), ("beta", @"DATA\MODS\beta\ol_missions.ini")],
            lists.Select(l => (l.Mod, l.Path)));
        Assert.Equal([5, 4], lists.Select(l => l.Sections.Count));
        var kept = new List<(MissionLinkFields Fields, string Mod)>();
        foreach (var list in lists)
        {
            foreach (var section in list.Sections.Where(s => !s.Skipped))
            {
                if (!kept.Any(k => k.Fields.Nickname!.Equals(section.Fields.Nickname, StringComparison.OrdinalIgnoreCase)))
                    kept.Add((section.Fields, list.Mod));
            }
        }
        Assert.Equal(["alpha_one", "alpha_two", "beta_one", "beta_late"], engine.Links.Select(l => l.Nickname));
        Assert.Equal(engine.Links.Count, kept.Count);
        for (var i = 0; i < kept.Count; i++)
            AssertSameLink(engine.Links[i], kept[i].Fields, kept[i].Mod);
    }

    [Fact]
    public void TheParseOfAListKeepsTheLinesOfEachLinkSectionAsTheEngineReaderReadsThem()
    {
        var text = "﻿nickname = before\r\n" + // 1: before the first section
                   "[OLMission]\r\n" + // 2
                   "  nickname\t=  ol_a  \r\n" + // 3
                   "; a comment\r\n" + // 4
                   @"script = missions\a;b.ini" + "\r\n" + // 5
                   "no equals here\r\n" + // 6
                   "color = red\r\n" + // 7
                   "after = x\r\n" + // 8
                   "after =\r\n" + // 9
                   "after = y\r\n" + // 10
                   "base = one\r\n" + // 11
                   "base = two\r\n" + // 12
                   "\r\n" + // 13
                   "[Other]\r\n" + // 14
                   "nickname = other\r\n" + // 15
                   "[ olmission ]\n" + // 16
                   "nickname = ol_b\n"; // 17

        var sections = MissionListSection.Parse(Encoding.UTF8.GetBytes(text));

        Assert.Equal([2, 16], sections.Select(s => s.Line));
        var first = sections[0];
        Assert.Equal(["nickname", "script", "color", "after", "after", "after", "base", "base"], first.Lines.Select(l => l.Key));
        Assert.Equal([3, 5, 7, 8, 9, 10, 11, 12], first.Lines.Select(l => l.Line));
        Assert.Equal("ol_a", first.Value("NICKNAME"));
        Assert.Equal(@"missions\a;b.ini", first.Value("script"));
        Assert.Equal(["x", "y"], first.Values("after"));
        Assert.Equal("two", first.Value("base"));
        Assert.Null(first.Value("start"));
        Assert.Equal("ol_b", sections[1].Value("nickname"));
    }

    [Fact]
    public void TheProblemsOfTypedFieldsRefuseATextThatTheListCannotKeep()
    {
        var fields = Launch with
        {
            Nickname = "mymod\nrescue",
            Base = " li01_01_base",
            After = ["mymod_intro", "mymod_patrol\r"],
            Delay = double.NaN,
        };

        var problems = fields.Problems(_ => true);

        Assert.Equal([(TextNotKept, "nickname"), (TextNotKept, "base"), (NotANumber, "delay"), (TextNotKept, "after")],
            problems.Select(p => (p.Kind, p.Key)));
        Assert.All(problems, p => Assert.True(p.Skips));
        // The INI files of the editor end a line at a CR, so a typed text cannot have one. The read of a list file keeps
        // a CR inside a value, as the engine reader does.
        Assert.Equal([(TextNotKept, "base")],
            (Launch with { Base = "li01\rx" }).Problems(_ => true).Select(p => (p.Kind, p.Key)));
        Assert.Equal([(NotANumber, "delay")],
            (Launch with { Delay = double.PositiveInfinity }).Problems(_ => true).Select(p => (p.Kind, p.Key)));
    }

    [Theory]
    [InlineData("Rescue")]
    [InlineData("$str:")]
    [InlineData("$STR:x")]
    [InlineData("1x")]
    public void ATypedOfferTextThatIsNotAPlaceholderOfTheModIsNotAText(string placeholder)
    {
        var fields = JobBoard with { OfferTitle = new MissionText(0, placeholder) };

        Assert.Equal([(NotAText, "offer_title")], fields.Problems(_ => true).Select(p => (p.Kind, p.Key)));
        // The engine reader skips the section that the fields write.
        using var folder = Folder(("mymod", fields.Write().Text));
        Assert.Empty(MissionList.Read(folder.Files(), @"DATA\", textPlaceholders: true).Links);
        Assert.Equal([NotAText], ReadOne(fields.Write().Text).Problems.Select(p => p.Kind));
    }

    [Fact]
    public void TheProblemsOfTypedFieldsFollowTheRulesOfTheReader()
    {
        var asked = new List<string>();

        Assert.Empty(Launch.Problems(path => { asked.Add(path); return true; }));
        Assert.Equal([Script], asked);
        Assert.Equal([ScriptNotFound], Launch.Problems(_ => false).Select(p => p.Kind));
        // The limit counts the UTF-8 bytes of the nickname: each 'é' is two bytes.
        Assert.Equal([NicknameTooLong],
            (Launch with { Nickname = new string('é', MissionList.MaxNickname / 2 + 1) }).Problems(_ => true).Select(p => p.Kind));
        Assert.Equal([LastWindowFirst],
            (Launch with { LastWindow = MissionWindow.Find("after_m01") }).Problems(_ => true).Select(p => p.Kind));
        Assert.Equal([NoOfferText, NoOfferText, NoOfferText, NoOfferIcon],
            (Launch with { Start = MissionStart.JobBoard }).Problems(_ => true).Select(p => p.Kind));
        Assert.Equal([NoNickname, NoScript, NoStart, NoBase, NoFirstWindow],
            new MissionLinkFields().Problems(_ => true).Select(p => p.Kind));
        // The reader takes an empty value as no value. An empty mission of "Missions done first" has no line.
        Assert.Equal([NoNickname, NoScript, NoBase, TextNotKept],
            (Launch with { Nickname = "", Script = "", Base = "", After = [""] }).Problems(_ => true).Select(p => p.Kind));
        Assert.Equal("A link on the job board needs an offer title.",
            (JobBoard with { OfferTitle = null }).Problems(_ => true).Single().Message);
    }

    // Compares a link of the engine reader with the fields of the read. The reader uses the window after the story
    // without a last window, 3 seconds without a delay, and a delay in the range.
    private static void AssertSameLink(ListLink link, MissionLinkFields fields, string mod)
    {
        Assert.Equal(
            (fields.Nickname, fields.Script, fields.Base, mod, fields.Start, fields.FirstWindow,
                fields.LastWindow ?? MissionWindow.All[^1], (float)Math.Clamp(fields.Delay ?? 3, 0, MissionLinkFields.MaxDelay),
                fields.WorthMin),
            (link.Nickname, link.Script, link.Base, link.Mod, (MissionStart?)link.Start, link.FirstWindow, link.LastWindow,
                link.Delay, link.WorthMin));
        Assert.Equal(fields.After, link.After);
        Assert.Equal(
            (fields.OfferTitle ?? default, fields.OfferText ?? default, fields.OfferBriefing ?? default,
                fields.OfferIcon ?? 0, fields.OfferReward ?? 0, fields.Test),
            (link.OfferTitle, link.OfferText, link.OfferBriefing, link.OfferIcon, link.OfferReward, link.Test));
    }

    private static MissionLinkRead ReadOne(string text)
    {
        using var folder = Folder(("mymod", text));
        return MissionListLinks.Read(folder.Files(), folder.FreelancerIni()).Lists.Single().Sections.Single();
    }

    // A game data folder with the script of the links and a mission list in each mod folder.
    private static MissionFolder Folder(params (string Mod, string Text)[] lists)
    {
        var folder = new MissionFolder();
        folder.Write(ScriptFile, MissionTestData.Story);
        foreach (var (mod, text) in lists)
            folder.Write(Path.Combine("DATA", "MODS", mod, MissionList.FileName), text);
        return folder;
    }

    // The section text with the line of a key set to a value. A key without a line gets a line at the end.
    private static string With(string text, string key, string value)
    {
        var lines = Lines(text);
        var index = lines.FindIndex(l => l.StartsWith(key + " =", StringComparison.Ordinal));
        if (index < 0)
            lines.Add($"{key} = {value}");
        else
            lines[index] = $"{key} = {value}";
        return string.Join("\n", lines);
    }

    private static string Without(string text, string key) =>
        string.Join("\n", Lines(text).Where(l => !l.StartsWith(key + " =", StringComparison.Ordinal)));

    private static List<string> Lines(string text) => text.ReplaceLineEndings("\n").Split('\n').ToList();
}
