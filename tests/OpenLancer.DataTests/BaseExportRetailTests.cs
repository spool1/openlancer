using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using LibreLancer;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Export;
using OpenLancer.Data.Games;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Validation;
using OpenLancer.Runtime.Strings;
using OpenLancer.Runtime.Thn;
using OpenLancer.Tests;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The export of a new base for each retail game (section G of the bases design). An edit session makes a base from
/// Li01_13_Base with the rooms Deck and Bar and a new station, and saves it. The Deck of the template has a door to the
/// ship dealer, so the base gets a copy of the Deck file without that door. The merged target build, the drop-in zip
/// and the FLMM script hold the base file and the room copy. They have the new <c>[Base]</c> before the first
/// <c>[system]</c>, and the <c>[MBase]</c> block in the order of the game. The packages go to a temporary folder. The
/// tests only read the game data, and they hold no retail text.
/// </summary>
public sealed class BaseExportRetailTests(ITestOutputHelper output)
{
    private const string New = "Li01_50_Base";

    static BaseExportRetailTests() => AppHandler.ConsoleInit(silent: true);

    [Fact]
    public void ANewBaseExportsForVanilla()
    {
        var root = GameDataPaths.RequireBase();

        Check(root, ExportTarget.Vanilla, "c5exportvanilla");

        RetailChecks.AssertBaseIsUnchanged(root);
    }

    [Fact]
    public void ANewBaseExportsForHdEdition() => Check(GameDataPaths.RequireHde(), ExportTarget.HdEdition, "c5exporthde");

