using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Cutscene;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// Rename and Delete in the row menu of the Cutscenes tab (section 2.2 rule 11 of the 1.0 content plan). Only the row of a
/// new cutscene of the active mod has them. They call <see cref="CutsceneFiles"/>, as <c>rename_item</c> and
/// <c>delete_items</c> do. A plan that leaves lines with "Missing" shows the plan dialog first, and the dialog lists these
/// lines. A deleted or moved saved file leaves the list at once, as in the Project window of Unity.
/// </summary>
public sealed class CutsceneBrowserTests
{
    private const string Flyby = CutsceneFilesTests.Flyby;
    private const string SaveStops = " The save stops until you fix it.";

    /// <summary>Only a new cutscene of the active mod has Rename and Delete. A retail script, a script of a lower mod, a
    /// patch and a whole file over a lower script keep their name.</summary>
    [Theory]
    [InlineData(ThnFileKind.NewHere, false, true)]
    [InlineData(ThnFileKind.Lower, false, false)]
    [InlineData(ThnFileKind.Lower, true, false)]
    [InlineData(ThnFileKind.PatchedHere, false, false)]
    [InlineData(ThnFileKind.PatchedHere, true, false)]
    [InlineData(ThnFileKind.WholeFileHere, true, false)]
    public void OnlyANewCutsceneHasRenameAndDelete(ThnFileKind kind, bool changedByLowerMod, bool items) =>
        Assert.Equal(items, CutsceneBrowser.HasFileItems(new ThnFileSource(kind, changedByLowerMod)));

    /// <summary>Both retail games play a new cutscene (#62). So the State row of the cutscene page and the Console line
    /// of New cutscene have no note about the retail games.</summary>
    [Fact]
    public void TheTextsOfANewCutsceneHaveNoNoteAboutTheRetailGames()
    {
        var source = new ThnFileSource(ThnFileKind.NewHere, false);

        Assert.Equal("New here", ThnPage.StateText(source, unsaved: false));
        Assert.Equal("New here, with unsaved edits", ThnPage.StateText(source, unsaved: true));
        Assert.Equal("Patched here, with unsaved edits",
            ThnPage.StateText(new ThnFileSource(ThnFileKind.PatchedHere, false), unsaved: true));
        Assert.Equal($"New cutscene {Flyby}. The next save writes it.", CutsceneBrowser.CreatedLine(Flyby));
    }

