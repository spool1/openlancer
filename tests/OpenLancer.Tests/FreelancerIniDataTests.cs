using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The <c>[Data]</c> lines that the active mod adds to <c>freelancer.ini</c> (see <see cref="FreelancerIniData"/>). The
/// editor writes them as the patch of <c>freelancer.ini</c>, only in format version 2, and only for the voices file and
/// the sounds file of the mod. The lists see a new line in the same session, before the save. The data is invented.
/// </summary>
public sealed class FreelancerIniDataTests
{
    private static readonly string VoicesFile = ContentPaths.VoicesFile("act");
    internal static readonly string VoicesValue = ContentPaths.DataValue(VoicesFile)!;

    private const string VoicesText = """
        [Voice]
        nickname = act_voice
        """;

    private static readonly string PatchText =
        $"[Data]\r\nol.append = true\r\nvoices = {VoicesValue}\r\n";

    /// <summary>A workspace of <see cref="ListWorkspace"/> whose mods have format version 2.</summary>
    internal static TestWorkspace Workspace(Dictionary<string, string>? lowerFiles = null,
        Dictionary<string, string>? activeFiles = null)
    {
        var ws = ListWorkspace.Create(lowerFiles, activeFiles);
        FormatVersion2(ws, "lower");
        FormatVersion2(ws, "act");
        return ws;
    }

    private static void FormatVersion2(TestWorkspace ws, string id) =>
        File.WriteAllText(Path.Combine(ws.ModFolder(id), ModManifest.FileName),
            $$"""{ "id": "{{id}}", "formatVersion": 2 }""");

    /// <summary>The new voices file of the mod and its line, as one edit.</summary>
    internal static EditCommand NewVoices() => EditCommand.Group("New voices",
    [
        EditCommand.NewFile(VoicesFile, ContentPathsTests.Sections(VoicesText)),
        FreelancerIniData.AddLine("voices", VoicesValue),
    ]);

    internal static bool HasVoice(EditSession session, string name) => session.Lists.List("voice")!.Find(name) != null;

    internal static string PatchFile(TestWorkspace ws) =>
        Path.Combine(ws.ModFolder("act"), Mod.PatchesFolder, ModOverlay.FreelancerIniPath);

