using System.IO;
using System.Linq;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Data.Mods;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>The test layer of a play from a trigger (section 5.4 of the M6c design, build step 2.2).</summary>
public sealed class TestLayerTests
{
    private static StartPlan Plan(string trigger) =>
        StartPlan.Make(MissionTestData.Index(StartPlanTests.Script), StartPlanTests.Host, MissionStartPoint.At(trigger));

    [Fact]
    public void TheLayerLoadsAsATierOneMod()
    {
        using var ws = new TestWorkspace();
        var folder = Path.Combine(ws.Root, "test.play", "start", "layer");

        TestLayer.Write(folder, Plan("t_chosen"));
        var mod = Mod.Load(folder);

        Assert.Equal(TestLayer.ModId, mod.Id);
        Assert.Equal(ModManifest.DataTier, mod.Manifest.Tier);
        Assert.True(File.Exists(Path.Combine(folder, "patches", "DATA", "MISSIONS", "TEST", "test.ini")));
    }

    [Fact]
    public void TheMergeAddsTheTwoTriggersAtTheEndOfTheScript()
    {
        using var ws = new TestWorkspace();
        ws.WriteBase(MissionTestData.Path, StartPlanTests.Script);
        var folder = Path.Combine(ws.Root, "test.play", "start", "layer");
        TestLayer.Write(folder, Plan("t_chosen"));

        var overlay = ws.Build(Mod.Load(folder));
        var sections = TestWorkspace.Sections(overlay, MissionTestData.Path);

        Assert.Empty(overlay.Diagnostics);
        Assert.Equal(["ol_play_setup", "ol_play_world"], sections.TakeLast(2).Select(s => s["nickname"]![0].ToString()));
        Assert.Equal(MissionTestData.Index(StartPlanTests.Script).Document.Sections.Count + 2, sections.Count);
        // The merge removes its directives, so the game reads plain triggers.
        Assert.All(sections.TakeLast(2), s => Assert.Null(s["ol.new"]));
    }

    [Fact]
    public void ASecondWriteReplacesTheFolderAndLeavesNoOtherFolder()
    {
        using var ws = new TestWorkspace();
        var start = Path.Combine(ws.Root, "test.play", "start");
        var folder = Path.Combine(start, "layer");
        TestLayer.Write(folder, Plan("t_chosen"));

        // An exact start has no setup trigger, so its layer has no patch.
        TestLayer.Write(folder, Plan("t_restore"));

        Assert.False(Directory.Exists(Path.Combine(folder, "patches")));
        Assert.Equal(TestLayer.ModId, Mod.Load(folder).Id);
        Assert.Equal(["layer"], Directory.GetDirectories(start).Select(d => Path.GetFileName(d)));
    }

    /// <summary>
    /// The patch of a start from the link (section 5.2 of the mission list design): the layer gives the link
    /// <c>test = true</c> in the whole list file of a lower mod. The patch finds the <c>[OLMission]</c> section by its
    /// nickname. The link keeps each other key, also each repeated <c>after</c> line, and the other links do not
    /// change.
    /// </summary>
    [Fact]
    public void ThePatchOfALinkGivesTheTestKeyToTheLinkInTheListOfALowerMod()
    {
        using var ws = new TestWorkspace();
        ws.WriteBase(MissionTestData.Path, StartPlanTests.Script);
        var low = ws.Mod("low", new() { [@"files\" + ListPath] = ListText });
        var before = MissionList.Read(ws.Build(low).CreateFileSystem(), @"DATA\");
        var folder = Path.Combine(ws.Root, "test.play", "start", "layer");
        TestLayer.Write(folder,
            StartPlan.MakeFromLink(MissionTestData.Path, StartHost.NewMission(before.Find("ol_board")!)));

        var overlay = ws.Build(low, Mod.Load(folder));
        var after = MissionList.Read(overlay.CreateFileSystem(), @"DATA\");

        Assert.Equal(["mod.json", Path.Combine("patches", ListPath)],
            TestWorkspace.Files(folder).Keys);
        Assert.Empty(overlay.Diagnostics);
        Assert.Equal(["ol_first", "ol_board"], before.Links.Select(l => l.Nickname));
        Assert.Equal(["ol_first", "ol_intro"], before.Find("ol_board")!.After);
        Assert.False(before.Find("ol_board")!.Test);
        Assert.Equal([before.Links[0], before.Links[1] with { Test = true }], after.Links);
    }

    /// <summary>A start from the link writes no patch into the script, and a later start of the script has no patch of
    /// the list. So each layer holds only the patches of its own plan.</summary>
    [Fact]
    public void ALayerAfterAStartFromTheLinkHoldsOnlyThePatchOfItsPlan()
    {
        using var ws = new TestWorkspace();
        var folder = Path.Combine(ws.Root, "test.play", "start", "layer");
        TestLayer.Write(folder, StartPlan.MakeFromLink(MissionTestData.Path, StartHost.NewMission(StartPlanTests.Link)));

        TestLayer.Write(folder, Plan("t_chosen"));

        Assert.Equal(["mod.json", Path.Combine("patches", MissionTestData.Path)],
            TestWorkspace.Files(folder).Keys);
    }

    private const string ListPath = @"DATA\MODS\ol_mod\ol_missions.ini";

    /// <summary>A list with a launch link and a job-board link with each key of the format.</summary>
    private const string ListText = """
        [OLMission]
        nickname = ol_first
        script = missions\test\test.ini
        first_window = after_m01
        start = launch
        base = ol_base_a
        delay = 3

        [OLMission]
        nickname = ol_board
        script = missions\test\test.ini
        first_window = after_m03
        last_window = after_m08
        start = jobboard
        base = ol_base_b
        worth_min = 20000
        after = ol_first
        after = ol_intro
        offer_title = 101
        offer_text = 102
        offer_briefing = 103
        offer_icon = 2
        offer_reward = 8000
        """;

    [Fact]
    public void TheLayerIsNotAModOfTheProfile()
    {
        using var ws = new TestWorkspace();
        ws.WriteProfile();
        var folder = Path.Combine(ws.Root, "test.play", "start", "layer");
        TestLayer.Write(folder, Plan("t_chosen"));

        var profile = ModProfile.Load(ws.ProfilePath);

        Assert.DoesNotContain(profile.Mods, m => m.Id == TestLayer.ModId);
    }
}
