using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenLancer.Data.Export;
using OpenLancer.Data.Overlay;
using Xunit;
using static OpenLancer.Tests.ExportGame;

namespace OpenLancer.Tests;

/// <summary>The drop-in zip of a retail target (section 7.10 of the M11 design).</summary>
public sealed class DropInPackageTests
{
    private const string TextPatch = "[Good]\nnickname = lf_hull\nprice = 5600\n\n[Good]\nol.new = true\nnickname = ol_hull\n" +
                                     "ids_name = $str:name\n";

    private static (ExportGame Game, Package Package) Export(bool hd = false, string patch = TextPatch, bool text = true)
    {
        var game = new ExportGame(hd);
        var files = new System.Collections.Generic.Dictionary<string, string> { [@"patches\" + GoodsPath] = patch };
        if (text)
            files["strings.json"] = """{ "strings": { "name": "Name" } }""";
        var mod = game.Mod("ol-test", files);
        return (game, DropInPackage.Write(game.Build(mod), mod.Manifest, game.Target));
    }

    private static ZipArchive Open(Package package) => new(new MemoryStream(package.Bytes!));

    private static string Entry(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public void TheZipHasDataAndExeAtItsTop()
    {
        var (game, package) = Export();
        using (game)
        {
            Assert.Equal("ol-test-1.2.0-vanilla-1.1.zip", package.FileName);
            using var zip = Open(package);
            Assert.Equal(["DATA/EQUIPMENT/goods.ini", "EXE/freelancer.ini", "EXE/ol_ol-test.dll", "ol-test README.txt"],
                zip.Entries.Select(e => e.FullName));
        }
    }

    [Fact]
    public void TheEntryNamesUseSlashes()
    {
        var (game, package) = Export();
        using (game)
        {
            using var zip = Open(package);
            Assert.All(zip.Entries, e => Assert.DoesNotContain('\\', e.FullName));
            Assert.All(zip.Entries, e => Assert.Equal(new DateTime(1980, 1, 1), e.LastWriteTime.DateTime));
        }
    }

    [Fact]
    public void TwoExportsGiveTheSameBytes()
    {
        var (first, one) = Export();
        var (second, two) = Export();
        using (first)
        using (second)
        {
            Assert.Equal(one.Bytes, two.Bytes);
            // Each local header of the zip has no extra field (the length at offset 28 is 0).
            var bytes = one.Bytes!;
            for (var i = 0; i + 30 <= bytes.Length; i++)
            {
                if (bytes[i] == 0x50 && bytes[i + 1] == 0x4B && bytes[i + 2] == 3 && bytes[i + 3] == 4)
                    Assert.Equal(0, BitConverter.ToUInt16(bytes, i + 28));
            }
        }
    }

    [Fact]
    public void AnUnchangedFileIsNotInTheZip()
    {
        var (game, package) = Export(patch: "[Good]\nnickname = lf_hull\nprice = 5600\n", text: false);
        using (game)
        {
            using var zip = Open(package);
            // No text, so no DLL and no freelancer.ini. The market file does not change.
            Assert.Equal(["DATA/EQUIPMENT/goods.ini", "ol-test README.txt"], zip.Entries.Select(e => e.FullName));
        }
    }

    [Fact]
    public void TheMergedFileKeepsTheCommentsOfTheGame()
    {
        var (game, package) = Export();
        using (game)
        {
            using var zip = Open(package);
            var goods = Entry(zip, "DATA/EQUIPMENT/goods.ini");
            Assert.StartsWith("; The goods of the test.\r\n[Good]\r\nnickname = lf_hull\r\nprice = 5600 ; the Patriot hull\r\n",
                goods);
            Assert.EndsWith("\r\n[Good]\r\nnickname = ol_hull\r\nids_name = 131073\r\n", goods);
        }
    }

    [Fact]
    public void TheReadmeListsEachFile()
    {
        var (game, package) = Export();
        using (game)
        {
            using var zip = Open(package);
            var readme = Entry(zip, "ol-test README.txt");
            Assert.Contains("- DATA\\EQUIPMENT\\goods.ini\r\n- EXE\\freelancer.ini\r\n- EXE\\ol_ol-test.dll\r\n", readme);
            Assert.Contains("1. Copy the files of the list from your game folder to a backup folder.", readme);
            Assert.Contains("This zip replaces whole files. It does not combine with other mods that change the same files.",
                readme);
            Assert.Contains("Freelancer © Microsoft Corporation. Mod ol-test was created under Microsoft's \"Game Content " +
                            "Usage Rules\"", readme);
            Assert.Contains(PackageTexts.RulesLink, readme);
            Assert.DoesNotContain("Donation", readme);
        }
    }

    [Fact]
    public void TheReadmeGivesTheFreelancerIniLines()
    {
        var (game, package) = Export(hd: true);
        using (game)
        {
            using var zip = Open(package);
            var readme = Entry(zip, "ol-test README.txt");
            Assert.Contains("- In [Resources], add \"DLL = ol_ol-test.dll\" as the 8th DLL line.", readme);
            Assert.Contains("keeps the options that the author picked in the HD Edition installer", readme);
            Assert.Contains("Two OpenLancer mods with text do not work together as drop-in zips", readme);
            Assert.Contains("Freelancer: HD Edition 0.7.1 (Nexus mod 29).", readme);
            Assert.Contains("DLL = Controls.dll\r\nDLL = ol_ol-test.dll\r\n", Entry(zip, "EXE/freelancer.ini"));
        }
    }

    [Fact]
    public void TheFileNamesHaveTheCaseOfTheBase()
    {
        using var game = new ExportGame();
        game.Game.Write(@"DATA\Solar\SolarArch.ini", "[Solar]\nnickname = s1\nmass = 1\n");
        var mod = game.Mod("m", new()
        {
            [@"patches\data\solar\solararch.ini"] = "[Solar]\nnickname = s1\nmass = 2\n",
            [@"files\data\solar\new\x.txt"] = "x",
        });

        var package = DropInPackage.Write(game.Build(mod), mod.Manifest, game.Target);

        using var zip = Open(package);
        Assert.Equal(["DATA/Solar/SolarArch.ini", "DATA/Solar/new/x.txt", "m README.txt"],
            zip.Entries.Select(e => e.FullName));
    }

    [Fact]
    public void AWholeFreelancerIniIsRefused()
    {
        using var game = new ExportGame();
        var mod = game.Mod("m", new() { [@"files\" + ModOverlay.FreelancerIniPath] = "[Freelancer]\ndata path = ..\\data\n" });

        var result = ModExport.Run(game.Request(mod) with { Forms = ExportForms.DropIn });

        var package = Assert.Single(result.Packages);
        Assert.Null(package.Path);
        Assert.Contains(result.Problems, p => p.Message.StartsWith(@"A whole EXE\freelancer.ini replaces the lines of the game."));
        Assert.False(Directory.Exists(result.OutputFolder));
    }

    /// <summary>The zip holds the generated route tables in the folder of the game, and the README lists them.</summary>
    [Fact]
    public void TheZipHoldsTheGeneratedRouteTables()
    {
        using var game = new RouteWorld().System("A", "gate B").System("B", "gate A").WriteInto(new ExportGame());
        var mod = RouteWorld.ConnectionMod(game);
        var files = RouteWorld.Build(game, mod);

        var package = DropInPackage.Write(files, mod.Manifest, game.Target);

        using var zip = Open(package);
        // The fake game has the folder DATA\universe, so the entries have that letter case.
        var all = zip.GetEntry("DATA/universe/systems_shortest_path.ini");
        Assert.True(all != null, string.Join(", ", zip.Entries.Select(e => e.FullName)));
        Assert.Equal(files.File(@"DATA\UNIVERSE\systems_shortest_path.ini")!.Bytes, ReadBytes(all!));
        Assert.NotNull(zip.GetEntry("DATA/universe/shortest_legal_path.ini"));
        Assert.NotNull(zip.GetEntry("DATA/universe/shortest_illegal_path.ini"));
        Assert.Contains(@"- DATA\universe\shortest_legal_path.ini", Entry(zip, "conn README.txt"));
    }

    /// <summary>The zip of a mod with a mission list holds the mission plugin, the list, and freelancer.ini with the line
    /// of the plugin as the last DLL line of [Initial SP DLLs]. The game creates the controllers in the order of these
    /// lines. The other sections keep their lines.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheZipOfAModWithAMissionListHoldsThePluginItsLineAndTheList(bool hd)
    {
        using var game = new ExportGame(hd);
        game.AddInitialDlls();
        var mod = game.ListMod();

        var result = ModExport.Run(game.Request(mod) with { Forms = ExportForms.DropIn, Plugin = game.Plugin() });

        Assert.True(result.Succeeded, string.Join("\n", result.Problems));
        using var zip = ZipFile.OpenRead(result.Packages.Single().Path!);
        Assert.Equal(["DATA/MODS/m/ol_missions.ini", "DLLS/BIN/olmissions.dll", "EXE/freelancer.ini", "m README.txt"],
            zip.Entries.Select(e => e.FullName));
        Assert.Equal(PluginBytes, ReadBytes(zip.GetEntry("DLLS/BIN/olmissions.dll")!));
        Assert.Contains("nickname = m_one", Entry(zip, "DATA/MODS/m/ol_missions.ini"));
        var ini = Parse(Entry(zip, "EXE/freelancer.ini"));
        var gameLines = DllLines(Parse(File.ReadAllText(game.Game.PathOf(ModOverlay.FreelancerIniPath))), MissionPlugin.SectionName);
        Assert.Equal([.. gameLines, PluginLine], DllLines(ini, MissionPlugin.SectionName));
        Assert.Equal(["Core.dll, FirstSupport, HIGHEST"], DllLines(ini, "Initial MP DLLs"));
        Assert.Equal(hd ? HdDlls : ["InfoCards.dll"], DllLines(ini, "Resources"));
    }

    /// <summary>The README of a zip with the mission plugin gives the plugin line with its place, and a block about the
    /// new missions: the plugin with its version and its SHA-256, the preview note, the rule for two mods with the
    /// plugin, and the order of a remove.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReadmeOfAZipWithThePluginTellsThePluginAndTheRemoveOrder(bool hd)
    {
        using var game = new ExportGame(hd);
        game.AddInitialDlls();
        var mod = game.ListMod();
        // A build of OpenLancer has a version resource, so it stands for a plugin with a version.
        var plugin = game.Plugin();
        File.Copy(typeof(MissionPlugin).Assembly.Location, plugin.Path, true);
        var versioned = MissionPlugin.NextTo(Path.Combine(game.Game.Folder, "program"))!;

        var result = ModExport.Run(game.Request(mod) with { Forms = ExportForms.DropIn, Plugin = versioned });

        Assert.True(result.Succeeded, string.Join("\n", result.Problems));
        using var zip = ZipFile.OpenRead(result.Packages.Single().Path!);
        var readme = Entry(zip, "m README.txt");
        Assert.Contains("- DLLS\\BIN\\olmissions.dll\r\n", readme);
        Assert.Contains("- In [Initial SP DLLs], add \"DLL = olmissions.dll, olmissions, NORMAL\" as the last DLL line.\r\n",
            readme);
        Assert.Contains(string.Join("\r\n",
            "New missions:",
            @"This mod adds new missions outside the story slots of the game. The mission plugin of OpenLancer, " +
            @"DLLS\BIN\olmissions.dll, starts them. The game loads the plugin from the line " +
            @"""DLL = olmissions.dll, olmissions, NORMAL"", the last DLL line of [Initial SP DLLs] in EXE\freelancer.ini.",
            $"Plugin version {versioned.FileVersion}. SHA-256 of olmissions.dll: {versioned.Sha256}.",
            "The new missions in the retail games are a preview. OpenLancer did not confirm them in a play test of the " +
            "retail games yet.",
            "When two mods have olmissions.dll, keep the file with the highest file version. The Details tab of the " +
            "properties of the file shows the version.",
            "Remove the mod only when no new mission runs in your game. A save with a running new mission loads without " +
            "that mission.",
            "When another mod with new missions stays in your game, keep the plugin line and the plugin. Delete only the " +
            "mission lists and the scripts of this mod.",
            "When no other mod with new missions stays, remove the plugin line first. Then delete olmissions.dll, the " +
            "mission lists and the scripts. The game stops at the main menu when it has the line and not the plugin.") +
            "\r\n", readme);
    }

    /// <summary>A zip without a mission list has no block about new missions.</summary>
    [Fact]
    public void TheReadmeOfAZipWithoutAMissionListHasNoPluginBlock()
    {
        var (game, package) = Export();
        using (game)
        {
            using var zip = Open(package);
            var readme = Entry(zip, "ol-test README.txt");
            Assert.DoesNotContain("New missions:", readme);
            Assert.DoesNotContain(MissionPlugin.FileName, readme);
        }
    }

    private static byte[] ReadBytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
