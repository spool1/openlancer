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
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The packages of a mod with new missions on the retail data of both games: the plugin file, the line of the plugin in
/// <c>[Initial SP DLLs]</c> of freelancer.ini and the mission list. The game creates the controllers in the order of the
/// <c>DLL</c> lines of that section, so the plugin is the last controller. The tests only read the game folders. The
/// mod, the plugin file and the packages go to a temporary folder.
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
    public void TheDropInZipHasThePluginAsTheLastControllerAndTheOtherSectionsStay(bool hd)
    {
        var root = hd ? GameDataPaths.RequireHde() : GameDataPaths.RequireBase();
        var target = hd ? ExportTarget.HdEdition : ExportTarget.Vanilla;
        var report = GameDetector.CheckRoot(root, cancel: TestContext.Current.CancellationToken);
        var gameIniPath = Path.Combine(root, "EXE", "freelancer.ini");
        var gameIniBytes = File.ReadAllBytes(gameIniPath);
        var folder = Path.Combine(Path.GetTempPath(), "openlancer-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var mod = WriteMod(Path.Combine(folder, "mods", ModId));
            var request = new ExportRequest
            {
                Mod = mod,
                Targets = [target],
                BaseOf = _ => report,
                OutputFolder = Path.Combine(folder, "exports"),
                Forms = ExportForms.DropIn,
                Plugin = WritePlugin(Path.Combine(folder, "program")),
                StringWriter = DllStringResourceWriter.Instance,
                Thn = ThornEvaluator.Instance,
            };

            var result = ModExport.Run(request);

            foreach (var problem in result.Problems)
                output.WriteLine(problem.ToString());
            Assert.Equal(target.Id, report.Target);
            Assert.True(result.Succeeded, string.Join("\n", result.Problems));
            using var zip = ZipFile.OpenRead(result.Packages.Single().Path!);
            Assert.Equal(PluginBytes, Bytes(zip, MissionPlugin.InstallPath));
            Assert.Contains($"script = {Script}", Encoding.UTF8.GetString(Bytes(zip, $@"DATA\MODS\{ModId}\ol_missions.ini")));
            Assert.NotNull(Find(zip, @"DATA\" + Script));
            var game = IniDocument.Parse(ModOverlay.FreelancerIniPath, gameIniBytes);
            var merged = IniDocument.Parse(ModOverlay.FreelancerIniPath, Bytes(zip, ModOverlay.FreelancerIniPath));
            var gameControllers = DllLines(game, MissionPlugin.SectionName);
            output.WriteLine($"{gameControllers.Length} controllers of the game, the last: {gameControllers[^1]}");
            Assert.NotEmpty(gameControllers);
            Assert.DoesNotContain(gameControllers, l => l.StartsWith(MissionPlugin.FileName, StringComparison.OrdinalIgnoreCase));
            Assert.Equal([.. gameControllers, "olmissions.dll, olmissions, NORMAL"], DllLines(merged, MissionPlugin.SectionName));
            Assert.Equal(DllLines(game, "Initial MP DLLs"), DllLines(merged, "Initial MP DLLs"));
            Assert.Equal(DllLines(game, "Resources"), DllLines(merged, "Resources"));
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

    /// <summary>A mod with one new mission and its list: a launch start in the window after Mission 3, and no mod
    /// text.</summary>
    private static Mod WriteMod(string folder)
    {
        Write(Path.Combine(folder, ModManifest.FileName),
            $$"""{ "id": "{{ModId}}", "name": "Mission export test", "version": "1.0.0", "formatVersion": 2 }""");
        Write(Path.Combine(folder, Mod.FilesFolder, "DATA", "MODS", ModId, "ol_missions.ini"), $"""
            [OLMission]
            nickname = {ModId}_one
            script = {Script}
            first_window = after_m03
            start = launch
            base = Li01_01_Base
            """);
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
