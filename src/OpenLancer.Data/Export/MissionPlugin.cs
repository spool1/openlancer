using System;
using System.Diagnostics;
using System.IO;
using LibreLancer.Data.Ini;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Export;

/// <summary>
/// The mission plugin of the retail games, <c>olmissions.dll</c>, and the one place for its facts. The plugin starts the
/// missions of the mission lists of the mods in the retail games. A package or a play copy of a retail game with a
/// mission list needs the plugin file and its line in <c>[Initial SP DLLs]</c> of <c>EXE\freelancer.ini</c>. The game
/// stops at the main menu when it has the line and not the file.
/// </summary>
/// <remarks>
/// The release has the plugin in <see cref="ReleaseFolder"/> next to the programs (<c>tools/release.ps1</c>). A source
/// build makes it with <c>native/olmissions/build.ps1</c>.
/// </remarks>
public sealed class MissionPlugin
{
    /// <summary>The file name of the plugin.</summary>
    public const string FileName = "olmissions.dll";

    /// <summary>The install path of the plugin in the game.</summary>
    public const string InstallPath = @"DLLS\BIN\" + FileName;

    /// <summary>The folder of the plugin next to the programs, as the release has it.</summary>
    public const string ReleaseFolder = @"tools\olmissions";

    /// <summary>The section of <c>EXE\freelancer.ini</c> whose <c>DLL</c> lines the game loads at the start of a game on
    /// one computer.</summary>
    public const string SectionName = "Initial SP DLLs";

    /// <summary>The values of the <c>DLL</c> line of the plugin: the file, the name of the plugin and its priority.</summary>
    internal static readonly string[] LineValues = [FileName, "olmissions", "NORMAL"];

    /// <summary>The line of the plugin in <see cref="SectionName"/>. It is the last <c>DLL</c> line of the section.</summary>
    public static readonly string Line = "DLL = " + string.Join(", ", LineValues);

    /// <summary>The reason of a refusal when the program has no plugin file.</summary>
    public static readonly string MissingText =
        $@"The mission plugin {FileName} is not in the folder {ReleaseFolder} next to the program. The release has it " +
        "there. In a source build, build it with native/olmissions/build.ps1 (see CONTRIBUTING.md). Then copy " +
        $"{FileName} into that folder.";

    private MissionPlugin(string path, byte[] bytes, string? fileVersion)
    {
        Path = path;
        Bytes = bytes;
        Sha256 = ContentHash.Of(bytes);
        FileVersion = fileVersion;
    }

    /// <summary>True when the owner play test confirmed the missions of the lists in the retail games. Until then, the
    /// editor shows the retail route of the lists as a preview.</summary>
    public static bool Checked => false;

    /// <summary>The plugin next to the running program, or null. Each call reads the file again, so a file that the user
    /// copies there while the program runs counts at the next call.</summary>
    public static MissionPlugin? Installed => NextTo(AppContext.BaseDirectory);

    /// <summary>The full path of the plugin file.</summary>
    public string Path { get; }

    /// <summary>The bytes of the plugin file.</summary>
    public byte[] Bytes { get; }

    /// <summary>The SHA-256 of <see cref="Bytes"/>, in lower-case hex digits.</summary>
    public string Sha256 { get; }

    /// <summary>The file version of the version resource, or null when the file has none.</summary>
    public string? FileVersion { get; }

    /// <summary>The plugin in <see cref="ReleaseFolder"/> of a program folder, or null when the file does not
    /// exist.</summary>
    /// <param name="programFolder">The folder of the program.</param>
    public static MissionPlugin? NextTo(string programFolder)
    {
        var path = System.IO.Path.Combine([programFolder, .. ReleaseFolder.Split('\\'), FileName]);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        // The version info reads the resource of the 32-bit DLL from the file. It does not load the DLL.
        var version = FileVersionInfo.GetVersionInfo(path).FileVersion;
        return new MissionPlugin(path, bytes, string.IsNullOrWhiteSpace(version) ? null : version);
    }

    /// <summary>True when a <c>DLL</c> line names the plugin file.</summary>
    internal static bool Names(Entry line) =>
        line.Count > 0 && line[0].ToString().Trim().Equals(FileName, StringComparison.OrdinalIgnoreCase);
}