    private static void AssertSaved(SaveResult result)
    {
        Assert.True(result.Saved, string.Join("\n", result.Problems));
        Assert.DoesNotContain(result.Problems, p => p.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void TheSaveWritesThePatchTextAndANewSessionReadsTheSameLines()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewVoices());

        AssertSaved(session.Save());

        Assert.Equal(PatchText, File.ReadAllText(PatchFile(ws)));
        Assert.Equal(new[] { new DataLine("voices", VoicesValue) }, session.DataLines!.Lines);
        Assert.False(session.DataLines.HasChanges);
        session.Dispose();
        var reopened = ws.Session("act");
        Assert.Equal(new[] { new DataLine("voices", VoicesValue) }, reopened.DataLines!.Lines);
        Assert.Contains(VoicesFile, reopened.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
        Assert.True(HasVoice(reopened, "act_voice"));
    }

    [Fact]
    public void ANewVoicesFileAndItsLineAreInTheRolesAndTheListsBeforeTheSave()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Assert.Equal([ListWorkspace.VoicesPath], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
        Assert.False(HasVoice(session, "act_voice"));
        var changes = new List<EditChange>();
        session.Changed += changes.Add;

        session.Execute(NewVoices());

        Assert.Equal([ListWorkspace.VoicesPath, VoicesFile], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
        Assert.True(HasVoice(session, "act_voice"));
        Assert.True(HasVoice(session, "pilot_f"));
        Assert.True(changes[^1].Structural);
        Assert.Contains(FreelancerIniData.Key, session.EditedPaths);
    }

    [Fact]
    public void TheNewFileAndItsLineAreOneUndoStep()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var world = session.WorldRevision;
        session.Execute(NewVoices());
        Assert.True(session.WorldRevision > world);

        session.Undo();
        Assert.False(HasVoice(session, "act_voice"));
        Assert.Equal([ListWorkspace.VoicesPath], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
        Assert.Empty(session.DataLines!.Lines);
        Assert.False(session.CanUndo);
        Assert.False(session.IsDirty);

        session.Redo();
        Assert.True(HasVoice(session, "act_voice"));
        Assert.Equal([ListWorkspace.VoicesPath, VoicesFile], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(new[] { new DataLine("voices", VoicesValue) }, session.DataLines.Lines);
    }

    /// <summary>A view can open freelancer.ini as a read-only document first. The key of the lines differs from its
    /// install path, so the undo, the redo and the save keep the two files apart.</summary>
    [Fact]
    public void TheReadOnlyDocumentOfFreelancerIniDoesNotTakeTheKeyOfTheLines()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var document = session.OpenDocument(ModOverlay.FreelancerIniPath)!;
        Assert.Equal(EditDocument.FreelancerIniRefusal, document.ReadOnlyReason);
        Assert.Equal("The editor changes only the [Data] lines of the mod in freelancer.ini.", document.ReadOnlyReason);

        session.Execute(NewVoices());
        session.Undo();
        Assert.Empty(session.DataLines!.Lines);
        session.Redo();
        Assert.True(HasVoice(session, "act_voice"));
        AssertSaved(session.Save());

        Assert.Equal(PatchText, File.ReadAllText(PatchFile(ws)));
        Assert.Same(document, session.OpenDocument(ModOverlay.FreelancerIniPath));
        Assert.DoesNotContain(ModOverlay.FreelancerIniPath, session.EditedPaths, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AddLineRefusesALineThatFreelancerIniAlreadyReads()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var e = Assert.Throws<InvalidOperationException>(() =>
            session.Execute(FreelancerIniData.AddLine("voices", @"audio\voices.ini")));
        Assert.Equal(@"freelancer.ini already reads audio\voices.ini.", e.Message);

        session.Execute(NewVoices());
        e = Assert.Throws<InvalidOperationException>(() =>
            session.Execute(FreelancerIniData.AddLine("Voices", VoicesValue.ToLowerInvariant())));
        Assert.Equal($"freelancer.ini already reads {VoicesValue.ToLowerInvariant()}.", e.Message);
        Assert.Single(session.DataLines!.Lines);
    }

    [Fact]
    public void AddLineRefusesAPathWithoutAFile()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var e = Assert.Throws<InvalidOperationException>(() =>
            session.Execute(FreelancerIniData.AddLine("voices", VoicesValue)));

        Assert.Contains($"have no file {VoicesValue} in the data folder", e.Message);
        Assert.False(session.CanUndo);
    }

    [Theory]
    [InlineData("equipment")]
    [InlineData("universe")]
    public void AddLineAndRemoveLineRefuseAKeyOtherThanVoicesAndSounds(string key)
    {
        var e = Assert.Throws<ArgumentException>(() => FreelancerIniData.AddLine(key, VoicesValue));
        Assert.Contains("only the [Data] lines voices and sounds", e.Message);
        Assert.Throws<ArgumentException>(() => FreelancerIniData.RemoveLine(key, VoicesValue));
        Assert.Throws<ArgumentException>(() => FreelancerIniData.AddLine("voices", " "));
    }

    [Fact]
    public void RemoveLineRefusesALineThatTheActiveModDoesNotAdd()
    {
        const string lowerValue = @"MODS\lower\voices.ini";
        using var ws = Workspace(lowerFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = $"[Data]\nol.append = true\nvoices = {lowerValue}\n",
            [@"files\DATA\MODS\lower\voices.ini"] = "[Voice]\nnickname = lower_voice\n",
        });
        var session = ws.Session("act");
        Assert.True(HasVoice(session, "lower_voice"));

        var e = Assert.Throws<InvalidOperationException>(() =>
            session.Execute(FreelancerIniData.RemoveLine("voices", lowerValue)));
        Assert.StartsWith($"The active mod does not add the line voices = {lowerValue}", e.Message);
        Assert.Throws<InvalidOperationException>(() =>
            session.Execute(FreelancerIniData.RemoveLine("voices", @"audio\voices.ini")));
        Assert.Throws<InvalidOperationException>(() =>
            session.Execute(FreelancerIniData.AddLine("voices", lowerValue)));
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void TheRemoveOfTheLastLineDeletesThePatch()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewVoices());
        AssertSaved(session.Save());
        Assert.True(File.Exists(PatchFile(ws)));

        session.Execute(EditCommand.Group("Delete voices",
        [
            FreelancerIniData.RemoveLine("voices", VoicesValue),
            EditCommand.DeleteFile(VoicesFile),
        ]));
        Assert.False(HasVoice(session, "act_voice"));
        AssertSaved(session.Save());

        Assert.False(File.Exists(PatchFile(ws)));
        Assert.Empty(session.DataLines!.Lines);
        Assert.Equal([ListWorkspace.VoicesPath], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AModWithAWholeFreelancerIniHasReadOnlyLines()
    {
        using var ws = Workspace(activeFiles: new()
        {
            [@"files\EXE\freelancer.ini"] = ListWorkspace.FreelancerIni,
        });
        var session = ws.Session("act");

        var e = Assert.Throws<EditException>(() => session.Execute(NewVoices()));

        Assert.Equal(EditErrorKind.Refused, e.Error.Kind);
        Assert.StartsWith("The active mod replaces freelancer.ini with a whole file", e.Message);
        Assert.Null(session.Get(new SectionRef(VoicesFile, new SectionIdentity("Voice", "act_voice"))));
        Assert.Equal([ListWorkspace.VoicesPath], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void APatchThatIsNotADataAppendHasReadOnlyLines()
    {
        using var ws = Workspace(activeFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Freelancer]\ndata path = ..\\other\n",
        });
        var session = ws.Session("act");

        var e = Assert.Throws<EditException>(() => session.Execute(NewVoices()));

        Assert.StartsWith("The patch of freelancer.ini of the active mod has other changes than [Data] lines", e.Message);
        Assert.Equal([ListWorkspace.VoicesPath], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AModOfFormatVersion1CannotAddALine()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");

        var e = Assert.Throws<EditException>(() => session.Execute(NewVoices()));

        Assert.Equal(EditErrorKind.Refused, e.Error.Kind);
        Assert.Equal(FreelancerIniData.FormatTooOld, e.Error.Detail);
        Assert.Equal("The mod uses formatVersion 1. A voice needs a [Data] line in freelancer.ini, and only " +
                     "formatVersion 2 can add one. Set formatVersion to 2 in mod.json.", e.Message);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void TheSaveGateRefusesALineWhoseFileIsGone()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewVoices());
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);

        session.Execute(EditCommand.DeleteFile(VoicesFile));

        var error = Assert.Single(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal($"The [Data] line voices = {VoicesValue} of the active mod names a file that does not exist. The " +
                     "merge refuses the line when the profile loads, so the game does not read the file. Make the file " +
                     "again, or remove the line.", error.Message);
        Assert.False(session.Save().Saved);
        Assert.False(File.Exists(PatchFile(ws)));
        Assert.Equal([ListWorkspace.VoicesPath], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);

        session.Undo();
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal([ListWorkspace.VoicesPath, VoicesFile], session.DataFiles.Paths("voices"), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The lines go into the freelancer.ini of the lower layer. When that file changes after the open, the
    /// patch would apply to old data, so the save stops and writes no patch.</summary>
    [Fact]
    public void AChangeOfTheLowerFreelancerIniAfterTheOpenStopsTheSave()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewVoices());
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni + "\n; changed on the disk\n");

        var result = session.Save();

        Assert.False(result.Saved);
        Assert.Contains(result.Problems, p => p.Severity == DiagnosticSeverity.Error &&
                                              p.Message.StartsWith("The base data, a lower mod or the mod list of the " +
                                                                   "profile changed after the profile opened"));
        Assert.False(File.Exists(PatchFile(ws)));
    }

    /// <summary>A mod has either a whole freelancer.ini or a patch of it, never both. When the mod gets a whole file
    /// after the open, the save stops and writes no patch.</summary>
    [Fact]
    public void AWholeFreelancerIniThatTheModGetsAfterTheOpenStopsTheSave()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewVoices());
        var whole = Path.Combine(ws.ModFolder("act"), Mod.FilesFolder, "EXE", "freelancer.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(whole)!);
        File.WriteAllText(whole, ListWorkspace.FreelancerIni);

        var result = session.Save();

        Assert.False(result.Saved);
        Assert.Contains(result.Problems, p => p.Severity == DiagnosticSeverity.Error &&
                                              p.Message == @"The active mod now replaces EXE\freelancer.ini with a " +
                                                           "whole file. Open the profile again.");
        Assert.False(File.Exists(PatchFile(ws)));
    }

