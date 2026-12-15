using System;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Export;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Publishing;
using Xunit;
using static OpenLancer.Tests.ExportGame;

namespace OpenLancer.Tests;

/// <summary>
/// The FLMM script of a mod with new missions: the plugin file, the plugin line in <c>[Initial SP DLLs]</c>, and the
/// refusal of a mission list or a script with mod text (section 6.5 of the mission design). The sections are
/// hand-written in the form of each game. The data is invented.
/// </summary>
public sealed partial class FlmmScriptTests
{
    private const string FreelancerIni = @"EXE\freelancer.ini";

    /// <summary>The plugin line of the source of the operation.</summary>
    private const string PluginSource = "DLL = olmissions.dll, olmissions, NORMAL";

    /// <summary>The DLL sections in the form of the retail game: <c>[Initial MP DLLs]</c> comes first and ends with the
    /// same two lines as <c>[Initial SP DLLs]</c>. Only the story line before them is in one section.</summary>
    private const string VanillaDlls = """
        [Initial MP DLLs]
        path = ..\dlls\bin
        DLL = Core.dll, FirstSupport, HIGHEST

        DLL = Core.dll, Populator, LOWEST ;populator
        DLL = Core.dll, LastPop, LOWEST

        [Initial SP DLLs]
        path = ..\dlls\bin
        DLL = Core.dll, FirstSupport, HIGHEST

        DLL = Core.dll, Story, BELOW_NORMAL ;story
        DLL = Core.dll, Populator, LOWEST ;populator
        DLL = Core.dll, LastPop, LOWEST

        """;

    /// <summary>The sections of <see cref="VanillaDlls"/> in the form of HD Edition: one more line of an added DLL after
    /// an empty line at the end of <c>[Initial SP DLLs]</c>.</summary>
    private const string HdDllSections = VanillaDlls + """
        DLL = names.dll, pilot 2 2-2

        """;

    /// <summary>A game with the DLL sections of its form, and the build of a mod with the plugin line and the
    /// placeholders of the FLMM package.</summary>
    private static (FlmmScript Script, TargetFiles Build) PluginScript(ExportGame game, Mod mod, string? sections = null)
    {
        game.AddInitialDlls(sections ?? (game.IsHd ? HdDllSections : VanillaDlls));
        var build = game.PluginBuild(mod, keepPlaceholders: true);
        return (FlmmScript.Build(build, mod, FlmmHeader.Of(PublishTexts.Of(mod.Manifest), game.Target), false), build);
    }

    /// <summary>The game file has the last two lines of <c>[Initial SP DLLs]</c> also in <c>[Initial MP DLLs]</c>. So the
    /// anchor in the form of the retail game starts at the story line. In HD Edition, the added last line is
    /// unique.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePluginLineAppendsAfterTheShortestRunThatFlmmFindsOnce(bool hd)
    {
        using var game = new ExportGame(hd);
        var mod = game.ListMod();

        var (script, _) = PluginScript(game, mod);

        Assert.Empty(script.Problems);
        string[] anchor = hd
            ? ["DLL = names.dll, pilot 2 2-2"]
            : ["DLL = Core.dll, Story, BELOW_NORMAL ;story", "DLL = Core.dll, Populator, LOWEST ;populator",
               "DLL = Core.dll, LastPop, LOWEST"];
        // The mod adds no [Data] line, so the plugin line is the only operation.
        Assert.Single(script.Xml.Split("\r\n"), l => l.StartsWith("<data ", StringComparison.Ordinal));
        Assert.Contains(Op("sectionappend", anchor, null, [PluginSource], FreelancerIni), script.Xml);
        Assert.Empty(ScriptFormProblems(script.Xml));
    }

    /// <summary>The game file after the operation has the plugin as the last controller of <c>[Initial SP DLLs]</c>,
    /// and <c>[Initial MP DLLs]</c> does not change. A <c>[Data]</c> line of the mod gets its own operation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterTheOperationsThePluginIsTheLastControllerAndTheOtherSectionStays(bool hd)
    {
        using var game = new ExportGame(hd);
        var mod = game.ListMod(more: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\ngoods = MODS\\m\\goods.ini\n",
            [@"files\DATA\MODS\m\goods.ini"] = "[Good]\nnickname = new_good\nprice = 1\n",
        });

        var (script, build) = PluginScript(game, mod);

