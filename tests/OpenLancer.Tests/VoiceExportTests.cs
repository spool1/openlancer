using System.IO;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Export;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Publishing;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The export of voices, sounds and base scenes (sections G.2 and G.3 of the dialogue design). The plans of the editor
/// make a voice with two comm lines, a sound and a base scene with a new character in the install of the base scene
/// tests, and the save writes them. The merged target build, the drop-in zip and the FLMM package then hold each
/// file and each <c>[Data]</c> line (see <see cref="VoiceExportKit"/>). The <c>[Data]</c> section of the game has its
/// <c>sounds</c> line before its <c>voices</c> line, so the new <c>sounds</c> line goes in the middle of the section.
/// All data is invented, and each file is in the temporary folder of the test.
/// </summary>
public sealed class VoiceExportTests
{
    private const string ModId = "act";

    /// <summary>A base scene in the bar of Ol01_01_Base with a new character on a spot of the bar.</summary>
    private static readonly BaseSceneSpec Scene = new("act_talk", BaseWorkspace.Station, "Bar",
        BaseSceneWorkspace.CutscenePath)
    {
        Characters = [new BaseSceneCharacter("juni") { Costume = "ol_costume", Spot = BaseSceneWorkspace.BarSpots[0] }],
    };

    /// <summary>The install of the base scene tests with a sounds file of the game, and the active mod in format version
    /// 2. The mod holds the voice content.</summary>
    private static (TestWorkspace Workspace, VoiceExportKit.Content Content, Mod Mod) Make()
    {
        var ws = BaseSceneWorkspace.Create(scene: null);
        ws.WriteBase(@"EXE\freelancer.ini", BaseWorkspace.FreelancerIni.Replace(@"voices = audio\voices.ini",
            "sounds = audio\\ol_sounds.ini\nvoices = audio\\voices.ini"));
        ws.WriteBase(@"DATA\AUDIO\ol_sounds.ini", "[Sound]\nnickname = ol_ambience\nfile = audio\\ol_ambience.wav\n");
        File.WriteAllText(Path.Combine(ws.ModFolder(ModId), ModManifest.FileName),
            $$"""{ "id": "{{ModId}}", "name": "Mod {{ModId}}", "version": "1.2.0", "formatVersion": 2 }""");
        var content = VoiceExportKit.Make(ws.Session(ModId), Scene);
        return (ws, content, Mod.Load(ws.ModFolder(ModId)));
    }

    private static TargetFiles Build(TestWorkspace ws, Mod mod, bool keepPlaceholders = false) =>
        TargetBuild.Run(GameBase.Standard(ws.Base), [mod], ModExport.DllName(ModId), TestWorkspace.FakeDllWriter.Instance,
            ThnScripts.Evaluator, keepPlaceholders);

    private static ExportTarget Target(bool hd) => hd ? ExportTarget.HdEdition : ExportTarget.Vanilla;

    /// <summary>The build has the new files of the mod, each new <c>[Data]</c> line after the last line of its key, and
    /// the new character in the merged <c>specific_npc.ini</c>.</summary>
    [Fact]
    public void TheBuildHasTheNewFilesTheDataLinesAndTheNewCharacter()
    {
        var (ws, content, mod) = Make();
        using (ws)
            VoiceExportKit.AssertBuild(Build(ws, mod), content);
    }

    /// <summary>The drop-in zip of each target holds the files and the merged <c>freelancer.ini</c>, and the engine
    /// readers find the voice, its lines and the sound in the zip.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDropInZipHoldsTheFilesAndTheDataLines(bool hd)
    {
        var (ws, content, mod) = Make();
        using (ws)
        {
            var build = Build(ws, mod);

            var package = DropInPackage.Write(build, mod.Manifest, Target(hd));

            Assert.Empty(package.Problems);
            VoiceExportKit.AssertDropIn(package.Bytes!, build, content, Path.Combine(ws.Root, "install"));
        }
    }

    /// <summary>The FLMM package of each target copies the files, adds the <c>[Data]</c> lines and adds the new
    /// character. It has no problem, because the voice content holds no mod text and the files of the test game are
    /// text.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFlmmPackageCopiesTheFilesAndAddsTheDataLinesAndTheCharacter(bool hd)
    {
        var (ws, content, mod) = Make();
        using (ws)
        {
            var build = Build(ws, mod, keepPlaceholders: true);

            var script = FlmmScript.Build(build, mod, FlmmHeader.Of(PublishTexts.Of(mod.Manifest), Target(hd)),
                probe: false);

            Assert.Empty(script.Problems);
            VoiceExportKit.AssertFlmm(script, build, content);
        }
    }

    /// <summary>The README of the drop-in zip and of the FLMM package names the voice bank of the mod. It also tells
    /// that a mod with a voice of the same name writes the same file (shared rule 1 of the content plan). The audio of
    /// the kit is recorded, so the README has no speech service line.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReadmeOfEachRetailPackageNamesTheVoiceBankAndTheClash(bool hd)
    {
        var (ws, _, mod) = Make();
        using (ws)
        {
            var texts = PublishTexts.Of(mod.Manifest);
            var dropIn = DropInPackage.Plan(Build(ws, mod), texts, Target(hd), null, flmmPackage: false).Readme!;
            var flmm = FlmmPackage.Plan(Build(ws, mod, keepPlaceholders: true), mod, texts, Target(hd), probe: false,
                null).Readme!;

            const string note = @"This mod adds voice banks to DATA\AUDIO: act_vane.utf. A mod with a voice of the " +
                                "same name writes the same file. Do not use the two mods together.";
            foreach (var readme in new[] { dropIn, flmm })
            {
                Assert.Contains("\r\n\r\n" + note + "\r\n", readme);
                Assert.DoesNotContain("speech service", readme);
            }
        }
    }
}