    /// <summary>The save does not overwrite a patch that something outside the editor changed after the editor read
    /// it. A save with overwrite replaces it.</summary>
    [Fact]
    public void TheSaveDoesNotOverwriteAPatchThatChangedOnTheDisk()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewVoices());
        AssertSaved(session.Save());
        var byHand = PatchText + "; changed by hand\r\n";
        File.WriteAllText(PatchFile(ws), byHand);
        session.Execute(EditCommand.Group("Delete voices",
        [
            FreelancerIniData.RemoveLine("voices", VoicesValue),
            EditCommand.DeleteFile(VoicesFile),
        ]));

        var result = session.Save();

        Assert.False(result.Saved);
        Assert.Contains(result.Problems, p => p.Severity == DiagnosticSeverity.Error &&
                                              p.Message.StartsWith("Something outside the editor changed this file"));
        Assert.Equal(byHand, File.ReadAllText(PatchFile(ws)));
        AssertSaved(session.Save(overwrite: true));
        Assert.False(File.Exists(PatchFile(ws)));
    }

    /// <summary>The editor cannot remove a line of a key other than voices and sounds. So the error of such a line whose
    /// file is gone tells the user to remove it from the patch by hand.</summary>
    [Fact]
    public void TheErrorOfALineOfAnotherKeyTellsHowToRemoveIt()
    {
        using var ws = Workspace(activeFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nequipment = equip\\no_such.ini\n",
        });
        var session = ws.Session("act");

        var error = Assert.Single(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);

        Assert.EndsWith(@"Make the file again, or remove the line from the patch of EXE\freelancer.ini and open the " +
                        "profile again.", error.Message);
    }

    /// <summary>A change that adds a line and removes it again changes no state. So the session keeps its data lists
    /// and its world revision.</summary>
    [Fact]
    public void AChangeThatAddsALineAndRemovesItKeepsTheWorld()
    {
        using var ws = Workspace();
        ws.WriteBase(@"DATA\AUDIO\extra_voices.ini", "[Voice]\nnickname = ol_extra\n");
        var session = ws.Session("act");
        var lists = session.Lists;
        var revision = session.WorldRevision;
        var value = @"audio\extra_voices.ini";

        session.Execute(EditCommand.Group("Add and remove",
        [
            FreelancerIniData.AddLine("voices", value),
            FreelancerIniData.RemoveLine("voices", value),
        ]));

        Assert.Same(lists, session.Lists);
        Assert.Equal(revision, session.WorldRevision);
        Assert.False(session.DataLines!.HasChanges);
    }
}
