using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Export;

/// <summary>The note of the Export dialog at the retail targets of a mod with new missions.</summary>
/// <param name="Text">The note in one or two sentences.</param>
/// <param name="Tooltip">The details of the note.</param>
/// <param name="Refused">True when the export refuses the retail packages, because the program has no plugin.</param>
public sealed record MissionPluginNote(string Text, string Tooltip, bool Refused);

/// <summary>
/// The mission plugin of the retail games, <c>olmissions.dll</c>, and the one place for its facts. The plugin starts the
/// missions of the mission lists of the mods in the retail games. A package or a play copy of a retail game with a
/// mission list needs the plugin file and its line in <c>[Initial SP DLLs]</c> of <c>EXE\freelancer.ini</c>. The game
/// stops at the main menu when it has the line and not the file.
/// </summary>
/// <remarks>
/// The release has the plugin in <see cref="ReleaseFolder"/> next to the programs (<c>tools/release.ps1</c>). A build of
/// OpenLancer from its source code makes it with <c>native/olmissions/build.ps1</c>.
/// </remarks>
public sealed class MissionPlugin
{
    /// <summary>The file name of the plugin.</summary>
    public const string FileName = "olmissions.dll";

    /// <summary>The install path of the plugin in an installed game. The packages of the retail games use it.</summary>
    public const string InstallPath = InstalledGameFolder + FileName;

    /// <summary>The folder of the DLLs of <see cref="SectionName"/> in an installed game: <c>path = ..\dlls\bin</c> of the
    /// section.</summary>
    private const string InstalledGameFolder = @"DLLS\BIN\";

    /// <summary>The folder of the DLLs of <see cref="SectionName"/> in a source build of the game: <c>path = .</c> of the
    /// section, so the folder of the program. The layout maps <c>EXE\</c> to <c>bin\</c> (see
    /// <see cref="GameBase.ToDisk"/>).</summary>
    private const string SourceBuildFolder = @"EXE\";

    /// <summary>The file name of the log that the plugin writes next to its file.</summary>
    private const string LogName = "olmissions.log";

    /// <summary>The file name of the older log. At a game start, the plugin moves a log of 1 MiB or more to this file.
    /// The move replaces an earlier older log.</summary>
    private const string OldLogName = LogName + ".old";

    /// <summary>The install path of the plugin in a game of the layout, in the folder from which the game loads the DLLs
    /// of <see cref="SectionName"/>.</summary>
    public static string InstallPathIn(GameLayout layout) => DllFolder(layout) + FileName;

    /// <summary>The install path of the log that the plugin writes in a game of the layout.</summary>
    public static string LogPathIn(GameLayout layout) => DllFolder(layout) + LogName;

    /// <summary>The install paths of the logs that the plugin writes in a game of the layout: the log and the older log.
    /// The game writes them, so a play copy does not copy them from the game.</summary>
    public static string[] LogPathsIn(GameLayout layout) => [LogPathIn(layout), DllFolder(layout) + OldLogName];

    private static string DllFolder(GameLayout layout) =>
        layout == GameLayout.SourceBuild ? SourceBuildFolder : InstalledGameFolder;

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
        "there. When you build OpenLancer from its source code, build the plugin with native/olmissions/build.ps1 (see " +
        $"CONTRIBUTING.md). Then copy {FileName} into that folder.";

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

    /// <summary>The preview note of the new missions in the retail games, while <see cref="Checked"/> is
    /// false.</summary>
    public const string PreviewText = "The new missions in the retail games are a preview. OpenLancer did not confirm " +
                                      "them in a play test of the retail games yet.";

    /// <summary>
    /// The note of the Export dialog for a mod with new missions, or null. A mod without a mission list, or an export
    /// with no retail target, gets no note. The note tells that each retail package that the export writes carries the
    /// plugin, or that the export refuses the retail packages because the program has no plugin.
    /// </summary>
    /// <param name="missionList">True when the mod has a mission list (see <see cref="Mods.Mod.HasMissionList"/>).</param>
    /// <param name="targets">The targets of the export.</param>
    /// <param name="plugin">The plugin of the program (<see cref="Installed"/>), or null.</param>
    public static MissionPluginNote? ExportNote(bool missionList, IEnumerable<ExportTarget> targets, MissionPlugin? plugin)
    {
        if (!missionList || !targets.Any(t => t.IsRetail))
            return null;
        const string Need = "This mod has a mission list. Its new missions need the mission plugin " + FileName +
                            " in the retail games.";
        if (plugin == null)
            return new MissionPluginNote(
                "New missions: the export refuses the retail packages, because this program has no mission plugin.",
                $"{Need} {MissingText}", Refused: true);
        var version = plugin.FileVersion is { } file ? $", version {file}," : "";
        return new MissionPluginNote(
            $"New missions: each retail package that the export writes carries the mission plugin {FileName}." +
            (Checked ? "" : " The retail route is a preview."),
            $"{Need} Each retail package that the export writes carries {FileName}{version} with the SHA-256 " +
            $"{plugin.Sha256}. It adds the " +
            $"line \"{Line}\" as the last DLL line of [{SectionName}] in EXE\\freelancer.ini. The README of the " +
            "package names them." + (Checked ? "" : $" {PreviewText} Test the packages in your game before you publish them."),
            Refused: false);
    }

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

    /// <summary>The plugin in <see cref="ReleaseFolder"/> of a program folder, or null when the file does not exist or
    /// the program cannot read it now.</summary>
    /// <param name="programFolder">The folder of the program.</param>
    public static MissionPlugin? NextTo(string programFolder)
    {
        var path = System.IO.Path.Combine([programFolder, .. ReleaseFolder.Split('\\'), FileName]);
        byte[] bytes;
        string? version;
        try
        {
            bytes = File.ReadAllBytes(path);
            // The version info reads the resource of the 32-bit DLL from the file. It does not load the DLL.
            version = FileVersionInfo.GetVersionInfo(path).FileVersion;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A missing file, or a file that another program writes now (for example a copy in File Explorer), is no
            // plugin. The next call reads the file again.
            return null;
        }
        return new MissionPlugin(path, bytes, string.IsNullOrWhiteSpace(version) ? null : version);
    }

    /// <summary>True when a <c>DLL</c> line names the plugin file.</summary>
    internal static bool Names(Entry line) =>
        line.Count > 0 && line[0].ToString().Trim().Equals(FileName, StringComparison.OrdinalIgnoreCase);
}