    /// <summary>
    /// The sources of the session give the items to a new cutscene before and after its save, and to no retail script,
    /// patch or script of a lower mod. The rows with the items are the rows that <see cref="CutsceneFiles"/> takes.
    /// </summary>
    [Fact]
    public void TheRowsWithTheItemsAreTheRowsThatTheFileCommandsTake()
    {
        const string lowScript = @"DATA\MODS\low\CUTSCENES\low.thn";
        using var ws = ThnSessions.Workspace(lowFiles: new Dictionary<string, string> { [@"files\" + lowScript] = ThnSessions.Script });
        var session = ws.Session("act");
        session.Execute(ThnEdits.NewCutscene(Flyby, ThnTemplates.NewSpaceScript()));
        var unsaved = session.CutsceneSource(Flyby);
        var retail = session.CutsceneSource(ThnSessions.ScriptPath);
        session.Execute(ThnEdits.SetDuration(ThnSessions.ScriptPath, 9));
        Assert.True(session.Save().Saved);

        Assert.True(CutsceneBrowser.HasFileItems(unsaved));
        Assert.True(CutsceneBrowser.HasFileItems(session.CutsceneSource(Flyby)));
        Assert.Null(CutsceneFiles.Lock(session, Flyby));
        Assert.False(CutsceneBrowser.HasFileItems(retail));
        foreach (var path in new[] { ThnSessions.ScriptPath, lowScript })
        {
            Assert.False(CutsceneBrowser.HasFileItems(session.CutsceneSource(path)), path);
            Assert.Equal(CutsceneFiles.NotNewCutscene, CutsceneFiles.Lock(session, path)?.Detail);
        }
    }

    /// <summary>
    /// The dialog of a rename lists each line that keeps the old path and shows "Missing": a room line and a mission line
    /// of the lower layer. The dialog of a delete lists each line that names the script. Each of these lines stops the
    /// save.
    /// </summary>
    [Fact]
    public void TheDialogListsTheLinesThatShowMissing()
    {
        var deck = new SectionRef(CutsceneFilesTests.DeckPath, new SectionIdentity("Room_Info", null));
        var bar = new SectionRef(CutsceneFilesTests.BarPath, new SectionIdentity("Room_Info", null));
        using var ws = CutsceneFilesTests.Install(CutsceneFilesTests.Trigger + "[Trigger]\nnickname = t2\nsystem = Zz02\n" +
                                                  "Act_CallThorn = " + CutsceneFilesTests.FlybyValue + "\n",
            deck: $"set_script = {CutsceneFilesTests.FlybyValue}\n");
        var session = ws.Session("act");
        CutsceneFilesTests.NewFlyby(session);
        CutsceneFilesTests.AddLines(session);
        const string lowerLine = "The active mod does not change a line of the lower layer, so this line keeps the old " +
                                 "path. The game does not find the cutscene of this line.";

        var rename = CutsceneFiles.Rename(session, Flyby, "flyby_2");
        var delete = CutsceneFiles.Delete(session, [Flyby]);

        Assert.Equal((true, true), (rename.NeedsConfirmation, delete.NeedsConfirmation));
        Assert.Equal(
        [
            $"{deck.Id} 'set_script' in zz02_01_deck.ini. {lowerLine}{SaveStops}",
            $"{Assert.Single(rename.MissionMissing).Ref} 'Act_CallThorn'. {lowerLine}{SaveStops}",
        ], PlanDialog.MissingLines(rename));
        var lines = PlanDialog.MissingLines(delete).ToList();
        Assert.Equal(4, lines.Count);
        Assert.Single(lines, l => l.StartsWith($"{bar.Id} 'set_script' in zz02_01_bar.ini. ", System.StringComparison.Ordinal));
        Assert.Single(lines, l => l.StartsWith($"{deck.Id} 'set_script' in zz02_01_deck.ini. ", System.StringComparison.Ordinal));
        Assert.Equal(2, lines.Count(l => l.Contains(
            "'Act_CallThorn'. The game plays no cutscene for this line, because the file is gone.", System.StringComparison.Ordinal)));
        Assert.All(lines, l => Assert.EndsWith(SaveStops, l, System.StringComparison.Ordinal));
    }

    /// <summary>
    /// A saved new cutscene that W deletes leaves the rows of the tab at once, also when the game data still has its file.
    /// An undo gives the row back. After a rename, the row of the new path replaces the row of the old path. The count
    /// of the toolbar follows the rows.
    /// </summary>
    [Fact]
    public void ADeletedOrMovedSavedCutsceneLeavesTheRowsBeforeTheSave()
    {
        using var ws = CutsceneFilesTests.Install();
        var session = ws.Session("act");
        CutsceneFilesTests.NewFlyby(session);
        Assert.True(session.Save().Saved);
        string[] data = [ThnSessions.ScriptPath, Flyby];
        var catalog = new CutsceneCatalog(data);

        List<string> Rows()
        {
            catalog.SetUnsaved(session.NewCutscenes.Select(p => (p, session.Cutscene(p)!)),
                p => data.Contains(p, VfsPath.Comparer), session.GoneCutscenes);
            Assert.Equal(catalog.All.Count(), catalog.Count);
            return [.. catalog.All.Select(e => e.Path)];
        }

        Assert.Equal(data, Rows(), VfsPath.Comparer);
        Assert.Empty(session.GoneCutscenes);

        session.Execute(CutsceneFiles.Delete(session, [Flyby]).Command!);
        Assert.Equal([Flyby], session.GoneCutscenes, VfsPath.Comparer);
        Assert.Equal([ThnSessions.ScriptPath], Rows(), VfsPath.Comparer);

        session.Undo();
        Assert.Empty(session.GoneCutscenes);
        Assert.Equal(data, Rows(), VfsPath.Comparer);

        session.Execute(CutsceneFiles.Rename(session, Flyby, "flyby_2").Command!);
        Assert.Equal([ThnSessions.ScriptPath, CutsceneFilesTests.Renamed], Rows(), VfsPath.Comparer);
    }

    /// <summary>A new cutscene that the session never saved has no file. Its delete removes its row through the new
    /// cutscenes, so it is not in the gone list.</summary>
    [Fact]
    public void AnUnsavedNewCutsceneIsNotInTheGoneList()
    {
        using var ws = CutsceneFilesTests.Install();
        var session = ws.Session("act");
        CutsceneFilesTests.NewFlyby(session);

        session.Execute(CutsceneFiles.Delete(session, [Flyby]).Command!);

        Assert.Empty(session.GoneCutscenes);
        Assert.Empty(session.NewCutscenes);
    }
}
