using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The link model of the missions outside the story slots: the links of the mission lists of the mods in the edit
/// view, the link of each script, the story windows and the nickname of a script without a link.
/// </summary>
public sealed class MissionListLinksTests
{
    private const string SlotScript = @"DATA\MISSIONS\M01A\m01a.ini";
    private const string Rescue = @"DATA\MISSIONS\LOW\rescue.ini";
    private const string Escort = @"DATA\MISSIONS\ACT\escort.ini";
    private const string OtherEscort = @"DATA\MISSIONS\OTHER\escort.ini";

    private const string LowList = """
        [OLMission]
        nickname = low_rescue
        script = missions\low\rescue.ini
        first_window = after_m02
        start = launch
        base = li01_01_base
        """;

    // A second link names the escort script, and a link names a slot script. The text of the offer has no string yet,
    // so the edit view keeps its placeholder.
    private const string ActList = """
        [OLMission]
        nickname = act_escort
        script = missions\act\escort.ini
        first_window = after_m03
        start = jobboard
        base = li01_01_base
        offer_title = $str:escort_title
        offer_text = $str:escort_text
        offer_briefing = $ifc:escort_briefing
        offer_icon = 2

        [OLMission]
        nickname = act_escort_again
        script = missions\act\escort.ini
        first_window = after_m05
        start = launch
        base = li01_01_base

        [OLMission]
        nickname = act_story
        script = missions\m01a\m01a.ini
        first_window = after_m01
        start = launch
        base = li01_01_base
        """;

    [Fact]
    public void EachScriptOfTwoModsGetsTheFirstLinkThatNamesItAndASlotScriptGetsNone()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var inputs = session.MissionInputs(FullCoverage.Instance);
        var scripts = MissionRun.Execute(inputs).Scripts;

        // The reader reads the lists in the order of the mod folders, not in the load order of the mods.
        Assert.Equal(["act_escort", "act_escort_again", "act_story", "low_rescue"], inputs.Links.All.Select(l => l.Nickname));
        Assert.Null(Script(SlotScript).Link);
        Assert.NotNull(Script(SlotScript).Slot);
        Assert.Equal(("low_rescue", "low"), (Script(Rescue).Link!.Nickname, Script(Rescue).Link!.Mod));
        Assert.Equal("act_escort", Script(Escort).Link!.Nickname);
        Assert.Same(inputs.Links.Find("LOW_RESCUE"), Script(Rescue).Link);
        Assert.Null(inputs.Links.Find("act_missing"));

        MissionScriptInfo Script(string path) => scripts.Single(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheScriptOfTheModelOfAScriptHasItsLink()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        Assert.Equal("act_escort", session.Missions.Model(Escort).Analysis.Script.Link?.Nickname);
        Assert.Null(session.Missions.Model(SlotScript).Analysis.Script.Link);
    }

    [Fact]
    public void AnOfferWithPlaceholdersKeepsItsLink()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var link = session.MissionInputs(FullCoverage.Instance).Links.ForScript(Escort)!;

