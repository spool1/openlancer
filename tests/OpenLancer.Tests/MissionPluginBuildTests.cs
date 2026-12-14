using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Export;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using Xunit;
using static OpenLancer.Tests.ExportGame;

namespace OpenLancer.Tests;

/// <summary>
/// A target build with the plugin line adds the line of the mission plugin to <c>[Initial SP DLLs]</c> and the plugin
/// file when the merged data has a mission list. The fixtures are hand-written in the form of each game.
/// </summary>
public sealed class MissionPluginBuildTests
{
    private const string List = """
        [OLMission]
        nickname = m_one
        script = missions\m\one.ini
        first_window = after_m03
        start = launch
        base = li01_01_base
        """;

    private static readonly byte[] PluginBytes = Encoding.ASCII.GetBytes("not a real plugin");

    private static readonly string[] ResourcesOfVanilla = ["InfoCards.dll"];

    /// <summary>A game with the sections of <c>[Initial SP DLLs]</c> and <c>[Initial MP DLLs]</c>.</summary>
    private static ExportGame Game(bool hd = false)
    {
        var game = new ExportGame(hd);
        game.AddInitialDlls();
        return game;
    }

    /// <summary>A mod with a mission list, and more files.</summary>
    private static Mod ListMod(ExportGame game, string id = "m", Dictionary<string, string>? more = null)
    {
        var files = new Dictionary<string, string>(more ?? []) { [$@"files\DATA\MODS\{id}\ol_missions.ini"] = List };
        return game.Mod(id, files);
    }

    /// <summary>A plugin file in the release folder of a test program folder.</summary>
    private static MissionPlugin Plugin(ExportGame game)
    {
        var folder = Path.Combine(game.Game.Folder, "program");
        var file = Path.Combine(folder, "tools", "olmissions", MissionPlugin.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, PluginBytes);
        return MissionPlugin.NextTo(folder)!;
    }

    private static TargetFiles Build(ExportGame game, IReadOnlyList<Mod> mods, bool line = true,
        MissionPlugin? plugin = null) =>
        TargetBuild.Run(game.Base, mods, ModExport.DllName(mods[^1].Id), TestWorkspace.FakeDllWriter.Instance,
            ThnScripts.Evaluator, pluginLine: line, plugin: plugin);

    /// <summary>The changed freelancer.ini of a build, parsed from its bytes.</summary>
    private static IniDocument FreelancerIni(TargetFiles files) =>
        Parse(Text(files.File(ModOverlay.FreelancerIniPath)!.Bytes), ModOverlay.FreelancerIniPath);

    /// <summary>The values of each <c>DLL</c> line of the sections with a name, in file order.</summary>
    private static string[] DllLines(IniDocument document, string section) =>
        document.Sections.Where(s => s.Name.Equals(section, StringComparison.OrdinalIgnoreCase))
            .SelectMany(s => s)
            .Where(e => e.Name.Equals("DLL", StringComparison.OrdinalIgnoreCase))
            .Select(e => string.Join(", ", e.Select(v => v.ToString()!.Trim())))
            .ToArray();

    private static string PluginLine => string.Join(", ", MissionPlugin.LineValues);

    private static void AssertNoProblems(TargetFiles files) => Assert.Empty(files.Diagnostics);

    [Fact]
    public void ThePluginLineHasTheValuesOfThePlugin()
    {
        Assert.Equal("DLL = olmissions.dll, olmissions, NORMAL", MissionPlugin.Line);
        Assert.Equal(@"DLLS\BIN\olmissions.dll", MissionPlugin.InstallPath);
        Assert.False(MissionPlugin.Checked);
        // The reason of a refusal names the folder of the release and the build script of a source build.
        Assert.Contains(@"tools\olmissions next to the program", MissionPlugin.MissingText);
        Assert.Contains("native/olmissions/build.ps1", MissionPlugin.MissingText);
    }

    [Fact]
    public void TheLineIsTheLastDllLineOfTheGameAfterTheLastControllerAndTheOtherSectionsStay()
    {
        using var game = Game();
        var mod = ListMod(game);

        var files = Build(game, [mod], plugin: Plugin(game));

        AssertNoProblems(files);
        var ini = FreelancerIni(files);
        Assert.Equal(["Core.dll, FirstSupport, HIGHEST", "Core.dll, SecondSupport, NORMAL", "Core.dll, LastPop, LOWEST", PluginLine],
            DllLines(ini, MissionPlugin.SectionName));
        Assert.Equal(["Core.dll, FirstSupport, HIGHEST"], DllLines(ini, "Initial MP DLLs"));
        Assert.Equal(ResourcesOfVanilla, DllLines(ini, "Resources"));
        // The game file keeps its other lines and comments, and the line comes right after the last DLL line.
        var text = Text(files.File(ModOverlay.FreelancerIniPath)!.Bytes);
        Assert.Contains("; a comment between the lines\r\n", text);
        Assert.Contains("DLL = Core.dll, LastPop, LOWEST ; the last controller\r\n" + MissionPlugin.Line + "\r\n", text);
    }

