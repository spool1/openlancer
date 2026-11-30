using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Export;
using OpenLancer.Data.Mods;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The FLMM script of a new base (section G.3 of the bases design). The tests check the insert of a new <c>[Base]</c>
/// before the first <c>[system]</c> of <c>universe.ini</c>. They also check the whole files of a base, the names of
/// three lines and the infocard of a station. A text with a <c>)</c> is a refusal. The FLMM test of a new base passed
/// with FLMM 1.31 and vanilla 1.1. The data is invented.
/// </summary>
public sealed partial class FlmmScriptTests
{
    private const string Universe = @"DATA\universe\universe.ini";
    private const string MBases = @"DATA\MISSIONS\mBases.ini";

    /// <summary>A <c>universe.ini</c> in the order of the game: <c>[Time]</c>, the bases, then the systems.</summary>
    private const string GameUniverse = """
        [Time]
        seconds_per_day = 1800

        [Base]
        nickname = Li01_01_Base
        system = Li01

        [system]
        nickname = Li01
        file = systems\Li01\li01.ini

        [system]
        nickname = Li02
        file = systems\Li02\li02.ini
        """;

    private const string NewBaseText = """{ "strings": { "ol01_01_base": "Harbor Rock", "ol01_02_base": "Iron Gate" } }""";

    /// <summary>The patch section of a new base with a name text.</summary>
    private static string NewBase(string nickname) =>
        $"[Base]\nol.new = true\nnickname = {nickname}\nsystem = Li01\nstrid_name = $str:{nickname.ToLowerInvariant()}\n" +
        $"file = MODS\\m\\BASES\\{nickname}.ini\n";