        Assert.Empty(script.Problems);
        Assert.Contains(Op("sectionappend", [@"goods = equipment\goods.ini"], null, [@"goods = MODS\m\goods.ini"],
            FreelancerIni), script.Xml);
        var gameText = Text(build.File(FreelancerIni)!.BaseBytes!);
        var gameIni = Parse(gameText);
        var applied = Parse(FlmmSectionAppend.Apply(gameText, script.Xml, FreelancerIni));
        Assert.Equal([.. DllLines(gameIni, MissionPlugin.SectionName), PluginLine], DllLines(applied, MissionPlugin.SectionName));
        Assert.Equal(DllLines(gameIni, "Initial MP DLLs"), DllLines(applied, "Initial MP DLLs"));
        Assert.Equal(DllLines(build.File(FreelancerIni)!.Merged!, MissionPlugin.SectionName),
            DllLines(applied, MissionPlugin.SectionName));
    }

    [Fact]
    public void ThePluginIsAWholeFileOfThePackage()
    {
        using var game = new ExportGame();

        var (script, _) = PluginScript(game, game.ListMod());

        var plugin = Assert.Single(script.Files, f => f.Path.Equals(MissionPlugin.InstallPath, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(PluginBytes, plugin.Bytes);
        Assert.Contains(script.Files, f => f.Path.Equals(@"DATA\MODS\m\ol_missions.ini", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Two equal <c>[Initial SP DLLs]</c> sections: FLMM finds each run of the last section also in the first
    /// one. Only the header line makes a run of an <c>[Initial SP DLLs]</c> unique when <c>[Initial MP DLLs]</c> has the
    /// same lines below its header, and an anchor does not include the header line. A section without a <c>DLL</c>
    /// line gives FLMM no place for the line.</summary>
    [Theory]
    [InlineData("[Initial SP DLLs]\npath = ..\\dlls\\bin\nDLL = Core.dll, LastPop, LOWEST\n\n" +
                "[Initial SP DLLs]\npath = ..\\dlls\\bin\nDLL = Core.dll, LastPop, LOWEST\n\n",
        "FLMM can find each run of lines that ends at the last DLL line of the section at more than one place.")]
    [InlineData("[Initial MP DLLs]\npath = ..\\dlls\\bin\nDLL = Core.dll, LastPop, LOWEST\n\n" +
                "[Initial SP DLLs]\npath = ..\\dlls\\bin\nDLL = Core.dll, LastPop, LOWEST\n\n",
        "FLMM can find each run of lines that ends at the last DLL line of the section at more than one place.")]
    [InlineData("[Initial SP DLLs]\npath = ..\\dlls\\bin\n\n",
        "The section has no DLL line, so FLMM has no place for the line.")]
    public void APluginLineWithoutAnAnchorIsRefusedWithTheDropInZip(string sections, string reason)
    {
        using var game = new ExportGame();

        var (script, _) = PluginScript(game, game.ListMod(), sections);

        var error = Assert.Single(script.Problems);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(FreelancerIni, error.Source);
        Assert.Equal("The FLMM package cannot add the line of the mission plugin to [Initial SP DLLs] of freelancer.ini. " +
                     reason + " Use the drop-in zip. Its README gives the line and its place.", error.Message);
        Assert.Empty(SteLint.Problems(error.Message));
        Assert.DoesNotContain("<data", script.Xml);
    }

    /// <summary>An offer text of the list and a title of the script are mod text. FLMM reads its macros only in the
    /// operations, and both files are whole files, so the FLMM package refuses them and names the drop-in zip.</summary>
    [Theory]
    [InlineData(@"files\DATA\MODS\m\ol_missions.ini", ListText + "\noffer_text = $str:offer\n",
        @"DATA\MODS\m\ol_missions.ini", "the mission list holds mod text, for example an offer text.")]
    [InlineData(@"files\DATA\MISSIONS\m\one.ini", "[Mission]\nmission_title = $str:offer\n",
        @"DATA\MISSIONS\m\one.ini", "the script of a new mission holds mod text, for example a title.")]
    public void ANewMissionWithModTextIsRefusedWithTheDropInZip(string file, string text, string path, string reason)
    {
        using var game = new ExportGame();
        var mod = game.Mod("m", new()
        {
            [@"files\DATA\MODS\m\ol_missions.ini"] = ListText,
            ["strings.json"] = """{ "strings": { "offer": "Escort" } }""",
            [file] = text,
        });

        var (script, _) = PluginScript(game, mod);

        var error = Assert.Single(script.Problems, p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal($"The FLMM package cannot hold this change in {path}: {reason} FLMM reads its text macros only in " +
                     "script operations, so an FLMM package carries new missions only without mod text. Use the drop-in " +
                     "zip, or change the mod.", error.Message);
        Assert.Empty(SteLint.Problems(error.Message));
    }

    /// <summary>The README of the FLMM package tells that FLMM installs and removes the plugin and its line. It gives
    /// the SHA-256 and the preview note. The order of a remove by hand is only in the drop-in zip.</summary>
    [Fact]
    public void TheReadmeOfTheFlmmPackageNamesThePlugin()
    {
        using var game = new ExportGame();
        var mod = game.ListMod();
        game.AddInitialDlls(VanillaDlls);
        var build = game.PluginBuild(mod, keepPlaceholders: true);

        var plan = FlmmPackage.Plan(build, mod, PublishTexts.Of(mod.Manifest), game.Target, false, null);

        Assert.Empty(plan.Problems.Where(p => p.Severity == DiagnosticSeverity.Error));
        var readme = plan.Readme!;
        Assert.Contains("\r\nNew missions:\r\nThis mod adds new missions outside the story slots of the game. The mission " +
                        @"plugin of OpenLancer, DLLS\BIN\olmissions.dll, starts them.", readme);
        Assert.Contains("\r\nFLMM copies the plugin and adds its line when you activate the mod. When you deactivate the " +
                        "mod, FLMM removes them.\r\n", readme);
        Assert.Contains($"\r\nSHA-256 of olmissions.dll: {build.Plugin!.Sha256}.\r\n", readme);
        Assert.Contains("\r\n" + MissionPlugin.PreviewText + "\r\n", readme);
        Assert.Contains("\r\nDeactivate the mod only when no new mission runs in your game.", readme);
        Assert.DoesNotContain("remove the plugin line first", readme);
        Assert.DoesNotContain("keep the file with the highest file version", readme);
        var block = readme[readme.IndexOf("New missions:", StringComparison.Ordinal)..];
        Assert.All(block.Split("\r\n").Take(6), line => Assert.Empty(SteLint.Problems(line)));
    }
}
