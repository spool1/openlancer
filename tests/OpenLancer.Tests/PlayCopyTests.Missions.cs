using System.IO;
using System.Linq;
using System.Text;
using OpenLancer.Data.Export;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.PlayCopies;
using Xunit;
using static OpenLancer.Tests.PlayGame;

namespace OpenLancer.Tests;

/// <summary>
/// The install of new missions into a play copy (Ctrl+F5): the mission plugin is a real file, the line is the last DLL
/// line of <c>[Initial SP DLLs]</c>, and the list is in the copy. The log that the game writes stays, and the checks do
/// not report it.
/// </summary>
public sealed partial class PlayCopyTests
{
    private static readonly string ListPath = @"DATA\MODS\m\ol_missions.ini";

    private static readonly byte[] GameLog = Encoding.ASCII.GetBytes("a log line of the game\r\n");

    /// <summary>The build of Play in the game of a mod with a mission list, with the fake plugin.</summary>
    private PlayBuildResult ListBuild(Mod mod)
    {
        var build = PlayBuild.Run(game.Export.Report(), [mod], TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator,
            game.Export.Plugin(), requirePlugin: true);
        Assert.False(build.HasErrors, string.Join("\n", build.Problems));
        return build;
    }

    private string[] CopyDllLines() =>
        ExportGame.DllLines(ExportGame.Parse(File.ReadAllText(game.CopyPath(ModOverlay.FreelancerIniPath))),
            MissionPlugin.SectionName);

    [Fact]
    public void TheInstallOfAMissionListAddsThePluginAsARealFileAndItsLine()
    {
        game.Export.AddInitialDlls();
        var gameIni = File.ReadAllBytes(game.Game.PathOf(ModOverlay.FreelancerIniPath));
        using var copy = game.Make();
        var before = Stamps(game.Root);

        var result = copy.Install(ListBuild(game.Export.ListMod()).Files, "test.json");

        Assert.Empty(result.Problems);
        Assert.Equal(ExportGame.PluginBytes, File.ReadAllBytes(game.CopyPath(MissionPlugin.InstallPath)));
        Assert.False(File.Exists(game.Game.PathOf(MissionPlugin.InstallPath)));
        Assert.Equal(ExportGame.PluginLine, CopyDllLines()[^1]);
        Assert.Equal(ExportGame.ListText, File.ReadAllText(game.CopyPath(ListPath)).Replace("\r\n", "\n"));
        Assert.Contains(MissionPlugin.InstallPath, copy.Record.Installed.Keys);
        Assert.Equal(gameIni, File.ReadAllBytes(game.Game.PathOf(ModOverlay.FreelancerIniPath)));
        Assert.Equal(before, Stamps(game.Root));
        Assert.Equal(game.CopyPath(ExportGame.PluginLogPath), copy.PluginLogPath);
    }

    /// <summary>The game writes the log of the plugin into the play copy. An install and the checks keep it. An install
    /// without the lists, and the uninstall, remove the plugin and its line.</summary>
    [Fact]
    public void TheLogOfTheGameStaysAndAnInstallWithoutListsRemovesThePlugin()
    {
        game.Export.AddInitialDlls();
        var gameIni = File.ReadAllBytes(game.Game.PathOf(ModOverlay.FreelancerIniPath));
        var mod = game.Export.ListMod();
        using var copy = game.Make();
        copy.Install(ListBuild(mod).Files, null);
        File.WriteAllBytes(copy.PluginLogPath, GameLog);

        var again = copy.Install(ListBuild(mod).Files, null);

        Assert.Empty(again.Problems);
        Assert.Equal(0, again.Written);
        Assert.Equal(GameLog, File.ReadAllBytes(copy.PluginLogPath));
        Assert.Empty(copy.Check().Problems);

        var plain = copy.Install(game.Build(game.Export.GoodsMod(GoodsPatch, "goods")), null);

        Assert.Empty(plain.Problems);
        Assert.False(File.Exists(game.CopyPath(MissionPlugin.InstallPath)));
        Assert.False(File.Exists(game.CopyPath(ListPath)));
        Assert.Equal(gameIni, File.ReadAllBytes(game.CopyPath(ModOverlay.FreelancerIniPath)));
        Assert.Equal(GameLog, File.ReadAllBytes(copy.PluginLogPath));
        Assert.Empty(copy.Check().Problems);

        copy.Install(ListBuild(mod).Files, null);
        var uninstalled = copy.Uninstall();

        Assert.Empty(uninstalled.Problems);
        Assert.False(File.Exists(game.CopyPath(MissionPlugin.InstallPath)));
        Assert.DoesNotContain(ExportGame.PluginLine, CopyDllLines());
        Assert.Equal(gameIni, File.ReadAllBytes(game.CopyPath(ModOverlay.FreelancerIniPath)));
        Assert.Equal(GameLog, File.ReadAllBytes(copy.PluginLogPath));
        Assert.Empty(copy.Check().Problems);
    }

    /// <summary>A game with a plugin log, for example after the install of a drop-in zip, keeps its log. The play copy
    /// does not link it, so the game of the play copy writes its own log and the game folder does not change.</summary>
    [Theory]
    [InlineData(PlayCopyMode.Links)]
    [InlineData(PlayCopyMode.Full)]
    public void ThePlayCopyDoesNotTakeThePluginLogOfTheGame(PlayCopyMode mode)
    {
        game.Game.WriteBytes(ExportGame.PluginLogPath, GameLog);
        var before = Stamps(game.Root);
        using var copy = game.Make(mode);

        Assert.False(File.Exists(copy.PluginLogPath));
        Assert.DoesNotContain(ExportGame.PluginLogPath, copy.Record.Entries.Keys);
        File.WriteAllText(copy.PluginLogPath, "a log line of the play copy\r\n");

        Assert.Empty(copy.Check().Problems);
        Assert.Empty(copy.Install(game.Build(GoodsMod()), null).Problems);
        Assert.Equal("a log line of the play copy\r\n", File.ReadAllText(copy.PluginLogPath));
        Assert.Equal(before, Stamps(game.Root));
    }
}
