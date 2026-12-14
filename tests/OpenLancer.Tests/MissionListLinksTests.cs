using System.Linq;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Missions;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The link model of the missions outside the story slots: the read of the mission lists, the story windows and the
/// nickname of a script without a link.
/// </summary>
public sealed class MissionListLinksTests
{
    private const string Rescue = @"DATA\MISSIONS\LOW\rescue.ini";

    [Fact]
    public void AFolderWithoutListsHasNoLinks()
    {
        using var folder = new MissionFolder();
        folder.Write(Rescue, Story);

        var links = MissionListLinks.Read(folder.Files(), folder.FreelancerIni());

        Assert.Empty(links.All);
        Assert.Null(links.ForScript(Rescue));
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
        Assert.Equal(nickname, MissionListLinks.DefaultNickname(path, mod));

    [Fact]
    public void TheDefaultNicknameIsNeverLongerThanTheReaderAllows()
    {
        var nickname = MissionListLinks.DefaultNickname(@"DATA\MISSIONS\M\" + new string('a', 2000) + ".ini", "mymod");

        Assert.Equal(MissionList.MaxNickname, nickname.Length);
        Assert.StartsWith("mymod_a", nickname);
    }
}