    /// <summary>A mod with the new base Ol01_01_Base and its name text.</summary>
    private static Mod NewBaseMod(ExportGame game, string id) => game.Mod(id, new()
    {
        ["strings.json"] = NewBaseText,
        [@"patches\" + Universe] = NewBase("Ol01_01_Base"),
    });

    /// <summary>The text of a <c>filereplace</c>: its <c>dest</c> lines and its <c>source</c> lines.</summary>
    private static string FileReplace(string[] dest, string[] source, string file = Universe) =>
        $"<data file=\"{file}\" method=\"filereplace\">\r\n" + Element("dest", dest) + Element("source", source) +
        "</data>\r\n";

    /// <summary>
    /// A new base is a filereplace of the header line and the key line of the first [system]. The source holds the
    /// [Base] with its name macro, an empty line and the same two lines. The result of the operation has the order of
    /// the merged file, in each game.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANewBaseIsAFileReplaceBeforeTheFirstSystem(bool hd)
    {
        using var game = new ExportGame(hd);
        game.Game.Write(Universe, GameUniverse);
        var mod = NewBaseMod(game, "m");
        var files = game.Build(mod, keepPlaceholders: true);

        var script = Script(game, mod);

        Assert.Empty(script.Problems);
        Assert.Contains(FileReplace(["[system]", "nickname = Li01"],
        [
            "[Base]", "nickname = Ol01_01_Base", "system = Li01", "strid_name = 0 ;GENERATESTRRES(\"Harbor Rock\")",
            @"file = MODS\m\BASES\Ol01_01_Base.ini", "", "[system]", "nickname = Li01",
        ]), script.Xml);
        Assert.Single(Regex.Matches(script.Xml, "<data "));
        Assert.Equal(Ids(files.File(Universe)!.Merged!.Sections), Ids(Replaced(GameUniverse, script.Xml)));
        Assert.Empty(script.Files);
        Assert.Empty(ScriptFormProblems(script.Xml));
    }

    /// <summary>
    /// The base and its station share one name key. Each of the two lines gets the macro with the same text. The FLMM
    /// test gave one id to one text on two lines, so the games link the base to its station.
    /// </summary>
    [Fact]
    public void TheBaseAndItsStationGetTheSameNameMacro()
    {
        using var game = new ExportGame();
        game.Game.Write(Universe, GameUniverse);
        const string system = @"DATA\universe\systems\Li01\li01.ini";
        game.Game.Write(system, "[Object]\nnickname = Li01_01\nbase = Li01_01_Base\n");
        var mod = game.Mod("m", new()
        {
            ["strings.json"] = NewBaseText,
            [@"patches\" + Universe] = NewBase("Ol01_01_Base"),
            [@"patches\" + system] = "[Object]\nol.new = true\nnickname = Ol01_01\nids_name = $str:ol01_01_base\n" +
                                     "base = Ol01_01_Base\ndock_with = Ol01_01_Base\n",
        });

        var script = Script(game, mod);

        Assert.Empty(script.Problems);
        const string macro = "0 ;GENERATESTRRES(\"Harbor Rock\")";
        Assert.Contains($"\r\nstrid_name = {macro}\r\n", script.Xml);
        Assert.Contains($"\r\nids_name = {macro}\r\n", script.Xml);
        Assert.Equal(2, Regex.Matches(script.Xml, Regex.Escape(macro)).Count);
    }

    /// <summary>
    /// Two new bases are one filereplace, the form of the FLMM test. Its source holds the bases in the order of the
    /// merged file, each with an empty line after it, and then the dest. With one operation for each base, the source
    /// of the first operation would not be one run of lines in the file after the second operation.
    /// </summary>
    [Fact]
    public void TwoNewBasesAreOneFileReplaceInTheOrderOfTheMergedFile()
    {
        using var game = new ExportGame();
        game.Game.Write(Universe, GameUniverse);
        var mod = game.Mod("m", new()
        {
            ["strings.json"] = NewBaseText,
            [@"patches\" + Universe] = NewBase("Ol01_01_Base") + "\n" + NewBase("Ol01_02_Base"),
        });
        var files = game.Build(mod, keepPlaceholders: true);

        var script = Script(game, mod);

        Assert.Empty(script.Problems);
        Assert.Single(Regex.Matches(script.Xml, "<data "));
        Assert.Contains(FileReplace(["[system]", "nickname = Li01"],
        [
            "[Base]", "nickname = Ol01_01_Base", "system = Li01", "strid_name = 0 ;GENERATESTRRES(\"Harbor Rock\")",
            @"file = MODS\m\BASES\Ol01_01_Base.ini", "",
            "[Base]", "nickname = Ol01_02_Base", "system = Li01", "strid_name = 0 ;GENERATESTRRES(\"Iron Gate\")",
            @"file = MODS\m\BASES\Ol01_02_Base.ini", "", "[system]", "nickname = Li01",
        ]), script.Xml);
        Assert.Equal(["Time", "Base Li01_01_Base", "Base Ol01_01_Base", "Base Ol01_02_Base", "system Li01", "system Li02"],
            Ids(Replaced(GameUniverse, script.Xml)));
        Assert.Equal(Ids(files.File(Universe)!.Merged!.Sections), Ids(Replaced(GameUniverse, script.Xml)));
    }

    /// <summary>A name text with a line end in one of the new bases gets <c>\n</c> in its macro. A name with a
    /// <c>)</c> refuses the filereplace of the bases, and the refusal names each base of the operation and the drop-in
    /// zip.</summary>
    [Fact]
    public void ABaseNameWithALineEndGetsABackslashNAndANameWithAParenthesisNamesEachBase()
    {
        using var game = new ExportGame();
        game.Game.Write(Universe, GameUniverse);
        var patch = NewBase("Ol01_01_Base") + "\n" + NewBase("Ol01_02_Base");
        var lines = game.Mod("lines", new()
        {
            ["strings.json"] = """{ "strings": { "ol01_01_base": "Harbor Rock", "ol01_02_base": "Iron\nGate" } }""",
            [@"patches\" + Universe] = patch,
        });
        var parenthesis = game.Mod("parenthesis", new()
        {
            ["strings.json"] = """{ "strings": { "ol01_01_base": "Harbor Rock", "ol01_02_base": "Iron Gate (old)" } }""",
            [@"patches\" + Universe] = patch,
        });

        var named = Script(game, lines);
        var refused = Script(game, parenthesis);

        Assert.Empty(named.Problems);
        Assert.Contains("\r\nstrid_name = 0 ;GENERATESTRRES(\"Iron\\nGate\")\r\n", named.Xml);
        Assert.Single(Regex.Matches(named.Xml, "method=\"filereplace\""));
        var error = Assert.Single(refused.Problems);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal($"The FLMM package cannot hold this change in {Universe}: the text '$str:ol01_02_base' of " +
                     "[Base] Ol01_01_Base, [Base] Ol01_02_Base has a ')'. FLMM finds the end of a macro at a ')', and no " +
                     "test result shows if it takes the first one. Use the drop-in zip, or change the mod.",
            error.Message);
        Assert.DoesNotContain("filereplace", refused.Xml);
    }

    /// <summary>
    /// The dest of a filereplace must occur once as text in the whole file, and the key line must directly follow the
    /// header. Else the package holds the whole merged file. With the name text of the base, the whole file would hold
    /// mod text, so the change is a refusal.
    /// </summary>
    [Theory]
    [InlineData("[system]\nnickname = Li010\nfile = systems\\Li010\\li010.ini\n\n",
        "FLMM can find the anchor of the first [system] at more than one place")]
    [InlineData("", "the first [system] has no nickname line directly after its header")]
    public void AFirstSystemThatFlmmCannotFindOnceGivesTheWholeFileOrARefusal(string more, string reason)
    {
        using var game = new ExportGame();
        var universe = more.Length > 0
            ? GameUniverse + "\n\n" + more
            : GameUniverse.Replace("[system]\nnickname = Li01\n", "[system]\n; the first system\nnickname = Li01\n");
        game.Game.Write(Universe, universe);
        var plain = game.Mod("plain", new()
        {
            [@"patches\" + Universe] = "[Base]\nol.new = true\nnickname = Ol01_01_Base\n",
        });
        var text = NewBaseMod(game, "text");

        var whole = Script(game, plain);
        var refused = Script(game, text);

        var warning = Assert.Single(whole.Problems);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains($"because {reason}.", warning.Message);
        Assert.Single(whole.Files);
        var error = Assert.Single(refused.Problems);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains($": {reason}, and the whole file would hold mod text. Use the drop-in zip", error.Message);
        Assert.DoesNotContain("filereplace", whole.Xml + refused.Xml);
    }

    /// <summary>The base file and the room copy of a new base hold no mod text. So the package copies them as whole
    /// files with the bytes of the merged files, without an operation and without a warning.</summary>
    [Fact]
    public void TheBaseFileAndARoomCopyAreWholeFilesOfThePackage()
    {
        using var game = new ExportGame();
        game.Game.Write(Universe, GameUniverse);
        const string baseFile = @"DATA\MODS\m\BASES\Ol01_01_Base.ini";
        const string roomCopy = @"DATA\MODS\m\BASES\ROOMS\Ol01_01_Base_Deck.ini";
        var mod = game.Mod("m", new()
        {
            ["strings.json"] = NewBaseText,
            [@"patches\" + Universe] = NewBase("Ol01_01_Base"),
            [@"files\" + baseFile] = "[BaseInfo]\nnickname = Ol01_01_Base\nstart_room = Deck\n\n[Room]\nnickname = Deck\n" +
                                     "file = MODS\\m\\BASES\\ROOMS\\Ol01_01_Base_Deck.ini\n",
            [@"files\" + roomCopy] = "[Room_Info]\nset_script = Scripts\\Bases\\ol_deck.thn\n\n[Hotspot]\n" +
                                     "name = IDS_HOTSPOT_BAR\nbehavior = ExitDoor\nroom_switch = Bar\n",
        });
        var files = game.Build(mod, keepPlaceholders: true);

        var script = Script(game, mod);

        Assert.Empty(script.Problems);
        Assert.Equal([baseFile, roomCopy], script.Files.Select(f => f.Path).Order(StringComparer.OrdinalIgnoreCase));
        foreach (var (path, bytes) in script.Files)
            Assert.Equal(files.File(path)!.Bytes, bytes);
        Assert.DoesNotContain($"<data file=\"{baseFile}\"", script.Xml);
        Assert.DoesNotContain($"<data file=\"{roomCopy}\"", script.Xml);
        Assert.Single(Regex.Matches(script.Xml, "<data "));
    }

    /// <summary>
    /// The three-line name of a bar character gets <c>\n</c> for each line end. This is so for a new character and
    /// for a changed name of a character of the game. A name with a <c>)</c> refuses its operation, and the refusal
    /// names the character and the drop-in zip.
    /// </summary>
    [Theory]
    [InlineData("[MBase]\nol.new = true\nnickname = Ol01_01_Base\n\n[GF_NPC]\nnickname = ol01_01_bartender\n" +
                "individual_name = $str:bartender\n", "ol01_01_bartender")]
    [InlineData("[GF_NPC]\nnickname = li01_01_bartender\nindividual_name = $str:bartender\n", "li01_01_bartender")]
    public void AThreeLineNameGetsABackslashNAndANameWithAParenthesisNamesTheCharacter(string patch, string character)
    {
        using var game = new ExportGame();
        game.Game.Write(MBases, "[MBase]\nnickname = Li01_01_Base\nlocal_faction = li_n_grp\n\n[GF_NPC]\n" +
                                "nickname = li01_01_bartender\nindividual_name = 100\n");
        Mod Bartender(string id, string name) => game.Mod(id, new()
        {
            ["strings.json"] = $$"""{ "strings": { "bartender": "{{name}}" } }""",
            [@"patches\" + MBases] = patch,
        });

        var named = Script(game, Bartender("lines", "Ol Guild\\nHarbor Rock Bartender\\nAda Vance"));
        var refused = Script(game, Bartender("parenthesis", "Ol Guild\\nHarbor Rock Bartender\\nAda Vance (retired)"));

        Assert.Empty(named.Problems);
        Assert.Contains("\r\nindividual_name = 0 ;GENERATESTRRES(\"Ol Guild\\nHarbor Rock Bartender\\nAda Vance\")\r\n",
            named.Xml);
        var error = Assert.Single(refused.Problems);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal($"The FLMM package cannot hold this change in {MBases}: the text '$str:bartender' of the character " +
                     $"{character} has a ')'. FLMM finds the end of a macro at a ')', and no test result shows if it " +
                     "takes the first one. Use the drop-in zip, or change the mod.", error.Message);
        Assert.Empty(SteLint.Problems(error.Message));
        Assert.DoesNotContain("Ada Vance", refused.Xml);
    }

    /// <summary>The infocard of a new station, as the editor writes it, has an XML header with quotes. The quotes stay
    /// plain in its macro, so the operation of the station is not refused.</summary>
    [Fact]
    public void TheInfocardOfANewStationIsAPlainMacro()
    {
        using var game = new ExportGame();
        const string system = @"DATA\universe\systems\Li01\li01.ini";
        game.Game.Write(system, "[Object]\nnickname = Li01_01\nbase = Li01_01_Base\n");
        var info = ItemEdits.ToInfocard("A rock & a harbor.\nOpen to all pilots.");
        var mod = game.Mod("m", new()
        {
            ["strings.json"] = JsonSerializer.Serialize(new { infocards = new Dictionary<string, string> { ["info"] = info } }),
            [@"patches\" + system] = "[Object]\nol.new = true\nnickname = Ol01_01\nids_info = $ifc:info\n",
        });

        var script = Script(game, mod);

        Assert.Empty(script.Problems);
        Assert.Contains($"\r\nids_info = 0 ;GENERATEXMLRES(\"{info}\")\r\n", script.Xml);
        Assert.Contains("encoding=\"UTF-16\"?><RDL><PUSH/><TEXT>A rock &amp; a harbor.</TEXT>", script.Xml);
        Assert.Empty(ScriptFormProblems(script.Xml));
    }

    /// <summary>The type and the key of each section, to compare the order of two files.</summary>
    private static string[] Ids(IReadOnlyList<LibreLancer.Data.Ini.Section> sections) =>
        [.. SectionIdentity.Identify(sections).Select(s => s.Key == null ? s.Type : $"{s.Type} {s.Key}")];

    /// <summary>The sections of a game file after the filereplace operations of a script on <c>universe.ini</c>.</summary>
    private static List<LibreLancer.Data.Ini.Section> Replaced(string gameText, string xml) =>
        ExportGame.Parse(FlmmFileReplace.Apply(gameText, xml, Universe)).Sections;
}
