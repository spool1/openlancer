using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Export;
using OpenLancer.Data.Games;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using ListLink = LibreLancer.Data.Schema.MissionLists.MissionLink;

namespace OpenLancer.Tests;

/// <summary>
/// A fake game for the export tests (milestone M11): a <see cref="FakeGame"/> with text INI files that have comments,
/// and a folder for mods. The game is Freelancer 1.0 by the hash of its code files, or HD Edition 0.7.1 by its marker
/// DLL. All files are hand-written. Deleted on dispose.
/// </summary>
internal sealed class ExportGame : IDisposable
{
    public const string GoodsPath = @"DATA\EQUIPMENT\goods.ini";
    public const string MarketPath = @"DATA\EQUIPMENT\market_ships.ini";

    public const string Goods = """
        ; The goods of the test.
        [Good]
        nickname = lf_hull
        price = 6600 ; the Patriot hull
        ids_name = 100

        [Good]
        nickname = g2
        price = 200
        """;

    public const string Market = """
        [BaseGood]
        base = li01_01_base
        marketgood = lf_hull, 0, -1, 1, 1, 0, 1, 1
        """;

    /// <summary>The <c>[Resources]</c> lines of the fake HD Edition: the 6 DLLs of the retail game and
    /// <c>Controls.dll</c>.</summary>
    public static readonly string[] HdDlls =
        ["InfoCards.dll", "MiscText.dll", "NameResources.dll", "EquipResources.dll", "OfferBribeResources.dll",
         "MiscTextInfo2.dll", "Controls.dll"];

    /// <summary>A hand-written <c>[Initial SP DLLs]</c> section in the form of the retail game: a path line, comments and
    /// an empty line between the <c>DLL</c> lines.</summary>
    public const string SpDlls = """
        [Initial SP DLLs]
        path = ..\dlls\bin
        DLL = Core.dll, FirstSupport, HIGHEST
        ; a comment between the lines
        DLL = Core.dll, SecondSupport, NORMAL

        DLL = Core.dll, LastPop, LOWEST ; the last controller

        """;

    /// <summary>The section of <see cref="SpDlls"/> in the form of HD Edition: one more line of an added DLL at the
    /// end.</summary>
    public const string HdSpDlls = SpDlls + """
        DLL = names.dll, pilot 2 2-2

        """;

    /// <summary>A hand-written <c>[Initial MP DLLs]</c> section.</summary>
    public const string MpDlls = """
        [Initial MP DLLs]
        path = ..\dlls\bin
        DLL = Core.dll, FirstSupport, HIGHEST

        """;

    /// <summary>A hand-written mission list with one link of a launch start, for <see cref="ListMod"/>.</summary>
    public const string ListText = """
        [OLMission]
        nickname = m_one
        script = missions\m\one.ini
        first_window = after_m03
        start = launch
        base = li01_01_base
        """;

    /// <summary>The install path of the list of <see cref="ListMod"/> with its default id.</summary>
    public const string ListPath = @"DATA\MODS\m\ol_missions.ini";

    /// <summary>The install path of the script of the link of <see cref="ListText"/>.</summary>
    public const string ListScript = @"DATA\missions\m\one.ini";

    /// <summary>The link of <see cref="ListText"/> in the list of <see cref="ListMod"/>, as the engine reader gives
    /// it.</summary>
    public static readonly ListLink ListLink = new()
    {
        Nickname = "m_one",
        Script = @"missions\m\one.ini",
        Base = "li01_01_base",
        Mod = "m",
        Start = MissionStart.Launch,
        FirstWindow = MissionWindow.Find("after_m03")!,
        LastWindow = MissionWindow.Find("after_story")!,
    };

    /// <summary>The bytes of the plugin file of <see cref="Plugin"/>.</summary>
    public static readonly byte[] PluginBytes = Encoding.ASCII.GetBytes("not a real plugin");

    /// <summary>The install path of the plugin log in an installed game.</summary>
    public static readonly string PluginLogPath = MissionPlugin.LogPathIn(GameLayout.Standard);

    /// <summary>The install path of the older plugin log in an installed game. At a game start, the plugin moves a log
    /// of 1 MiB or more to this file.</summary>
    public const string PluginOldLogPath = @"DLLS\BIN\olmissions.log.old";

    /// <summary>The values of the line of the mission plugin, as <see cref="DllLines"/> gives them.</summary>
    public static string PluginLine => string.Join(", ", MissionPlugin.LineValues);

    public ExportGame(bool hd = false)
    {
        Game = new FakeGame();
        IsHd = hd;
        ModsFolder = Path.Combine(Game.Folder, "mods");
        if (hd)
        {
            Game.Write(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n\n[Data]\nuniverse = universe\\universe.ini\n" +
                                              "goods = equipment\\goods.ini\nmarkets = equipment\\market_ships.ini\n\n" +
                                              "[Resources]\n" + string.Concat(HdDlls.Select(d => $"DLL = {d}\n")));
            Game.WriteBytes(@"EXE\Controls.dll", FakeGame.TextDll(new() { [1] = "HDE v0.7.1" }));
        }
        else
        {
            Game.Write(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n\n[Data]\nuniverse = universe\\universe.ini\n" +
                                              "goods = equipment\\goods.ini\nmarkets = equipment\\market_ships.ini\n\n" +
                                              "[Resources]\nDLL = InfoCards.dll ; the infocards\n");
        }
        Game.Write(GoodsPath, Goods);
        Game.Write(MarketPath, Market);
    }

    public FakeGame Game { get; }

    public bool IsHd { get; }

    public string Root => Game.Root;

    public string ModsFolder { get; }