    [Fact]
    public void TheLineOfHdEditionComesAfterTheLineOfTheAddedDll()
    {
        using var game = Game(hd: true);
        var mod = ListMod(game);

        var files = Build(game, [mod], plugin: Plugin(game));

        AssertNoProblems(files);
        var ini = FreelancerIni(files);
        var lines = DllLines(ini, MissionPlugin.SectionName);
        Assert.Equal(["names.dll, pilot 2 2-2", PluginLine], lines[^2..]);
        Assert.Equal(5, lines.Length);
        Assert.Equal(["Core.dll, FirstSupport, HIGHEST"], DllLines(ini, "Initial MP DLLs"));
        Assert.Equal(HdDlls, DllLines(ini, "Resources"));
    }

    [Fact]
    public void ABuildWithoutAListGetsNoLineAndNoPlugin()
    {
        using var game = Game();
        var mod = game.GoodsMod("[Good]\nnickname = lf_hull\nprice = 5600\n");

        var files = Build(game, [mod], plugin: Plugin(game));

        AssertNoProblems(files);
        Assert.Null(files.File(ModOverlay.FreelancerIniPath));
        Assert.Null(files.File(MissionPlugin.InstallPath));
        Assert.Empty(files.MissionLists);
        Assert.False(files.NeedsPlugin);
    }

