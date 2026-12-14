using OpenLancer.Data.Export;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The request of the programs takes the mission plugin next to the program. The Export dialog, the checks and "Play this
/// mod alone" of the Mods window, oltool export, oltool publish and the agent tool export_mod build their request with
/// <see cref="ExportRequest.Of"/>, so all of them get the same plugin.
/// </summary>
[Collection(nameof(ProgramFolderCollection))]
public sealed class ExportRequestPluginTests
{
    [Fact]
    public void TheRequestTakesThePluginNextToTheProgramAtEachCall()
    {
        ProgramPlugin.SkipWhenInstalled();
        using var game = new ExportGame();
        var mod = game.ListMod();
        ExportRequest Request() => ExportRequest.Of(mod, [ExportTarget.Vanilla], [game.Report()], game.Game.Folder,
            ExportForms.All, TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator, out _);

        var before = Request();
        using var plugin = new ProgramPlugin();
        var after = Request();

        Assert.Null(before.Plugin);
        Assert.Equal(ProgramPlugin.FilePath, after.Plugin!.Path);
        Assert.Equal(ExportGame.PluginBytes, after.Plugin.Bytes);
        Assert.Equal(MissionPlugin.Installed!.Sha256, after.Plugin.Sha256);
    }
}