    public ExportTarget Target => IsHd ? ExportTarget.HdEdition : ExportTarget.Vanilla;

    public GameBase Base => GameBase.Standard(Root);

    /// <summary>The builds of the detector: the build of the game with the files of the game now.</summary>
    public KnownBuilds Builds => FakeGame.Builds((IsHd ? "hde-0.7.1" : "vanilla-1.0", Game.Manifest()));

    /// <summary>The check of the game.</summary>
    public GameReport Report() => Game.Detect(Builds);

    /// <summary>Writes a mod of format version 2 and loads it.</summary>
    /// <param name="files">The path of each file in the mod folder to its text.</param>
    /// <param name="manifest">More fields of mod.json, for example <c>, "tier": 2</c>.</param>
    public Mod Mod(string id, Dictionary<string, string> files, string manifest = "")
    {
        var folder = Path.Combine(ModsFolder, id);
        Write(Path.Combine(folder, ModManifest.FileName),
            $$"""{ "id": "{{id}}", "name": "Mod {{id}}", "version": "1.2.0", "formatVersion": 2 {{manifest}} }""");
        foreach (var (path, text) in files)
            Write(Path.Combine(folder, path), text);
        return Data.Mods.Mod.Load(folder);
    }

    /// <summary>Puts sections before <c>[Resources]</c> in <c>freelancer.ini</c> of the game.</summary>
    /// <param name="sections">The text of the sections, or null for <see cref="SpDlls"/> (<see cref="HdSpDlls"/> in
    /// HD Edition) and <see cref="MpDlls"/>.</param>
    public void AddInitialDlls(string? sections = null)
    {
        var text = File.ReadAllText(Game.PathOf(ModOverlay.FreelancerIniPath)).Replace("\r\n", "\n");
        Game.Write(ModOverlay.FreelancerIniPath,
            text.Replace("[Resources]", (sections ?? (IsHd ? HdSpDlls : SpDlls) + MpDlls) + "[Resources]"));
    }

    /// <summary>A mod with the mission list <see cref="ListText"/>, and more files.</summary>
    /// <param name="more">The path of each more file in the mod folder to its text.</param>
    public Mod ListMod(string id = "m", Dictionary<string, string>? more = null) =>
        Mod(id, new Dictionary<string, string>(more ?? []) { [$@"files\DATA\MODS\{id}\ol_missions.ini"] = ListText });

    /// <summary>Writes <see cref="PluginBytes"/> as the plugin file in the release folder of a test program folder, and
    /// gives that plugin.</summary>
    public MissionPlugin Plugin()
    {
        var folder = Path.Combine(Game.Folder, "program");
        var file = Path.Combine(folder, "tools", "olmissions", MissionPlugin.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, PluginBytes);
        return MissionPlugin.NextTo(folder)!;
    }

    /// <summary>A mod with one patch of the goods.</summary>
    public Mod GoodsMod(string patch, string id = "m") => Mod(id, new() { [@"patches\" + GoodsPath] = patch });

    /// <summary>Merges one mod on the game with the retail rules.</summary>
    public TargetFiles Build(Mod mod, bool keepPlaceholders = false) =>
        TargetBuild.Run(Base, [mod], ModExport.DllName(mod.Id), TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator,
            keepPlaceholders);

    /// <summary>Merges one mod on the game with the retail rules, the line of the mission plugin and the plugin of
    /// <see cref="Plugin"/>, as the packages of a retail target do.</summary>
    /// <param name="keepPlaceholders">True for the build of an FLMM package, which keeps the text placeholders.</param>
    public TargetFiles PluginBuild(Mod mod, bool keepPlaceholders = false) =>
        TargetBuild.Run(Base, [mod], ModExport.DllName(mod.Id), TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator,
            keepPlaceholders, pluginLists: PluginLists.Mods, plugin: Plugin());

    /// <summary>An export request of one mod into a folder of the test.</summary>
    public ExportRequest Request(Mod mod, params ExportTarget[] targets)
    {
        var report = Report();
        return new ExportRequest
        {
            Mod = mod,
            Targets = targets.Length == 0 ? [Target] : targets,
            BaseOf = t => t.Id == report.Target ? report : null,
            OutputFolder = Path.Combine(Game.Folder, "exports", mod.Id),
            StringWriter = TestWorkspace.FakeDllWriter.Instance,
            Thn = ThnScripts.Evaluator,
        };
    }

    /// <summary>The text of a file, decoded in code page 1252.</summary>
    public static string Text(byte[] bytes) => IniDocument.TextEncoding.GetString(bytes);

    /// <summary>Parses INI text as the engine parses it.</summary>
    public static IniDocument Parse(string text, string path = "test.ini") =>
        IniDocument.Parse(path, IniDocument.TextEncoding.GetBytes(text));

    /// <summary>A section of a parsed file by its key.</summary>
    public static Section Section(IniDocument document, string nickname) =>
        document.Sections.Single(s => s["nickname"]?[0].ToString() == nickname);

    /// <summary>The values of each <c>DLL</c> line of the sections with a name, in file order.</summary>
    public static string[] DllLines(IniDocument document, string section) =>
        document.Sections.Where(s => s.Name.Equals(section, StringComparison.OrdinalIgnoreCase))
            .SelectMany(s => s)
            .Where(e => e.Name.Equals("DLL", StringComparison.OrdinalIgnoreCase))
            .Select(e => string.Join(", ", e.Select(v => v.ToString()!.Trim())))
            .ToArray();

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.Replace("\r\n", "\n").Replace("\n", "\r\n"), Encoding.ASCII);
    }

    public void Dispose() => Game.Dispose();
}