    [Fact]
    public void ABuildWithoutTheFlagAndTheDefaultMergeGetNoLine()
    {
        using var game = Game();
        var mod = ListMod(game);

        var files = Build(game, [mod], line: false, plugin: Plugin(game));
        var overlay = ModOverlay.Build(game.Base, [mod], TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator,
            OverlayOptions.Default);

        AssertNoProblems(files);
        Assert.Null(files.File(ModOverlay.FreelancerIniPath));
        Assert.Null(files.File(MissionPlugin.InstallPath));
        Assert.False(files.NeedsPlugin);
        // The list is a part of the build also without the flag.
        Assert.Equal([@"DATA\MODS\m\ol_missions.ini"], files.MissionLists, StringComparer.OrdinalIgnoreCase);
        Assert.False(OverlayOptions.Default.MissionPluginLine);
        Assert.Empty(overlay.Diagnostics);
        Assert.DoesNotContain(overlay.Files, f => f.Path.Equals(ModOverlay.FreelancerIniPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AGameWithTheLineAsTheLastDllLineGetsNoSecondLine()
    {
        using var game = Game();
        game.AddInitialDlls(SpDlls + "DLL = OLMISSIONS.DLL, olmissions, NORMAL\n\n");
        var mod = ListMod(game);

        var files = Build(game, [mod], plugin: Plugin(game));

        AssertNoProblems(files);
        // The merge does not change freelancer.ini, so the build does not hold it.
        Assert.Null(files.File(ModOverlay.FreelancerIniPath));
        Assert.NotNull(files.File(MissionPlugin.InstallPath));
    }

    [Fact]
    public void AGameWithTheLineBeforeOtherDllLinesGetsAWarningAndNoSecondLine()
    {
        using var game = Game();
        game.AddInitialDlls("[Initial SP DLLs]\nDLL = olmissions.dll, olmissions, NORMAL\nDLL = Core.dll, LastPop, LOWEST\n\n");
        var mod = ListMod(game);

        var files = Build(game, [mod], plugin: Plugin(game));

        var warning = Assert.Single(files.Diagnostics);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("move the line to the end of the section", warning.Message);
        Assert.Null(files.File(ModOverlay.FreelancerIniPath));
    }

    [Fact]
    public void AGameWithoutTheSectionGivesAnError()
    {
        using var game = new ExportGame();
        var mod = ListMod(game);

        var files = Build(game, [mod], plugin: Plugin(game));

        var error = Assert.Single(files.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("No [Initial SP DLLs] section", error.Message);
        Assert.True(files.HasErrors);
    }

    [Fact]
    public void AListOfALowerModAlsoCounts()
    {
        using var game = Game();
        var low = ListMod(game, "low");
        var high = game.GoodsMod("[Good]\nnickname = lf_hull\nprice = 5600\n", "high");

        var files = Build(game, [low, high], plugin: Plugin(game));

        AssertNoProblems(files);
        Assert.Equal([@"DATA\MODS\low\ol_missions.ini"], files.MissionLists, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(PluginLine, DllLines(FreelancerIni(files), MissionPlugin.SectionName)[^1]);
        Assert.NotNull(files.File(MissionPlugin.InstallPath));
    }

    [Fact]
    public void ThePluginFileHasItsKindItsBytesAndItsPlaceInTheOrderOfThePaths()
    {
        using var game = Game();
        var mod = ListMod(game);

        var files = Build(game, [mod], plugin: Plugin(game));

        var plugin = files.File(MissionPlugin.InstallPath)!;
        Assert.Equal(TargetFileKind.Plugin, plugin.Kind);
        Assert.Equal(PluginBytes, plugin.Bytes);
        Assert.False(plugin.HasBase);
        Assert.False(plugin.IsModFile);
        Assert.False(files.NeedsPlugin);
        Assert.Equal(files.Files.Select(f => f.Path).Order(StringComparer.OrdinalIgnoreCase), files.Files.Select(f => f.Path));
        Assert.Equal(1, files.Files.Count(f => f.Kind == TargetFileKind.Plugin));
    }

    [Fact]
    public void ThePluginFileHasABaseWhenTheGameHasThePlugin()
    {
        using var game = Game();
        game.Game.WriteBytes(MissionPlugin.InstallPath, Encoding.ASCII.GetBytes("an older plugin"));
        var mod = ListMod(game);

        var files = Build(game, [mod], plugin: Plugin(game));

        AssertNoProblems(files);
        var plugin = files.File(MissionPlugin.InstallPath)!;
        Assert.True(plugin.HasBase);
        Assert.Equal(PluginBytes, plugin.Bytes);
    }

    [Fact]
    public void ABuildWithTheLineAndNoPluginNeedsThePluginAndGivesNoDiagnostic()
    {
        using var game = Game();
        var mod = ListMod(game);

        var files = Build(game, [mod]);

        AssertNoProblems(files);
        Assert.True(files.NeedsPlugin);
        Assert.Null(files.File(MissionPlugin.InstallPath));
        // The line is in the build. A package or an install refuses such a build.
        Assert.Equal(PluginLine, DllLines(FreelancerIni(files), MissionPlugin.SectionName)[^1]);
    }

    [Fact]
    public void AModFileAtThePathOfThePluginIsAnError()
    {
        using var game = Game();
        var mod = ListMod(game, more: new() { [@"files\" + MissionPlugin.InstallPath] = "a plugin of the mod" });

        var files = Build(game, [mod], plugin: Plugin(game));

        var error = Assert.Single(files.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(MissionPlugin.InstallPath, error.Message);
        var file = Assert.Single(files.Files, f => f.Path.Equals(MissionPlugin.InstallPath, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(TargetFileKind.ModFile, file.Kind);
    }

    [Fact]
    public void TheLineDoesNotChangeTheIndexOfTheTextDllAndBothLinesAreInOneDocument()
    {
        using var game = Game();
        var mod = ListMod(game, more: new()
        {
            [@"patches\" + GoodsPath] = "[Good]\nol.new = true\nnickname = ol_hull\nids_name = $str:name\n",
            ["strings.json"] = """{ "strings": { "name": "Name" } }""",
        });

        var without = Build(game, [mod], line: false);
        var with = Build(game, [mod], plugin: Plugin(game));

        // The line adds no diagnostic to those of the text.
        Assert.False(with.HasErrors);
        Assert.Equal(without.Diagnostics, with.Diagnostics);
        Assert.Equal(2, without.StringIds.DllIndex);
        Assert.Equal(without.StringIds.DllIndex, with.StringIds.DllIndex);
        var ini = FreelancerIni(with);
        Assert.Equal([.. ResourcesOfVanilla, ModExport.DllName(mod.Id)], DllLines(ini, "Resources"));
        Assert.Equal(PluginLine, DllLines(ini, MissionPlugin.SectionName)[^1]);
        // The kept document of the merge has both lines too.
        var merged = with.File(ModOverlay.FreelancerIniPath)!.Merged!;
        Assert.Equal(DllLines(ini, "Resources"), DllLines(merged, "Resources"));
        Assert.Equal(DllLines(ini, MissionPlugin.SectionName), DllLines(merged, MissionPlugin.SectionName));
    }

    [Fact]
    public void NextToGivesNullForAMissingFile()
    {
        using var game = new ExportGame();
        var folder = Path.Combine(game.Game.Folder, "program");

        Assert.Null(MissionPlugin.NextTo(folder));
        Directory.CreateDirectory(Path.Combine(folder, "tools", "olmissions"));
        Assert.Null(MissionPlugin.NextTo(folder));
    }

    [Fact]
    public void NextToGivesTheBytesTheHashAndTheVersionOfTheFile()
    {
        using var game = new ExportGame();

        var plugin = Plugin(game);

        Assert.Equal(PluginBytes, plugin.Bytes);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(PluginBytes)), plugin.Sha256);
        Assert.Null(plugin.FileVersion);
        Assert.Equal(Path.Combine(game.Game.Folder, "program", "tools", "olmissions", "olmissions.dll"), plugin.Path);

        // A file with a version resource gives its file version. A build of OpenLancer has one.
        var source = typeof(MissionPlugin).Assembly.Location;
        File.Copy(source, plugin.Path, true);
        var versioned = MissionPlugin.NextTo(Path.Combine(game.Game.Folder, "program"))!;
        Assert.NotNull(versioned.FileVersion);
        Assert.Equal(FileVersionInfo.GetVersionInfo(source).FileVersion, versioned.FileVersion);
    }
}
