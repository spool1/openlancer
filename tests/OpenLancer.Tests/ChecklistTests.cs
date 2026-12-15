using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Export;
using OpenLancer.Data.Games;
using OpenLancer.Data.IO;
using OpenLancer.Data.PlayCopies;
using OpenLancer.Data.Thn;
using Xunit;
using static OpenLancer.Tests.ExportGame;

namespace OpenLancer.Tests;

/// <summary>The checklist for testers (decision D322 of the M11 design): one line for each entry that the mod adds,
/// changes or removes, in plain words.</summary>
public sealed class ChecklistTests
{
    private const string CutscenePath = @"DATA\SCRIPTS\BASES\city.thn";

    private const string Cutscene = """
        duration = 10
        entities = {
            { entity_name = "Camera_0", type = CAMERA, spatialprops = { pos = { 1, 2, 3 } } },
            { entity_name = "Light_0", type = LIGHT, spatialprops = { pos = { 0, 0, 0 } } }
        }
        events = {}
        """;

    /// <summary>A mod like the sample mod: a lower price, a new ship package for sale, and a moved camera.</summary>
    internal static Data.Mods.Mod SampleLike(ExportGame game)
    {
        game.Game.WriteBytes(CutscenePath, ThnScripts.Compile(Cutscene));
        return game.Mod("ol-sample", new()
        {
            ["strings.json"] = """{ "strings": { "starrunner": "Starrunner" } }""",
            [@"patches\" + GoodsPath] = "[Good]\nnickname = lf_hull\nprice = 5600\n\n[Good]\nol.new = true\n" +
                                        "nickname = ol_starrunner_package\ncategory = ship\nids_name = $str:starrunner\n",
            [@"patches\" + MarketPath] = "[BaseGood]\nbase = li01_01_base\nmarketgood = ol_starrunner_package, 0, -1, 1, 1, 0, 1, 1\n",
            [@"patches\" + CutscenePath] = "ol_thn_patch = 1\nentities = {\n" +
                                           "\t{ ol_match = \"Camera_0\", ol_set = { [\"spatialprops.pos\"] = { 1, 32, 3 } } }\n}\n",
        });
    }

    [Fact]
    public void TheChecklistOfTheSampleHasThePriceLineThePackageLineAndTheCutsceneLine()
    {
        using var game = new ExportGame();

        var lines = PackageTexts.Checklist(game.Build(SampleLike(game)));

        Assert.Contains("- Good 'lf_hull': price 6600 -> 5600.", lines);
        Assert.Contains("- New Good 'ol_starrunner_package'.", lines);
        Assert.Contains("- New market good 'ol_starrunner_package' at base 'li01_01_base'.", lines);
        Assert.Contains($"- Cutscene {CutscenePath}: 1 entity changed.", lines);
        Assert.Contains("- Text: 1 string and 0 infocards in EXE\\ol_ol-sample.dll.", lines);
        Assert.Contains(GoodsPath, lines);
    }

    /// <summary>A second link of the list of <see cref="ListMod"/>: a job-board start in two windows, after the first
    /// link and with a worth rule.</summary>
    private const string JobBoardLink = """

        [OLMission]
        nickname = m_two
        script = missions\m\two.ini
        first_window = after_m03
        last_window = after_m04
        start = jobboard
        base = li01_02_base
        after = m_one
        worth_min = 50000
        offer_title = 1
        offer_text = 2
        offer_briefing = 3
        offer_icon = 1
        offer_reward = 1000
        """;

    /// <summary>A mod with the list of <see cref="ListMod"/>, <see cref="JobBoardLink"/>, a bad link and the two
    /// scripts.</summary>
    private static Data.Mods.Mod TwoLinks(ExportGame game) =>
        game.Mod("m", new()
        {
            [@"files\DATA\MODS\m\ol_missions.ini"] = ListText + JobBoardLink + "\n\n[OLMission]\nnickname = m_bad\n",
            [@"files\DATA\MISSIONS\m\one.ini"] = "[Mission]\n",
            [@"files\DATA\MISSIONS\m\two.ini"] = "[Mission]\n",
        });

    /// <summary>The checklist of a retail package with a mission list names the plugin with its SHA-256. The list gets a
    /// line for each link that the game keeps, in list order, with the words of the column Link of the Missions tab. A
    /// link that the game skips gets no line.</summary>
    [Fact]
    public void TheChecklistNamesThePluginAndEachLinkOfTheList()
    {
        using var game = new ExportGame();
        game.AddInitialDlls();
        var files = game.PluginBuild(TwoLinks(game));

        var lines = PackageTexts.Checklist(files).ToList();

        Assert.Equal(ContentHash.Of(PluginBytes), files.Plugin!.Sha256);
        var plugin = lines.IndexOf(MissionPlugin.InstallPath);
        Assert.Equal("- The mission plugin of OpenLancer. It starts the new missions of the mission lists. " +
                     $"SHA-256 of olmissions.dll: {files.Plugin.Sha256}.", lines[plugin + 1]);
        var list = lines.IndexOf(@"DATA\MODS\m\ol_missions.ini");
        Assert.Equal(
        [
            "- New file DATA\\MODS\\m\\ol_missions.ini with 3 sections.",
            @"- New mission m_one. Script: missions\m\one.ini. After Mission 3 or later: At a launch from li01_01_base, " +
            "after 3 s.",
            @"- New mission m_two. Script: missions\m\two.ini. After Mission 3 to after Mission 4: On the job board of " +
            "li01_02_base. Missions done first: m_one. Worth at least: 50,000 credits.",
        ], lines.Skip(list + 1).TakeWhile(l => l.StartsWith("- ")));
    }

    /// <summary>Each list file of the checklist gets only the lines of its own links. A list of the game folder, for
    /// example of an installed drop-in zip, gives no line under the list of the mod.</summary>
    [Fact]
    public void AListFileGetsOnlyTheLinesOfItsOwnLinks()
    {
        using var game = new ExportGame();
        game.AddInitialDlls();
        game.Game.Write(@"DATA\MODS\other\ol_missions.ini", "[OLMission]\nnickname = other_one\nscript = " +
            "missions\\other\\x.ini\nfirst_window = after_m03\nstart = launch\nbase = li01_01_base\n");
        game.Game.Write(@"DATA\missions\other\x.ini", "[Mission]\n");
        var mod = game.ListMod(more: new() { [@"files\DATA\missions\m\one.ini"] = "[Mission]\n" });

        var lines = PackageTexts.Checklist(game.PluginBuild(mod));

        Assert.Contains(lines, l => l.StartsWith("- New mission m_one. ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("other_one", StringComparison.Ordinal));
    }

    /// <summary>The checklist of the target OpenLancer has no plugin, and it still names each link of the list.</summary>
    [Fact]
    public void TheChecklistWithoutThePluginStillNamesTheLinks()
    {
        using var game = new ExportGame();
        game.AddInitialDlls();
        var files = game.Build(TwoLinks(game));

        var lines = PackageTexts.Checklist(files);

        Assert.Null(files.Plugin);
        Assert.DoesNotContain(MissionPlugin.InstallPath, lines);
        Assert.Contains(lines, l => l.StartsWith("- New mission m_one. "));
        Assert.Contains(lines, l => l.StartsWith("- New mission m_two. "));
    }

    [Fact]
    public void TheMergedCutsceneIsTextWithTheChange()
    {
        using var game = new ExportGame();

        var files = game.Build(SampleLike(game));

        var cutscene = files.File(CutscenePath)!;
        Assert.Equal(TargetFileKind.Cutscene, cutscene.Kind);
        var text = System.Text.Encoding.ASCII.GetString(cutscene.Bytes);
        Assert.StartsWith("duration = 10\n", text);
        Assert.Contains("pos = { 1, 32, 3 }", text);
        Assert.Equal(ThnScripts.Evaluate(text), cutscene.MergedTree);
    }
}

/// <summary>The THN names that only Librelancer defines (section 7.6 of the M11 design).</summary>
public sealed class ThnRetailNamesTests
{
    [Fact]
    public void EachLibrelancerOnlyNameBecomesItsNumber()
    {
        // The numbers of the retail tables of the THN format.
        var expected = new Dictionary<string, float>
        {
            ["UNKNOWN_ENTITY"] = 0, ["SUB_SCENE"] = 10, ["DELETED"] = 12, ["UNDEFINED_EVENT"] = 0, ["USER_EVENT"] = 1,
            ["START_SUB_SCENE"] = 12, ["START_REVERB_PROP_ANIM"] = 17, ["SUBTITLE"] = 19, ["STREAM"] = 4,
        };
        Assert.Equal(expected.Keys.Order(), ThnRetailNames.LibrelancerOnly.Order());
        foreach (var (name, number) in expected)
        {
            var tree = ThnTable.FromRecord(new ThnField("x", new ThnSymbol(name)),
                new ThnField("list", ThnTable.FromList(new ThnSymbol(name), new ThnSymbol("CAMERA"))));

            var retail = ThnRetailNames.Apply(tree, ThnScripts.Evaluator.Symbols);

            Assert.Equal(new ThnNumber(number), retail["x"]);
            Assert.Equal(ThnTable.FromList(new ThnNumber(number), new ThnSymbol("CAMERA")), retail["list"]);
            Assert.Equal([name], ThnRetailNames.Find(tree));
            Assert.Empty(ThnRetailNames.Find(retail));
        }
    }

    [Fact]
    public void ARetailNameStaysAName()
    {
        var tree = ThnTable.FromRecord(new ThnField("type", new ThnSymbol("CAMERA")));

        Assert.Equal(tree, ThnRetailNames.Apply(tree, ThnScripts.Evaluator.Symbols));
    }

    [Fact]
    public void AnUnchangedTreeIsLeftOut()
    {
        using var game = new ExportGame();
        game.Game.WriteBytes(@"DATA\SCRIPTS\a.thn", ThnScripts.Compile("duration = 5\nentities = {\n" +
                                                                       "{ entity_name = \"Cam\", type = CAMERA }\n}\nevents = {}\n"));
        // The patch sets the value that the cutscene has.
        var mod = game.Mod("m", new()
        {
            [@"patches\DATA\SCRIPTS\a.thn"] = "ol_thn_patch = 1\nentities = {\n\t{ ol_match = \"Cam\", ol_set = { type = CAMERA } } }\n",
        });

        var files = game.Build(mod);

        Assert.Empty(files.Files);
        Assert.DoesNotContain(files.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }
}

/// <summary>The file list of a game folder (decision D319 of the M11 design).</summary>
public sealed class HdeManifestTests
{
    [Fact]
    public void WriteManifestLeavesOutUninstallerSaveAndLogs()
    {
        using var game = new FakeGame();
        game.Write("unins000.exe", "x");
        game.Write("unins000.dat", "x");
        game.Write("UNINSTAL.EXE", "x");
        game.Write(@"SAVE\PerfOptions.ini", "x");
        game.Write(@"EXE\flhook.log", "x");
        game.Write(@"DATA\unins.txt", "kept, because it is not in the root");
        game.Write("README.md", "kept");
        var file = Path.Combine(game.Folder, "list.tsv");

        var count = ManifestWriter.Write(game.Root, file);

        var paths = File.ReadAllLines(file).Select(l => l.Split('\t')[0]).ToList();
        Assert.Equal(count, paths.Count);
        Assert.Equal(paths.Order(System.StringComparer.Ordinal), paths);
        Assert.Contains("data/unins.txt", paths);
        Assert.Contains("readme.md", paths);
        Assert.Contains("exe/freelancer.ini", paths);
        Assert.DoesNotContain(paths, p => p.StartsWith("unins") || p.StartsWith("save/") || p.EndsWith(".log"));
        Assert.DoesNotContain(File.ReadAllText(file), "\r");
        Assert.Equal(paths.Count, KnownBuilds.Parse("test", File.ReadAllText(file)).Count);
    }

    [Fact]
    public void WriteManifestRefusesAPlayCopy()
    {
        using var game = new FakeGame();
        game.Write(PlayCopyRecord.FileName, "{}");

        var error = Assert.Throws<System.InvalidOperationException>(() =>
            ManifestWriter.Write(game.Root, Path.Combine(game.Folder, "list.tsv")));

        Assert.Contains("is an OpenLancer play copy", error.Message);
        Assert.False(File.Exists(Path.Combine(game.Folder, "list.tsv")));
    }

    [Fact]
    public void WriteManifestNeverWritesIntoTheGameFolder()
    {
        using var game = new FakeGame();
        var before = FakeGame.Snapshot(game.Root);

        var error = Assert.Throws<System.InvalidOperationException>(() =>
            ManifestWriter.Write(game.Root, Path.Combine(game.Root, "list.tsv")));

        Assert.Contains("OpenLancer does not write into the game folder", error.Message);
        Assert.Equal(before, FakeGame.Snapshot(game.Root));
    }

    [Fact]
    public void WriteManifestNeverWritesIntoAnotherGameFolder()
    {
        using var game = new FakeGame();
        using var other = new FakeGame();
        var before = FakeGame.Snapshot(other.Root);
        var file = Path.Combine(other.Root, "DATA", "lists", "list.tsv");

        var error = Assert.Throws<System.InvalidOperationException>(() => ManifestWriter.Write(game.Root, file));

        Assert.Contains($"is in the game folder {other.Root}. OpenLancer does not write into a game folder.", error.Message);
        Assert.Equal(before, FakeGame.Snapshot(other.Root));
    }

    [Fact]
    public void TheManifestParsesAndHasNoSaveOrUninstallerRow()
    {
        var rows = KnownBuilds.Embedded.Rows("hde-0.7.1");

        Assert.True(rows.Count > 8000);
        Assert.DoesNotContain(rows.Keys, p => p.StartsWith("save/") || p.EndsWith(".log") ||
                                              !p.Contains('/') && p.StartsWith("unins"));
        Assert.Contains("exe/freelancer.ini", rows.Keys);
        Assert.Contains("data/scripts/bases/li_01_cityscape_hardpoint_01.thn", rows.Keys);
        Assert.Null(KnownBuilds.ParentOf("hde-0.7.1"));
    }

    [Fact]
    public void AnHdInstallComparesWithItsFileList()
    {
        using var game = new ExportGame(hd: true);
        var builds = game.Builds;

        Assert.Equal(DataState.NotChanged, game.Game.Detect(builds).Data);
        game.Game.Write(GoodsPath, "[Good]\nnickname = changed\n");
        var report = game.Game.Detect(builds);

        Assert.Equal(DataState.Changed, report.Data);
        Assert.Contains(report.Findings, f => f.Severity == GameSeverity.Warning &&
                                              f.Text.EndsWith(" " + GameTexts.HdeInstallerOptions));
        Assert.Contains("hde-0.7.1", KnownBuilds.Embedded.Ids);
    }
}
