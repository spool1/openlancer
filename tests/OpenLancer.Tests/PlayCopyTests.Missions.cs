using System.IO;
using System.Linq;
using System.Text;
using OpenLancer.Data.Export;
using OpenLancer.Data.Missions.Run;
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
    private const string ListPath = ExportGame.ListPath;

    private static readonly byte[] GameLog = Encoding.ASCII.GetBytes("a log line of the game\r\n");

    /// <summary>The build of Play in the game of a mod with a mission list, with the fake plugin.</summary>
    private PlayBuildResult ListBuild(Mod mod)
    {
        var build = PlayBuild.Run(game.Export.Report(), [mod], TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator,
            game.Export.Plugin(), requirePlugin: true);
        Assert.False(build.HasErrors, string.Join("\n", build.Problems));
        return build;
    }

    /// <summary>The game runs each list of the play copy, so a list of the game folder also needs the plugin. Without a
    /// plugin, the error names that list, because no mod of the profile has one.</summary>
    [Fact]
    public void AListOfTheGameFolderWithoutAPluginGivesAnErrorThatNamesTheList()
    {
        game.Export.AddInitialDlls();
        game.Export.Game.Write(@"DATA\MODS\other\ol_missions.ini", "[OLMission]\nnickname = other_one\nscript = " +
            "missions\\other\\x.ini\nfirst_window = after_m03\nstart = launch\nbase = li01_01_base\n");
        var mod = game.Export.GoodsMod("[Good]\nnickname = lf_hull\nprice = 5600\n");

        var build = PlayBuild.Run(game.Export.Report(), [mod], TestWorkspace.FakeDllWriter.Instance,
            ThnScripts.Evaluator, plugin: null, requirePlugin: true);

        var error = Assert.Single(build.Problems, p => p.Severity == OpenLancer.Data.DiagnosticSeverity.Error);
        var list = Assert.Single(build.Files.MissionLists);
        Assert.Equal(@"DATA\MODS\other\ol_missions.ini", list, ignoreCase: true);
        Assert.Equal(PlayCopyTexts.PluginMissing(game.Export.Report().Name, list), error.Message);
        Assert.StartsWith($"The game folder has the mission list {list}, so the play copy", error.Message);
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

    /// <summary>A game with plugin logs, for example after the install of a drop-in zip, keeps its logs. The play copy
    /// does not link them, so the game of the play copy writes its own logs and the game folder does not change. The
    /// plugin moves a log of 1 MiB or more to <c>olmissions.log.old</c> at a game start, so that file is a log too.
    /// </summary>
    [Theory]
    [InlineData(PlayCopyMode.Links)]
    [InlineData(PlayCopyMode.Full)]
    public void ThePlayCopyDoesNotTakeThePluginLogsOfTheGame(PlayCopyMode mode)
    {
        game.Game.WriteBytes(ExportGame.PluginLogPath, GameLog);
        game.Game.WriteBytes(ExportGame.PluginOldLogPath, GameLog);
        var before = Stamps(game.Root);
        using var copy = game.Make(mode);
        var oldLog = game.CopyPath(ExportGame.PluginOldLogPath);

        Assert.False(File.Exists(copy.PluginLogPath));
        Assert.False(File.Exists(oldLog));
        Assert.DoesNotContain(ExportGame.PluginLogPath, copy.Record.Entries.Keys);
        Assert.DoesNotContain(ExportGame.PluginOldLogPath, copy.Record.Entries.Keys);
        File.WriteAllText(copy.PluginLogPath, "a log line of the play copy\r\n");
        File.WriteAllText(oldLog, "an older log line of the play copy\r\n");

        Assert.Empty(copy.Check().Problems);
        Assert.Empty(copy.Install(game.Build(GoodsMod()), null).Problems);
        Assert.Equal("a log line of the play copy\r\n", File.ReadAllText(copy.PluginLogPath));
        Assert.Equal("an older log line of the play copy\r\n", File.ReadAllText(oldLog));
        Assert.Equal(before, Stamps(game.Root));
    }

    /// <summary>"Play mission in the game > From the link" merges the test layer after the mods, only for its build. The
    /// list of the play copy then has <c>test = true</c> for the link, and the mod does not change.</summary>
    [Fact]
    public void TheTestLayerOfAStartFromTheLinkGivesTheLinkTestTrueInThePlayCopy()
    {
        game.Export.AddInitialDlls();
        var mod = game.Export.ListMod();
        var list = Path.Combine(mod.Folder, "files", ListPath);
        var before = File.ReadAllText(list);
        var plan = StartPlan.MakeFromLink(ExportGame.ListScript, StartHost.NewMission(ExportGame.ListLink));
        var folder = Path.Combine(game.Game.Folder, "layer");
        TestLayer.Write(folder, plan);
        var layer = Mod.Load(folder);
        var report = game.Export.Report();
        using var copy = game.Make();

        var build = PlayBuild.Run(report, [mod], TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator,
            game.Export.Plugin(), requirePlugin: true, testLayer: layer);
        var result = copy.Install(build.Files, "test.json");

        Assert.False(build.HasErrors, string.Join("\n", build.Problems));
        Assert.Empty(result.Problems);
        var link = ExportGame.Section(ExportGame.Parse(File.ReadAllText(game.CopyPath(ListPath))), "m_one");
        Assert.True(link["test"]?[0].ToBoolean());
        Assert.Equal(ExportGame.ListLink.Base, link["base"]?[0].ToString());
        Assert.Equal(ExportGame.PluginLine, CopyDllLines()[^1]);
        Assert.Equal(before, File.ReadAllText(list));
    }
}
