using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using LibreLancer;
using OpenLancer.Data;
using OpenLancer.Data.Export;
using OpenLancer.Data.Games;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Runtime.Strings;
using OpenLancer.Runtime.Thn;
using OpenLancer.Tests;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The packages of a mod with new missions on the retail data of both games: the plugin file, the line of the plugin in
/// <c>[Initial SP DLLs]</c> of freelancer.ini and the mission list. The game creates the controllers in the order of the
/// <c>DLL</c> lines of that section, so the plugin is the last controller. The drop-in zip holds the merged
/// freelancer.ini. The FLMM package adds the line with an operation of its script, and the tests apply it as FLMM does.
/// The tests only read the game folders. The mod, the plugin file and the packages go to a temporary folder.
/// </summary>
public sealed class MissionExportRetailTests(ITestOutputHelper output)
{
    private const string ModId = "olm1dexport";

    private const string Script = @"missions\" + ModId + @"\one.ini";

    private static readonly byte[] PluginBytes = Encoding.ASCII.GetBytes("a test plugin of the export");

    static MissionExportRetailTests() => AppHandler.ConsoleInit(silent: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDropInZipHasThePluginAsTheLastControllerAndTheOtherSectionsStay(bool hd) =>
        Export(hd, ExportForms.DropIn, jobBoard: false, (result, gameIniBytes) =>
        {
            Assert.True(result.Succeeded, string.Join("\n", result.Problems));
            using var zip = ZipFile.OpenRead(result.Packages.Single().Path!);
            Assert.Equal(PluginBytes, Bytes(zip, MissionPlugin.InstallPath));
            Assert.Contains($"script = {Script}", Encoding.UTF8.GetString(Bytes(zip, $@"DATA\MODS\{ModId}\ol_missions.ini")));
            Assert.NotNull(Find(zip, @"DATA\" + Script));
            AssertControllers(gameIniBytes, Bytes(zip, ModOverlay.FreelancerIniPath));
        });

    /// <summary>The sectionappend of script.xml puts the plugin line after the last controller of the game file. FLMM
    /// finds its anchor once, also where <c>[Initial MP DLLs]</c> has the same last lines.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFlmmPackageAppendsThePluginAsTheLastControllerAndTheOtherSectionsStay(bool hd) =>
        Export(hd, ExportForms.Flmm, jobBoard: false, (result, gameIniBytes) =>
        {
            Assert.True(result.Succeeded, string.Join("\n", result.Problems));
            using var outer = ZipFile.OpenRead(result.Packages.Single().Path!);
            using var flmod = new ZipArchive(Find(outer, ModId + ".zip.flmod")!.Open());
            Assert.Equal(PluginBytes, Bytes(flmod, MissionPlugin.InstallPath));
            Assert.Contains($"script = {Script}", Encoding.UTF8.GetString(Bytes(flmod, $@"DATA\MODS\{ModId}\ol_missions.ini")));
            Assert.NotNull(Find(flmod, @"DATA\" + Script));
            Assert.Null(Find(flmod, ModOverlay.FreelancerIniPath));
            var xml = Encoding.ASCII.GetString(Bytes(flmod, "script.xml"));
            output.WriteLine(xml);
            var gameText = IniDocument.TextEncoding.GetString(gameIniBytes);
            AssertControllers(gameIniBytes,
                IniDocument.TextEncoding.GetBytes(FlmmSectionAppend.Apply(gameText, xml, ModOverlay.FreelancerIniPath)));
        });

    /// <summary>A job-board start with an offer text of the mod: the drop-in zip carries the new mission and its text.
    /// The FLMM package refuses the mission list and names the drop-in zip (question MQ13 of the mission
    /// design).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOfferTextOfTheModRefusesOnlyTheFlmmPackage(bool hd) =>
        Export(hd, ExportForms.All, jobBoard: true, (result, gameIniBytes) =>
        {
            var dropIn = result.Packages.Single(p => p.Form == PackageForm.DropIn).Path;
            Assert.NotNull(dropIn);
            Assert.Null(result.Packages.Single(p => p.Form == PackageForm.Flmm).Path);
            var error = Assert.Single(result.Problems, p => p.Severity == DiagnosticSeverity.Error);
            Assert.Equal($@"The FLMM package cannot hold this change in DATA\MODS\{ModId}\ol_missions.ini: the mission " +
                         "list holds mod text, for example an offer text. FLMM reads its text macros only in script " +
                         "operations, so an FLMM package carries new missions only without mod text. Use the drop-in " +
                         "zip, or change the mod.", error.Message);
            // The export makes the drop-in zip, so the error does not stop the export of the target.
            var check = result.Checks.Single();
            Assert.Equal((1, 1), (check.Errors, check.FlmmOnlyErrors));
            using var zip = ZipFile.OpenRead(dropIn);
            Assert.Equal(PluginBytes, Bytes(zip, MissionPlugin.InstallPath));
            Assert.Contains("start = jobboard", Encoding.UTF8.GetString(Bytes(zip, $@"DATA\MODS\{ModId}\ol_missions.ini")));
            var textDll = ModExport.DllName(ModId);
            Assert.NotNull(Find(zip, @"EXE\" + textDll));
            AssertControllers(gameIniBytes, Bytes(zip, ModOverlay.FreelancerIniPath), textDll);
        });

    /// <summary>Exports the test mod for the target of a game, runs the checks on the result, and checks that the game
    /// folder did not change.</summary>
    /// <param name="hd">True for HD Edition, false for the retail game.</param>
    /// <param name="forms">The package forms.</param>
    /// <param name="jobBoard">True for a job-board start with offer texts of the mod (see <see cref="WriteMod"/>).</param>
    /// <param name="check">The checks of the result, with the bytes of freelancer.ini of the game.</param>
    private void Export(bool hd, ExportForms forms, bool jobBoard, Action<ExportResult, byte[]> check)
    {
        var root = hd ? GameDataPaths.RequireHde() : GameDataPaths.RequireBase();
        var target = hd ? ExportTarget.HdEdition : ExportTarget.Vanilla;
        var report = GameDetector.CheckRoot(root, cancel: TestContext.Current.CancellationToken);
        var gameIniPath = Path.Combine(root, "EXE", "freelancer.ini");
        var gameIniBytes = File.ReadAllBytes(gameIniPath);
        var folder = Path.Combine(Path.GetTempPath(), "openlancer-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var request = new ExportRequest
            {
                Mod = WriteMod(Path.Combine(folder, "mods", ModId), jobBoard),
                Targets = [target],
                BaseOf = _ => report,
                OutputFolder = Path.Combine(folder, "exports"),
                Forms = forms,
                Plugin = WritePlugin(Path.Combine(folder, "program")),
                StringWriter = DllStringResourceWriter.Instance,
                Thn = ThornEvaluator.Instance,
            };

            var result = ModExport.Run(request);

            foreach (var problem in result.Problems)
                output.WriteLine(problem.ToString());
            Assert.Equal(target.Id, report.Target);
            check(result, gameIniBytes);
            Assert.Equal(gameIniBytes, File.ReadAllBytes(gameIniPath));
            if (!hd)
                RetailChecks.AssertBaseIsUnchanged(root);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Checks the <c>DLL</c> lines of freelancer.ini of a package against the file of the game: the plugin is
    /// the last controller of <c>[Initial SP DLLs]</c>, and <c>[Initial MP DLLs]</c> does not change. <c>[Resources]</c>
    /// gets only the text DLL of the mod.</summary>
    /// <param name="textDll">The text DLL of the mod, or null for a mod without text.</param>
    private void AssertControllers(byte[] gameIniBytes, byte[] mergedBytes, string? textDll = null)
    {
        var game = IniDocument.Parse(ModOverlay.FreelancerIniPath, gameIniBytes);
        var merged = IniDocument.Parse(ModOverlay.FreelancerIniPath, mergedBytes);
        var gameControllers = DllLines(game, MissionPlugin.SectionName);
        output.WriteLine($"{gameControllers.Length} controllers of the game, the last: {gameControllers[^1]}");
        Assert.NotEmpty(gameControllers);
        Assert.DoesNotContain(gameControllers, l => l.StartsWith(MissionPlugin.FileName, StringComparison.OrdinalIgnoreCase));
        Assert.Equal([.. gameControllers, "olmissions.dll, olmissions, NORMAL"], DllLines(merged, MissionPlugin.SectionName));
        Assert.Equal(DllLines(game, "Initial MP DLLs"), DllLines(merged, "Initial MP DLLs"));
        Assert.Equal([.. DllLines(game, "Resources"), .. textDll == null ? Array.Empty<string>() : [textDll]],
            DllLines(merged, "Resources"));
    }

    /// <summary>A mod with one new mission and its list, in the window after Mission 3 at Li01_01_Base. A launch start
    /// has no mod text. A job-board start has an offer title and an offer text of the mod.</summary>
    private static Mod WriteMod(string folder, bool jobBoard)
    {
        Write(Path.Combine(folder, ModManifest.FileName),
            $$"""{ "id": "{{ModId}}", "name": "Mission export test", "version": "1.0.0", "formatVersion": 2 }""");
        var start = jobBoard
            ? """
              start = jobboard
              base = Li01_01_Base
              offer_title = $str:offer_title
              offer_text = $str:offer_text
              offer_reward = 1000
              """
            : """
              start = launch
              base = Li01_01_Base
              """;
        Write(Path.Combine(folder, Mod.FilesFolder, "DATA", "MODS", ModId, "ol_missions.ini"), $"""
            [OLMission]
            nickname = {ModId}_one
            script = {Script}
            first_window = after_m03
            {start}
            """);
        if (jobBoard)
            Write(Path.Combine(folder, "strings.json"),
                """{ "strings": { "offer_title": "Escort", "offer_text": "Escort a freighter to Manhattan." } }""");
        Write(Path.Combine([folder, Mod.FilesFolder, "DATA", .. Script.Split('\\')]), $"""
            [Mission]
            mission_title = 0
            mission_offer = 0
            reward = 0

            [Trigger]
            nickname = {ModId}_accept
            InitState = ACTIVE
            Cnd_MsnResponse = accept
            Act_ActTrig = {ModId}_win

            [Trigger]
            nickname = {ModId}_win
            Cnd_Timer = 5
            Act_ChangeState = SUCCEED
            """);
        return Mod.Load(folder);
    }

    /// <summary>Writes <see cref="PluginBytes"/> as the plugin file next to a program folder, and gives that
    /// plugin.</summary>
    private static MissionPlugin WritePlugin(string programFolder)
    {
        var file = Path.Combine([programFolder, .. MissionPlugin.ReleaseFolder.Split('\\'), MissionPlugin.FileName]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, PluginBytes);
        return MissionPlugin.NextTo(programFolder)!;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ReplaceLineEndings("\r\n"));
    }

    /// <summary>The entry of an install path. The entries have the letter case of the game folder.</summary>
    private static ZipArchiveEntry? Find(ZipArchive zip, string installPath) =>
        zip.Entries.SingleOrDefault(e => e.FullName.Equals(installPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));

    private static byte[] Bytes(ZipArchive zip, string installPath)
    {
        var entry = Find(zip, installPath);
        Assert.True(entry != null, $"No entry {installPath} in {string.Join(", ", zip.Entries.Select(e => e.FullName))}.");
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>The values of each <c>DLL</c> line of the sections with a name, in file order.</summary>
    private static string[] DllLines(IniDocument document, string section) =>
        document.Sections.Where(s => s.Name.Equals(section, StringComparison.OrdinalIgnoreCase))
            .SelectMany(s => s)
            .Where(e => e.Name.Equals("DLL", StringComparison.OrdinalIgnoreCase))
            .Select(e => string.Join(", ", e.Select(v => v.ToString()!.Trim())))
            .ToArray();
}