        // The edit view gives the id of a text of the mod, and keeps the placeholder of a text that the mod does not have.
        Assert.NotEqual(0u, link.OfferTitle.Ids);
        Assert.Null(link.OfferTitle.Placeholder);
        Assert.Equal(new MissionText(0, "$str:escort_text"), link.OfferText);
        Assert.NotEqual(0u, link.OfferBriefing.Ids);
        Assert.Equal((MissionStart.JobBoard, 2u), (link.Start, link.OfferIcon));
    }

    [Fact]
    public void TheSessionReadsTheListsOnceForEachEditView()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var first = session.MissionInputs(FullCoverage.Instance).Links;

        Assert.Same(first, session.MissionInputs(FullCoverage.Instance).Links);
    }

    [Fact]
    public void TheSessionReadsTheListsAgainAfterASaveChangesTheEditView()
    {
        using var ws = Workspace();
        var session = ws.Session("low");
        var first = session.MissionInputs(FullCoverage.Instance).Links;
        var rescue = new SectionRef(@"DATA\MODS\low\ol_missions.ini", new SectionIdentity("OLMission", "low_rescue"));

        session.Execute(EditSessionTests.Set(rescue, "first_window", new StringValue("after_m04")));
        var saved = session.Save();

        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        var second = session.MissionInputs(FullCoverage.Instance).Links;
        Assert.NotSame(first, second);
        Assert.Equal("after_m04", second.Find("low_rescue")!.FirstWindow.Name);
        Assert.Equal("after_m02", first.Find("low_rescue")!.FirstWindow.Name);
    }

    [Fact]
    public void AFolderWithoutListsHasNoLinks()
    {
        using var folder = new MissionFolder();
        folder.Write(Rescue, Story);

        var links = MissionListLinks.Read(folder.Files(), folder.FreelancerIni());

        Assert.Empty(links.All);
        Assert.Null(links.ForScript(Rescue));
        Assert.Null(MissionRun.Execute(folder.Inputs() with { Links = links }).Scripts.Single(s => s.Slot == null).Link);
    }

    [Fact]
    public void TheWindowsHavePlainNamesTheirStagesAndTheNextStoryMission()
    {
        var windows = MissionListLinks.Windows;

        Assert.Equal(MissionWindow.All, windows.Select(w => w.Window));
        Assert.Equal(
            ["After Mission 1", "After Mission 2", "After Mission 3", "After Mission 4", "After Mission 5", "After Mission 7",
             "After Mission 8", "After the story"],
            windows.Select(w => w.Label));
        Assert.Equal([5, 9, 12, 15, 18, 24, 27, 42], windows.Select(w => w.Window.Stage));
        Assert.Equal(["M02", "M03", "M04", "M05", "M06", "M08", "M09", null], windows.Select(w => w.Next?.Slot));
        Assert.All(windows.Where(w => w.Next != null), w => Assert.True(w.Next!.StartStage > w.Window.Stage));
    }

    [Theory]
    [InlineData(@"DATA\MISSIONS\MYMOD\rescue.ini", "mymod", "mymod_rescue")]
    [InlineData(@"DATA\MISSIONS\MYMOD\Big Rescue.INI", "mymod", "mymod_big rescue")]
    [InlineData(@"DATA\MISSIONS\MYMOD\a,b;c.ini", "mymod", "mymod_a_b_c")]
    [InlineData("missions/side/escort.v2.ini", "my-mod", "my-mod_escort.v2")]
    [InlineData(@"DATA\MISSIONS\SIDE\side.ini", null, "side")]
    public void TheDefaultNicknameJoinsTheModAndTheFileName(string path, string? mod, string nickname) =>
        Assert.Equal(nickname, MissionListLinks.Empty.DefaultNickname(path, mod));

    [Fact]
    public void TheDefaultNicknameIsNeverLongerThanTheReaderAllows()
    {
        var nickname = MissionListLinks.Empty.DefaultNickname(@"DATA\MISSIONS\M\" + new string('a', 2000) + ".ini", "mymod");
        // The reader counts the UTF-8 bytes. Each 'é' is two bytes.
        var wide = MissionListLinks.Empty.DefaultNickname(@"DATA\MISSIONS\M\" + new string('é', 2000) + ".ini", "mymod");

        Assert.Equal(MissionList.MaxNickname, nickname.Length);
        Assert.StartsWith("mymod_a", nickname);
        Assert.Equal(MissionList.MaxNickname, System.Text.Encoding.UTF8.GetByteCount(wide));
        Assert.Equal(6 + MissionList.MaxNickname / 2 - 3, wide.Length);
    }

    [Fact]
    public void TheDefaultNicknameGetsANumberWhileALinkHasIt()
    {
        using var ws = Workspace();
        var links = ws.Session("act").MissionInputs(FullCoverage.Instance).Links;

        Assert.Equal("act_escort_2", links.DefaultNickname(@"DATA\MISSIONS\X\escort.ini", "act"));
        Assert.Equal("low_rescue_2", links.DefaultNickname(@"DATA\MISSIONS\X\RESCUE.ini", "low"));
        Assert.Equal("act_patrol", links.DefaultNickname(@"DATA\MISSIONS\X\patrol.ini", "act"));
    }

    [Fact]
    public void AScriptWithoutASlotAndALinkPlaysAsANewMissionWithAFreeNickname()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var script = session.Missions.Model(OtherEscort).Analysis.Script;
        var listed = MissionRun.Execute(session.MissionInputs(FullCoverage.Instance)).Scripts
            .Single(s => s.Path.Equals(OtherEscort, StringComparison.OrdinalIgnoreCase));

        // The link act_escort of another script has the default nickname, so the script gets a number.
        Assert.Equal(("act", null), (script.ModId, script.Link));
        Assert.Equal(("act_escort_2", null, null), (script.Host.Name, script.Host.Link, script.Host.Slot));
        Assert.Equal(script.Host.Name, listed.Host.Name);
    }

    private static TestWorkspace Workspace()
    {
        var ws = new TestWorkspace();
        ws.WriteBase(SlotScript, Story);
        ws.Mod("low", new Dictionary<string, string>
        {
            [@"files\DATA\MODS\low\ol_missions.ini"] = LowList,
            [@"files\" + Rescue] = Story,
        });
        ws.Mod("act", new Dictionary<string, string>
        {
            [@"files\DATA\MODS\act\ol_missions.ini"] = ActList,
            [@"files\" + Escort] = Story,
            [@"files\" + OtherEscort] = Story,
            ["strings.json"] = """
                { "strings": { "escort_title": "Escort" }, "infocards": { "escort_briefing": "<RDL/>" } }
                """,
        });
        ws.WriteProfile("low", "act");
        return ws;
    }
}
