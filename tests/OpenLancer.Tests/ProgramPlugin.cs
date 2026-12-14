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
/// The fake mission plugin (<see cref="ExportGame.PluginBytes"/>) in the release folder next to the test program and
/// the oltool of the test folder. Only a test of <see cref="ProgramFolderCollection"/> makes it. Dispose deletes it.
/// </summary>
internal sealed class ProgramPlugin : IDisposable
{
    private static readonly string Folder =
        Path.Combine([AppContext.BaseDirectory, .. MissionPlugin.ReleaseFolder.Split('\\')]);

    private readonly bool toolsExisted = Directory.Exists(Path.GetDirectoryName(Folder));

    public ProgramPlugin()
    {
        SkipWhenInstalled();
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(FilePath, ExportGame.PluginBytes);
    }

    /// <summary>The full path of the plugin file.</summary>
    public static string FilePath => Path.Combine(Folder, MissionPlugin.FileName);

    /// <summary>Skips the test when the test program has a plugin file of its own. A test of a program without a plugin
    /// calls it first.</summary>
    public static void SkipWhenInstalled() =>
        Assert.SkipWhen(File.Exists(FilePath), $"The test program has a plugin file at {FilePath}.");

    public void Dispose()
    {
        File.Delete(FilePath);
        Directory.Delete(toolsExisted ? Folder : Path.GetDirectoryName(Folder)!, recursive: true);
    }
}
