using System;
using System.IO;
using OpenLancer.Data.Export;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The tests that write a file into the folder of the test program. The collection runs alone, so no other test sees the
/// file.
/// </summary>
[CollectionDefinition(nameof(ProgramFolderCollection), DisableParallelization = true)]
public sealed class ProgramFolderCollection;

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
        var folder = Path.Combine(AppContext.BaseDirectory, "tools", "olmissions");
        var file = Path.Combine(folder, MissionPlugin.FileName);
        Assert.SkipWhen(File.Exists(file), $"The test program has a plugin file at {file}.");
        using var game = new ExportGame();
        var mod = game.ListMod();
        ExportRequest Request() => ExportRequest.Of(mod, [ExportTarget.Vanilla], [game.Report()], game.Game.Folder,
            ExportForms.All, TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator, out _);
        var toolsExisted = Directory.Exists(Path.GetDirectoryName(folder));

        var before = Request();
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(file, ExportGame.PluginBytes);

            var after = Request();

            Assert.Null(before.Plugin);
            Assert.Equal(file, after.Plugin!.Path);
            Assert.Equal(ExportGame.PluginBytes, after.Plugin.Bytes);
            Assert.Equal(MissionPlugin.Installed!.Sha256, after.Plugin.Sha256);
        }
        finally
        {
            File.Delete(file);
            Directory.Delete(toolsExisted ? folder : Path.GetDirectoryName(folder)!, recursive: true);
        }
    }
}
