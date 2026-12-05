using System.IO;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.Schema;
using LibreLancer.Data.Schema.Interface;
using LibreLancer.Interface;
using LibreLancer.Resources;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Thn;
using OpenLancer.Runtime.Play;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The load of a hot reload refuses a play view with merge errors (section 12.2 of the M4 design), as the start of a play
/// refuses it. The game then keeps its data. When the game takes the new data, the sound manager forgets its loaded
/// sounds. <c>PlayReloadRetailTests</c> has the retail proofs of the reload.
/// </summary>
public sealed class PlayReloadTests
{
    [Fact]
    public void ALoadOfAViewWithMergeErrorsThrowsWithTheErrors()
    {
        using var ws = new TestWorkspace();
        ws.Mod("act", new() { [@"patches\DATA\missing.ini"] = "[Good]\nnickname = g1\nprice = 1\n" });
        ws.WriteProfile("act");

        var refused = Assert.Throws<ModLoadException>(() => PlayReload.Load(ws.ProfilePath, "act"));

        Assert.Contains("The mods of the play have merge errors:", refused.Message);
        Assert.Contains("does not exist.", refused.Message);
    }

    /// <summary>
    /// The swap of new data makes the sound manager forget its loaded sounds and voice banks (engine change OL-0092). So
    /// a voice line that a save changed during the play plays its new audio. When the game keeps its old data, the
    /// sounds stay.
    /// </summary>
    [Fact]
    public void ASwapOfNewDataMakesTheSoundManagerForgetItsLoadedSounds()
    {
        using var ws = new TestWorkspace();
        // A freelancer.ini without the resource DLLs, so the game data loads no string resources.
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n");
        ws.WriteBase(@"DATA\INTERFACE\BASESIDE\navbar.ini", "[NavBar]\n");
        ws.Mod("act", new());
        ws.WriteProfile("act");
        var files = PlayView.Build(ModProfile.Load(ws.ProfilePath), "act").CreateFileSystem();
        var unloads = 0;
        var gameData = new GameDataManager(new GameItemDb(files), new ServerResourceManager(null, files));
        // OpenLancer.Tests has a PlayGame of its own, so the name of the parts of the game is in full.
        var game = new Runtime.Play.PlayGame(files, gameData, new UiData(), new SaveGameFolder(), () => unloads++);
        var data = NewData(ws);
        var otherBase = Directory.CreateDirectory(Path.Combine(ws.Root, "other-base")).FullName;
        var otherData = data with
        {
            Overlay = ModOverlay.Build(otherBase, [], TestWorkspace.FakeDllWriter.Instance, ThnScripts.Evaluator),
        };

        Assert.NotNull(PlayReload.Swap(otherData, game));
        Assert.Equal(0, unloads);

        Assert.Null(PlayReload.Swap(data, game));
        Assert.Equal(1, unloads);
        Assert.Same(data.Items, game.Data.Items);
    }

    /// <summary>The data of a reload with only the tables that a swap copies to the UI. A full load needs the files of
    /// a real game.</summary>
    private static PlayData NewData(TestWorkspace ws)
    {
        var overlay = PlayView.Build(ModProfile.Load(ws.ProfilePath), "act");
        var items = new GameItemDb(overlay.CreateFileSystem());
        items.Ini.BaseNavBar = new BaseNavBarIni(items.Ini.Freelancer.DataPath, items.VFS);
        items.Ini.Rollover = new RolloverIni();
        return new PlayData(overlay, items, new NavmapIcons());
    }
}