    private void Check(string root, ExportTarget target, string modId)
    {
        using var workspace = new RetailWorkspace(root, modId);
        var session = workspace.Open();
        var plan = BasePlans.Create(session, new BaseSpec(New, "Li01", "Li01_13_Base", "Harbor Rock")
        {
            Rooms = ["Deck", "Bar"],
            Text = BasePlansRetailTests.Texts(session, root),
            Dock = new DockSpec { Position = new Vector3(-20000, 0, -45000) },
        });
        Assert.True(plan.CanRun, string.Join(" ", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
        var view = session.Base(New)!;
        var copies = view.Rooms.Where(r => r.Own).Select(r => r.File!).ToList();
        string[] files = [view.File!, .. copies];
        var fixtures = view.Characters.Where(c => c.Role != null).Select(c => c.Nickname).ToList();
        var universe = session.UniversePath!;
        var mbases = session.Bases.MBasesPath!;
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));
        output.WriteLine($"{files.Length} new files, {fixtures.Count} fixture characters");
        Assert.NotEmpty(copies);
        Assert.NotEmpty(fixtures);
        var mod = Mod.Load(workspace.ModFolder);

        // The merged target build of Ctrl+F5 and of the export, with the target checks of the bases.
        var build = TargetBuild.Run(GameBase.Standard(root), [mod], ModExport.DllName(modId),
            DllStringResourceWriter.Instance, ThornEvaluator.Instance);
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(TargetChecks.Run(build), d => d.Severity == DiagnosticSeverity.Error);
        AssertFiles("target build", files, universe, mbases, path => build.File(path)?.Bytes);

        // The packages of the export.
        var report = GameDetector.CheckRoot(root, cancel: TestContext.Current.CancellationToken);
        var result = ModExport.Run(new ExportRequest
        {
            Mod = mod,
            Targets = [target],
            BaseOf = _ => report,
            OutputFolder = Path.Combine(workspace.Root, "exports"),
            StringWriter = DllStringResourceWriter.Instance,
            Thn = ThornEvaluator.Instance,
        });
        foreach (var problem in result.Problems)
            output.WriteLine(problem.ToString());
        Assert.Equal(target.Id, report.Target);
        var dropIn = result.Packages.Single(p => p.Form == PackageForm.DropIn).Path;
        Assert.NotNull(dropIn);
        using (var zip = ZipFile.OpenRead(dropIn))
            AssertFiles("drop-in zip", files, universe, mbases, path => Entry(zip, path));

        // The FLMM package holds the names of three lines and the infocard of the station. No text of the base has a ')'.
        Assert.NotNull(result.Packages.Single(p => p.Form == PackageForm.Flmm).Path);
        Assert.DoesNotContain(result.Problems, p => p.Severity == DiagnosticSeverity.Error);

        // The script puts the new base before the first [system], and it copies the base file and the room copy.
        var placeholders = TargetBuild.Run(GameBase.Standard(root), [mod], ModExport.DllName(modId),
            DllStringResourceWriter.Instance, ThornEvaluator.Instance, keepPlaceholders: true);
        var script = FlmmScript.Build(placeholders, mod, FlmmHeader.Of(PublishTexts.Of(mod.Manifest), target),
            probe: false);
        Assert.Equal(files.Order(StringComparer.OrdinalIgnoreCase), script.Files.Select(f => f.Path)
            .Where(p => files.Contains(p, StringComparer.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        Assert.All(script.Files.Where(f => files.Contains(f.Path, StringComparer.OrdinalIgnoreCase)),
            f => Assert.Equal(placeholders.File(f.Path)!.Bytes, f.Bytes));
        Assert.DoesNotContain(script.Problems, p => p.Severity == DiagnosticSeverity.Error);
        var names = Regex.Matches(script.Xml, "\r\nindividual_name = 0 ;GENERATESTRRES\\(\"(.*)\"\\)\r\n")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(fixtures.Count, names.Count);
        Assert.All(names, n => Assert.Contains(@"\n", n));
        Assert.Contains("\r\nids_info = 0 ;GENERATEXMLRES(\"<?xml version=\"1.0\" encoding=\"UTF-16\"?><RDL>", script.Xml);
        output.WriteLine(string.Join("\n", names));
        var file = placeholders.File(universe)!;
        var gameText = IniDocument.TextEncoding.GetString(file.BaseDocument!.IsBinary
            ? FlmmText.Of(file.BaseDocument)
            : file.BaseBytes!);
        var replaced = IniDocument.Parse(universe,
            IniDocument.TextEncoding.GetBytes(FlmmFileReplace.Apply(gameText, script.Xml, universe))).Sections;
        Assert.Equal(Ids(file.Merged!.Sections), Ids(replaced));
        AssertUniverse("FLMM script", replaced);
    }

    /// <summary>Checks the new files, the place of the new <c>[Base]</c> and the <c>[MBase]</c> block of one form of
    /// the merged files.</summary>
    /// <param name="bytes">The bytes of a file of the form by its install path, or null when the form does not hold
    /// it.</param>
    private void AssertFiles(string form, IReadOnlyList<string> files, string universe, string mbases,
        Func<string, byte[]?> bytes)
    {
        foreach (var path in files)
            Assert.True(bytes(path) != null, $"The {form} holds no {path}.");
        AssertUniverse(form, IniDocument.Parse(universe, bytes(universe)!).Sections);

        var sections = IniDocument.Parse(mbases, bytes(mbases)!).Sections;
        var at = sections.FindIndex(s => Is(s.Name, "MBase") && s["nickname"]?[0].ToString() == New);
        Assert.True(at >= 0, $"The {form} has no [MBase] {New}.");
        Assert.Equal("nickname", sections[at][0].Name);
        var block = sections.Skip(at + 1).ToList();
        Assert.All(block, s => Assert.Contains(s.Name, (string[])["MVendor", "BaseFaction", "GF_NPC", "MRoom"],
            StringComparer.OrdinalIgnoreCase));
        var firstRoom = block.FindIndex(s => Is(s.Name, "MRoom"));
        Assert.True(firstRoom > 0);
        Assert.DoesNotContain(block.Skip(firstRoom), s => Is(s.Name, "GF_NPC"));
        output.WriteLine($"{form}: [MBase] {New} at section {at + 1} of {sections.Count}, " +
                         string.Join(", ", block.Select(s => s.Name)));
    }

    /// <summary>The new <c>[Base]</c> comes directly before the first <c>[system]</c>, after each base of the
    /// game.</summary>
    private void AssertUniverse(string form, IReadOnlyList<Section> sections)
    {
        var first = UniverseOrder.FirstSystem(sections);
        Assert.True(first > 0, form);
        Assert.Equal(New, IniPatcher.KeyOf(sections[first - 1]));
        Assert.True(UniverseOrder.IsBase(sections[first - 1]), form);
        Assert.DoesNotContain(sections.Skip(first), UniverseOrder.IsBase);
        output.WriteLine($"{form}: the first [system] at section {first + 1} of {sections.Count}");
    }

    /// <summary>The bytes of the zip entry of an install path, in any letter case, or null.</summary>
    private static byte[]? Entry(ZipArchive zip, string path)
    {
        var entry = zip.Entries.SingleOrDefault(e =>
            e.FullName.Equals(path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        if (entry == null)
            return null;
        using var stream = new MemoryStream();
        using (var read = entry.Open())
            read.CopyTo(stream);
        return stream.ToArray();
    }

    private static string[] Ids(IReadOnlyList<Section> sections) =>
        [.. SectionIdentity.Identify(sections).Select(s => s.Key == null ? s.Type : $"{s.Type} {s.Key}")];

    private static bool Is(string name, string type) => name.Equals(type, StringComparison.OrdinalIgnoreCase);
}
